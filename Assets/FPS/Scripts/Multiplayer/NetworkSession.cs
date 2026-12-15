using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using Unity.Collections;
using Unity.FPS.AI;
using Unity.FPS.Game;
using Unity.FPS.Gameplay;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace Unity.FPS.Multiplayer
{
    /// <summary>
    /// Owns the Unity Netcode for GameObjects <see cref="NetworkManager"/> for the whole game.
    /// It is created on demand (when the player hosts or joins) and survives scene loads.
    ///
    /// Phase 0: host / join over LAN, connection approval, player limit.
    /// Phase 1: player prefab spawning and per-player camera/input isolation.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkSession : MonoBehaviour
    {
        public const ushort DefaultPort = 7777;
        public const int MaxPlayers = 4;

        /// <summary>Prefab path relative to a Resources folder.</summary>
        public const string PlayerPrefabResourcePath = "Network/Player_Networked";

        public static NetworkSession Instance { get; private set; }

        public NetworkManager Manager { get; private set; }
        public UnityTransport Transport { get; private set; }

        /// <summary>Raised whenever the status message or player count changes.</summary>
        public event Action Changed;

        public bool IsOnline => Manager != null && Manager.IsListening;
        public bool IsHost => Manager != null && Manager.IsHost;
        public bool IsClient => Manager != null && Manager.IsClient;

        /// <summary>True once this machine has an established connection (host or client).</summary>
        public bool IsConnected => Manager != null && Manager.IsConnectedClient;

        public int PlayerCount => Manager != null ? Manager.ConnectedClientsIds.Count : 0;
        public string StatusMessage { get; private set; } = "Offline";

        [Tooltip("Phase 0: leave off so no avatar spawns in the menu. Phase 1 spawns players when the mission loads.")]
        public bool SpawnPlayerAvatars = false;

        int m_ApprovedClients;
        bool m_SceneEventsHooked;

        // Session role, kept here because the NetworkManager's own flags are already torn
        // down by the time the disconnect callback runs.
        bool m_SessionActive;
        bool m_StartedAsServer;
        bool m_ShuttingDown;
        bool m_ReturningToMenu;

        const string k_EnemySnapshotMessage = "Sentinel_EnemySnapshot";
        const string k_EnemyKillMessage = "Sentinel_EnemyKill";
        const string k_EnemyDamageMessage = "Sentinel_EnemyDamage";
        const string k_GameStateMessage = "Sentinel_GameState";

        // Player life-cycle. Public because NetworkPlayer raises and answers them.
        public const string k_PlayerDamageMessage = "Sentinel_PlayerDamage";
        public const string k_PlayerDownMessage = "Sentinel_PlayerDown";
        public const string k_PlayerRespawnMessage = "Sentinel_PlayerRespawn";

        readonly List<EnemyController> m_Enemies = new List<EnemyController>();
        bool[] m_EnemyDead = Array.Empty<bool>();
        GameModeManager m_GameMode;
        RoundManager m_Round;

        // Server-side spawn points, so a new round can put every player back where it started.
        readonly Dictionary<ulong, (Vector3 position, Quaternion rotation)> m_SpawnPoints = new();
        bool m_RespawnedThisRound;
        bool m_PlayerPrefabMissingLogged;
        string m_InitializedSceneName;
        string m_PendingSceneInit;
        float m_NextEnemySnapshotTime;
        float m_NextGameStateTime;
        bool m_ClientKillListenerRegistered;

        // Best-of-5 match state. The RoundManager is destroyed with the level on every round
        // reload, so the server mirrors the score here and seeds it back into the next
        // round's manager; the heartbeat carries the same values to the clients.
        int m_MatchRound = 1;
        int m_PlayerWins;
        int m_BotWins;
        int m_LastRoundResult;
        bool m_RoundAdvanced;
        bool m_MatchComplete;

        public static NetworkSession EnsureExists()
        {
            if (Instance != null)
                return Instance;

            GameObject go = new GameObject("Network Session");
            return go.AddComponent<NetworkSession>();
        }

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);

            try
            {
                CreateManager();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Debug.LogError("[Network] Could not create the NetworkManager. Host/join is unavailable.");
                Destroy(gameObject);
            }
        }

        void OnDestroy()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnUnitySceneLoaded;
            UnityEngine.SceneManagement.SceneManager.sceneUnloaded -= OnSceneUnloaded;
            UnregisterMessageHandlers();

            if (Instance == this)
            {
                Instance = null;
                SquadHUD.Shutdown();
            }

            if (Manager != null)
                Destroy(Manager.gameObject);
        }

        void CreateManager()
        {
            // Built inactive so the NetworkConfig is fully set before NetworkManager.Awake runs.
            // The NetworkManager must be a root object: NGO does not support nested managers.
            GameObject go = new GameObject("Network Manager");
            go.SetActive(false);

            Manager = go.AddComponent<NetworkManager>();
            Transport = go.AddComponent<UnityTransport>();

            // A NetworkManager added at runtime does not get a serialized NetworkConfig,
            // so create one before touching any configuration.
            if (Manager.NetworkConfig == null)
                Manager.NetworkConfig = new NetworkConfig();

            GameObject playerPrefab = Resources.Load<GameObject>(PlayerPrefabResourcePath);
            if (playerPrefab != null)
            {
                // Register the prefab for manual spawning after a mission scene loads.
                // PlayerPrefab is intentionally left null so no avatar spawns in the menu.
                Manager.NetworkConfig.Prefabs.Add(new NetworkPrefab { Prefab = playerPrefab });
            }
            else
            {
                Debug.LogWarning("[Network] No network player prefab at Resources/" + PlayerPrefabResourcePath +
                                 ". Run Tools > Multiplayer > Setup Network Player Prefab. " +
                                 "Players will connect without avatars until then.");
            }

            Manager.NetworkConfig.NetworkTransport = Transport;
            Manager.NetworkConfig.ConnectionApproval = true;
            Manager.NetworkConfig.EnableSceneManagement = true;

            Manager.ConnectionApprovalCallback = ApprovalCheck;
            Manager.OnClientConnectedCallback += OnClientConnected;
            Manager.OnClientDisconnectCallback += OnClientDisconnected;
            Manager.OnTransportFailure += OnTransportFailure;

            go.SetActive(true);
            DontDestroyOnLoad(go);

            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnUnitySceneLoaded;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnUnitySceneLoaded;
            UnityEngine.SceneManagement.SceneManager.sceneUnloaded -= OnSceneUnloaded;
            UnityEngine.SceneManagement.SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        void ApprovalCheck(NetworkManager.ConnectionApprovalRequest request,
            NetworkManager.ConnectionApprovalResponse response)
        {
            // The host also counts toward MaxPlayers, so remote clients are capped at MaxPlayers - 1.
            if (m_ApprovedClients >= MaxPlayers - 1)
            {
                response.Approved = false;
                response.Reason = "Server is full";
                return;
            }

            m_ApprovedClients++;
            response.Approved = true;
            response.CreatePlayerObject = SpawnPlayerAvatars && Manager.NetworkConfig.PlayerPrefab != null;
            response.Pending = false;
            response.Position = Vector3.zero;
            response.Rotation = Quaternion.identity;
        }

        void OnClientConnected(ulong clientId)
        {
            SetStatus(BuildStatus());

            // A client that arrives mid-mission is held until the next round boundary, so
            // tell the squad what is going on.
            if (m_StartedAsServer && !string.IsNullOrEmpty(m_InitializedSceneName))
            {
                DisplayMessageEvent message = Events.DisplayMessageEvent;
                message.Message = "A teammate joined - they deploy at the next round.";
                message.DelayBeforeDisplay = 0f;
                EventManager.Broadcast(message);
            }
        }

        void OnClientDisconnected(ulong clientId)
        {
            bool wasServer = m_StartedAsServer;
            bool listening = Manager != null && Manager.IsListening;

            // m_ApprovedClients only means anything on the machine that runs approval.
            if (wasServer && Manager != null && clientId != Manager.LocalClientId)
                m_ApprovedClients = Mathf.Max(0, m_ApprovedClients - 1);

            if (listening)
                SetStatus(BuildStatus());
            else
                SetStatus(wasServer ? "Offline" : "Host disconnected");

            // A client that loses the host is stranded in the mission: no snapshots, no
            // scene changes, no way back to the menu. Return it to IntroMenu instead.
            if (m_SessionActive && !wasServer && !m_ShuttingDown && !m_ReturningToMenu &&
                !listening)
                HandleServerLost();
        }

        /// <summary>Client: the server went away, so tear the session down and go back to the menu.</summary>
        void HandleServerLost()
        {
            m_ReturningToMenu = true;
            Shutdown();
            StartCoroutine(ReturnToMenuAfterServerLoss());
        }

        System.Collections.IEnumerator ReturnToMenuAfterServerLoss()
        {
            yield return null;

            UnityEngine.SceneManagement.SceneManager.LoadScene("IntroMenu");
            yield return null;

            m_ReturningToMenu = false;
            SetStatus("Host disconnected - back at the menu");
        }

        void OnTransportFailure() => SetStatus("Network transport failure");

        public bool StartHost(ushort port = DefaultPort)
        {
            if (Manager == null)
                return false;

            if (Manager.IsListening)
                Shutdown();

            // Bind the listen socket to all interfaces so LAN clients can reach the host.
            Transport.SetConnectionData("0.0.0.0", port, "0.0.0.0");

            bool started = Manager.StartHost();
            SetStatus(started ? BuildStatus() : "Failed to host");
            if (started)
            {
                m_SessionActive = true;
                m_StartedAsServer = true;
                HookSceneEvents();
                RegisterMessageHandlers();
                SquadHUD.EnsureExists();
            }
            return started;
        }

        public bool StartClient(string address, ushort port = DefaultPort)
        {
            if (Manager == null)
                return false;

            if (string.IsNullOrWhiteSpace(address))
            {
                SetStatus("Enter the host IP address");
                return false;
            }

            if (Manager.IsListening)
                Shutdown();

            address = address.Trim();
            Transport.SetConnectionData(address, port);

            bool started = Manager.StartClient();
            SetStatus(started ? "Connecting to " + address + ":" + port + "..." : "Failed to start client");
            if (started)
            {
                m_SessionActive = true;
                m_StartedAsServer = false;
                HookSceneEvents();
                RegisterMessageHandlers();
                SquadHUD.EnsureExists();
            }
            return started;
        }

        public void Shutdown()
        {
            // Guards OnClientDisconnected: a deliberate leave must not be mistaken for
            // the host vanishing underneath a client.
            m_ShuttingDown = true;

            if (Manager != null && Manager.IsListening)
                Manager.Shutdown();

            UnregisterMessageHandlers();
            m_ApprovedClients = 0;
            m_SceneEventsHooked = false;
            m_SessionActive = false;
            m_StartedAsServer = false;

            // The next session starts a fresh best-of-5.
            m_MatchRound = 1;
            m_PlayerWins = 0;
            m_BotWins = 0;
            m_LastRoundResult = 0;
            m_RoundAdvanced = false;
            m_MatchComplete = false;

            SquadHUD.Shutdown();

            m_ShuttingDown = false;
            SetStatus("Offline");
        }

        /// <summary>
        /// Loads a mission scene through NGO. Only the host may call this; clients follow automatically.
        /// </summary>
        public bool LoadMissionScene(string sceneName)
        {
            if (Manager == null || !Manager.IsListening)
            {
                SetStatus("Start a session first");
                return false;
            }

            if (!Manager.IsServer)
            {
                SetStatus("Only the host can start the mission");
                return false;
            }

            if (Manager.SceneManager == null)
            {
                SetStatus("Scene manager is not ready");
                return false;
            }

            Manager.SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
            return true;
        }

        void HookSceneEvents()
        {
            if (Manager == null || Manager.SceneManager == null)
                return;

            Manager.SceneManager.OnLoadEventCompleted -= OnSceneLoadCompleted;
            Manager.SceneManager.OnLoadEventCompleted += OnSceneLoadCompleted;
            m_SceneEventsHooked = true;
        }

        void Update()
        {
            // A client whose host disappeared is left frozen in the mission: no enemy
            // snapshots, no scene changes, no way back to the menu. The disconnect callback
            // covers the graceful case; this covers a host that just went away.
            if (m_SessionActive && !m_StartedAsServer && !m_ShuttingDown && !m_ReturningToMenu &&
                Manager != null && !Manager.IsListening)
            {
                HandleServerLost();
                return;
            }

            // StartHost/StartClient normally create the scene manager synchronously,
            // but hooking here also covers a delayed initialization.
            if (!m_SceneEventsHooked && Manager != null && Manager.IsListening && Manager.SceneManager != null)
                HookSceneEvents();

            if (!string.IsNullOrEmpty(m_PendingSceneInit) && Manager != null && Manager.IsListening)
                InitializeSceneState(m_PendingSceneInit);

            if (Manager == null || !Manager.IsListening || !Manager.IsServer)
                return;

            if (string.IsNullOrEmpty(m_InitializedSceneName))
                return;

            if (Time.time >= m_NextGameStateTime)
            {
                SendGameState();
                m_NextGameStateTime = Time.time + 0.25f;
            }

            if (Time.time >= m_NextEnemySnapshotTime)
            {
                SendEnemySnapshot();
                m_NextEnemySnapshotTime = Time.time + 0.1f;
            }

            if (m_Round != null)
            {
                TickRespawn();
                TickRoundFlow();
            }
        }

        /// <summary>
        /// Server: keeps the mirror of the match score up to date (the RoundManager dies with
        /// the level on every round reload) and, once the Intermission countdown ends, either
        /// starts the next round by reloading the level or ends the match.
        /// </summary>
        void TickRoundFlow()
        {
            // Mirror the score every frame; it is what seeds the next round's RoundManager.
            m_MatchRound = m_Round.RoundNumber;
            m_PlayerWins = m_Round.PlayerRoundWins;
            m_BotWins = m_Round.BotRoundWins;
            m_LastRoundResult = (int) m_Round.LastRoundResult;

            if (m_MatchComplete || m_RoundAdvanced)
                return;

            if (m_Round.CurrentPhase == RoundManager.Phase.Intermission &&
                m_Round.PhaseTimeRemaining <= 0f)
            {
                m_RoundAdvanced = true;
                AdvanceMatch();
            }
        }

        /// <summary>
        /// Server: match point reached - release the GameFlowManager and let it load the
        /// win scene (next level or WinScene) or the lose scene. Otherwise reload the level
        /// so the bots, the clock and the spawn points reset for the next round.
        /// </summary>
        void AdvanceMatch()
        {
            if (m_Round.MatchOver)
            {
                m_MatchComplete = true;

                GameFlowManager flow = FindAnyObjectByType<GameFlowManager>();
                if (flow != null)
                {
                    flow.HoldSceneTransitions = false;
                    flow.EndGame(m_Round.PlayersWonMatch);
                }

                return;
            }

            if (Manager == null || Manager.SceneManager == null)
                return;

            string levelScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            if (!string.IsNullOrEmpty(levelScene))
                Manager.SceneManager.LoadScene(levelScene, LoadSceneMode.Single);
        }

        /// <summary>
        /// Server: the moment a round opens, everyone is back on their feet at their spawn
        /// point - belt and braces on top of the per-level player spawn, so a best-of-5
        /// rematch always starts from a clean state.
        ///
        /// The round boundary is also where a client that joined mid-mission gets its
        /// avatar: the mission keeps running for the squad already in it, and nobody
        /// spawns into live combat.
        /// </summary>
        void TickRespawn()
        {
            if (m_Round.CurrentPhase != RoundManager.Phase.Warmup)
            {
                m_RespawnedThisRound = false;
                return;
            }

            if (m_RespawnedThisRound)
                return;

            if (HasMissingAvatar())
                ServerSpawnPlayers();

            // Players can exist a frame after the phase opens, so only latch once they do.
            if (RespawnAllPlayers())
                m_RespawnedThisRound = true;
        }

        /// <summary>True while some connected client has no avatar in the level yet.</summary>
        bool HasMissingAvatar()
        {
            if (Manager == null)
                return false;

            NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>();
            foreach (ulong clientId in Manager.ConnectedClientsIds)
            {
                bool found = false;
                for (int i = 0; i < players.Length; i++)
                {
                    if (players[i] != null && players[i].IsSpawned &&
                        players[i].OwnerClientId == clientId)
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                    return true;
            }

            return false;
        }

        bool RespawnAllPlayers()
        {
            NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>();
            bool respawnedAny = false;

            for (int i = 0; i < players.Length; i++)
            {
                NetworkPlayer player = players[i];
                if (player == null || !player.IsSpawned)
                    continue;

                if (!m_SpawnPoints.TryGetValue(player.OwnerClientId, out var spawn))
                    continue;

                player.ServerRespawnAt(spawn.position, spawn.rotation);
                player.IsDown.Value = false;
                respawnedAny = true;
            }

            return respawnedAny;
        }

        /// <summary>
        /// Server: records a player as down and loses the round once every player is.
        /// The host calls this directly; clients reach it through the player-down message.
        /// </summary>
        public void NotifyPlayerDown(ulong clientId)
        {
            if (Manager == null || !Manager.IsServer)
                return;

            NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>();
            if (players.Length == 0)
                return;

            NetworkPlayer down = null;
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] != null && players[i].IsSpawned && players[i].OwnerClientId == clientId)
                    down = players[i];
            }

            if (down == null || down.IsDown.Value)
                return;

            down.IsDown.Value = true;

            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] != null && players[i].IsSpawned && !players[i].IsDown.Value)
                    return;
            }

            // Everyone is down: this is the server-side elimination check.
            if (m_GameMode != null)
                m_GameMode.DefeatByElimination();
        }

        void OnPlayerDown(ulong sender, FastBufferReader reader)
        {
            // The sender identifies the player; the payload is redundant but keeps the
            // buffer non-empty so an empty write can never be misread.
            reader.ReadValueSafe(out ulong reportedClientId);
            NotifyPlayerDown(reportedClientId == 0 ? sender : reportedClientId);
        }

        void OnPlayerDamage(ulong sender, FastBufferReader reader)
        {
            reader.ReadValueSafe(out float damage);
            if (damage <= 0f)
                return;

            // Only the owner's copy carries the health the HUD reads.
            NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>();
            for (int i = 0; i < players.Length; i++)
            {
                NetworkPlayer player = players[i];
                if (player == null || !player.IsSpawned || !player.IsOwner ||
                    player.OwnerClientId != sender)
                    continue;

                Health health = player.GetComponent<Health>();
                if (health != null)
                    health.TakeDamage(damage, null);

                return;
            }
        }

        void OnPlayerRespawn(ulong sender, FastBufferReader reader)
        {
            reader.ReadValueSafe(out Vector3 position);
            reader.ReadValueSafe(out Quaternion rotation);

            NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>();
            for (int i = 0; i < players.Length; i++)
            {
                NetworkPlayer player = players[i];
                if (player == null || !player.IsSpawned || !player.IsOwner ||
                    player.OwnerClientId != sender)
                    continue;

                player.ApplyRespawn(position, rotation);
                return;
            }
        }

        void OnUnitySceneLoaded(Scene scene, LoadSceneMode loadMode)
        {
            if (Manager == null || !Manager.IsListening)
                return;

            // Clients: make sure the level's single-player Player is disabled even if
            // the NGO load event is processed later.
            if (!Manager.IsServer && scene.name != "IntroMenu")
                DisableLocalScenePlayer();

            InitializeSceneState(scene.name);
        }

        void OnSceneLoadCompleted(string sceneName, LoadSceneMode loadMode,
            List<ulong> clientsCompleted, List<ulong> clientsTimedOut)
        {
            if (Manager == null || !Manager.IsListening)
                return;

            // Menu and end scenes have no mission to run - and no scene player to replace,
            // so spawning players there would drop avatars into a UI scene.
            if (sceneName == "IntroMenu" || sceneName == "WinScene" || sceneName == "LoseScene")
                return;

            if (Manager.IsServer)
                ServerSpawnPlayers();
            else
                DisableLocalScenePlayer();

            InitializeSceneState(sceneName);
        }

        void ServerSpawnPlayers()
        {
            GameObject prefab = Resources.Load<GameObject>(PlayerPrefabResourcePath);
            if (prefab == null)
            {
                // Only once: a missing prefab would otherwise log on every warmup frame.
                if (!m_PlayerPrefabMissingLogged)
                {
                    m_PlayerPrefabMissingLogged = true;
                    Debug.LogError("[Network] Cannot spawn players: no prefab at Resources/" +
                                   PlayerPrefabResourcePath +
                                   ". Run Tools > Multiplayer > Setup Network Player Prefab.");
                }

                return;
            }

            Vector3 origin;
            Quaternion rotation;
            FindScenePlayer(out origin, out rotation);

            // The level ships with a single-player Player prefab instance. In a network
            // session that copy is replaced by one spawned NetworkObject per client.
            DisableLocalScenePlayer();

            // Authored Player markers (Tools > Missions > Setup Mission Spawns) decide where
            // the squad starts and respawns. Levels without markers keep the original
            // single-player start plus a small grid so every player has room to move.
            SpawnPoint[] playerSpawns = SpawnPoint.FindPlayerSpawns();

            int index = 0;
            foreach (ulong clientId in Manager.ConnectedClientsIds)
            {
                // A client that joined mid-mission already got its avatar at the next round
                // boundary; spawning a second one here would duplicate it.
                if (HasLiveAvatar(clientId))
                {
                    index++;
                    continue;
                }

                Vector3 position;
                Quaternion spawnRotation;
                if (playerSpawns.Length > 0)
                {
                    SpawnPoint spawn = playerSpawns[index % playerSpawns.Length];
                    position = spawn.transform.position;
                    spawnRotation = spawn.transform.rotation;
                }
                else
                {
                    Vector3 offset = new Vector3((index % 2) * 1.5f, 0f, (index / 2) * 1.5f);
                    position = origin + offset;
                    spawnRotation = rotation;
                }

                GameObject instance = Instantiate(prefab, position, spawnRotation);
                NetworkObject networkObject = instance.GetComponent<NetworkObject>();

                if (networkObject == null)
                {
                    Debug.LogError("[Network] The network player prefab has no NetworkObject component.");
                    Destroy(instance);
                    continue;
                }

                networkObject.SpawnWithOwnership(clientId, true);
                m_SpawnPoints[clientId] = (position, spawnRotation);
                index++;
            }
        }

        /// <summary>True when this client already owns a spawned avatar in the level.</summary>
        bool HasLiveAvatar(ulong clientId)
        {
            NetworkPlayer[] players = FindObjectsByType<NetworkPlayer>();
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i] != null && players[i].IsSpawned &&
                    players[i].OwnerClientId == clientId)
                    return true;
            }

            return false;
        }

        PlayerCharacterController FindScenePlayer(out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;

            PlayerCharacterController[] players = FindObjectsByType<PlayerCharacterController>();
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i].GetComponent<NetworkObject>() == null)
                {
                    position = players[i].transform.position;
                    rotation = players[i].transform.rotation;
                    return players[i];
                }
            }

            return null;
        }

        void DisableLocalScenePlayer()
        {
            // Keep the level's single-player Player GameObject alive (the HUD holds
            // references to it) but strip its controls, camera, audio and visuals.
            // The spawned NetworkPlayers replace it visually.
            PlayerCharacterController[] players = FindObjectsByType<PlayerCharacterController>();
            for (int i = 0; i < players.Length; i++)
            {
                PlayerCharacterController player = players[i];
                if (player.GetComponent<NetworkObject>() != null)
                    continue;

                player.enabled = false;

                PlayerInputHandler input = player.GetComponent<PlayerInputHandler>();
                if (input != null) input.enabled = false;

                PlayerWeaponsManager weapons = player.GetComponent<PlayerWeaponsManager>();
                if (weapons != null) weapons.enabled = false;

                // Jetpack polls PlayerInputHandler from its own Update, so leaving it
                // enabled keeps calling into an input handler that never ran Start().
                Jetpack jetpack = player.GetComponent<Jetpack>();
                if (jetpack != null) jetpack.enabled = false;

                CharacterController controller = player.GetComponent<CharacterController>();
                if (controller != null) controller.enabled = false;

                Camera[] cameras = player.GetComponentsInChildren<Camera>(true);
                for (int c = 0; c < cameras.Length; c++)
                    cameras[c].gameObject.SetActive(false);

                AudioListener[] listeners = player.GetComponentsInChildren<AudioListener>(true);
                for (int l = 0; l < listeners.Length; l++)
                    listeners[l].enabled = false;

                Renderer[] renderers = player.GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < renderers.Length; r++)
                    renderers[r].enabled = false;

                // The blob shadow is a Projector, not a Renderer, so it survives the
                // loop above and would leave a shadow with no body at the spawn point.
                // Projector is deprecated in Unity 6, so match it by type name.
                Behaviour[] behaviours = player.GetComponentsInChildren<Behaviour>(true);
                for (int b = 0; b < behaviours.Length; b++)
                {
                    if (behaviours[b].GetType().Name == "Projector")
                        behaviours[b].enabled = false;
                }

                // The level's single-player Player must not stay in the actors list. Enemy
                // detection scans every actor, and if this dummy ever became hittable again
                // the bots would shoot something no one can see and lose the round for all.
                // Actor.OnDestroy unregisters it from the ActorsManager.
                Actor actor = player.GetComponent<Actor>();
                if (actor != null)
                    Destroy(actor);
            }
        }

        void RegisterMessageHandlers()
        {
            if (Manager == null || Manager.CustomMessagingManager == null)
                return;

            Manager.CustomMessagingManager.UnregisterNamedMessageHandler(k_EnemySnapshotMessage);
            Manager.CustomMessagingManager.UnregisterNamedMessageHandler(k_EnemyKillMessage);
            Manager.CustomMessagingManager.UnregisterNamedMessageHandler(k_EnemyDamageMessage);
            Manager.CustomMessagingManager.UnregisterNamedMessageHandler(k_GameStateMessage);
            Manager.CustomMessagingManager.UnregisterNamedMessageHandler(k_PlayerDamageMessage);
            Manager.CustomMessagingManager.UnregisterNamedMessageHandler(k_PlayerDownMessage);
            Manager.CustomMessagingManager.UnregisterNamedMessageHandler(k_PlayerRespawnMessage);

            // Both roles listen for these: the payload is only ever acted on by the machine
            // that owns the player in question.
            Manager.CustomMessagingManager.RegisterNamedMessageHandler(k_PlayerDamageMessage, OnPlayerDamage);
            Manager.CustomMessagingManager.RegisterNamedMessageHandler(k_PlayerRespawnMessage, OnPlayerRespawn);

            if (Manager.IsServer)
            {
                Manager.CustomMessagingManager.RegisterNamedMessageHandler(k_EnemyKillMessage, OnEnemyKillClaim);
                Manager.CustomMessagingManager.RegisterNamedMessageHandler(k_EnemyDamageMessage, OnEnemyDamageClaim);
                Manager.CustomMessagingManager.RegisterNamedMessageHandler(k_PlayerDownMessage, OnPlayerDown);
            }
            else
            {
                Manager.CustomMessagingManager.RegisterNamedMessageHandler(k_EnemySnapshotMessage, OnEnemySnapshot);
                Manager.CustomMessagingManager.RegisterNamedMessageHandler(k_GameStateMessage, OnGameState);

                EventManager.RemoveListener<EnemyKillEvent>(OnClientEnemyKilled);
                EventManager.AddListener<EnemyKillEvent>(OnClientEnemyKilled);
                m_ClientKillListenerRegistered = true;
            }
        }

        void UnregisterMessageHandlers()
        {
            if (Manager != null && Manager.CustomMessagingManager != null)
            {
                Manager.CustomMessagingManager.UnregisterNamedMessageHandler(k_EnemySnapshotMessage);
                Manager.CustomMessagingManager.UnregisterNamedMessageHandler(k_EnemyKillMessage);
                Manager.CustomMessagingManager.UnregisterNamedMessageHandler(k_EnemyDamageMessage);
                Manager.CustomMessagingManager.UnregisterNamedMessageHandler(k_GameStateMessage);
                Manager.CustomMessagingManager.UnregisterNamedMessageHandler(k_PlayerDamageMessage);
                Manager.CustomMessagingManager.UnregisterNamedMessageHandler(k_PlayerDownMessage);
                Manager.CustomMessagingManager.UnregisterNamedMessageHandler(k_PlayerRespawnMessage);
            }

            if (m_ClientKillListenerRegistered)
            {
                EventManager.RemoveListener<EnemyKillEvent>(OnClientEnemyKilled);
                m_ClientKillListenerRegistered = false;
            }
        }

        void OnSceneUnloaded(Scene scene)
        {
            m_InitializedSceneName = null;
            m_PendingSceneInit = null;
            m_GameMode = null;
            m_Round = null;
            m_SpawnPoints.Clear();
            m_RespawnedThisRound = false;
            m_RoundAdvanced = false;
            m_Enemies.Clear();
            m_EnemyDead = Array.Empty<bool>();
        }

        void InitializeSceneState(string sceneName)
        {
            if (Manager == null || !Manager.IsListening || string.IsNullOrEmpty(sceneName))
                return;

            if (sceneName == "IntroMenu" || sceneName == "WinScene" || sceneName == "LoseScene")
                return;

            if (m_InitializedSceneName == sceneName)
                return;

            GameModeManager gameMode = FindAnyObjectByType<GameModeManager>();
            if (gameMode == null)
            {
                m_PendingSceneInit = sceneName;
                return;
            }

            m_PendingSceneInit = null;
            m_InitializedSceneName = sceneName;
            m_GameMode = gameMode;
            m_GameMode.SetAuthoritative(Manager.IsServer);
            m_GameMode.NetworkedMode = true;

            m_Round = FindAnyObjectByType<RoundManager>();
            if (m_Round != null)
            {
                m_Round.SetAuthoritative(Manager.IsServer);

                // A completed match starts a fresh best-of-5 on the next mission scene
                // (Level01 -> Level02); a mid-match round reload keeps the running score.
                if (m_MatchComplete)
                {
                    m_MatchComplete = false;
                    m_RoundAdvanced = false;
                    m_MatchRound = 1;
                    m_PlayerWins = 0;
                    m_BotWins = 0;
                    m_LastRoundResult = (int) RoundManager.RoundResult.None;
                }

                // Only the server owns the score; clients pick it up on the heartbeat.
                if (Manager.IsServer)
                    m_Round.ApplyMatchState(m_MatchRound, m_PlayerWins, m_BotWins,
                        (RoundManager.RoundResult) m_LastRoundResult);

                // Round-end events must not load the win/lose scene yet: the server calls
                // GameFlowManager.EndGame itself once the match is decided.
                GameFlowManager flow = FindAnyObjectByType<GameFlowManager>();
                if (flow != null)
                    flow.HoldSceneTransitions = true;
            }

            // With a RoundManager in the level the mode runs a best-of-5 instead of a
            // single mission-long round.
            m_GameMode.BestOfFive = m_Round != null;

            // Make sure the mission's bot wave exists before the enemy list is built: the
            // wire IDs below are list indices, so every peer must see the same bots.
            BotDirector.EnsureSpawned(sceneName);

            BuildEnemyList();

            if (!Manager.IsServer)
            {
                DestroyObjectiveManager();
                ConfigureClientEnemies();
            }

            m_NextEnemySnapshotTime = Time.time;
            m_NextGameStateTime = Time.time;
        }

        void BuildEnemyList()
        {
            m_Enemies.Clear();
            EnemyController[] enemies = FindObjectsByType<EnemyController>();
            Array.Sort(enemies, CompareEnemies);
            m_Enemies.AddRange(enemies);
            m_EnemyDead = new bool[m_Enemies.Count];
        }

        static int CompareEnemies(EnemyController a, EnemyController b)
        {
            // The index in this list is the wire ID for snapshots and damage claims, so
            // both peers must build it in the exact same order. The full hierarchy path
            // is stable even when two enemies share a name or a sibling index.
            int byName = string.CompareOrdinal(a.gameObject.name, b.gameObject.name);
            if (byName != 0)
                return byName;

            int byPath = string.CompareOrdinal(GetHierarchyPath(a.transform), GetHierarchyPath(b.transform));
            if (byPath != 0)
                return byPath;

            return a.transform.GetSiblingIndex().CompareTo(b.transform.GetSiblingIndex());
        }

        static string GetHierarchyPath(Transform transform)
        {
            string path = transform.name;
            Transform current = transform.parent;
            while (current != null)
            {
                path = current.name + "/" + path;
                current = current.parent;
            }

            return path;
        }

        void DestroyObjectiveManager()
        {
            ObjectiveManager manager = FindAnyObjectByType<ObjectiveManager>();
            if (manager != null)
                Destroy(manager);
        }

        void ConfigureClientEnemies()
        {
            for (int i = 0; i < m_Enemies.Count; i++)
            {
                EnemyController enemy = m_Enemies[i];
                if (enemy == null)
                    continue;

                enemy.enabled = false;
                DisableComponents<EnemyMobile>(enemy.gameObject);
                DisableComponents<EnemyTurret>(enemy.gameObject);
                DisableComponents<NavigationModule>(enemy.gameObject);
                DisableComponents<DetectionModule>(enemy.gameObject);
                DisableComponents<NavMeshAgent>(enemy.gameObject);
                DisableComponents<WeaponController>(enemy.gameObject);

                // EnemyController is disabled before its Start runs, so it never subscribes
                // to Health. Subscribe here instead: this is what forwards client damage
                // and kills to the server.
                Health health = enemy.GetComponent<Health>();
                if (health != null)
                {
                    int index = i;
                    health.OnDamaged += (damage, source) => OnClientEnemyDamaged(index, damage);
                    health.OnDie += () => OnClientEnemyDied(index);
                }
            }
        }

        void OnClientEnemyDamaged(int index, float damage)
        {
            if (Manager == null || !Manager.IsListening || Manager.IsServer || damage <= 0f)
                return;

            if (index < 0 || index >= m_EnemyDead.Length || m_EnemyDead[index])
                return;

            using (FastBufferWriter writer = new FastBufferWriter(16, Allocator.Temp))
            {
                writer.WriteValueSafe(index);
                writer.WriteValueSafe(damage);
                Manager.CustomMessagingManager.SendNamedMessage(k_EnemyDamageMessage,
                    NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
            }
        }

        void OnClientEnemyDied(int index)
        {
            if (Manager == null || !Manager.IsListening || Manager.IsServer)
                return;

            if (index < 0 || index >= m_EnemyDead.Length || m_EnemyDead[index])
                return;

            m_EnemyDead[index] = true;
            SendKillClaim(index);
        }

        static void DisableComponents<T>(GameObject root) where T : Behaviour
        {
            T[] components = root.GetComponentsInChildren<T>(true);
            for (int i = 0; i < components.Length; i++)
                components[i].enabled = false;
        }

        void OnClientEnemyKilled(EnemyKillEvent evt)
        {
            if (Manager == null || !Manager.IsListening || Manager.IsServer || evt.Enemy == null)
                return;

            int index = -1;
            for (int i = 0; i < m_Enemies.Count; i++)
            {
                if (m_Enemies[i] != null && m_Enemies[i].gameObject == evt.Enemy)
                {
                    index = i;
                    break;
                }
            }

            if (index < 0 || m_EnemyDead[index])
                return;

            m_EnemyDead[index] = true;
            SendKillClaim(index);
        }

        void SendKillClaim(int index)
        {
            if (Manager == null || Manager.CustomMessagingManager == null)
                return;

            using (FastBufferWriter writer = new FastBufferWriter(8, Allocator.Temp))
            {
                writer.WriteValueSafe(index);
                Manager.CustomMessagingManager.SendNamedMessage(k_EnemyKillMessage,
                    NetworkManager.ServerClientId, writer);
            }
        }

        void OnEnemyDamageClaim(ulong sender, FastBufferReader reader)
        {
            if (Manager == null || !Manager.IsServer)
                return;

            reader.ReadValueSafe(out int index);
            reader.ReadValueSafe(out float damage);

            if (index < 0 || index >= m_Enemies.Count)
                return;

            EnemyController enemy = m_Enemies[index];
            if (enemy == null)
                return;

            Health health = enemy.GetComponent<Health>();
            if (health == null || health.CurrentHealth <= 0f)
                return;

            // Clamp to the enemy's maximum so a malformed or modified client cannot
            // one-shot the whole encounter with a huge value.
            damage = Mathf.Clamp(damage, 0f, health.MaxHealth);
            if (damage <= 0f)
                return;

            // Attribute the hit to the sending player so the bot's detection module
            // can pursue the attacker, exactly as it would for the host.
            GameObject damageSource = null;
            if (Manager.ConnectedClients.TryGetValue(sender, out NetworkClient client) &&
                client.PlayerObject != null)
            {
                damageSource = client.PlayerObject.gameObject;
            }

            health.TakeDamage(damage, damageSource);
        }

        void OnEnemyKillClaim(ulong sender, FastBufferReader reader)
        {
            if (Manager == null || !Manager.IsServer)
                return;

            reader.ReadValueSafe(out int index);
            if (index < 0 || index >= m_Enemies.Count)
                return;

            EnemyController enemy = m_Enemies[index];
            if (enemy == null)
                return;

            Health health = enemy.GetComponent<Health>();
            if (health != null && health.CurrentHealth > 0f)
                health.Kill();
        }

        void SendEnemySnapshot()
        {
            if (Manager == null || !Manager.IsServer || Manager.CustomMessagingManager == null)
                return;

            if (m_Enemies.Count == 0)
                return;

            using (FastBufferWriter writer =
                new FastBufferWriter(64 + m_Enemies.Count * 64, Allocator.Temp))
            {
                writer.WriteValueSafe(m_Enemies.Count);

                for (int i = 0; i < m_Enemies.Count; i++)
                {
                    EnemyController enemy = m_Enemies[i];
                    Health health = enemy != null ? enemy.GetComponent<Health>() : null;
                    bool alive = enemy != null && (health == null || health.CurrentHealth > 0f);
                    Vector3 position = alive ? enemy.transform.position : Vector3.zero;
                    Quaternion rotation = alive ? enemy.transform.rotation : Quaternion.identity;
                    float currentHealth = alive && health != null ? health.CurrentHealth : 0f;

                    writer.WriteValueSafe(position);
                    writer.WriteValueSafe(rotation);
                    writer.WriteValueSafe(alive);
                    writer.WriteValueSafe(currentHealth);
                }

                Manager.CustomMessagingManager.SendNamedMessageToAll(k_EnemySnapshotMessage, writer,
                    NetworkDelivery.Unreliable);
            }
        }

        void OnEnemySnapshot(ulong sender, FastBufferReader reader)
        {
            if (Manager == null || Manager.IsServer)
                return;

            reader.ReadValueSafe(out int count);
            for (int i = 0; i < count; i++)
            {
                reader.ReadValueSafe(out Vector3 position);
                reader.ReadValueSafe(out Quaternion rotation);
                reader.ReadValueSafe(out bool alive);
                reader.ReadValueSafe(out float currentHealth);

                if (i >= m_Enemies.Count)
                    continue;

                EnemyController enemy = m_Enemies[i];
                if (enemy == null)
                    continue;

                Health health = enemy.GetComponent<Health>();

                if (!alive || m_EnemyDead[i])
                {
                    if (health != null && health.CurrentHealth > 0f)
                        health.CurrentHealth = 0f;

                    if (enemy.gameObject.activeSelf)
                        enemy.gameObject.SetActive(false);
                    continue;
                }

                // The server owns enemy health. Applying the snapshot keeps the client's
                // floating health bar in step with the authoritative value.
                if (health != null)
                    health.CurrentHealth = currentHealth;

                enemy.transform.SetPositionAndRotation(position, rotation);
            }
        }

        void SendGameState()
        {
            if (Manager == null || !Manager.IsServer || m_GameMode == null ||
                Manager.CustomMessagingManager == null)
                return;

            using (FastBufferWriter writer = new FastBufferWriter(96, Allocator.Temp))
            {
                writer.WriteValueSafe(m_GameMode.TimeRemaining);
                writer.WriteValueSafe(m_GameMode.Kills);
                writer.WriteValueSafe(m_GameMode.Score);

                // Round phase rides along on the same reliable-enough 4 Hz heartbeat so both
                // peers always agree on Warmup / InCombat / RoundEnd / Intermission.
                writer.WriteValueSafe(m_Round != null ? (int) m_Round.CurrentPhase : (int) RoundManager.Phase.InCombat);
                writer.WriteValueSafe(m_Round != null ? m_Round.PhaseTimeRemaining : 0f);

                // So the clients can show the same result banner the server decided on.
                writer.WriteValueSafe((int) m_GameMode.CurrentOutcome);
                writer.WriteValueSafe((int) m_GameMode.Reason);

                // Best-of-5 score: who is playing which round and what the tally is.
                writer.WriteValueSafe(m_Round != null ? m_Round.RoundNumber : m_MatchRound);
                writer.WriteValueSafe(m_Round != null ? m_Round.PlayerRoundWins : m_PlayerWins);
                writer.WriteValueSafe(m_Round != null ? m_Round.BotRoundWins : m_BotWins);
                writer.WriteValueSafe(m_Round != null
                    ? (int) m_Round.LastRoundResult
                    : m_LastRoundResult);

                Manager.CustomMessagingManager.SendNamedMessageToAll(k_GameStateMessage, writer,
                    NetworkDelivery.ReliableSequenced);
            }
        }

        void OnGameState(ulong sender, FastBufferReader reader)
        {
            if (Manager == null || Manager.IsServer)
                return;

            reader.ReadValueSafe(out float timeRemaining);
            reader.ReadValueSafe(out int kills);
            reader.ReadValueSafe(out int score);
            reader.ReadValueSafe(out int roundPhase);
            reader.ReadValueSafe(out float roundTimeRemaining);
            reader.ReadValueSafe(out int outcome);
            reader.ReadValueSafe(out int reason);
            reader.ReadValueSafe(out int matchRound);
            reader.ReadValueSafe(out int playerWins);
            reader.ReadValueSafe(out int botWins);
            reader.ReadValueSafe(out int lastResult);

            if (m_GameMode == null)
                m_GameMode = FindAnyObjectByType<GameModeManager>();

            if (m_GameMode != null)
            {
                m_GameMode.ApplyNetworkState(timeRemaining, kills, score);
                m_GameMode.ApplyNetworkOutcome(outcome, reason);
            }

            if (m_Round == null)
                m_Round = FindAnyObjectByType<RoundManager>();

            // Applied after the game mode so the RoundEnd banner sees the fresh outcome.
            if (m_Round != null)
            {
                m_Round.ApplyNetworkState(roundPhase, roundTimeRemaining, matchRound,
                    playerWins, botWins, lastResult);
            }
        }

        string BuildStatus()
        {
            if (Manager == null || !Manager.IsListening)
                return "Offline";

            string role = Manager.IsHost ? "Hosting" : "Connected";
            return role + " - " + Manager.ConnectedClientsIds.Count + "/" + MaxPlayers + " players";
        }

        void SetStatus(string message)
        {
            StatusMessage = message;
            Changed?.Invoke();
        }

        /// <summary>Best-effort LAN IPv4 address to show to the host.</summary>
        public static string GetLocalIPv4()
        {
            if (Application.platform == RuntimePlatform.WebGLPlayer)
                return "127.0.0.1";

            try
            {
                IPAddress[] addresses = Dns.GetHostEntry(Dns.GetHostName()).AddressList;
                for (int i = 0; i < addresses.Length; i++)
                {
                    if (addresses[i].AddressFamily == AddressFamily.InterNetwork &&
                        !IPAddress.IsLoopback(addresses[i]))
                        return addresses[i].ToString();
                }
            }
            catch (Exception)
            {
                // Fall through to loopback.
            }

            return "127.0.0.1";
        }
    }
}
