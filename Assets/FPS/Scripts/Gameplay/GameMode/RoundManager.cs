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
    /// no longer <c>InProgress</c>. RoundEnd covers the result banner, Intermission the pause
    /// before the level changes. The actual fade and scene load stay with the Microgame's
    /// GameFlowManager, which already owns them.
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

        GameModeManager m_Mode;

        /// <summary>Server: switches to a phase and restarts its countdown.</summary>
        public void Begin(Phase phase, float duration)
        {
            CurrentPhase = phase;
            PhaseTimeRemaining = Mathf.Max(0f, duration);
            ApplyPhaseRules();
        }

        /// <summary>Client: applies the authoritative phase broadcast by the server.</summary>
        public void ApplyNetworkState(int phase, float timeRemaining)
        {
            CurrentPhase = (Phase) Mathf.Clamp(phase, (int) Phase.Warmup, (int) Phase.Intermission);
            PhaseTimeRemaining = Mathf.Max(0f, timeRemaining);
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
                    Begin(Phase.RoundEnd, RoundEndDuration);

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

        void ResolveMode()
        {
            if (m_Mode == null)
                m_Mode = FindAnyObjectByType<GameModeManager>();
        }
    }
}
