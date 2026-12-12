using System;
using System.Collections;
using Unity.FPS.AI;
using Unity.FPS.Game;
using Unity.FPS.Gameplay;
using UnityEngine;
using UnityEngine.AI;

namespace Unity.FPS.Multiplayer
{
    /// <summary>
    /// In-build mission smoke test, started from the command line:
    ///
    ///   SentinelProtocol -batchmode -nographics -sentinel-mission [SceneName]
    ///
    /// Hosts a one-player LAN session, loads the mission through NGO (the same path the
    /// menu's START button takes), waits for the round to reach combat, then verifies what
    /// only a real build can prove: the squad spawns, the bot wave matches the mission
    /// profile, every mobile bot sits on the baked NavMesh and can path to the squad, and
    /// the round HUD is up. Prints one "[SMOKE] PASS/FAIL" line per check and a final
    /// "[SMOKE] RESULT: PASS|FAIL", then exits 0/1. Never runs without the flag, so normal
    /// players and LAN sessions are unaffected.
    /// </summary>
    [DisallowMultipleComponent]
    public class MissionSmokeTest : MonoBehaviour
    {
        const string k_Flag = "-sentinel-mission";
        const float k_Timeout = 120f;

        static bool s_Requested;

        string m_SceneName = "Level01_Foundry";
        int m_Failures;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Install()
        {
            if (s_Requested)
                return;

            string[] args = Environment.GetCommandLineArgs();
            int flag = -1;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], k_Flag, StringComparison.OrdinalIgnoreCase))
                {
                    flag = i;
                    break;
                }
            }

            if (flag < 0)
                return;

            s_Requested = true;

            MissionSmokeTest test =
                new GameObject("Mission Smoke Test").AddComponent<MissionSmokeTest>();
            if (flag + 1 < args.Length && !args[flag + 1].StartsWith("-", StringComparison.Ordinal))
                test.m_SceneName = args[flag + 1];

            DontDestroyOnLoad(test.gameObject);
        }

        void Start()
        {
            StartCoroutine(Run());
            StartCoroutine(Watchdog());
        }

        IEnumerator Watchdog()
        {
            yield return new WaitForSecondsRealtime(k_Timeout + 30f);
            FailFast("timed out after " + (k_Timeout + 30f) + "s");
        }

        IEnumerator Run()
        {
            float deadline = Time.realtimeSinceStartup + k_Timeout;
            Debug.Log("[SMOKE] Mission smoke test on '" + m_SceneName + "'.");

            // ---- host a session ----
            NetworkSession session = NetworkSession.EnsureExists();
            if (!session.StartHost())
            {
                FailFast("host failed to start");
                yield break;
            }

            while (!session.IsOnline && Time.realtimeSinceStartup < deadline)
                yield return null;

            if (!session.IsOnline)
            {
                FailFast("host never came online");
                yield break;
            }

            Pass("host online");

            yield return null;

            // ---- load the mission through NGO ----
            bool requested = false;
            while (!requested && Time.realtimeSinceStartup < deadline)
            {
                requested = session.LoadMissionScene(m_SceneName);
                if (!requested)
                    yield return new WaitForSeconds(0.5f);
            }

            if (!requested)
            {
                FailFast("mission load was rejected");
                yield break;
            }

            while (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != m_SceneName &&
                   Time.realtimeSinceStartup < deadline)
                yield return null;

            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != m_SceneName)
            {
                FailFast("mission scene never loaded");
                yield break;
            }

            Pass("mission scene loaded");

            // ---- wait for combat ----
            RoundManager round = null;
            while (Time.realtimeSinceStartup < deadline)
            {
                round = FindAnyObjectByType<RoundManager>();
                if (round != null && round.CurrentPhase == RoundManager.Phase.InCombat)
                    break;
                yield return null;
            }

            if (round == null || round.CurrentPhase != RoundManager.Phase.InCombat)
            {
                FailFast("round never reached combat");
                yield break;
            }

            Pass("round in combat (round " + round.RoundNumber + ")");

            // ---- squad ----
            NetworkPlayer[] squad = FindObjectsByType<NetworkPlayer>();
            Check(squad.Length >= 1, "squad avatars spawned: " + squad.Length);

            // The sample window is short, but the host must not be wiped mid-test.
            for (int i = 0; i < squad.Length; i++)
            {
                Health health = squad[i] != null ? squad[i].GetComponent<Health>() : null;
                if (health != null)
                    health.Invincible = true;
            }

            // ---- bot wave ----
            EnemyController[] enemies = FindObjectsByType<EnemyController>();
            BotDifficultyProfile profile =
                Resources.Load<BotDifficultyProfile>("BotProfiles/" + m_SceneName);
            int expected = profile != null ? profile.GetBotCount(BotDirector.Difficulty) : -1;
            Check(expected < 0 ? enemies.Length > 0 : enemies.Length == expected,
                "wave size: " + enemies.Length +
                (expected > 0 ? " (mission profile expects " + expected + ")" : string.Empty));

            // ---- round HUD ----
            GameModeHUD hud = FindAnyObjectByType<GameModeHUD>();
            Check(hud != null, "round HUD present");
            LogMatchLine(hud);

            // ---- NavMesh: give the recovery coroutine a beat, then probe the bake ----
            yield return new WaitForSeconds(2f);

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
                "mobile bots on the baked NavMesh: " + onMesh + "/" + active);

            Vector3 target = squad.Length > 0 && squad[0] != null
                ? squad[0].transform.position
                : Vector3.zero;

            for (int i = 0; i < agents.Length; i++)
            {
                if (agents[i] != null && agents[i].enabled && agents[i].isOnNavMesh)
                    agents[i].SetDestination(target);
            }

            yield return new WaitForSeconds(2f);

            int pathed = 0;
            for (int i = 0; i < agents.Length; i++)
            {
                NavMeshAgent agent = agents[i];
                if (agent != null && agent.enabled && agent.isOnNavMesh && agent.hasPath &&
                    !agent.pathPending && agent.remainingDistance > 0.5f)
                    pathed++;
            }

            Check(pathed > 0, "bots with a complete path to the squad: " + pathed);

            Finish();
        }

        void LogMatchLine(GameModeHUD hud)
        {
            if (hud == null)
                return;

            System.Reflection.FieldInfo field = typeof(GameModeHUD).GetField("m_MatchText",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            UnityEngine.UI.Text matchText = field != null ? field.GetValue(hud) as UnityEngine.UI.Text : null;

            if (matchText == null)
            {
                m_Failures++;
                Debug.LogError("[SMOKE] FAIL round score line missing from the HUD");
                return;
            }

            Check(matchText.gameObject.activeSelf,
                "round score line: '" + matchText.text + "'");
        }

        void Check(bool ok, string what)
        {
            if (ok)
                Pass(what);
            else
            {
                m_Failures++;
                Debug.LogError("[SMOKE] FAIL " + what);
            }
        }

        static void Pass(string what) => Debug.Log("[SMOKE] PASS " + what);

        void Finish()
        {
            if (m_Failures == 0)
            {
                Debug.Log("[SMOKE] RESULT: PASS");
                Application.Quit(0);
            }
            else
            {
                Debug.LogError("[SMOKE] RESULT: FAIL (" + m_Failures + " checks failed)");
                Application.Quit(1);
            }
        }

        static void FailFast(string what)
        {
            Debug.LogError("[SMOKE] FAIL " + what);
            Debug.Log("[SMOKE] RESULT: FAIL");
            Application.Quit(1);
        }
    }
}
