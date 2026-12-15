using Unity.FPS.AI;
using Unity.FPS.Game;
using UnityEngine;
using UnityEngine.AI;

namespace Unity.FPS.Gameplay
{
    /// <summary>
    /// "Blackout Protocol" - a small, self-contained gameplay mode for the FPS Microgame.
    ///
    /// This script also drives the four-level campaign:
    ///   Level 1 (Level01_Foundry / FOUNDRY)    -> Level 2 (Level02_Observatory / OBSERVATORY)
    ///   -> Level 3 (Level03_Depot / DEPOT)      -> Level 4 (Level04_Core / CORE) -> WinScene
    ///
    /// RULES
    ///  * Destroy every hostile bot in the level.
    ///  * You have a limited amount of time (TimeLimit). The clock counts down while playing.
    ///  * Every kill is worth ScorePerKill points and buys TimeBonusPerKill extra seconds.
    ///  * Sprint is disabled while the mode is active (heavy combat gear).
    ///  * You have one life: no respawn.
    ///
    /// VICTORY
    ///  * Every hostile bot is destroyed before the clock reaches 00:00.
    ///  * Leftover seconds are converted to bonus points.
    ///
    /// DEFEAT
    ///  * The player dies, OR
    ///  * The clock reaches 00:00.
    ///
    /// The script reuses the Microgame's own events (EnemyKillEvent / AllObjectivesCompletedEvent /
    /// PlayerDeathEvent) so the victory screen, the defeat screen and the fade-out still come from
    /// the stock GameFlowManager.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("FPS/Game Mode/Game Mode Manager")]
    public class GameModeManager : MonoBehaviour
    {
        public const string ScorePrefsKey = "BlackoutProtocol.Score";
        public enum Outcome
        {
            InProgress,
            Victory,
            Defeat
        }

        public enum EndReason
        {
            None,
            AllBotsDestroyed,
            TimeExpired,
            PlayerKilled
        }

        [Header("Mission")] [Tooltip("Name shown at the top of the mission HUD")]
        public string MissionName = "BLACKOUT PROTOCOL";

        [Tooltip("Objective the player must complete to win")]
        public string ObjectiveText = "Destroy every hostile bot before the clock runs out";

        [Tooltip("Seconds the player has to finish the mission")]
        public float TimeLimit = 150f;

        [Header("Level")] [Tooltip("Level number shown on the HUD and the intro banner")]
        public int LevelNumber = 1;

        [Tooltip("Level name shown on the HUD and the intro banner")]
        public string LevelName = "FOUNDRY";

        [Tooltip("Scene loaded when this level is won. Leave empty to use the stock WinScene.")]
        public string NextLevelSceneName = "";

        [Tooltip("Start with the score saved by the previous level")]
        public bool CarryScoreFromPreviousLevel = false;

        [Tooltip("Save the score so the next level can continue it")]
        public bool CarryScoreToNextLevel = true;

        [Header("Scoring")] [Tooltip("Points awarded for every enemy killed")]
        public int ScorePerKill = 100;

        [Tooltip("Extra seconds added to the clock for every enemy killed")]
        public float TimeBonusPerKill = 5f;

        [Tooltip("Points awarded for every second left on the clock when winning")]
        public int ScorePerRemainingSecond = 10;

        [Header("Rules")] [Tooltip("Rule: the player cannot sprint while this mode is active")]
        public bool DisableSprint = true;

        [Tooltip("Rule: the jetpack stays offline for the whole mission")]
        public bool DisableJetpack = true;

        [Header("References (auto-found when empty)")] [Tooltip("Player in the scene")]
        public PlayerCharacterController Player;

        [Tooltip("Enemy manager used to display how many bots are left")]
        public EnemyManager Enemies;

        GameModeHUD m_Hud;

        public float TimeRemaining { get; private set; }
        public int Kills { get; private set; }
        public int Score { get; private set; }
        public Outcome CurrentOutcome { get; private set; } = Outcome.InProgress;
        public EndReason Reason { get; private set; } = EndReason.None;

        public bool IsRunning => CurrentOutcome == Outcome.InProgress;

        /// <summary>
        /// True once the <em>mission</em> is decided, which is not the same thing as
        /// <see cref="CurrentOutcome"/> leaving <see cref="Outcome.InProgress"/>: in a
        /// best-of-5 that flips after every round, while the mission is still running.
        /// Set from the match end on every role, and from the offline win/loss paths.
        /// </summary>
        public bool MatchOver { get; private set; }

        /// <summary>
        /// Driven by <see cref="RoundManager"/>: false while the round is in its Warmup phase,
        /// which pauses the mission clock. Defaults to true so a scene without a RoundManager
        /// behaves exactly as it did before the round state machine existed.
        /// </summary>
        public bool CombatActive { get; set; } = true;

        /// <summary>
        /// False on networked clients: the server owns the clock, score and loss condition,
        /// and the client only displays the replicated values.
        /// </summary>
        public bool IsAuthoritative { get; private set; } = true;

        public void SetAuthoritative(bool authoritative) => IsAuthoritative = authoritative;

        /// <summary>
        /// True while a network session runs the round. Local death then stops ending the
        /// round on this machine: the server calls <see cref="DefeatByElimination"/> once
        /// every player is down, and the result is replicated to the clients.
        /// </summary>
        public bool NetworkedMode { get; set; }

        /// <summary>
        /// True while a best-of-5 match runs (set by the network session whenever the level
        /// has a RoundManager). Round outcomes then show a round banner instead of the
        /// mission banner - the mission banner only appears when the match itself is over.
        /// </summary>
        public bool BestOfFive { get; set; }

        /// <summary>Applies the server's authoritative mission state to a client.</summary>
        public void ApplyNetworkState(float timeRemaining, int kills, int score)
        {
            TimeRemaining = Mathf.Max(0f, timeRemaining);
            Kills = kills;
            Score = score;
        }

        /// <summary>Text shown as the level heading on the HUD and intro banner.</summary>
        public string LevelLabel => "LEVEL " + LevelNumber + " · " + LevelName;

        public int TotalEnemies => Enemies != null ? Enemies.NumberOfEnemiesTotal : 0;
        public int EnemiesRemaining => Enemies != null ? Enemies.NumberOfEnemiesRemaining : 0;

        /// <summary>Rules displayed on the HUD. Kept in one place so the on-screen text always matches the code.</summary>
        public string RulesText
        {
            get
            {
                string killRule = ScorePerKill + " pts & +" + TimeBonusPerKill.ToString("0.#") + "s per kill";
                string restrictions = DisableSprint ? "no sprint" : "sprint allowed";
                string roundRule = BestOfFive
                    ? "\nBEST OF " + (RoundManager.RoundsToWin * 2 - 1) +
                      "   first to " + RoundManager.RoundsToWin
                    : string.Empty;

                return "RULES  " + killRule + "  ·  " + restrictions + "\n" +
                       "WIN  all bots down     LOSE  death or 00:00" + roundRule;
            }
        }

        void Awake()
        {
            if (TimeLimit <= 0f)
                TimeLimit = 150f;

            if (Player == null)
                Player = FindAnyObjectByType<PlayerCharacterController>();

            if (Enemies == null)
                Enemies = FindAnyObjectByType<EnemyManager>();

            TimeRemaining = TimeLimit;

            ApplyActionRules();
        }

        /// <summary>
        /// Fallback configuration used when the mode auto-installs itself (no GameModeManager
        /// saved in the scene). It keeps every level playable even if the Level Setup tool
        /// was not run, and it never overrides values saved in the Inspector.
        ///
        /// The values come from <see cref="MatchFlowManager"/>, which owns the campaign table
        /// and the rotation between missions.
        /// </summary>
        public void ApplyLevelDefaults(string sceneName)
        {
            if (!MatchFlowManager.TryGetMission(sceneName, out MatchFlowManager.MissionInfo mission))
                return;

            LevelNumber = mission.LevelNumber;
            LevelName = mission.MapName;
            TimeLimit = mission.TimeLimit;

            // "" after the last mission: the stock WinScene takes over from there.
            string nextScene = MatchFlowManager.NextSceneAfter(sceneName);
            NextLevelSceneName = nextScene == null || nextScene == MatchFlowManager.EndSceneName
                ? string.Empty
                : nextScene;

            CarryScoreFromPreviousLevel = mission.LevelNumber > 1;
            CarryScoreToNextLevel = true;
        }

        void Start()
        {
            // TimeRemaining is set here (not Awake) so configuration applied between
            // AddComponent and Start - e.g. ApplyLevelDefaults - is respected.
            TimeRemaining = TimeLimit;

            EventManager.AddListener<EnemyKillEvent>(OnEnemyKilled);
            EventManager.AddListener<AllObjectivesCompletedEvent>(OnAllObjectivesCompleted);
            EventManager.AddListener<PlayerDeathEvent>(OnPlayerDeath);

            ApplyLevelFlow();

            m_Hud = GameModeHUD.Create(this);
            MissionChatter.Create(this);

            // The Microgame's NavMeshSurface can add its data a frame after the enemies'
            // NavMeshAgents initialize in a build, which logs "Failed to create agent".
            // Re-enabling those agents once the navmesh exists fixes them.
            StartCoroutine(RecoverNavMeshAgents());
        }

        void ApplyLevelFlow()
        {
            if (CarryScoreFromPreviousLevel)
                Score = PlayerPrefs.GetInt(ScorePrefsKey, 0);

            // The campaign table decides where a win goes: the next mission, or the WinScene
            // after the last one. A scene the table does not know keeps its own configured
            // NextLevelSceneName, so hand-made levels behave exactly as before.
            string sceneName = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            string nextScene = MatchFlowManager.NextSceneAfter(sceneName);

            if (nextScene == null)
                nextScene = NextLevelSceneName;

            if (string.IsNullOrEmpty(nextScene))
                nextScene = MatchFlowManager.EndSceneName;

            GameFlowManager flow = FindAnyObjectByType<GameFlowManager>();
            if (flow != null)
                flow.WinSceneName = nextScene;
            else
                Debug.LogWarning("[Game Mode] No GameFlowManager found; cannot route to " + nextScene);
        }

        System.Collections.IEnumerator RecoverNavMeshAgents()
        {
            yield return null;

            NavMeshAgent[] agents = FindObjectsByType<NavMeshAgent>();
            for (int i = 0; i < agents.Length; i++)
            {
                if (!agents[i].enabled || !agents[i].isOnNavMesh)
                {
                    agents[i].enabled = false;
                    agents[i].enabled = true;
                }
            }
        }

        void Update()
        {
            if (!IsAuthoritative || !IsRunning || !CombatActive)
                return;

            TimeRemaining -= Time.deltaTime;

            if (TimeRemaining <= 0f)
            {
                TimeRemaining = 0f;
                Defeat(EndReason.TimeExpired);
            }
        }

        void OnEnemyKilled(EnemyKillEvent evt)
        {
            if (!IsAuthoritative || !IsRunning)
                return;

            Kills++;
            Score += ScorePerKill;
            TimeRemaining += TimeBonusPerKill;

            // small feedback toast, reusing the Microgame notification system
            DisplayMessageEvent message = Events.DisplayMessageEvent;
            message.Message = "+" + ScorePerKill + " pts  ·  +" + TimeBonusPerKill.ToString("0.#") + "s";
            message.DelayBeforeDisplay = 0f;
            EventManager.Broadcast(message);
        }

        void OnAllObjectivesCompleted(AllObjectivesCompletedEvent evt)
        {
            if (!IsAuthoritative || !IsRunning)
                return;

            // the stock "Eliminate all the enemies" objective was completed -> that is our victory condition
            Score += Mathf.RoundToInt(TimeRemaining) * ScorePerRemainingSecond;
            CurrentOutcome = Outcome.Victory;
            Reason = EndReason.AllBotsDestroyed;

            if (CarryScoreToNextLevel)
            {
                PlayerPrefs.SetInt(ScorePrefsKey, Score);
                PlayerPrefs.Save();
            }

            // Offline the mission itself is the result; a best-of-5 is only decided once a
            // side has won RoundsToWin rounds, which ShowRoundEndBanner records instead.
            if (!BestOfFive)
            {
                MatchOver = true;
                RecordMissionOutcome(true, 0, 0);
            }

            // In a best-of-5 the round banner comes from the RoundManager the moment the
            // phase flips to RoundEnd, so the mission banner is reserved for the match end.
            if (m_Hud != null && !BestOfFive)
                m_Hud.ShowEnd(true, "All hostile bots destroyed", Score,
                    MatchFlowManager.NextMissionLine(CurrentScene()));
        }

        void OnPlayerDeath(PlayerDeathEvent evt)
        {
            if (NetworkedMode)
                return;

            Defeat(EndReason.PlayerKilled);
        }

        /// <summary>
        /// Server: every player is down, so the round is lost. Broadcasts the player death
        /// event afterwards because the owning player suppresses its own death event in a
        /// network session, and the GameFlowManager still needs to know the mission is over.
        /// </summary>
        public void DefeatByElimination()
        {
            if (!IsRunning)
                return;

            Defeat(EndReason.PlayerKilled);
            EventManager.Broadcast(Events.PlayerDeathEvent);
        }

        /// <summary>Client: shows the round result the server decided.</summary>
        public void ApplyNetworkOutcome(int outcome, int reason)
        {
            if (IsAuthoritative || CurrentOutcome != Outcome.InProgress)
                return;

            if (outcome == (int) Outcome.InProgress)
                return;

            CurrentOutcome = (Outcome) outcome;
            Reason = (EndReason) reason;

            // A best-of-5 match end reaches clients through ShowRoundEndBanner instead.
            if (!BestOfFive)
                MatchOver = true;

            if (m_Hud == null || BestOfFive)
                return;

            if (CurrentOutcome == Outcome.Victory)
            {
                m_Hud.ShowEnd(true, "All hostile bots destroyed", Score);
            }
            else
            {
                string subtitle = Reason == EndReason.TimeExpired
                    ? "The clock ran out."
                    : "You were eliminated.";
                m_Hud.ShowEnd(false, subtitle, Score);
            }
        }

        /// <summary>
        /// Shows the round result banner at the end of a best-of-5 round. Called by the
        /// RoundManager on both roles, so the server and the clients always show the same
        /// text. When the round also decided the match, the mission banner is shown instead
        /// and the result is written to the session record for the final summary.
        /// </summary>
        public void ShowRoundEndBanner(bool matchOver, bool playersWon, int playerWins, int botWins)
        {
            if (!BestOfFive)
                return;

            // Both roles run this: the server from its own phase transition, the clients
            // from the replicated phase, so every peer records the same session.
            if (matchOver)
            {
                MatchOver = true;
                RecordMissionOutcome(playersWon, playerWins, botWins);
            }

            if (m_Hud == null)
                return;

            string reason = CurrentOutcome == Outcome.Victory
                ? "All hostile bots destroyed"
                : Reason == EndReason.TimeExpired
                    ? "The clock ran out."
                    : "Your squad was eliminated.";

            if (matchOver)
            {
                // The subtitle keeps the story reason; the detail line carries the tally
                // and where the squad goes next.
                m_Hud.ShowEnd(playersWon, reason, Score,
                    MatchFlowManager.EndBannerDetail(CurrentScene(), playersWon, playerWins, botWins));
            }
            else
            {
                m_Hud.ShowRoundResult(playersWon, reason, playerWins, botWins);
            }
        }

        /// <summary>Mirrors the mission result into <see cref="MatchFlowManager"/>'s session record.</summary>
        void RecordMissionOutcome(bool cleared, int playerWins, int botWins)
        {
            MatchFlowManager.RecordMission(CurrentScene(), cleared, Score, playerWins, botWins);
        }

        static string CurrentScene() =>
            UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;

        void Defeat(EndReason reason)
        {
            if (!IsAuthoritative || !IsRunning)
                return;

            CurrentOutcome = Outcome.Defeat;
            Reason = reason;

            // Offline the mission result is final here; in a best-of-5 the round is only
            // one of up to five, so ShowRoundEndBanner records the match instead.
            if (!BestOfFive)
            {
                MatchOver = true;
                RecordMissionOutcome(false, 0, 0);
            }

            if (m_Hud != null && !BestOfFive)
            {
                string subtitle = reason == EndReason.TimeExpired
                    ? "The clock ran out."
                    : "You were eliminated.";
                // No "next mission" line on a loss: the campaign stops here.
                m_Hud.ShowEnd(false, subtitle, Score, string.Empty);
            }

            if (reason == EndReason.TimeExpired)
            {
                // The stock GameFlowManager already knows how to lose: it listens for this event,
                // fades to black and loads LoseScene. Reuse it instead of duplicating scene loading.
                // During a best-of-5 the network session holds the transition until the match is over.
                EventManager.Broadcast(Events.PlayerDeathEvent);
            }
        }

        void ApplyActionRules()
        {
            if (Player == null)
                return;

            if (DisableSprint)
                Player.SprintSpeedModifier = 1f;

            if (DisableJetpack)
            {
                Jetpack jetpack = Player.GetComponent<Jetpack>();
                if (jetpack != null)
                    jetpack.enabled = false;
            }
        }

        void OnDestroy()
        {
            EventManager.RemoveListener<EnemyKillEvent>(OnEnemyKilled);
            EventManager.RemoveListener<AllObjectivesCompletedEvent>(OnAllObjectivesCompleted);
            EventManager.RemoveListener<PlayerDeathEvent>(OnPlayerDeath);
        }

        void OnValidate()
        {
            TimeLimit = Mathf.Max(1f, TimeLimit);
            ScorePerKill = Mathf.Max(0, ScorePerKill);
            TimeBonusPerKill = Mathf.Max(0f, TimeBonusPerKill);
            ScorePerRemainingSecond = Mathf.Max(0, ScorePerRemainingSecond);
        }
    }
}
