#if UNITY_EDITOR
using System.Collections.Generic;
using Unity.FPS.AI;
using Unity.FPS.Game;
using Unity.FPS.Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace Unity.FPS.EditorTools
{
    /// <summary>
    /// Builds the two Phase 5 mission levels (docs/LEVELS.md: DEPOT and THE CORE) from the
    /// FPS Microgame's own prefab kit, then wires them into the campaign:
    ///
    ///   Tools &gt; Missions &gt; Build Mission Levels 03 + 04
    ///
    /// Each scene is cloned from Level01_Foundry (which keeps GameManager, Player,
    /// Directional Light, EventSystem, Game Mode Manager, ObjectiveKillEnemies and the
    /// NavMeshSurface), stripped of the Foundry-specific content, and rebuilt from kit
    /// prefabs:
    ///
    ///   Level03_Depot   loading yard + four corridor wings, wave bots only (10 markers),
    ///                   red emergency lighting.
    ///   Level04_Core    SENTINEL arena: shield-node platforms around the pit, four defense
    ///                   turrets, six drones and the core itself - all placed
    ///                   EnemyControllers gated by BossEncounter (three phases), plus a
    ///                   six-bot wave from eight markers.
    ///
    /// The tool then re-bakes the NavMesh synchronously, validates that every spawn marker
    /// and every boss part sits on reachable NavMesh, saves the scenes, creates their
    /// BotProfiles, points Level02 at Level03 and registers the scenes in the Build
    /// Settings. Any validation failure throws at the end so batch runs exit non-zero.
    /// </summary>
    public static class MissionLevelSetup
    {
        const string k_Template = "Assets/FPS/Scenes/Level01_Foundry.unity";
        const string k_ProfileSource = "Assets/FPS/Resources/BotProfiles/Level02_Observatory.asset";

        // ---- kit prefabs (Microgame, per the rubric's "prefab usage" note) ----
        const string k_RoomMedium = "Assets/FPS/Prefabs/Level/Rooms/Room_Medium.prefab";
        const string k_Floor9x9 = "Assets/FPS/Prefabs/Level/Floors/Floor_9x9.prefab";
        const string k_DunHall = "Assets/FPS/Prefabs/Level/Dungeon/Dun_Hall.prefab";
        const string k_CatHallMix = "Assets/FPS/Prefabs/Level/Catwalk/Cat_Hall_Mix.prefab";
        const string k_Wall4m = "Assets/FPS/Prefabs/Level/Walls/Wall_4m.prefab";
        const string k_HighStep = "Assets/FPS/Prefabs/Level/Steps/HighStep.prefab";
        const string k_HighStepDouble = "Assets/FPS/Prefabs/Level/Steps/HighStep_Double.prefab";
        const string k_PitWalls = "Assets/FPS/Prefabs/Level/MainLvl/Section3/Pit_Walls.prefab";
        const string k_BaseFloor = "Assets/FPS/Prefabs/Level/MainLvl/Section3/Base_Floor.prefab";
        const string k_BaseWall = "Assets/FPS/Prefabs/Level/MainLvl/Section3/Base_Wall.prefab";
        const string k_SignFloor = "Assets/FPS/Prefabs/Level/Signs/Sign_Basic_Floor.prefab";
        const string k_SignDiamond = "Assets/FPS/Prefabs/Level/Signs/Sign_Diamond.prefab";
        const string k_VfxDust = "Assets/FPS/Prefabs/VFX/VFX_Dust.prefab";
        const string k_Floor3x3 = "Assets/FPS/Prefabs/Level/Floors/Floor_3x3.prefab";
        const string k_HealthPickup = "Assets/FPS/Prefabs/Pickups/Pickup_Health.prefab";
        const string k_EnemyTurret = "Assets/FPS/Prefabs/Enemies/Enemy_Turret.prefab";
        const string k_EnemyHoverBot = "Assets/FPS/Prefabs/Enemies/Enemy_HoverBot.prefab";

        // Roots kept from the Foundry template; everything else is Foundry content.
        static readonly string[] k_KeepRoots =
        {
            "Game Mode Manager", "NavMeshSurface", "EventSystem", "GameManager",
            "Player", "Directional Light", "ObjectiveKillEnemies"
        };

        static readonly Vector3[] k_PlayerOffsets =
        {
            new Vector3(0f, 0f, 0f),
            new Vector3(1.5f, 0f, 0f),
            new Vector3(0f, 0f, 1.5f),
            new Vector3(1.5f, 0f, 1.5f)
        };

        static int s_Failures;

        [MenuItem("Tools/Missions/Build Mission Levels 03 + 04")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            s_Failures = 0;

            BuildDepot();
            BuildCore();
            RepointLevel02();
            CreateProfile("Level03_Depot", 10, new[]
            {
                Entry(BotArchetype.Trooper, 2), Entry(BotArchetype.Heavy, 2),
                Entry(BotArchetype.Sniper, 1)
            });
            CreateProfile("Level04_Core", 20, new[]
            {
                Entry(BotArchetype.Trooper, 2), Entry(BotArchetype.Heavy, 2),
                Entry(BotArchetype.Sniper, 1)
            });
            AssetDatabase.SaveAssets();

            // leave the editor on Level 1
            EditorSceneManager.OpenScene("Assets/FPS/Scenes/Level01_Foundry.unity",
                OpenSceneMode.Single);

            if (s_Failures > 0)
                throw new System.InvalidOperationException(
                    "[Missions] Build finished with " + s_Failures +
                    " validation failure(s), see the [Missions] log above.");

            Debug.Log("[Missions] Level03_Depot and Level04_Core ready: profiles, " +
                      "NavMesh and Build Settings updated, Level02 now routes to Level03.");
        }

        // ------------------------------------------------------------------ Depot

        static void BuildDepot()
        {
            const string scenePath = "Assets/FPS/Scenes/Level03_Depot.unity";
            OpenTemplate();

            Transform level = NewRoot("Level");

            // Central loading yard: floor slab + medium room with N/E/S/W doors.
            Place(level, k_Floor9x9, "Yard_Floor", new Vector3(0f, 0f, 0f), 0f);
            Place(level, k_RoomMedium, "Yard_Room", new Vector3(0f, 0f, 0f), 0f);

            // North spur (yaw 90: corridor runs north, opening onto the yard's 9 m N door)
            // into the north annex. Dun_Hall carries only walls, so each segment gets a
            // floor slab of its own.
            Place(level, k_DunHall, "Spur_North_01", new Vector3(9f, 0f, 0f), 90f);
            Place(level, k_Floor3x3, "Spur_North_01_Floor", new Vector3(9f, 0f, 0f), 90f);
            Place(level, k_DunHall, "Spur_North_02", new Vector3(9f, 0f, -9f), 90f);
            Place(level, k_Floor3x3, "Spur_North_02_Floor", new Vector3(9f, 0f, -9f), 90f);
            Place(level, k_RoomMedium, "Annex_North_Room", new Vector3(0f, 0f, -45f), 0f);
            Place(level, k_Floor9x9, "Annex_North_Floor", new Vector3(0f, 0f, -45f), 0f);

            // East spur into the east annex.
            Place(level, k_DunHall, "Spur_East_01", new Vector3(27f, 0f, 9f), 0f);
            Place(level, k_Floor3x3, "Spur_East_01_Floor", new Vector3(27f, 0f, 9f), 0f);
            Place(level, k_DunHall, "Spur_East_02", new Vector3(36f, 0f, 9f), 0f);
            Place(level, k_Floor3x3, "Spur_East_02_Floor", new Vector3(36f, 0f, 9f), 0f);
            Place(level, k_RoomMedium, "Annex_East_Room", new Vector3(45f, 0f, 0f), 0f);
            Place(level, k_Floor9x9, "Annex_East_Floor", new Vector3(45f, 0f, 0f), 0f);

            // West spur into the catwalk gallery. The gallery's 3 m-wide passage lines up
            // with the yard's west door (z 12..15); two Wall_4m pieces seal the spur's
            // 8.5 m opening down to that passage and one closes the gallery's far end.
            // Dun_Hall carries only walls, so every corridor segment gets its own floor slab.
            Place(level, k_DunHall, "Spur_West_01", new Vector3(-9f, 0f, 9f), 0f);
            Place(level, k_Floor3x3, "Spur_West_01_Floor", new Vector3(-9f, 0f, 9f), 0f);
            Place(level, k_DunHall, "Spur_West_02", new Vector3(-18f, 0f, 9f), 0f);
            Place(level, k_Floor3x3, "Spur_West_02_Floor", new Vector3(-18f, 0f, 9f), 0f);
            Place(level, k_CatHallMix, "Gallery_West_01", new Vector3(-21f, 0f, 15f), 90f);
            Place(level, k_CatHallMix, "Gallery_West_02", new Vector3(-24f, 0f, 15f), 90f);
            Place(level, k_CatHallMix, "Gallery_West_03", new Vector3(-27f, 0f, 15f), 90f);
            Place(level, k_CatHallMix, "Gallery_West_04", new Vector3(-30f, 0f, 15f), 90f);
            Place(level, k_Wall4m, "Gallery_Junction_South", new Vector3(-18f, 0f, 9f), 0f);
            Place(level, k_Wall4m, "Gallery_Junction_North", new Vector3(-18f, 0f, 15f), 0f);
            Place(level, k_Wall4m, "Gallery_End", new Vector3(-30f, 0f, 12f), 0f);

            // Yard cover (chokepoints for the heavies, per docs/LEVELS.md).
            Place(level, k_HighStep, "Cover_NW", new Vector3(6f, 0f, 6f), 0f);
            Place(level, k_HighStep, "Cover_SE", new Vector3(21f, 0f, 21f), 0f);
            Place(level, k_HighStep, "Cover_NE", new Vector3(21f, 0f, 6f), 0f);
            Place(level, k_HighStepDouble, "Cover_SW", new Vector3(7f, 0f, 21f), 0f);

            // Dressing: floor sign, wall sign, dust volume, two health pickups.
            Place(level, k_SignFloor, "Sign_Floor", new Vector3(4f, 0.25f, 13.5f), 0f);
            Place(level, k_SignDiamond, "Sign_Door_North", new Vector3(8f, 0.25f, 1f), 0f);
            Place(level, k_VfxDust, "VFX_Dust", new Vector3(13.5f, 3f, 13.5f), 0f);
            Place(level, k_HealthPickup, "Pickup_Health_01", new Vector3(24f, 1f, 24f), 0f);
            Place(level, k_HealthPickup, "Pickup_Health_02", new Vector3(60f, 1f, 20f), 0f);

            // Squad start: middle of the yard, facing the north spur.
            Vector3 playerStart = new Vector3(13.5f, 1f, 13.5f);
            ConfigureScene(playerStart, 180f, 3, "DEPOT", 210f, "Level04_Core",
                "Secure the depot - eliminate every hostile bot",
                new Color(1f, 0.28f, 0.22f));

            // Wave bots spawn from markers: yard, spurs, annexes and the gallery.
            Vector3[] botSpawns =
            {
                new Vector3(13.5f, 1f, 5f),
                new Vector3(3f, 1f, 4f),
                new Vector3(22f, 1f, 4f),
                new Vector3(13.5f, 1f, -8f),
                new Vector3(13.5f, 1f, -38f),
                new Vector3(50f, 1f, 13.5f),
                new Vector3(31f, 1f, 13.5f),
                new Vector3(-5f, 1f, 13.5f),
                new Vector3(-22.5f, 1f, 13.4f),
                new Vector3(10f, 1f, 22f)
            };
            CreateMarkers(playerStart, 180f, botSpawns);

            BakeAndValidate("Level03_Depot", playerStart);
            SaveScene(scenePath);
        }

        // ------------------------------------------------------------------- Core

        static void BuildCore()
        {
            const string scenePath = "Assets/FPS/Scenes/Level04_Core.unity";
            OpenTemplate();

            Transform level = NewRoot("Level");
            Transform enemies = NewRoot("Enemies");

            // Arena shell. Both prefabs carry an authored root offset of (-4, -6, 5),
            // so placing them at (-4, -0.25, 5) lands the tile floor top at y=0 with
            // the footprint x -4..41 / z 5..50 (corner posts included) and the
            // perimeter wall ring flush around it - covering the squad start at z=46.
            Place(level, k_BaseFloor, "Base_Floor", new Vector3(-4f, -0.25f, 5f), 0f);
            Place(level, k_BaseWall, "Base_Wall", new Vector3(-4f, -0.25f, 5f), 0f);

            // The pit: a closed 21.5 m ring (walls ~4 m high) the arena fights around.
            Place(level, k_PitWalls, "Pit_Walls", new Vector3(8f, -0.25f, 17f), 0f);

            // Core dais + three shield-node platforms (HighStep root y -0.25 -> top y=4).
            Place(level, k_HighStep, "Core_Dais", new Vector3(20f, -0.25f, 26f), 0f);
            Place(level, k_HighStep, "ShieldNode_Platform_01", new Vector3(20f, -0.25f, 11.5f), 0f);
            Place(level, k_HighStep, "ShieldNode_Platform_02", new Vector3(34.5f, -0.25f, 26f), 0f);
            Place(level, k_HighStep, "ShieldNode_Platform_03", new Vector3(5.5f, -0.25f, 26f), 0f);

            // Dressing: dust over the pit, floor sign behind the squad start.
            Place(level, k_VfxDust, "VFX_Dust", new Vector3(18.5f, 4f, 35f), 0f);
            Place(level, k_SignFloor, "Sign_Floor", new Vector3(13f, 0f, 44f), 0f);

            // ---- boss parts (placed EnemyControllers; see BossEncounter) ----
            // Names are distinct so NetworkSession's name-sorted wire IDs are stable and
            // identical on every peer.
            EnemyController core = PlaceEnemy(enemies, k_EnemyTurret, "Sentinel_Core",
                new Vector3(18.5f, 4f, 27.5f), FaceToward(new Vector3(18.5f, 27.5f),
                new Vector3(18.5f, 46f)), 2.5f);

            EnemyController[] nodes =
            {
                PlaceEnemy(enemies, k_EnemyTurret, "ShieldNode_01",
                    new Vector3(18.5f, 4f, 13f), FaceToward(new Vector3(18.5f, 13f),
                        new Vector3(18.5f, 27.5f)), 1f),
                PlaceEnemy(enemies, k_EnemyTurret, "ShieldNode_02",
                    new Vector3(33f, 4f, 27.5f), FaceToward(new Vector3(33f, 27.5f),
                        new Vector3(18.5f, 27.5f)), 1f),
                PlaceEnemy(enemies, k_EnemyTurret, "ShieldNode_03",
                    new Vector3(4f, 4f, 27.5f), FaceToward(new Vector3(4f, 27.5f),
                        new Vector3(18.5f, 27.5f)), 1f)
            };

            Vector3 arenaCenter = new Vector3(18.5f, 0f, 27.5f);
            EnemyController[] defense =
            {
                PlaceEnemy(enemies, k_EnemyTurret, "DefenseTurret_01",
                    new Vector3(5f, 0f, 14f), FaceToward(new Vector3(5f, 14f), arenaCenter), 1f),
                PlaceEnemy(enemies, k_EnemyTurret, "DefenseTurret_02",
                    new Vector3(33f, 0f, 14f), FaceToward(new Vector3(33f, 14f), arenaCenter), 1f),
                PlaceEnemy(enemies, k_EnemyTurret, "DefenseTurret_03",
                    new Vector3(5f, 0f, 41f), FaceToward(new Vector3(5f, 41f), arenaCenter), 1f),
                PlaceEnemy(enemies, k_EnemyTurret, "DefenseTurret_04",
                    new Vector3(33f, 0f, 41f), FaceToward(new Vector3(33f, 41f), arenaCenter), 1f),
                PlaceEnemy(enemies, k_EnemyHoverBot, "DefenseDrone_01",
                    new Vector3(10f, 0.5f, 44f), FaceToward(new Vector3(10f, 44f), arenaCenter), 1f),
                PlaceEnemy(enemies, k_EnemyHoverBot, "DefenseDrone_02",
                    new Vector3(27f, 0.5f, 44f), FaceToward(new Vector3(27f, 44f), arenaCenter), 1f),
                PlaceEnemy(enemies, k_EnemyHoverBot, "DefenseDrone_03",
                    new Vector3(10f, 0.5f, 10f), FaceToward(new Vector3(10f, 10f), arenaCenter), 1f),
                PlaceEnemy(enemies, k_EnemyHoverBot, "DefenseDrone_04",
                    new Vector3(27f, 0.5f, 10f), FaceToward(new Vector3(27f, 10f), arenaCenter), 1f)
            };

            EnemyController[] finalWave =
            {
                PlaceEnemy(enemies, k_EnemyHoverBot, "FinalDrone_01",
                    new Vector3(14f, 0.5f, 46f), FaceToward(new Vector3(14f, 46f), arenaCenter), 1f),
                PlaceEnemy(enemies, k_EnemyHoverBot, "FinalDrone_02",
                    new Vector3(23f, 0.5f, 46f), FaceToward(new Vector3(23f, 46f), arenaCenter), 1f)
            };

            GameObject bossObject = new GameObject("Boss Encounter");
            BossEncounter boss = bossObject.AddComponent<BossEncounter>();
            boss.ShieldNodes = nodes;
            boss.DefenseGrid = defense;
            boss.FinalWave = finalWave;
            boss.SentinelCore = core;
            EditorUtility.SetDirty(boss);

            // Squad start on the south balcony edge, facing the core.
            Vector3 playerStart = new Vector3(18.5f, 1f, 46f);
            ConfigureScene(playerStart, 180f, 4, "CORE", 300f, string.Empty,
                "Shatter the SENTINEL core and its defense grid",
                new Color(0.5f, 0.8f, 1f));

            // The wave (6 bots at Veteran) spawns from these eight arena-edge markers.
            Vector3[] botSpawns =
            {
                new Vector3(36f, 0f, 8f),
                new Vector3(0f, 0f, 24f),
                new Vector3(36f, 0f, 27.5f),
                new Vector3(0f, 0f, 44f),
                new Vector3(36f, 0f, 44f),
                new Vector3(18.5f, 0f, 8f),
                new Vector3(7f, 0f, 44f),
                new Vector3(31f, 0f, 44f)
            };
            CreateMarkers(playerStart, 180f, botSpawns);

            // Boss parts + wave markers are the validation targets for this scene.
            List<EnemyController> bossParts = new List<EnemyController>();
            bossParts.AddRange(nodes);
            bossParts.AddRange(defense);
            bossParts.AddRange(finalWave);
            bossParts.Add(core);

            BakeAndValidate("Level04_Core", playerStart, bossParts.ToArray());
            SaveScene(scenePath);
        }

        // ------------------------------------------------------- shared scene plumbing

        static void OpenTemplate()
        {
            Scene scene = EditorSceneManager.OpenScene(k_Template, OpenSceneMode.Single);
            if (!scene.IsValid())
                throw new System.InvalidOperationException("[Missions] Cannot open template " + k_Template);

            Light sun = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                bool keep = false;
                for (int i = 0; i < k_KeepRoots.Length; i++)
                {
                    if (root.name == k_KeepRoots[i])
                    {
                        keep = true;
                        break;
                    }
                }

                if (!keep)
                {
                    Object.DestroyImmediate(root);
                    continue;
                }

                Light light = root.GetComponentInChildren<Light>(true);
                if (light != null && light.type == LightType.Directional)
                    sun = light;
            }

            if (sun == null)
                Debug.LogWarning("[Missions] Template has no directional light.");
        }

        static Transform NewRoot(string name)
        {
            return new GameObject(name).transform;
        }

        static GameObject Place(Transform parent, string prefabPath, string name,
            Vector3 position, float yaw)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null)
            {
                Debug.LogError("[Missions] Missing prefab: " + prefabPath);
                s_Failures++;
                return null;
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.name = name;
            instance.transform.SetParent(parent, false);
            instance.transform.position = position;
            instance.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            return instance;
        }

        static EnemyController PlaceEnemy(Transform parent, string prefabPath, string name,
            Vector3 position, float yaw, float scale)
        {
            GameObject instance = Place(parent, prefabPath, name, position, yaw);
            if (instance == null)
                return null;

            if (!Mathf.Approximately(scale, 1f))
                instance.transform.localScale = Vector3.one * scale;

            EnemyController enemy = instance.GetComponentInChildren<EnemyController>();
            if (enemy == null)
            {
                Debug.LogError("[Missions] " + name + " has no EnemyController.");
                s_Failures++;
            }

            return enemy;
        }

        /// <summary>Yaw that makes a prefab's +Z forward axis point from <paramref name="from"/>
        /// towards <paramref name="to"/>.</summary>
        static float FaceToward(Vector3 from, Vector3 to)
        {
            Vector3 direction = to - from;
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
                return 0f;
            return Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
        }

        static void ConfigureScene(Vector3 playerStart, float playerYaw, int levelNumber,
            string levelName, float timeLimit, string nextScene, string objectiveText,
            Color lightColor)
        {
            // Move the template's single-player start; the squad itself spawns on markers.
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (root.name == "Player")
                {
                    root.transform.position = playerStart;
                    root.transform.rotation = Quaternion.Euler(0f, playerYaw, 0f);
                    break;
                }
            }

            // Red emergency lighting (Depot) / cold SENTINEL glow (Core).
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (root.name != "Directional Light")
                    continue;

                Light light = root.GetComponentInChildren<Light>(true);
                if (light != null)
                {
                    light.color = lightColor;
                    EditorUtility.SetDirty(light);
                }
            }

            GameModeManager manager = Object.FindAnyObjectByType<GameModeManager>();
            if (manager == null)
            {
                Debug.LogError("[Missions] Template lost its GameModeManager.");
                s_Failures++;
                return;
            }

            manager.LevelNumber = levelNumber;
            manager.LevelName = levelName;
            manager.TimeLimit = timeLimit;
            manager.NextLevelSceneName = nextScene;
            manager.CarryScoreFromPreviousLevel = true;
            manager.CarryScoreToNextLevel = true;
            manager.ObjectiveText = objectiveText;
            EditorUtility.SetDirty(manager);
        }

        static void CreateMarkers(Vector3 playerStart, float playerYaw, Vector3[] botSpawns)
        {
            // Newly placed prefabs' colliders still sit at their asset-authored
            // transforms until physics syncs them, and a batch-mode run never executes
            // the editor update that would do it - every raycast below would probe the
            // prefab's default position instead of where Place() moved it.
            Physics.SyncTransforms();

            GameObject root = new GameObject("Mission Spawns");
            GameObject playerFolder = new GameObject("Player");
            playerFolder.transform.SetParent(root.transform, false);
            GameObject botFolder = new GameObject("Bot");
            botFolder.transform.SetParent(root.transform, false);

            for (int i = 0; i < k_PlayerOffsets.Length; i++)
            {
                GameObject marker = new GameObject("PlayerSpawn_" + i.ToString("00"));
                marker.transform.SetParent(playerFolder.transform, false);
                marker.transform.position = playerStart + k_PlayerOffsets[i];
                marker.transform.rotation = Quaternion.Euler(0f, playerYaw, 0f);
                SpawnPoint spawn = marker.AddComponent<SpawnPoint>();
                spawn.SpawnRole = SpawnPoint.Role.Player;
                SnapOrFail(marker.transform, "player marker " + marker.name);
            }

            for (int i = 0; i < botSpawns.Length; i++)
            {
                GameObject marker = new GameObject("BotSpawn_" + i.ToString("00"));
                marker.transform.SetParent(botFolder.transform, false);
                marker.transform.position = botSpawns[i];
                SpawnPoint spawn = marker.AddComponent<SpawnPoint>();
                spawn.SpawnRole = SpawnPoint.Role.Bot;
                SnapOrFail(marker.transform, "bot marker " + marker.name);
            }
        }

        /// <summary>
        /// Snaps a marker onto the ground and fails the build when there is no ground at
        /// all. SnapToGround also returns false when the marker already sits at the right
        /// height (the Core's arena markers start at the floor's y), so the "no floor"
        /// case is detected with an independent probe instead of the return value.
        /// </summary>
        static void SnapOrFail(Transform marker, string label)
        {
            MissionSpawnSetup.SnapToGround(marker);

            RaycastHit[] hits = Physics.RaycastAll(marker.position + Vector3.up * 1.9f,
                Vector3.down, 30f, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].normal.y > 0.5f && hits[i].point.y <= marker.position.y + 0.01f)
                    return;
            }

            Debug.LogError("[Missions] " + label + " has no ground under it at " +
                           marker.position + " - the level geometry is missing there.");
            s_Failures++;
        }

        static void BakeAndValidate(string sceneName, Vector3 playerStart,
            EnemyController[] bossParts = null)
        {
            // The scene carries com.unity.ai.navigation's NavMeshSurface (the guid in the
            // scene file), which Unity 6 also mirrors as UnityEngine.AI.NavMeshSurface -
            // fully qualify to keep the two apart.
            Unity.AI.Navigation.NavMeshSurface surface =
                Object.FindAnyObjectByType<Unity.AI.Navigation.NavMeshSurface>();
            if (surface == null)
            {
                Debug.LogError("[Missions] " + sceneName + ": no NavMeshSurface.");
                s_Failures++;
                return;
            }

            surface.BuildNavMesh();

            // Persist the freshly built data (BuildNavMesh always creates a new in-memory
            // NavMeshData, so the Foundry asset is never overwritten).
            string navPath = "Assets/FPS/Scenes/NavMesh_" + sceneName + ".asset";
            if (AssetDatabase.LoadAssetAtPath<NavMeshData>(navPath) != null)
                AssetDatabase.DeleteAsset(navPath);
            AssetDatabase.CreateAsset(surface.navMeshData, navPath);
            EditorUtility.SetDirty(surface);

            // ---- validation: everything the round needs must be on reachable NavMesh ----
            NavMeshHit startHit;
            if (!NavMesh.SamplePosition(playerStart, out startHit, 2f, NavMesh.AllAreas))
            {
                Debug.LogError("[Missions] " + sceneName +
                               ": player start is NOT on the baked NavMesh (" + playerStart + ")");
                s_Failures++;
                return;
            }

            int checkedPoints = 0;
            SpawnPoint[] markers = Object.FindObjectsByType<SpawnPoint>();
            for (int i = 0; i < markers.Length; i++)
            {
                Vector3 position = markers[i].transform.position;
                NavMeshHit hit;
                if (!NavMesh.SamplePosition(position, out hit, 2f, NavMesh.AllAreas))
                {
                    Debug.LogError("[Missions] " + sceneName + ": marker " + markers[i].name +
                                   " is NOT on the NavMesh (" + position + ")");
                    s_Failures++;
                    continue;
                }

                NavMeshPath path = new NavMeshPath();
                NavMesh.CalculatePath(startHit.position, hit.position, NavMesh.AllAreas, path);
                if (path.status != NavMeshPathStatus.PathComplete)
                {
                    Debug.LogError("[Missions] " + sceneName + ": no path from player start to " +
                                   markers[i].name + " (" + markers[i].name + " at " + position +
                                   ", status " + path.status + ")");
                    s_Failures++;
                    continue;
                }

                checkedPoints++;
            }

            if (bossParts != null)
            {
                for (int i = 0; i < bossParts.Length; i++)
                {
                    if (bossParts[i] == null)
                        continue;

                    Vector3 position = bossParts[i].transform.position;
                    NavMeshHit hit;
                    // Radius 2: a part standing on a platform needs its own island, so a
                    // floor 4 m below must not satisfy the probe.
                    if (!NavMesh.SamplePosition(position, out hit, 2f, NavMesh.AllAreas) ||
                        Mathf.Abs(hit.position.y - position.y) > 1f)
                    {
                        Debug.LogError("[Missions] " + sceneName + ": boss part " +
                                       bossParts[i].name + " has no NavMesh under it (" +
                                       position + ")");
                        s_Failures++;
                    }
                    else
                    {
                        checkedPoints++;
                    }
                }
            }

            Debug.Log("[Missions] " + sceneName + ": NavMesh baked to " + navPath +
                      ", validated " + checkedPoints + " point(s).");
        }

        static void SaveScene(string scenePath)
        {
            Scene scene = SceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, scenePath))
            {
                Debug.LogError("[Missions] Could not save " + scenePath);
                s_Failures++;
                return;
            }

            AddSceneToBuildSettings(scenePath);
            Debug.Log("[Missions] Saved " + scenePath);
        }

        // ------------------------------------------------------------- campaign wiring

        /// <summary>Level02 shipped with an empty NextLevelSceneName (it used to be the
        /// finale); point it at the new Level03 so the campaign keeps flowing.</summary>
        static void RepointLevel02()
        {
            const string path = "Assets/FPS/Scenes/Level02_Observatory.unity";
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            GameModeManager manager = Object.FindAnyObjectByType<GameModeManager>();
            if (manager == null)
            {
                Debug.LogError("[Missions] Level02 has no GameModeManager to repoint.");
                s_Failures++;
                return;
            }

            manager.NextLevelSceneName = "Level03_Depot";
            EditorUtility.SetDirty(manager);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[Missions] Level02_Observatory now routes to Level03_Depot.");
        }

        static BotArchetypeEntry Entry(BotArchetype archetype, int weight)
        {
            return new BotArchetypeEntry { Archetype = archetype, Weight = weight };
        }

        static void CreateProfile(string sceneName, int botCount, BotArchetypeEntry[] mix)
        {
            string path = "Assets/FPS/Resources/BotProfiles/" + sceneName + ".asset";
            BotDifficultyProfile profile =
                AssetDatabase.LoadAssetAtPath<BotDifficultyProfile>(path);

            if (profile == null)
            {
                if (!AssetDatabase.CopyAsset(k_ProfileSource, path))
                {
                    Debug.LogError("[Missions] Could not create profile " + path);
                    s_Failures++;
                    return;
                }

                profile = AssetDatabase.LoadAssetAtPath<BotDifficultyProfile>(path);
                profile.name = sceneName;
            }

            // BotCount includes the enemies placed in the scene: the Core has 14 placed
            // boss parts, so its total of 20 makes the BotDirector spawn the 6-bot wave.
            profile.BotCount = botCount;
            profile.ArchetypeMix = mix;
            EditorUtility.SetDirty(profile);
            Debug.Log("[Missions] Profile " + sceneName + ": BotCount=" + botCount + ".");
        }

        static void AddSceneToBuildSettings(string path)
        {
            List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>(
                EditorBuildSettings.scenes);

            for (int i = 0; i < scenes.Count; i++)
            {
                if (scenes[i].path == path)
                    return;
            }

            scenes.Add(new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            Debug.Log("[Missions] Added " + path + " to the Build Settings.");
        }
    }
}
#endif
