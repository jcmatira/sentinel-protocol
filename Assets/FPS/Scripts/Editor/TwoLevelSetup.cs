#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using Unity.FPS.AI;
using Unity.FPS.Game;
using Unity.FPS.Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Unity.FPS.EditorTools
{
    /// <summary>
    /// Turns the prefab-built levels that ship with the FPS Microgame into a small campaign:
    ///
    ///   IntroMenu -> LEVEL 1  FOUNDRY      (Level01_Foundry)
    ///             -> LEVEL 2  OBSERVATORY  (Level02_Observatory)
    ///             -> LEVEL 3  DEPOT        (Level03_Depot)
    ///             -> LEVEL 4  CORE         (Level04_Core)
    ///             -> WinScene
    ///
    /// The level geometry, props, enemies and pickups in the first two scenes are the
    /// Microgame's own prefabs (Room/Section/Dungeon kit, Enemy_*, Pickup_*, GameManager,
    /// Player...); Levels 3 and 4 are assembled from the same kit by MissionLevelSetup.
    /// This tool only adds / configures the GameModeManager component on each scene and
    /// registers the mission scenes in the Build Settings.
    /// </summary>
    public static class TwoLevelSetup
    {
        const string k_Level1Path = "Assets/FPS/Scenes/Level01_Foundry.unity";
        const string k_Level2Path = "Assets/FPS/Scenes/Level02_Observatory.unity";
        const string k_Level3Path = "Assets/FPS/Scenes/Level03_Depot.unity";
        const string k_Level4Path = "Assets/FPS/Scenes/Level04_Core.unity";

        /// <summary>
        /// Keeps the later levels in the Build Settings so the campaign transitions work
        /// even if the setup command below was not run yet.
        /// </summary>
        [InitializeOnLoadMethod]
        static void EnsureLevelScenesInBuildSettings()
        {
            EditorApplication.delayCall += () =>
            {
                List<EditorBuildSettingsScene> scenes = EditorBuildSettings.scenes.ToList();
                bool changed = false;
                string[] required = { k_Level2Path, k_Level3Path, k_Level4Path };
                for (int i = 0; i < required.Length; i++)
                {
                    if (scenes.Any(s => s.path == required[i]))
                        continue;

                    scenes.Add(new EditorBuildSettingsScene(required[i], true));
                    Debug.Log("[Levels] Added " + required[i] + " to the Build Settings.");
                    changed = true;
                }

                if (changed)
                    EditorBuildSettings.scenes = scenes.ToArray();
            };
        }

        [MenuItem("Tools/Levels/Setup Two-Level Campaign")]
        public static void Setup()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            bool level1Ok = ConfigureLevel(k_Level1Path, 1, "FOUNDRY", 150f, "Level02_Observatory", false, true);
            bool level2Ok = ConfigureLevel(k_Level2Path, 2, "OBSERVATORY", 180f, "Level03_Depot", true, true);
            bool level3Ok = ConfigureLevel(k_Level3Path, 3, "DEPOT", 210f, "Level04_Core", true, true);
            bool level4Ok = ConfigureLevel(k_Level4Path, 4, "CORE", 300f, string.Empty, true, true);

            if (!level1Ok || !level2Ok || !level3Ok || !level4Ok)
            {
                EditorUtility.DisplayDialog("Levels",
                    "One of the levels could not be configured. Check the Console for details.", "OK");
                return;
            }

            AddSceneToBuildSettings(k_Level2Path);
            AddSceneToBuildSettings(k_Level3Path);
            AddSceneToBuildSettings(k_Level4Path);
            AssetDatabase.SaveAssets();

            // leave the user on Level 1
            EditorSceneManager.OpenScene(k_Level1Path, OpenSceneMode.Single);

            Debug.Log("[Levels] Campaign ready: LEVEL 1 FOUNDRY -> LEVEL 2 OBSERVATORY -> LEVEL 3 DEPOT -> LEVEL 4 CORE -> WinScene.");
        }

        static bool ConfigureLevel(string path, int number, string levelName, float timeLimit,
            string nextLevel, bool carryScoreIn, bool carryScoreOut)
        {
            Scene scene;
            try
            {
                scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            }
            catch (System.Exception e)
            {
                Debug.LogError("[Levels] Could not open " + path + ": " + e.Message);
                return false;
            }

            GameModeManager manager = Object.FindAnyObjectByType<GameModeManager>();
            if (manager == null)
            {
                GameObject go = new GameObject("Game Mode Manager");
                Undo.RegisterCreatedObjectUndo(go, "Create Game Mode Manager");
                manager = go.AddComponent<GameModeManager>();
            }

            manager.LevelNumber = number;
            manager.LevelName = levelName;
            manager.TimeLimit = timeLimit;
            manager.NextLevelSceneName = nextLevel;
            manager.CarryScoreFromPreviousLevel = carryScoreIn;
            manager.CarryScoreToNextLevel = carryScoreOut;

            EditorUtility.SetDirty(manager);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            int enemies = Object.FindObjectsByType<EnemyController>().Length;
            int pickups = Object.FindObjectsByType<Pickup>().Length;
            int botMarkers = 0;
            SpawnPoint[] spawnPoints = Object.FindObjectsByType<SpawnPoint>();
            for (int i = 0; i < spawnPoints.Length; i++)
            {
                if (spawnPoints[i].SpawnRole == SpawnPoint.Role.Bot)
                    botMarkers++;
            }
            bool hasPlayer = Object.FindAnyObjectByType<PlayerCharacterController>() != null;
            bool hasFlow = Object.FindAnyObjectByType<GameFlowManager>() != null;

            Debug.Log("[Levels] " + levelName + ": Player=" + hasPlayer + ", GameFlow=" + hasFlow +
                      ", Bots=" + enemies + ", BotMarkers=" + botMarkers + ", Pickups=" + pickups +
                      ", Next=" + (string.IsNullOrEmpty(nextLevel) ? "WinScene" : nextLevel));

            // A level with no placed enemies is still playable when its wave spawns from
            // authored Bot markers (Level03_Depot works exactly that way).
            if (!hasPlayer || !hasFlow || (enemies == 0 && botMarkers == 0))
            {
                Debug.LogWarning("[Levels] " + levelName +
                                 " is missing a player, a GameFlowManager or any enemies/markers, so it is not playable.");
                return false;
            }

            return true;
        }

        static void AddSceneToBuildSettings(string path)
        {
            List<EditorBuildSettingsScene> scenes = EditorBuildSettings.scenes.ToList();

            if (scenes.Any(s => s.path == path))
                return;

            scenes.Add(new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            Debug.Log("[Levels] Added " + path + " to the Build Settings.");
        }
    }
}
#endif
