using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Unity.FPS.Gameplay
{
    /// <summary>
    /// Single source of truth for the four-mission campaign: the mission table (scene,
    /// codename, map, target, difficulty, briefing line and radio chatter), the rotation
    /// between missions, and the session record that feeds the end-of-run summary.
    ///
    /// Everything here is static and plain C# on purpose:
    ///
    ///  * the table must be readable while a scene is still loading (the HUD builds its
    ///    intro card in <c>Start</c>, before any scene object exists),
    ///  * the session record has to survive the scene reloads that happen on every round
    ///    and every mission, which destroys every MonoBehaviour in the level,
    ///  * it has no authority of its own - the server still decides when a scene loads.
    ///
    /// <see cref="GameModeManager"/> reads the table for its per-level defaults and for the
    /// scene it routes to after a win, so the rotation lives in exactly one place.
    /// </summary>
    public static class MatchFlowManager
    {
        /// <summary>One entry of the campaign table.</summary>
        public struct MissionInfo
        {
            /// <summary>Scene name in Build Settings.</summary>
            public string SceneName;

            /// <summary>1-4, shown on the HUD and the intro card.</summary>
            public int LevelNumber;

            /// <summary>Operation codename from the story bible (COLD START, DEAD SIGNAL, ...).</summary>
            public string Codename;

            /// <summary>Facility name shown next to the codename (FOUNDRY, OBSERVATORY, ...).</summary>
            public string MapName;

            /// <summary>What the squad is there to destroy.</summary>
            public string Target;

            /// <summary>Story difficulty tier (Recruit ... Nightmare).</summary>
            public string Difficulty;

            /// <summary>One line of briefing, shown on the intro card.</summary>
            public string Briefing;

            /// <summary>Seconds on the mission clock.</summary>
            public float TimeLimit;

            /// <summary>Radio lines played a couple of seconds after the level opens.</summary>
            public string[] OpeningChatter;

            /// <summary>Radio lines played once the fight is under way.</summary>
            public string[] MidChatter;

            /// <summary>Radio line played when the squad clears the mission.</summary>
            public string VictoryChatter;

            /// <summary>Radio line played when the squad loses the mission.</summary>
            public string DefeatChatter;
        }

        /// <summary>How one mission of the session went, for the final summary screen.</summary>
        public struct MissionResult
        {
            public string SceneName;
            public string Codename;
            public string MapName;
            public bool Cleared;

            /// <summary>Running session score at the moment the mission ended.</summary>
            public int Score;

            public int PlayerWins;
            public int BotWins;
        }

        /// <summary>Scene loaded after the last mission is cleared.</summary>
        public const string EndSceneName = "WinScene";

        /// <summary>The scene that starts a fresh session (its load clears the record).</summary>
        public const string FirstMissionScene = "Level01_Foundry";

        /// <summary>The four missions, in campaign order.</summary>
        public static readonly MissionInfo[] Campaign =
        {
            new MissionInfo
            {
                SceneName = "Level01_Foundry",
                LevelNumber = 1,
                Codename = "COLD START",
                MapName = "FOUNDRY",
                Target = "drone assembly line",
                Difficulty = "RECRUIT",
                Briefing = "The machines are not built in a factory. They are born in one. Cut the cord.",
                TimeLimit = 150f,
                OpeningChatter = new[]
                {
                    "COMMAND: Hammerhead, you are green to enter the foundry.",
                    "HAMMER-1: Copy. Moving on the assembly line."
                },
                MidChatter = new[]
                {
                    "HAMMER-3: The chassis presses never stopped. This line has been running for months.",
                    "COMMAND: Good. SENTINEL has not fortified this deep. Keep it that way."
                },
                VictoryChatter = "COMMAND: Foundry is dark. Nice work, Hammerhead.",
                DefeatChatter = "COMMAND: Hammerhead is down. We are pulling you out."
            },

            new MissionInfo
            {
                SceneName = "Level02_Observatory",
                LevelNumber = 2,
                Codename = "DEAD SIGNAL",
                MapName = "OBSERVATORY",
                Target = "command uplink array",
                Difficulty = "VETERAN",
                Briefing = "Every order SENTINEL gives goes through that array. Make it deaf.",
                TimeLimit = 180f,
                OpeningChatter = new[]
                {
                    "COMMAND: The uplink array is above you. Fight up through the pit.",
                    "HAMMER-2: Watch the balconies. Snipers love those sightlines."
                },
                MidChatter = new[]
                {
                    "HAMMER-4: Signal traffic is spiking. It knows we are here.",
                    "SENTINEL: Unauthorized biological assets detected. Correction scheduled."
                },
                VictoryChatter = "COMMAND: The array is silent. The northern sector is blind.",
                DefeatChatter = "COMMAND: The uplink held. Regroup before it reasserts."
            },

            new MissionInfo
            {
                SceneName = "Level03_Depot",
                LevelNumber = 3,
                Codename = "SUPPLY LINE",
                MapName = "DEPOT",
                Target = "machine supply hub",
                Difficulty = "ELITE",
                Briefing = "No fuel, no fleet. No fleet, no war.",
                TimeLimit = 210f,
                OpeningChatter = new[]
                {
                    "COMMAND: Sub-level depot. Fuel lines everywhere - watch your footing.",
                    "HAMMER-2: Heavies in the corridors. I will take point."
                },
                MidChatter = new[]
                {
                    "HAMMER-3: Nothing leaves this place alive. We cut the war off right here.",
                    "SENTINEL: Supply integrity at risk. Rerouting defenders."
                },
                VictoryChatter = "COMMAND: Depot is dry. The machine has nothing left to burn.",
                DefeatChatter = "COMMAND: The depot held. Fall back before they seal the doors."
            },

            new MissionInfo
            {
                SceneName = "Level04_Core",
                LevelNumber = 4,
                Codename = "JUDGMENT",
                MapName = "CORE",
                Target = "SENTINEL",
                Difficulty = "NIGHTMARE",
                Briefing = "It knows we are here. It has known since the first shot. Go anyway.",
                TimeLimit = 300f,
                OpeningChatter = new[]
                {
                    "COMMAND: Core chamber below. Nodes first, then the grid, then SENTINEL.",
                    "HAMMER-1: Understood. Nobody goes home until it is off."
                },
                MidChatter = new[]
                {
                    "SENTINEL: Biological assets persist. Recalculating acceptable losses.",
                    "HAMMER-4: The core is opening - finish it now!"
                },
                VictoryChatter = "COMMAND: ...SENTINEL is offline. Hammerhead, report.",
                DefeatChatter = "COMMAND: The core sealed. Hammerhead is silent."
            }
        };

        static readonly List<MissionResult> s_Results = new List<MissionResult>();

        /// <summary>
        /// The session record. Cleared when the app starts (so a build never carries the
        /// previous run) and again whenever the first mission loads, so a replay from the
        /// menu starts a fresh session.
        /// </summary>
        public static IReadOnlyList<MissionResult> Results => s_Results;

        public static int MissionsCleared
        {
            get
            {
                int cleared = 0;
                for (int i = 0; i < s_Results.Count; i++)
                {
                    if (s_Results[i].Cleared)
                        cleared++;
                }

                return cleared;
            }
        }

        /// <summary>Running session score: the score carried by the most recent mission.</summary>
        public static int TotalScore => s_Results.Count > 0 ? s_Results[s_Results.Count - 1].Score : 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOnDomainReload() => s_Results.Clear();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode loadMode)
        {
            // Loading the first mission is the start of a new session.
            if (scene.name == FirstMissionScene)
                s_Results.Clear();
        }

        /// <summary>Index of a mission scene in <see cref="Campaign"/>, or -1.</summary>
        public static int IndexOf(string sceneName)
        {
            for (int i = 0; i < Campaign.Length; i++)
            {
                if (Campaign[i].SceneName == sceneName)
                    return i;
            }

            return -1;
        }

        /// <summary>Table entry for a mission scene. False when the scene is not a mission.</summary>
        public static bool TryGetMission(string sceneName, out MissionInfo mission)
        {
            int index = IndexOf(sceneName);
            if (index < 0)
            {
                mission = default;
                return false;
            }

            mission = Campaign[index];
            return true;
        }

        /// <summary>
        /// Scene loaded after this one is won: the next mission, or <see cref="EndSceneName"/>
        /// after the last one. Null when the scene is not part of the campaign, so callers can
        /// fall back to their own configuration.
        /// </summary>
        public static string NextSceneAfter(string sceneName)
        {
            int index = IndexOf(sceneName);
            if (index < 0)
                return null;

            return index + 1 < Campaign.Length ? Campaign[index + 1].SceneName : EndSceneName;
        }

        /// <summary>Codename of the mission that follows this one, or null.</summary>
        public static string NextCodenameAfter(string sceneName)
        {
            int index = IndexOf(sceneName);
            if (index < 0 || index + 1 >= Campaign.Length)
                return null;

            return Campaign[index + 1].Codename;
        }

        /// <summary>Map of the mission that follows this one, or null.</summary>
        public static string NextMapAfter(string sceneName)
        {
            int index = IndexOf(sceneName);
            if (index < 0 || index + 1 >= Campaign.Length)
                return null;

            return Campaign[index + 1].MapName;
        }

        /// <summary>
        /// Records how a mission ended. Called on every peer (the server from the match end,
        /// clients and single-player from the same banner), and idempotent: re-recording the
        /// same scene replaces the previous entry instead of stacking a duplicate.
        /// </summary>
        public static void RecordMission(string sceneName, bool cleared, int score,
            int playerWins, int botWins)
        {
            if (string.IsNullOrEmpty(sceneName))
                return;

            TryGetMission(sceneName, out MissionInfo mission);
            string codename = mission.Codename ?? sceneName;
            string mapName = mission.MapName ?? string.Empty;

            for (int i = 0; i < s_Results.Count; i++)
            {
                if (s_Results[i].SceneName != sceneName)
                    continue;

                s_Results[i] = new MissionResult
                {
                    SceneName = sceneName,
                    Codename = codename,
                    MapName = mapName,
                    Cleared = cleared,
                    Score = score,
                    PlayerWins = playerWins,
                    BotWins = botWins
                };
                return;
            }

            s_Results.Add(new MissionResult
            {
                SceneName = sceneName,
                Codename = codename,
                MapName = mapName,
                Cleared = cleared,
                Score = score,
                PlayerWins = playerWins,
                BotWins = botWins
            });
        }

        /// <summary>"NEXT  CODENAME · MAP", or the line shown after the last mission.</summary>
        public static string NextMissionLine(string sceneName)
        {
            string codename = NextCodenameAfter(sceneName);
            if (codename == null)
                return "OPERATION BLACKOUT COMPLETE";

            return "NEXT  " + codename + "  ·  " + NextMapAfter(sceneName);
        }

        /// <summary>Text shown under the end-of-mission banner for this scene.</summary>
        public static string EndBannerDetail(string sceneName, bool cleared, int playerWins,
            int botWins)
        {
            // Offline single-player has no best-of-5 to report, so it says what happened
            // instead of an empty 0 - 0 tally.
            string detail = playerWins > 0 || botWins > 0
                ? "MATCH  " + playerWins + " - " + botWins
                : cleared
                    ? "SQUAD CLEARED THE MISSION"
                    : "SQUAD LOST THE MISSION";

            if (!cleared)
                return detail;

            return detail + "     " + NextMissionLine(sceneName);
        }
    }
}
