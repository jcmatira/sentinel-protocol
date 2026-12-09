using Unity.Collections;
using Unity.FPS.Game;
using Unity.FPS.Gameplay;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace Unity.FPS.Multiplayer
{
    /// <summary>
    /// Makes the FPS Microgame player work as a networked player:
    /// only the owning client keeps the camera, audio listener, input, movement and weapons.
    /// Remote copies are visual proxies driven by <see cref="Unity.Netcode.Components.NetworkTransform"/>.
    ///
    /// The Microgame player is first-person only, so it has no third-person body mesh.
    /// Remote copies therefore get a simple robot avatar built from primitives, otherwise
    /// other players would only see the ShadowProjector blob.
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    public class NetworkPlayer : NetworkBehaviour
    {
        Camera[] m_PlayerCameras;
        AudioListener[] m_AudioListeners;
        PlayerInputHandler m_InputHandler;
        PlayerCharacterController m_CharacterController;
        PlayerWeaponsManager m_WeaponsManager;
        GameObject m_RemoteAvatar;

        static Material s_BodyMaterial;
        static Material s_AccentMaterial;

        /// <summary>
        /// Server-side record of whether this client's player is down. The server writes it
        /// when the owner reports its death, and clears it on respawn, which is what the
        /// all-players-down elimination check reads.
        /// </summary>
        public readonly NetworkVariable<bool> IsDown = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        void Awake()
        {
            m_PlayerCameras = GetComponentsInChildren<Camera>(true);
            m_AudioListeners = GetComponentsInChildren<AudioListener>(true);
            m_InputHandler = GetComponent<PlayerInputHandler>();
            m_CharacterController = GetComponent<PlayerCharacterController>();
            m_WeaponsManager = GetComponent<PlayerWeaponsManager>();
        }

        public override void OnNetworkSpawn()
        {
            bool isLocalPlayer = IsOwner;

            for (int i = 0; i < m_PlayerCameras.Length; i++)
            {
                if (m_PlayerCameras[i] != null)
                    m_PlayerCameras[i].gameObject.SetActive(isLocalPlayer);
            }

            for (int i = 0; i < m_AudioListeners.Length; i++)
            {
                if (m_AudioListeners[i] != null)
                    m_AudioListeners[i].enabled = isLocalPlayer;
            }

            if (m_InputHandler != null)
                m_InputHandler.enabled = isLocalPlayer;

            if (m_CharacterController != null)
                m_CharacterController.enabled = isLocalPlayer;

            if (m_WeaponsManager != null)
                m_WeaponsManager.enabled = isLocalPlayer;

            // The server needs a physical body for every player, otherwise enemy weapons can
            // neither detect nor hit the clients. Only the movement script stays owner-only.
            CharacterController unityCharacterController = GetComponent<CharacterController>();
            if (unityCharacterController != null)
                unityCharacterController.enabled = isLocalPlayer || (IsServer && !IsOwner);

            // The stock player only has a projected blob shadow. Give remote copies a
            // visible body so teammates can actually see each other.
            if (isLocalPlayer)
            {
                HideRemoteAvatar();
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;

                // The server owns the round outcome, so dying here must not end it locally.
                if (m_CharacterController != null)
                    m_CharacterController.SuppressDeathEvent = true;

                // A downed player keeps watching the fight through a free-fly camera.
                if (GetComponent<SpectatorController>() == null)
                    gameObject.AddComponent<SpectatorController>();

                Health localHealth = GetComponent<Health>();
                if (localHealth != null)
                {
                    localHealth.OnDie += ReportDownToServer;
                    localHealth.OnDie += BeginSpectating;
                }
            }
            else
            {
                ShowRemoteAvatar();

                // On the server this copy is the hitbox enemies shoot at. Forward every hit to
                // the machine that owns the real health rather than keeping a second one.
                if (IsServer)
                {
                    Health serverHealth = GetComponent<Health>();
                    if (serverHealth != null)
                        serverHealth.OnDamaged += ForwardDamageToOwner;
                }
            }
        }

        /// <summary>Owner: hands the camera to the free-fly spectator while this player is down.</summary>
        void BeginSpectating()
        {
            if (!IsOwner)
                return;

            SpectatorController spectator = GetComponent<SpectatorController>();
            if (spectator != null)
                spectator.Begin();
        }

        /// <summary>Owner: tells the server this player is down so it can count eliminations.</summary>
        void ReportDownToServer()
        {
            NetworkManager networkManager = NetworkManager.Singleton;
            if (networkManager == null || !networkManager.IsListening)
                return;

            // The host is the server, so it can answer directly instead of messaging itself.
            if (networkManager.IsServer)
            {
                if (NetworkSession.Instance != null)
                    NetworkSession.Instance.NotifyPlayerDown(OwnerClientId);
                return;
            }

            if (networkManager.CustomMessagingManager == null)
                return;

            using (FastBufferWriter writer = new FastBufferWriter(sizeof(ulong), Allocator.Temp))
            {
                writer.WriteValueSafe(OwnerClientId);
                networkManager.CustomMessagingManager.SendNamedMessage(
                    NetworkSession.k_PlayerDownMessage, NetworkManager.ServerClientId, writer,
                    NetworkDelivery.ReliableSequenced);
            }
        }

        /// <summary>Server: relays an incoming hit to the machine that owns this player's health.</summary>
        void ForwardDamageToOwner(float amount, GameObject damageSource)
        {
            if (!IsSpawned || amount <= 0f)
                return;

            NetworkManager networkManager = NetworkManager.Singleton;
            if (networkManager == null || networkManager.CustomMessagingManager == null)
                return;

            using (FastBufferWriter writer = new FastBufferWriter(sizeof(float), Allocator.Temp))
            {
                writer.WriteValueSafe(amount);
                networkManager.CustomMessagingManager.SendNamedMessage(
                    NetworkSession.k_PlayerDamageMessage, OwnerClientId, writer,
                    NetworkDelivery.ReliableSequenced);
            }

            // This copy exists only so enemies have something to shoot. Refill it so it can
            // never clamp to zero and go silent while the owner is still alive - the owner's
            // health is the real one, and it can be higher after a pickup.
            Health serverHealth = GetComponent<Health>();
            if (serverHealth != null)
                serverHealth.CurrentHealth = serverHealth.MaxHealth;
        }

        /// <summary>Server: puts this player back on its feet at the given spawn point.</summary>
        public void ServerRespawnAt(Vector3 position, Quaternion rotation)
        {
            if (!IsSpawned || !IsServer)
                return;

            NetworkManager networkManager = NetworkManager.Singleton;

            // The owner has to perform the teleport itself: NetworkTransform refuses to commit
            // a transform from a non-authoritative context.
            if (networkManager != null && OwnerClientId == networkManager.LocalClientId)
            {
                ApplyRespawn(position, rotation);
                return;
            }

            if (networkManager == null || networkManager.CustomMessagingManager == null)
                return;

            using (FastBufferWriter writer = new FastBufferWriter(32, Allocator.Temp))
            {
                writer.WriteValueSafe(position);
                writer.WriteValueSafe(rotation);
                networkManager.CustomMessagingManager.SendNamedMessage(
                    NetworkSession.k_PlayerRespawnMessage, OwnerClientId, writer,
                    NetworkDelivery.ReliableSequenced);
            }
        }

        /// <summary>Owner: restores health and teleports back to the spawn point.</summary>
        public void ApplyRespawn(Vector3 position, Quaternion rotation)
        {
            if (!IsOwner)
                return;

            // Take the camera back from the spectator before the character controller
            // starts steering it again.
            SpectatorController spectator = GetComponent<SpectatorController>();
            if (spectator != null)
                spectator.End();

            Health health = GetComponent<Health>();
            if (health != null)
                health.ResetToFull();

            if (m_CharacterController != null)
                m_CharacterController.ResetState();

            NetworkTransform networkTransform = GetComponent<NetworkTransform>();
            if (networkTransform == null)
            {
                transform.SetPositionAndRotation(position, rotation);
                return;
            }

            // Toggle the controller so its internal state cannot fight the transform change.
            CharacterController controller = GetComponent<CharacterController>();
            bool controllerWasEnabled = controller != null && controller.enabled;
            if (controllerWasEnabled)
                controller.enabled = false;

            networkTransform.Teleport(position, rotation, Vector3.one);

            if (controllerWasEnabled)
                controller.enabled = true;
        }

        void HideRemoteAvatar()
        {
            if (m_RemoteAvatar != null)
                m_RemoteAvatar.SetActive(false);
        }

        void ShowRemoteAvatar()
        {
            if (m_RemoteAvatar == null)
                m_RemoteAvatar = BuildRemoteAvatar();

            m_RemoteAvatar.SetActive(true);
        }

        GameObject BuildRemoteAvatar()
        {
            GameObject root = new GameObject("Remote Avatar");
            root.layer = gameObject.layer;
            root.transform.SetParent(transform, false);

            Material body = GetBodyMaterial();
            Material accent = GetAccentMaterial();

            // Torso
            CreatePart(PrimitiveType.Capsule, "Torso", root.transform,
                new Vector3(0f, 0.95f, 0f), new Vector3(0.62f, 0.9f, 0.5f), body);

            // Head and visor
            CreatePart(PrimitiveType.Sphere, "Head", root.transform,
                new Vector3(0f, 1.92f, 0f), Vector3.one * 0.42f, body);
            CreatePart(PrimitiveType.Cube, "Visor", root.transform,
                new Vector3(0f, 1.94f, 0.18f), new Vector3(0.3f, 0.1f, 0.08f), accent);

            // Shoulders and arms
            CreatePart(PrimitiveType.Cube, "Shoulder L", root.transform,
                new Vector3(-0.42f, 1.55f, 0f), new Vector3(0.22f, 0.18f, 0.34f), body);
            CreatePart(PrimitiveType.Cube, "Shoulder R", root.transform,
                new Vector3(0.42f, 1.55f, 0f), new Vector3(0.22f, 0.18f, 0.34f), body);
            CreatePart(PrimitiveType.Capsule, "Arm L", root.transform,
                new Vector3(-0.44f, 1.15f, 0f), new Vector3(0.16f, 0.4f, 0.16f), body);
            CreatePart(PrimitiveType.Capsule, "Arm R", root.transform,
                new Vector3(0.44f, 1.15f, 0f), new Vector3(0.16f, 0.4f, 0.16f), body);

            // Chest light makes the avatar readable in dark levels.
            CreatePart(PrimitiveType.Cube, "Chest Light", root.transform,
                new Vector3(0f, 1.45f, 0.24f), new Vector3(0.2f, 0.08f, 0.04f), accent);

            // The blob shadow exists only because the Microgame player has no body.
            // Projector is deprecated in Unity 6, so find it by type name instead.
            Behaviour[] behaviours = GetComponentsInChildren<Behaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i].GetType().Name == "Projector")
                    behaviours[i].enabled = false;
            }

            return root;
        }

        static void CreatePart(PrimitiveType type, string name, Transform parent, Vector3 localPosition,
            Vector3 localScale, Material material)
        {
            GameObject part = GameObject.CreatePrimitive(type);
            part.name = name;
            part.layer = parent.gameObject.layer;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPosition;
            part.transform.localRotation = Quaternion.identity;
            part.transform.localScale = localScale;

            Collider collider = part.GetComponent<Collider>();
            if (collider != null)
                Destroy(collider);

            Renderer renderer = part.GetComponent<Renderer>();
            if (renderer != null)
                renderer.sharedMaterial = material;
        }

        static Material GetBodyMaterial()
        {
            if (s_BodyMaterial == null)
            {
                s_BodyMaterial = CreateMaterial("Universal Render Pipeline/Lit",
                    new Color(0.16f, 0.19f, 0.24f));
            }

            return s_BodyMaterial;
        }

        static Material GetAccentMaterial()
        {
            if (s_AccentMaterial == null)
            {
                s_AccentMaterial = CreateMaterial("Universal Render Pipeline/Unlit",
                    new Color(0.25f, 0.92f, 1f));
            }

            return s_AccentMaterial;
        }

        static Material CreateMaterial(string shaderName, Color color)
        {
            // Shader.Find returns null for shaders Unity stripped out of the build.
            // That used to happen to URP Unlit (no asset referenced it), and passing
            // null to the Material constructor threw, which aborted BuildRemoteAvatar
            // and left the remote player invisible. Fall back instead of throwing.
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
                shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
                shader = Shader.Find("Standard");
            if (shader == null)
            {
                // Last resort: primitives ship with the render pipeline's default
                // material, so that shader is always present in a player build.
                GameObject probe = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Renderer probeRenderer = probe.GetComponent<Renderer>();
                shader = probeRenderer.sharedMaterial.shader;
                probeRenderer.enabled = false;
                Destroy(probe);
            }

            Material material = new Material(shader);
            if (material.HasProperty("_BaseColor"))
                material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", color);
            return material;
        }
    }
}
