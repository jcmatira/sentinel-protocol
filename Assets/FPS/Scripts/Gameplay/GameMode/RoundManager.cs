using UnityEngine;

namespace Unity.FPS.Gameplay
{
    /// <summary>
    /// The four phases of a round:
    ///
    ///   Warmup -> InCombat -> RoundEnd -> Intermission
    ///
    /// The server is the only machine that advances the phases; clients just apply the value
    /// broadcast by <c>NetworkSession</c>, so both peers always agree on what the round is doing.
    ///
    /// Warmup is a grace period before the mission clock starts - <see cref="GameModeManager"/>
    /// keeps its clock paused until combat begins, so the countdown cannot be eaten while the
    /// level intro banner is still on screen.
    ///
    /// InCombat is driven by <see cref="GameModeManager"/>: it lasts until the mission outcome is
    /// no longer <c>InProgress</c>. RoundEnd shows the round result banner, Intermission the pause
    /// before the next round. In a network session (best-of-5) the NetworkSession watches the
    /// end of Intermission and either reloads the level for the next round or lets the
    /// GameFlowManager load the win/lose scene; offline, the stock GameFlowManager owns the
    /// transition as before.
    ///
    /// The match score (rounds won, best of <see cref="RoundsToWin"/>) lives here because the
    /// HUD displays it, but this component is destroyed with the level on every round reload -
    /// the server's NetworkSession mirrors the values and seeds them back in on the next load.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("FPS/Game Mode/Round Manager")]
    public class RoundManager : MonoBehaviour
    {
        public enum Phase
        {
            Warmup = 0,
            InCombat = 1,
            RoundEnd = 2,
            Intermission = 3
        }

        /// <summary>Who took the last round. Replicated so clients can show the same banner.</summary>
        public enum RoundResult
        {
            None = 0,
            PlayersWon = 1,
            BotsWon = 2
        }

        /// <summary>Rounds a side must win to take the match (best of five).</summary>
        public const int RoundsToWin = 3;

        [Header("Phase durations (seconds)")]
        [Tooltip("Grace period before the mission clock starts counting down")]
        public float WarmupDuration = 5f;

        [Tooltip("How long the result banner is shown before the level transitions")]
        public float RoundEndDuration = 4f;

        [Tooltip("Pause between the result banner and the next level or the menu")]
        public float IntermissionDuration = 3f;

        /// <summary>Current phase of the round.</summary>
        public Phase CurrentPhase { get; private set; } = Phase.Warmup;

        /// <summary>
        /// Seconds left in this phase. During <see cref="Phase.InCombat"/> this mirrors the
        /// mission clock, so the HUD can show one countdown for the whole round.
        /// </summary>
        public float PhaseTimeRemaining { get; private set; }

        /// <summary>
        /// False on networked clients: the server owns the phase transitions and the client only
        /// displays the replicated value.
        /// </summary>
        public bool IsAuthoritative { get; private set; } = true;

        public void SetAuthoritative(bool authoritative) => IsAuthoritative = authoritative;

        // ---------- best-of-5 match score ----------
        // Server-owned; clients receive a copy on the game-state heartbeat.

        /// <summary>Number of the round currently being played (starts at 1).</summary>
        public int RoundNumber { get; private set; } = 1;

        /// <summary>Rounds won by the players.</summary>
        public int PlayerRoundWins { get; private set; }

        /// <summary>Rounds won by the bots (squad wiped or timed out).</summary>
        public int BotRoundWins { get; private set; }

        /// <summary>Who took the most recent round.</summary>
        public RoundResult LastRoundResult { get; private set; } = RoundResult.None;

        /// <summary>True once a side has won <see cref="RoundsToWin"/> rounds.</summary>
        public bool MatchOver => PlayerRoundWins >= RoundsToWin || BotRoundWins >= RoundsToWin;

        /// <summary>True when the players took the match.</summary>
        public bool PlayersWonMatch => PlayerRoundWins >= RoundsToWin;

        GameModeManager m_Mode;

        /// <summary>Server: switches to a phase and restarts its countdown.</summary>
        public void Begin(Phase phase, float duration) => ApplyPhase(phase, duration);

        /// <summary>
        /// Server: seeds the match score when the level (re)loads. Only the server calls this;
        /// clients get the score from the heartbeat.
        /// </summary>
        public void ApplyMatchState(int roundNumber, int playerWins, int botWins, RoundResult lastResult)
        {
            RoundNumber = Mathf.Max(1, roundNumber);
            PlayerRoundWins = Mathf.Max(0, playerWins);
            BotRoundWins = Mathf.Max(0, botWins);
            LastRoundResult = lastResult;
        }

        /// <summary>Client: applies the authoritative phase and match score broadcast by the server.</summary>
        public void ApplyNetworkState(int phase, float timeRemaining, int roundNumber, int playerWins,
            int botWins, int lastResult)
        {
            // Match score first: the RoundEnd transition below may show a banner that reads it.
            ApplyMatchState(roundNumber, playerWins, botWins,
                (RoundResult) Mathf.Clamp(lastResult, (int) RoundResult.None, (int) RoundResult.BotsWon));

            ApplyPhase((Phase) Mathf.Clamp(phase, (int) Phase.Warmup, (int) Phase.Intermission),
                timeRemaining);
        }

        void ApplyPhase(Phase phase, float duration)
        {
            Phase previous = CurrentPhase;
            CurrentPhase = phase;
            PhaseTimeRemaining = Mathf.Max(0f, duration);

            ResolveMode();

            // Both roles show the banner from this one place: the server has just recorded
            // the result, and the client has just applied the replicated score.
            if (previous == Phase.InCombat && phase == Phase.RoundEnd && m_Mode != null &&
                m_Mode.BestOfFive)
            {
                m_Mode.ShowRoundEndBanner(MatchOver, LastRoundResult == RoundResult.PlayersWon,
                    PlayerRoundWins, BotRoundWins);
            }

            ApplyPhaseRules();
        }

        void Start()
        {
            ResolveMode();

            // A client is told what to do by the server, so it must not pick its own phase.
            if (IsAuthoritative)
                Begin(Phase.Warmup, WarmupDuration);
        }

        void Update()
        {
            if (!IsAuthoritative)
                return;

            ResolveMode();

            if (CurrentPhase == Phase.InCombat)
            {
                if (m_Mode == null)
                    return;

                // The mission clock is this phase's timer.
                PhaseTimeRemaining = m_Mode.TimeRemaining;

                if (!m_Mode.IsRunning)
                {
                    // The round is over: credit the win before the phase transition, so the
                    // RoundEnd banner reads an up-to-date match score.
                    if (m_Mode.BestOfFive)
                        RecordRoundResult();

                    Begin(Phase.RoundEnd, RoundEndDuration);
                }

                return;
            }

            PhaseTimeRemaining -= Time.deltaTime;
            if (PhaseTimeRemaining > 0f)
                return;

            switch (CurrentPhase)
            {
                case Phase.Warmup:
                    Begin(Phase.InCombat, m_Mode != null ? m_Mode.TimeRemaining : 0f);
                    break;

                case Phase.RoundEnd:
                    Begin(Phase.Intermission, IntermissionDuration);
                    break;

                case Phase.Intermission:
                    // Terminal: the GameFlowManager owns the fade and the scene load from here.
                    PhaseTimeRemaining = 0f;
                    break;
            }
        }

        void ApplyPhaseRules()
        {
            ResolveMode();

            if (m_Mode != null)
                m_Mode.CombatActive = CurrentPhase == Phase.InCombat;
        }

        /// <summary>
        /// Server: credits the finished round to the side that took it. Victory means the bots
        /// are all destroyed; either defeat (squad wiped or timeout) means the bots took it.
        /// </summary>
        void RecordRoundResult()
        {
            if (m_Mode.CurrentOutcome == GameModeManager.Outcome.Victory)
            {
                PlayerRoundWins++;
                LastRoundResult = RoundResult.PlayersWon;
            }
            else
            {
                BotRoundWins++;
                LastRoundResult = RoundResult.BotsWon;
            }

            RoundNumber++;
        }

        void ResolveMode()
        {
            if (m_Mode == null)
                m_Mode = FindAnyObjectByType<GameModeManager>();
        }
    }
}
