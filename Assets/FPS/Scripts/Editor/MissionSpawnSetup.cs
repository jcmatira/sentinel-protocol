#if UNITY_EDITOR
using Unity.FPS.AI;
using Unity.FPS.Gameplay;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Unity.FPS.EditorTools
{
    /// <summary>
    /// Adds authored spawn markers to the mission levels:
    ///
    ///   Mission Spawns/Player - four Player markers around the level's single-player start
    ///                             (the exact spots the network session used to hard-code as
    ///                             a grid), so the squad spawns and respawns where the level
    ///                             designer expects.
    ///   Mission Spawns/Bot     - one Bot marker per enemy already placed in the level, which
    ///                             is where the BotDirector's fallback chain derived its
    ///                             candidates from. Markers make that design visible and
    ///                             editable: moving a marker moves the wave, moving the
    ///                             enemy no longer does.
    ///
    /// The tool is idempotent: markers already present keep their spot, so re-running it
    /// after a scene edit only fills the gaps. Every marker (new or existing) is then
    /// snapped onto the ground: the levels' single-player start sits below the floor mesh,
    /// and a marker that inherits that Y would spawn avatars inside geometry, where the
    /// character controller depenetrates sideways as well as up. Run it via
    /// Tools &gt; Missions &gt; Setup Mission Spawns.
    /// </summary>
    public static class MissionSpawnSetup
    {
        const string k_SpawnsRoot = "Mission Spawns";
        const string k_PlayerFolder = "Player";
        const string k_BotFolder = "Bot";

        static readonly string[] k_MissionScenes =
        {
            "Assets/FPS/Scenes/Level01_Foundry.unity",
            "Assets/FPS/Scenes/Level02_Observatory.unity",
            "Assets/FPS/Scenes/Level03_Depot.unity",
            "Assets/FPS/Scenes/Level04_Core.unity"
        };

        // Same grid NetworkSession used before markers existed, so converting a level
        // does not move anyone's spawn by even a centimetre.
        static readonly Vector3[] k_PlayerOffsets =
        {
            new Vector3(0f, 0f, 0f),
            new Vector3(1.5f, 0f, 0f),
            new Vector3(0f, 0f, 1.5f),
            new Vector3(1.5f, 0f, 1.5f)
        };

        [MenuItem("Tools/Missions/Setup Mission Spawns")]
        public static void Setup()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            int created = 0;
            for (int i = 0; i < k_MissionScenes.Length; i++)
                created += SetupScene(k_MissionScenes[i]);

            Debug.Log("[Missions] Spawn markers ready: " + created + " created.");
        }

        static int SetupScene(string scenePath)
        {
            if (!EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single).IsValid())
            {
                Debug.LogError("[Missions] Cannot open " + scenePath);
                return 0;
            }

            int created = 0;
            Transform root = EnsureFolder(k_SpawnsRoot, null);

            // ---------- player spawns ----------
            Transform playerFolder = EnsureFolder(k_PlayerFolder, root);
            if (playerFolder.childCount == 0)
            {
                PlayerCharacterController start = FindLevelStart();
                if (start != null)
                {
                    for (int i = 0; i < k_PlayerOffsets.Length; i++)
                    {
                        GameObject marker = new GameObject("PlayerSpawn_" + i.ToString("00"));
                        marker.transform.SetParent(playerFolder, false);
                        marker.transform.position = start.transform.position + k_PlayerOffsets[i];
                        marker.transform.rotation = start.transform.rotation;

                        SpawnPoint spawn = marker.AddComponent<SpawnPoint>();
                        spawn.SpawnRole = SpawnPoint.Role.Player;
                        created++;
                    }
                }
                else
                {
                    Debug.LogWarning("[Missions] " + scenePath +
                                     ": no single-player start found, player spawns skipped.");
                }
            }

            // ---------- bot spawns ----------
            Transform botFolder = EnsureFolder(k_BotFolder, root);
            if (botFolder.childCount == 0)
            {
                EnemyController[] enemies = Object.FindObjectsByType<EnemyController>();
                System.Array.Sort(enemies, CompareByHierarchyPath);

                for (int i = 0; i < enemies.Length; i++)
                {
                    GameObject marker = new GameObject("BotSpawn_" + i.ToString("00"));
                    marker.transform.SetParent(botFolder, false);
                    marker.transform.position = enemies[i].transform.position;
                    marker.transform.rotation = enemies[i].transform.rotation;

                    SpawnPoint spawn = marker.AddComponent<SpawnPoint>();
                    spawn.SpawnRole = SpawnPoint.Role.Bot;
                    created++;
                }

                if (enemies.Length == 0)
                    Debug.Log("[Missions] " + scenePath +
                              ": no placed enemies, the BotDirector keeps its fallback chain.");
            }

            // ---------- ground snapping ----------
            // Both folders, whether the markers above were just created or already
            // existed: the spawn Y must be the floor's Y, not the level start's.
            int snapped = SnapFolder(playerFolder) + SnapFolder(botFolder);
            if (snapped > 0)
                Debug.Log("[Missions] " + scenePath + ": snapped " + snapped +
                          " marker(s) onto the ground.");

            EditorSceneManager.SaveScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            return created;
        }

        static int SnapFolder(Transform folder)
        {
            int snapped = 0;
            for (int i = 0; i < folder.childCount; i++)
            {
                Transform marker = folder.GetChild(i);
                if (marker.GetComponent<SpawnPoint>() == null)
                    continue;
                if (SnapToGround(marker))
                    snapped++;
            }

            return snapped;
        }

        /// <summary>
        /// Drops (or lifts) a marker onto the highest walkable surface at its x/z.
        ///
        /// The probe starts at about avatar height so anything hanging above the spawn
        /// (pipes, walkways) is below the ray's origin and cannot be mistaken for the
        /// ground; only surfaces facing up count, which skips ceilings, and triggers are
        /// ignored because a spawning capsule passes through them. The level start's
        /// controller and any placed enemy are skipped too - the first is disabled when
        /// a session starts, the second stands on its own marker. Taking the highest
        /// qualifying hit matches what a spawning capsule ends up resting on.
        /// </summary>
        public static bool SnapToGround(Transform marker)
        {
            Vector3 origin = marker.position + Vector3.up * 1.9f;
            // Triggers (zone volumes, door sensors) are raycast-hittable but a spawning
            // capsule passes straight through them, so they are never ground.
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 30f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

            float ground = float.MinValue;
            string groundName = null;
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].normal.y <= 0.5f)
                    continue;
                if (hits[i].point.y > origin.y)
                    continue;
                // The level start's controller is switched off when a network session
                // takes over, and a placed enemy stands ON its marker - neither is
                // ground, and probing them would lift the marker onto a body.
                if (hits[i].collider.GetComponentInParent<PlayerCharacterController>() != null)
                    continue;
                if (hits[i].collider.GetComponentInParent<EnemyController>() != null)
                    continue;
                if (hits[i].point.y > ground)
                {
                    ground = hits[i].point.y;
                    groundName = hits[i].collider.name;
                }
            }

            Debug.Log("[Missions] " + marker.name + ": probe from y=" +
                      origin.y.ToString("0.000") + " found ground y=" +
                      (ground == float.MinValue ? "none" : ground.ToString("0.000")) +
                      (groundName != null ? " (" + groundName + ")" : string.Empty) +
                      ", marker was y=" + marker.position.y.ToString("0.000"));

            if (ground == float.MinValue || Mathf.Abs(marker.position.y - ground) < 0.001f)
                return false;

            Vector3 position = marker.position;
            position.y = ground;
            marker.position = position;
            return true;
        }

        static PlayerCharacterController FindLevelStart()
        {
            PlayerCharacterController[] players = Object.FindObjectsByType<PlayerCharacterController>();
            for (int i = 0; i < players.Length; i++)
            {
                if (players[i].GetComponent<NetworkObject>() == null)
                    return players[i];
            }

            return null;
        }

        static Transform EnsureFolder(string name, Transform parent)
        {
            if (parent != null)
            {
                Transform existing = parent.Find(name);
                if (existing != null)
                    return existing;
            }
            else
            {
                GameObject root = GameObject.Find(name);
                if (root != null)
                    return root.transform;
            }

            GameObject folder = new GameObject(name);
            if (parent != null)
                folder.transform.SetParent(parent, false);

            return folder.transform;
        }

        static int CompareByHierarchyPath(EnemyController a, EnemyController b)
        {
            int byName = string.CompareOrdinal(a.name, b.name);
            if (byName != 0)
                return byName;

            return string.CompareOrdinal(GetHierarchyPath(a.transform), GetHierarchyPath(b.transform));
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
    }
}
#endif
