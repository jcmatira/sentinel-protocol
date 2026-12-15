using System;
using System.Collections;
using Unity.FPS.Game;
using Unity.FPS.Gameplay;
using UnityEngine;

namespace Unity.FPS.Multiplayer
{
    /// <summary>
    /// In-build four-instance LAN test, started from the command line on one machine:
    ///
    ///   SentinelProtocol -batchmode -nographics -sentinel-lan host   -logFile lan_host.log
    ///   SentinelProtocol -batchmode -nographics -sentinel-lan client -logFile lan_c1.log
    ///   SentinelProtocol -batchmode -nographics -sentinel-lan client -logFile lan_c2.log
    ///   SentinelProtocol -batchmode -nographics -sentinel-lan leaver -logFile lan_c3.log
    ///
    /// The host waits for all three clients to connect over 127.0.0.1, loads Level01_Foundry
    /// through NGO and asserts that all four squad avatars spawn. The leaver then leaves the
    /// session from inside the mission, which is what a player clicking LEAVE SESSION does;
    /// the host must keep playing with an updated roster and no exceptions, and the two
    /// remaining clients must be returned to the menu when the host shuts the session down.
    ///
    /// Each instance prints "[LAN] PASS/FAIL" per check plus a final "[LAN] RESULT: PASS|FAIL"
    /// and exits 0/1. Never runs without the flag, so a normal launch is unaffected.
    /// </summary>
    [DisallowMultipleComponent]
    public class LanSessionSmokeTest : MonoBehaviour
    {
        const string k_Flag = "-sentinel-lan";
        const string k_Mission = "Level01_Foundry";
        const string k_Menu = "IntroMenu";
        const string k_HostAddress = "127.0.0.1";
        const float k_Deadline = 300f;
        const float k_Watchdog = 330f;

        static bool s_Requested;

        string m_Role = "host";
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

                LanSessionSmokeTest test =
                    new GameObject("LAN Session Smoke Test").AddComponent<LanSessionSmokeTest>();
                if (i + 1 < args.Length && !args[i + 1].StartsWith("-", StringComparison.Ordinal))
                    test.m_Role = args[i + 1].ToLowerInvariant();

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
            Debug.Log("[LAN] Role: " + m_Role + "  (4 instances over " + k_HostAddress + ")");

            m_Session = NetworkSession.EnsureExists();

            if (m_Role == "host")
                yield return RunHost();
            else
                yield return RunClient(m_Role == "leaver");

            Finish();
        }

        // ---------- the host ----------

        IEnumerator RunHost()
        {
            Check(m_Session.StartHost(), "host started");
            yield return WaitUntil(() => m_Session.IsOnline, "host online", 15f);
            if (m_Abort) yield break;

            yield return WaitUntil(() => m_Session.PlayerCount >= 4,
                "4 instances connected (roster " + m_Session.PlayerCount + "/4)", 90f);
            if (m_Abort) yield break;

            // The squad must not be able to wipe itself while the test waits for the leave.
            StartCoroutine(KeepHostInvincible());

            bool accepted = false;
            for (int attempt = 0; attempt < 10 && !accepted; attempt++)
            {
                accepted = m_Session.LoadMissionScene(k_Mission);
                if (!accepted)
                    yield return new WaitForSeconds(0.5f);
            }

            Check(accepted, "host loaded " + k_Mission);
            if (!accepted)
            {
                m_Abort = true;
                yield break;
            }

            yield return WaitUntil(() => ActiveScene() == k_Mission, k_Mission + " loaded", 60f);
            if (m_Abort) yield break;

            yield return WaitUntil(() => AvatarCount() >= 4,
                "4 squad avatars spawned (found " + AvatarCount() + ")", 30f);
            if (m_Abort) yield break;

            Check(AvatarCount() == 4, "squad of 4 standing in the mission");

            // The leaver leaves from inside the mission; the host must shrug it off.
            yield return WaitUntil(() => m_Session.PlayerCount == 3,
                "roster dropped to 3/4 after the leave", 90f);
            if (m_Abort) yield break;

            yield return new WaitForSeconds(2f);

            Check(m_Session.IsOnline, "host still online after the leave");
            Check(IsMissionScene(ActiveScene()),
                "host still in the mission after the leave (" + ActiveScene() + ")");
        }

        IEnumerator KeepHostInvincible()
        {
            while (true)
            {
                NetworkPlayer[] squad = FindObjectsByType<NetworkPlayer>();
                for (int i = 0; i < squad.Length; i++)
                {
                    Health health = squad[i] != null ? squad[i].GetComponent<Health>() : null;
                    if (health != null)
                        health.Invincible = true;
                }

                yield return new WaitForSeconds(2f);
            }
        }

        // ---------- the clients ----------

        IEnumerator RunClient(bool leaveWhenReady)
        {
            yield return ConnectWithRetry();
            if (m_Abort) yield break;

            Check(m_Session.IsConnected, "connected to the host at " + k_HostAddress);

            yield return WaitUntil(() => ActiveScene() == k_Mission,
                k_Mission + " synced from the host", 60f);
            if (m_Abort) yield break;

            yield return WaitUntil(() => LocalAvatar() != null, "local avatar spawned", 30f);
            if (m_Abort) yield break;

            Check(LocalAvatar() != null, "squad avatar owned by this instance");

            if (leaveWhenReady)
            {
                // Let the other two instances finish their own spawn checks first.
                yield return new WaitForSeconds(6f);

                m_Session.Shutdown();
                yield return new WaitForSeconds(1f);

                Check(!m_Session.IsOnline, "left the session from inside the mission");
                yield break;
            }

            // The host ends the session: this client must notice and go back to the menu
            // instead of being left frozen in the level with no snapshots.
            yield return WaitUntil(() => !m_Session.IsOnline, "session ended by the host", 120f);
            if (m_Abort) yield break;

            yield return WaitUntil(() => ActiveScene() == k_Menu,
                "returned to " + k_Menu + " after losing the host", 20f);

            Check(ActiveScene() == k_Menu, "no soft-lock: back at the menu (" + ActiveScene() + ")");
        }

        IEnumerator ConnectWithRetry()
        {
            const int k_Attempts = 6;

            for (int attempt = 1; attempt <= k_Attempts; attempt++)
            {
                if (m_Session.StartClient(k_HostAddress))
                {
                    float until = Time.realtimeSinceStartup + 8f;
                    while (!m_Session.IsConnected && Time.realtimeSinceStartup < until)
                        yield return null;

                    if (m_Session.IsConnected)
                        yield break;
                }

                m_Session.Shutdown();
                yield return new WaitForSeconds(1f);
            }

            m_Abort = true;
            m_Failures++;
            Debug.LogError("[LAN] FAIL could not connect to the host at " + k_HostAddress);
        }

        // ---------- helpers ----------

        static string ActiveScene() =>
            UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;

        static bool IsMissionScene(string sceneName) =>
            sceneName != k_Menu && sceneName != "WinScene" && sceneName != "LoseScene";

        static int AvatarCount()
        {
            int count = 0;
            NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>();
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] != null && players[i].IsSpawned)
                    count++;
            }

            return count;
        }

        static NetworkPlayer LocalAvatar()
        {
            NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>();
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] != null && players[i].IsSpawned && players[i].IsOwner)
                    return players[i];
            }

            return null;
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
            Debug.LogError("[LAN] FAIL timeout waiting for " + what);
        }

        void Check(bool ok, string what)
        {
            m_Checks++;
            if (ok)
                Debug.Log("[LAN] PASS " + what);
            else
            {
                m_Failures++;
                Debug.LogError("[LAN] FAIL " + what);
            }
        }

        void Finish()
        {
            Application.logMessageReceived -= OnLog;

            if (m_Session != null)
                m_Session.Shutdown();

            bool pass = m_Failures == 0 && m_Exceptions == 0;
            if (pass)
                Debug.Log("[LAN] RESULT: PASS (" + m_Checks + " checks)");
            else
                Debug.LogError("[LAN] RESULT: FAIL (" + m_Failures + " failed checks, " +
                               m_Exceptions + " exceptions)");

            Application.Quit(pass ? 0 : 1);
        }

        static void FailFast(string what)
        {
            Debug.LogError("[LAN] FAIL " + what);
            Debug.Log("[LAN] RESULT: FAIL");
            Application.Quit(1);
        }
    }
}
