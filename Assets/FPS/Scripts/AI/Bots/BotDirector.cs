using Unity.FPS.Game;
using UnityEngine;
using UnityEngine.AI;

namespace Unity.FPS.AI
{
    /// <summary>
    /// Spawns the mission's bot wave at scene load (docs/MULTIPLAYER.md "BotDirector").
    ///
    /// Spawning happens while the scene is loading, before <c>NetworkSession</c> builds its
    /// replicated enemy list, and it is fully deterministic (profile data + scene content
    /// only, no random state): every peer derives the same bot names in the same order, so
    /// the index-based enemy wire IDs stay identical across server and clients. Clients then
    /// disable the AI on those bots through the usual ConfigureClientEnemies path.
    /// </summary>
    public class BotDirector : MonoBehaviour
    {
        /// <summary>
        /// Difficulty tier used for the next spawned wave. Defaults to Veteran (the baseline
        /// baked into the profiles); a lobby can set this before a mission scene loads.
        /// </summary>
        public static BotDifficultyTier Difficulty = BotDifficultyTier.Veteran;

        /// <summary>
        /// Idempotent within a loaded scene: called both from GameModeBootstrap (so
        /// single-player gets bots too) and from NetworkSession right before it builds the
        /// enemy list (so the wave exists no matter which sceneLoaded handler runs first).
        /// The director is a scene object, so a round reload naturally spawns a fresh wave.
        /// </summary>
        public static void EnsureSpawned(string sceneName)
        {
            if (FindAnyObjectByType<BotDirector>() != null)
                return;

            GameObject root = new GameObject("Bot Director");
            root.AddComponent<BotDirector>().SpawnWave(sceneName);
        }

        void SpawnWave(string sceneName)
        {
            BotDifficultyProfile profile =
                Resources.Load<BotDifficultyProfile>("BotProfiles/" + sceneName);

            if (profile == null)
            {
                Debug.Log($"[BotDirector] No bot profile for '{sceneName}', wave skipped.");
                return;
            }

            if (profile.MobileBotPrefab == null || profile.TurretBotPrefab == null)
            {
                Debug.LogError($"[BotDirector] Profile '{profile.name}' is missing base prefabs.");
                return;
            }

            // The profile counts the whole round's bots, including the enemies the scene
            // already places; only the remainder is spawned at runtime.
            int placedCount = FindObjectsByType<EnemyController>().Length;
            int total = profile.GetBotCount(Difficulty);
            int toSpawn = Mathf.Max(0, total - placedCount);

            if (toSpawn == 0)
            {
                Debug.Log($"[BotDirector] {sceneName}: {total} bots at {Difficulty}, " +
                          $"{placedCount} already placed, nothing to spawn.");
                return;
            }

            SpawnManager spawnManager = gameObject.AddComponent<SpawnManager>();
            spawnManager.Build();

            PatrolPath patrolPath = FindAnyObjectByType<PatrolPath>();

            for (int i = 0; i < toSpawn; i++)
            {
                BotArchetype archetype = profile.GetArchetype(i);
                ArchetypeStats stats = BotArchetypes.Get(archetype);

                spawnManager.GetSpawnPose(i, out Vector3 position, out Quaternion rotation);

                // Snap onto the navmesh so bots never spawn inside geometry or off-mesh.
                if (NavMesh.SamplePosition(position, out NavMeshHit hit, 4f, NavMesh.AllAreas))
                {
                    position = hit.position;
                    rotation = Quaternion.Euler(0f, rotation.eulerAngles.y, 0f);
                }

                GameObject prefab = stats.Stationary
                    ? profile.TurretBotPrefab
                    : profile.MobileBotPrefab;

                GameObject bot = Instantiate(prefab, position, rotation);
                bot.name = $"Bot_{i:00}_{archetype}";

                ApplyStats(bot, archetype, stats, profile, patrolPath);
            }

            Debug.Log($"[BotDirector] {sceneName}: spawned {toSpawn} bots at {Difficulty} " +
                      $"({total} total, {placedCount} placed).");
        }

        static void ApplyStats(GameObject bot, BotArchetype archetype, ArchetypeStats stats,
            BotDifficultyProfile profile, PatrolPath patrolPath)
        {
            BotDifficultyTier tier = Difficulty;

            Health health = bot.GetComponent<Health>();
            if (health != null)
                health.MaxHealth =
                    Mathf.Max(1f, health.MaxHealth * stats.Health * profile.GetHealthMultiplier(tier));

            DetectionModule detection = bot.GetComponentInChildren<DetectionModule>();
            if (detection != null)
            {
                detection.DetectionRange *= stats.DetectionRange;
                detection.AttackRange *= stats.AttackRange;
            }

            float moveScale = stats.MoveSpeed * profile.GetMoveSpeedMultiplier(tier);
            NavigationModule navigation = bot.GetComponentInChildren<NavigationModule>();
            if (navigation != null)
                navigation.MoveSpeed *= moveScale;

            NavMeshAgent agent = bot.GetComponent<NavMeshAgent>();
            if (agent != null && !stats.Stationary)
                agent.speed *= moveScale;

            WeaponController weapon = bot.GetComponentInChildren<WeaponController>();
            if (weapon != null)
            {
                weapon.DelayBetweenShots /=
                    stats.FireRate * profile.GetFireRateMultiplier(tier);
                weapon.BulletSpreadAngle =
                    stats.Spread / Mathf.Max(0.1f, profile.GetAccuracyMultiplier(tier));
                weapon.DamageMultiplier =
                    stats.Damage * profile.GetDamageMultiplier(tier);
            }

            // Reaction time: turrets already gate their first shot with DetectionFireDelay,
            // mobile bots get the new per-enemy ReactionDelay gate instead.
            float reaction = stats.ReactionSeconds * profile.GetReactionTimeMultiplier(tier);
            EnemyTurret turret = bot.GetComponent<EnemyTurret>();
            if (turret != null)
            {
                turret.DetectionFireDelay = reaction;
            }
            else
            {
                EnemyController controller = bot.GetComponent<EnemyController>();
                if (controller != null)
                {
                    controller.ReactionDelay = reaction;

                    // Mobile bots without a patrol path would idle in place; give them the
                    // scene's route when there is one (null-safe either way).
                    if (patrolPath != null && !stats.Stationary)
                        controller.PatrolPath = patrolPath;
                }
            }

            Debug.Log($"[BotDirector] {bot.name}: HP x{stats.Health}, " +
                      $"damage x{stats.Damage}, fire x{stats.FireRate}, reaction {reaction:0.00}s.");
        }
    }
}
