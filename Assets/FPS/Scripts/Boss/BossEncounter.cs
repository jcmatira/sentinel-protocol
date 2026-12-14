using System;
using System.Collections.Generic;
using Unity.FPS.AI;
using Unity.FPS.Game;
using Unity.FPS.Multiplayer;
using UnityEngine;

namespace Unity.FPS.Gameplay
{
    /// <summary>
    /// Three-phase SENTINEL boss for THE CORE (docs/LEVELS.md):
    ///
    ///   Phase 1  SHIELD NODES   the three nodes are vulnerable; the core, the defense
    ///                           grid and the final drone wave are invincible and asleep.
    ///   Phase 2  DEFENSE GRID   nodes down -> turrets and drones wake up and become
    ///                           vulnerable; the core is still shielded.
    ///   Phase 3  CORE EXPOSED   defense grid down -> the SENTINEL core and the final
    ///                           wave come online; killing the core ends the mission.
    ///
    /// Every combatant in the encounter is a regular scene EnemyController, so damage and
    /// kills flow through the existing replicated claim path (Sentinel_EnemyDamage /
    /// Sentinel_EnemyKill) and the deterministic index-based wire IDs - no new network
    /// messages, no mid-fight spawning. All parts exist from scene load; the encounter
    /// only gates *vulnerability* and, on the machine that owns the simulation, AI
    /// activation (sleeping bots have DetectionRange 0, so they idle in Patrol and are
    /// immune to being woken by return fire while invincible).
    ///
    /// Phase is derived locally from the same replicated deaths on every peer: the server
    /// transitions first and clients follow within a round trip, which is fine because the
    /// 4 Hz enemy snapshot keeps health values in step and a client that shoots a
    /// still-shielded part simply produces a claim the server rejects. AI is only ever
    /// toggled when this peer is not a remote client - NetworkSession has already
    /// force-disabled enemy AI on clients, and re-enabling it there would desync them.
    /// </summary>
    [DisallowMultipleComponent]
    public class BossEncounter : MonoBehaviour
    {
        public enum Phase
        {
            ShieldNodes = 1,
            DefenseGrid = 2,
            CoreExposed = 3
        }

        [Header("Encounter parts (scene EnemyControllers)")]
        public EnemyController[] ShieldNodes = Array.Empty<EnemyController>();
        public EnemyController[] DefenseGrid = Array.Empty<EnemyController>();
        public EnemyController[] FinalWave = Array.Empty<EnemyController>();
        public EnemyController SentinelCore;

        [Header("Hit points")]
        public float NodeHealth = 60f;
        public float DefenseHealth = 40f;
        public float CoreHealth = 250f;

        /// <summary>Current phase; starts at ShieldNodes and only moves forward.</summary>
        public Phase CurrentPhase { get; private set; } = Phase.ShieldNodes;

        /// <summary>Raised on every peer when the fight advances.</summary>
        public event Action<Phase> PhaseChanged;

        readonly Dictionary<EnemyController, float> m_SleepingDetectionRange =
            new Dictionary<EnemyController, float>();

        void Awake()
        {
            // Phase 1: only the shield nodes can be hurt; everything else sleeps.
            ConfigureGroup(ShieldNodes, NodeHealth, vulnerable: true);
            ConfigureGroup(DefenseGrid, DefenseHealth, vulnerable: false);
            ConfigureGroup(FinalWave, DefenseHealth, vulnerable: false);
            ConfigureEnemy(SentinelCore, CoreHealth, vulnerable: false);

            // The nodes themselves never shoot back, in any phase.
            for (int i = 0; i < ShieldNodes.Length; i++)
            {
                if (ShieldNodes[i] == null)
                    continue;

                EnemyTurret turret = ShieldNodes[i].GetComponentInChildren<EnemyTurret>();
                if (turret != null)
                    turret.enabled = false;
            }

            Debug.Log("[Boss] SENTINEL encounter armed: " + Count(ShieldNodes) + " nodes, " +
                      Count(DefenseGrid) + " defense parts, " + Count(FinalWave) +
                      " final-wave parts, core HP " + CoreHealth + ".");
        }

        void Update()
        {
            // Only move forward: a kill-all sweep can drop several groups at once and the
            // state machine then cascades over the next frames.
            if (CurrentPhase == Phase.ShieldNodes && AllDown(ShieldNodes))
                Advance(Phase.DefenseGrid);

            if (CurrentPhase == Phase.DefenseGrid && AllDown(DefenseGrid))
                Advance(Phase.CoreExposed);
        }

        void Advance(Phase phase)
        {
            CurrentPhase = phase;

            if (phase == Phase.DefenseGrid)
            {
                Wake(DefenseGrid);
                Announce("SHIELD NODES DESTROYED  //  DEFENSE GRID ONLINE");
            }
            else if (phase == Phase.CoreExposed)
            {
                Wake(FinalWave);
                WakeEnemy(SentinelCore);
                Announce("DEFENSE GRID DESTROYED  //  SENTINEL CORE EXPOSED");
            }

            Debug.Log("[Boss] SENTINEL phase -> " + phase);
            PhaseChanged?.Invoke(phase);
        }

        // ---------- encounter bookkeeping ----------

        void ConfigureGroup(EnemyController[] group, float maxHealth, bool vulnerable)
        {
            for (int i = 0; i < group.Length; i++)
                ConfigureEnemy(group[i], maxHealth, vulnerable);
        }

        void ConfigureEnemy(EnemyController enemy, float maxHealth, bool vulnerable)
        {
            if (enemy == null)
                return;

            Health health = enemy.GetComponent<Health>();
            if (health != null)
            {
                // Set before Health.Start runs (Awake phase), so CurrentHealth picks the
                // value up on the first frame.
                health.MaxHealth = maxHealth;
                health.Invincible = !vulnerable;
            }

            if (!vulnerable)
                Sleep(enemy);
        }

        /// <summary>
        /// Puts a part to sleep: no detection (bots idle in Patrol with a null path) and no
        /// turret behaviour. Only the peer that owns the simulation may touch AI state.
        /// </summary>
        void Sleep(EnemyController enemy)
        {
            if (enemy == null || IsRemoteClient())
                return;

            DetectionModule detection = enemy.GetComponentInChildren<DetectionModule>();
            if (detection != null && !m_SleepingDetectionRange.ContainsKey(enemy))
            {
                m_SleepingDetectionRange[enemy] = detection.DetectionRange;
                detection.DetectionRange = 0f;
            }

            EnemyTurret turret = enemy.GetComponentInChildren<EnemyTurret>();
            if (turret != null)
                turret.enabled = false;
        }

        void Wake(EnemyController[] group)
        {
            for (int i = 0; i < group.Length; i++)
                WakeEnemy(group[i]);
        }

        void WakeEnemy(EnemyController enemy)
        {
            if (enemy == null)
                return;

            // Vulnerability is encounter state, not simulation state: every peer must drop
            // the shield or a client whose local TakeDamage rejects the hit would never send
            // the damage claim and the server's already-unshielded part could not be hurt.
            Health health = enemy.GetComponent<Health>();
            if (health != null)
                health.Invincible = false;

            // AI activation, however, belongs to the peer that owns the simulation.
            if (IsRemoteClient())
                return;

            DetectionModule detection = enemy.GetComponentInChildren<DetectionModule>();
            if (detection != null && m_SleepingDetectionRange.TryGetValue(enemy, out float range))
                detection.DetectionRange = range;

            EnemyTurret turret = enemy.GetComponentInChildren<EnemyTurret>();
            if (turret != null)
                turret.enabled = true;
        }

        /// <summary>
        /// True when this peer is a client in a network session: then NetworkSession owns
        /// the enemy AI state and this component must not touch it.
        /// </summary>
        static bool IsRemoteClient()
        {
            NetworkSession session = NetworkSession.Instance;
            return session != null && session.Manager != null &&
                   session.Manager.IsListening && !session.Manager.IsServer;
        }

        /// <summary>
        /// A group counts as down when every assigned part is dead. Death is observed the
        /// same way on both peers: the server destroys the object after its death delay,
        /// clients zero the health (kill claim / snapshot) and deactivate it.
        /// </summary>
        static bool AllDown(EnemyController[] group)
        {
            for (int i = 0; i < group.Length; i++)
            {
                EnemyController enemy = group[i];
                if (enemy == null)
                    continue;

                Health health = enemy.GetComponent<Health>();
                if (health != null && health.CurrentHealth > 0f)
                    return false;
            }

            return true;
        }

        static int Count(EnemyController[] group)
        {
            int count = 0;
            for (int i = 0; i < group.Length; i++)
            {
                if (group[i] != null)
                    count++;
            }

            return count;
        }

        static void Announce(string text)
        {
            DisplayMessageEvent message = Events.DisplayMessageEvent;
            message.Message = text;
            message.DelayBeforeDisplay = 0f;
            EventManager.Broadcast(message);
        }
    }
}
