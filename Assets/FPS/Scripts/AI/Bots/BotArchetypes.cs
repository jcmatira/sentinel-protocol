using UnityEngine;

namespace Unity.FPS.AI
{
    /// <summary>
    /// Base stat multipliers for one archetype, applied over the stats of the base prefab it
    /// is spawned from (mobile archetypes use Enemy_HoverBot, the sniper uses Enemy_Turret).
    /// Multipliers are relative to the prefab values; profile/tier multipliers stack on top.
    /// </summary>
    public struct ArchetypeStats
    {
        public bool Stationary;
        public float Health;
        public float DetectionRange;
        public float AttackRange;
        public float MoveSpeed;
        public float FireRate;
        public float Spread;
        public float ReactionSeconds;
        public float Damage;
    }

    public static class BotArchetypes
    {
        public static ArchetypeStats Get(BotArchetype archetype)
        {
            switch (archetype)
            {
                case BotArchetype.Scout:
                    return new ArchetypeStats
                    {
                        Stationary = false,
                        Health = 0.7f,
                        DetectionRange = 1.5f,
                        AttackRange = 1.2f,
                        MoveSpeed = 1.35f,
                        FireRate = 1.3f,
                        Spread = 4f,
                        ReactionSeconds = 0.3f,
                        Damage = 1f,
                    };
                case BotArchetype.Heavy:
                    return new ArchetypeStats
                    {
                        Stationary = false,
                        Health = 2.2f,
                        DetectionRange = 0.9f,
                        AttackRange = 0.8f,
                        MoveSpeed = 0.55f,
                        FireRate = 0.65f,
                        Spread = 3f,
                        ReactionSeconds = 1f,
                        Damage = 1.1f,
                    };
                case BotArchetype.Sniper:
                    return new ArchetypeStats
                    {
                        Stationary = true,
                        Health = 0.9f,
                        DetectionRange = 2f,
                        AttackRange = 1.6f,
                        MoveSpeed = 1f,
                        FireRate = 0.05f,
                        Spread = 0.2f,
                        ReactionSeconds = 1.2f,
                        Damage = 6f,
                    };
                default: // Trooper: the prefab baseline
                    return new ArchetypeStats
                    {
                        Stationary = false,
                        Health = 1f,
                        DetectionRange = 1f,
                        AttackRange = 1f,
                        MoveSpeed = 1f,
                        FireRate = 1f,
                        Spread = 1.5f,
                        ReactionSeconds = 0.6f,
                        Damage = 1f,
                    };
            }
        }
    }
}
