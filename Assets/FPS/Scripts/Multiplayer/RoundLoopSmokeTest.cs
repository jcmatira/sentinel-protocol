using System;
using System.Collections;
using Unity.FPS.AI;
using Unity.FPS.Game;
using Unity.FPS.Gameplay;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace Unity.FPS.Multiplayer
{
    /// <summary>
    /// In-build best-of-5 smoke test, started from the command line:
    ///
    ///   SentinelProtocol -batchmode -nographics -sentinel-rounds
    ///
    /// Hosts a one-player LAN session from the menu and plays the whole four-mission
    /// campaign exactly the way a real session does it:
    ///
    ///   IntroMenu -> FOUNDRY (3 round wins) -> OBSERVATORY (3 round wins)
    ///             -> DEPOT (3 round wins)   -> CORE (3 round wins) -> WinScene
    ///
    /// Round tails are shortened (RoundEnd/Intermission = 1s) and the host player is made
    /// invincible so an AFK squad cannot flip a round; each wave is killed the moment
    /// combat opens (the kill sweep also drops the SENTINEL boss's invincible phases, so
    /// the Core mission plays through BossEncounter to its victory condition). Verifies
    /// per round: avatars standing on the authored Player markers,
    /// wave size vs the mission profile, mobile bots on the baked NavMesh, the round HUD
    /// match line and result banner, score credit, the round reload, the match-score reset
    /// on each new mission, all three campaign scene transitions, and zero uncaught
    /// exceptions. Prints "[ROUNDS] PASS/FAIL" per check plus a final
    /// "[ROUNDS] RESULT: PASS|FAIL" and exits 0/1. Never runs without the flag.
    /// </summary>
    [DisallowMultipleComponent]
    public class RoundLoopSmokeTest : MonoBehaviour
    {
        const string k_Flag = "-sentinel-rounds";
        const string k_Mission1 = "Level01_Foundry";
        const string k_Mission2 = "Level02_Observatory";
        const string k_Mission3 = "Level03_Depot";
        const string k_Mission4 = "Level04_Core";
        const string k_EndScene = "WinScene";
        const float k_Deadline = 780f;
        const float k_Watchdog = 840f;

        static bool s_Requested;

        NetworkSession m_Session;
        float m_StartTime;
        int m_Checks;
        int m_Failures;
        int m_Exceptions;
        bool m_Abort;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            if (s_Requested)
                return;

            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                if (!string.Equals(args[i], k_Flag, StringComparison.OrdinalIgnoreCase))
                    continue;

                s_Requested = true;
                RoundLoopSmokeTest test =
                    new GameObject("Round Loop Smoke Test").AddComponent<RoundLoopSmokeTest>();
                DontDestroyOnLoad(test.gameObject);
                return;
            }
        }

        void Awake()
        {
            m_StartTime = Time.realtimeSinceStartup;
            Application.logMessageReceived += OnLog;
        }

        void OnDestroy() => Application.logMessageReceived -= OnLog;

        void OnLog(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Assert)
                m_Exceptions++;
        }

        void Start()
        {
            StartCoroutine(Run());
            StartCoroutine(Watchdog());
        }

        IEnumerator Watchdog()
        {
            yield return new WaitForSecondsRealtime(k_Watchdog);
            FailFast("watchdog fired after " + k_Watchdog + "s");
        }

        IEnumerator Run()
        {
            Debug.Log("[ROUNDS] Best-of-5 loop test: " + k_Mission1 + " -> " + k_Mission2 +
                      " -> " + k_Mission3 + " -> " + k_Mission4 + " -> " + k_EndScene + ".");

            m_Session = NetworkSession.EnsureExists();
            Check(m_Session.StartHost(), "host started");
            yield return WaitUntil(() => m_Session.IsOnline, "host online", 10f);
            if (m_Abort) { Finish(); yield break; }

            yield return RunMatch(k_Mission1, k_Mission2);
            if (m_Abort) { Finish(); yield break; }

            yield return RunMatch(k_Mission2, k_Mission3);
            if (m_Abort) { Finish(); yield break; }

            yield return RunMatch(k_Mission3, k_Mission4);
            if (m_Abort) { Finish(); yield break; }

            yield return RunMatch(k_Mission4, k_EndScene);
            if (m_Abort) { Finish(); yield break; }

            Check(ActiveScene() == k_EndScene, "campaign ended on " + k_EndScene);
            Finish();
        }

        IEnumerator RunMatch(string sceneName, string nextScene)
        {
            Debug.Log("[ROUNDS] === Match on " + sceneName + " ===");

            if (ActiveScene() != sceneName)
            {
                bool accepted = false;
                for (int attempt = 0; attempt < 10 && !accepted; attempt++)
                {
                    accepted = m_Session.LoadMissionScene(sceneName);
                    if (!accepted)
                        yield return new WaitForSeconds(0.5f);
                }

                Check(accepted, "host loaded " + sceneName);
                if (!accepted)
                {
                    m_Abort = true;
                    yield break;
                }

                yield return WaitUntil(() => ActiveScene() == sceneName, sceneName + " loaded", 60f);
                if (m_Abort) yield break;
            }

            for (int round = 1; round <= 3; round++)
            {
                yield return PlayRound(sceneName, round, round == 1);
                if (m_Abort) yield break;
            }

            // Match decided: the server fades out and NGO carries everyone to the next scene.
            yield return WaitUntil(() => ActiveScene() == nextScene,
                nextScene + " after the match", 40f);
        }

        IEnumerator PlayRound(string sceneName, int round, bool expectFreshScore)
        {
            // Round 1's RoundManager is the one we are waiting for, so there is no previous
            // instance to exclude yet; rounds 2+ arrive on a scene reload with a new one.
            RoundManager previous = round == 1 ? null : FindAnyObjectByType<RoundManager>();

            yield return WaitUntil(() =>
            {
                RoundManager found = FindAnyObjectByType<RoundManager>();
                return found != null && found != previous &&
                       found.RoundNumber == round &&
                       found.CurrentPhase == RoundManager.Phase.Warmup;
            }, "round " + round + " warmup", 60f);
            if (m_Abort) yield break;

            RoundManager roundManager = FindAnyObjectByType<RoundManager>();
            roundManager.RoundEndDuration = 1f;
            roundManager.IntermissionDuration = 1f;

            if (expectFreshScore)
                Check(roundManager.PlayerRoundWins == 0 && roundManager.BotRoundWins == 0,
                    "match score reset to 0 - 0");

            // Avatars are spawned by the server at scene load; shield them immediately so
            // the AFK squad can never be wiped during the warmup.
            yield return WaitUntil(() => FindObjectsByType<NetworkPlayer>().Length > 0,
                "squad spawned for round " + round, 20f);
            if (m_Abort) yield break;

            NetworkPlayer[] squad = FindObjectsByType<NetworkPlayer>();
            Check(squad.Length == 1, "round " + round + " squad size: " + squad.Length);
            for (int i = 0; i < squad.Length; i++)
            {
                Health health = squad[i] != null ? squad[i].GetComponent<Health>() : null;
                if (health != null)
                    health.Invincible = true;
            }

            // Spawn markers: the squad must stand on the authored Player markers.
            SpawnPoint[] markers = SpawnPoint.FindPlayerSpawns();
            Check(markers.Length == 4, "round " + round + " player markers: " + markers.Length);
            if (markers.Length > 0 && squad.Length > 0 && squad[0] != null)
            {
                float nearest = float.MaxValue;
                int nearestIndex = -1;
                for (int i = 0; i < markers.Length; i++)
                {
                    float distance = Vector3.Distance(markers[i].transform.position,
                        squad[0].transform.position);
                    if (distance < nearest)
                    {
                        nearest = distance;
                        nearestIndex = i;
                    }
                }

                // The delta is part of the message: a vertical component means the
                // marker sits off the floor (physics settles the avatar onto the
                // real surface), a horizontal one means the avatar was pushed away.
                Vector3 delta = nearestIndex >= 0
                    ? squad[0].transform.position - markers[nearestIndex].transform.position
                    : Vector3.zero;

                // Probe straight down (ignoring the avatar itself) so the message says
                // what surface is actually under the spawn: marker Y vs floor Y vs the
                // Y the avatar's controller settled at.
                string ground = "ground: none";
                Vector3 probeFrom = new Vector3(
                    nearestIndex >= 0 ? markers[nearestIndex].transform.position.x : squad[0].transform.position.x,
                    (nearestIndex >= 0 ? markers[nearestIndex].transform.position.y : squad[0].transform.position.y) + 5f,
                    nearestIndex >= 0 ? markers[nearestIndex].transform.position.z : squad[0].transform.position.z);
                RaycastHit[] hits = Physics.RaycastAll(probeFrom, Vector3.down, 30f);
                float bestY = float.MinValue;
                string bestName = null;
                for (int h = 0; h < hits.Length; h++)
                {
                    if (hits[h].collider.transform.IsChildOf(squad[0].transform))
                        continue;
                    if (hits[h].point.y > bestY)
                    {
                        bestY = hits[h].point.y;
                        bestName = hits[h].collider.name;
                    }
                }
                if (bestName != null)
                    ground = "floor@marker y=" + bestY.ToString("0.000") + " (" + bestName + ")";

                // Surface directly under the avatar's feet.
                string support = "support: none";
                RaycastHit[] under = Physics.RaycastAll(
                    squad[0].transform.position + Vector3.up * 0.5f, Vector3.down, 10f);
                float underY = float.MinValue;
                string underName = null;
                for (int h = 0; h < under.Length; h++)
                {
                    if (under[h].collider.transform.IsChildOf(squad[0].transform))
                        continue;
                    if (under[h].point.y > underY)
                    {
                        underY = under[h].point.y;
                        underName = under[h].collider.name;
                    }
                }
                if (underName != null)
                    support = "under-avatar y=" + underY.ToString("0.000") + " (" + underName + ")";

                // Walkable surface near the marker (NavMesh sits on the baked floor).
                string nav = "navmesh: none";
                if (nearestIndex >= 0 &&
                    UnityEngine.AI.NavMesh.SamplePosition(markers[nearestIndex].transform.position,
                        out UnityEngine.AI.NavMeshHit navHit, 6f,
                        UnityEngine.AI.NavMesh.AllAreas))
                {
                    nav = "navmesh y=" + navHit.position.y.ToString("0.000");
                }

                // Live controller state of the avatar.
                string ccInfo = "cc: none";
                CharacterController cc = squad[0].GetComponent<CharacterController>();
                if (cc != null)
                {
                    float bottom = squad[0].transform.position.y + cc.center.y - cc.height * 0.5f;
                    ccInfo = "cc enabled=" + cc.enabled + " bottom y=" + bottom.ToString("0.000");
                }

                // The level's own single-player start (kept alive but disabled) shows
                // what Y the designers authored versus where physics puts things.
                string sceneStart = "scene-player: none";
                PlayerCharacterController[] allPlayers = FindObjectsByType<PlayerCharacterController>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);
                for (int p = 0; p < allPlayers.Length; p++)
                {
                    if (allPlayers[p].GetComponent<NetworkObject>() == null)
                    {
                        sceneStart = "scene-player y=" +
                            allPlayers[p].transform.position.y.ToString("0.000");
                        break;
                    }
                }

                Check(nearest < 0.05f,
                    "round " + round + " avatar on PlayerSpawn marker (" +
                    nearest.ToString("0.000") + "m, delta " +
                    delta.x.ToString("0.00") + "/" + delta.y.ToString("0.00") + "/" +
                    delta.z.ToString("0.00") +
                    ", avatar y=" + squad[0].transform.position.y.ToString("0.000") +
                    ", marker y=" + (nearestIndex >= 0
                        ? markers[nearestIndex].transform.position.y.ToString("0.000")
                        : "?") +
                    ", " + ground + ", " + support + ", " + nav + ", " + ccInfo +
                    ", " + sceneStart + ")");
            }

            // Wave: matches the mission profile, and the mobile bots sit on the baked NavMesh.
            EnemyController[] enemies = FindObjectsByType<EnemyController>();
            BotDifficultyProfile profile =
                Resources.Load<BotDifficultyProfile>("BotProfiles/" + sceneName);
            int expected = profile != null ? profile.GetBotCount(BotDirector.Difficulty) : -1;
            Check(expected < 0 ? enemies.Length > 0 : enemies.Length == expected,
                "round " + round + " wave size: " + enemies.Length +
                (expected > 0 ? " (profile: " + expected + ")" : string.Empty));

            yield return null; // let RecoverNavMeshAgents re-enable the agents

            NavMeshAgent[] agents = FindObjectsByType<NavMeshAgent>();
            int active = 0;
            int onMesh = 0;
            for (int i = 0; i < agents.Length; i++)
            {
                if (agents[i] == null || !agents[i].enabled)
                    continue;
                active++;
                if (agents[i].isOnNavMesh)
                    onMesh++;
            }

            Check(active > 0 && onMesh == active,
                "round " + round + " bots on NavMesh: " + onMesh + "/" + active);

            // Round HUD: match line reads the seeded score while combat is open.
            yield return WaitUntil(() =>
                roundManager.CurrentPhase == RoundManager.Phase.InCombat,
                "round " + round + " combat", 30f);
            if (m_Abort) yield break;

            yield return null;
            string matchLine = ReadHudText("m_MatchText");
            Check(matchLine == "ROUND " + round + "    " + (round - 1) + " - 0",
                "round " + round + " HUD match line: '" + matchLine + "'");

            // Clear the wave; the stock objective chain turns that into the round win.
            enemies = FindObjectsByType<EnemyController>();
            for (int i = 0; i < enemies.Length; i++)
            {
                Health health = enemies[i] != null ? enemies[i].GetComponent<Health>() : null;
                if (health != null)
                    health.Kill();
            }

            yield return WaitUntil(() =>
                roundManager.CurrentPhase == RoundManager.Phase.RoundEnd,
                "round " + round + " result banner", 30f);
            if (m_Abort) yield break;

            Check(roundManager.PlayerRoundWins == round,
                "round " + round + " credited to the players (" +
                roundManager.PlayerRoundWins + " - " + roundManager.BotRoundWins + ")");
            Check(roundManager.LastRoundResult == RoundManager.RoundResult.PlayersWon,
                "round " + round + " result recorded as PlayersWon");

            yield return null; // let the HUD publish the banner + match line
            string banner = ReadHudText("m_BannerTitle");
            string expectedBanner = round == 3 ? "MISSION COMPLETE" : "ROUND WON";
            Check(banner == expectedBanner, "round " + round + " banner: '" + banner + "'");

            if (round < 3)
            {
                string expectedLine = "ROUND " + (round + 1) + "    " + round + " - 0";
                string line = ReadHudText("m_MatchText");
                Check(line == expectedLine,
                    "round " + round + " post-banner match line: '" + line + "'");
            }
        }

        // ---------- helpers ----------

        static string ActiveScene() =>
            UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;

        static string ReadHudText(string fieldName)
        {
            GameModeHUD hud = FindAnyObjectByType<GameModeHUD>();
            if (hud == null)
                return "<no HUD>";

            System.Reflection.FieldInfo field = typeof(GameModeHUD).GetField(fieldName,
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            UnityEngine.UI.Text text =
                field != null ? field.GetValue(hud) as UnityEngine.UI.Text : null;
            return text != null ? text.text : "<missing " + fieldName + ">";
        }

        IEnumerator WaitUntil(Func<bool> condition, string what, float timeout)
        {
            float until = Time.realtimeSinceStartup + timeout;
            while (!condition() && Time.realtimeSinceStartup < until &&
                   Time.realtimeSinceStartup < m_StartTime + k_Deadline)
                yield return null;

            if (condition())
                yield break;

            m_Abort = true;
            m_Failures++;
            Debug.LogError("[ROUNDS] FAIL timeout waiting for " + what);
        }

        void Check(bool ok, string what)
        {
            m_Checks++;
            if (ok)
            {
                Debug.Log("[ROUNDS] PASS " + what);
            }
            else
            {
                m_Failures++;
                Debug.LogError("[ROUNDS] FAIL " + what);
            }
        }

        void Finish()
        {
            Application.logMessageReceived -= OnLog;

            bool pass = m_Failures == 0 && m_Exceptions == 0;
            if (pass)
                Debug.Log("[ROUNDS] RESULT: PASS (" + m_Checks + " checks)");
            else
                Debug.LogError("[ROUNDS] RESULT: FAIL (" + m_Failures + " failed checks, " +
                               m_Exceptions + " exceptions)");

            Application.Quit(pass ? 0 : 1);
        }

        static void FailFast(string what)
        {
            Debug.LogError("[ROUNDS] FAIL " + what);
            Debug.Log("[ROUNDS] RESULT: FAIL");
            Application.Quit(1);
        }
    }
}
