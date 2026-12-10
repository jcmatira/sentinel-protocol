using System;
using UnityEngine;

namespace Unity.FPS.AI
{
    public enum BotArchetype
    {
        Scout,
        Trooper,
        Heavy,
        Sniper,
    }

    public enum BotWeaponTier
    {
        Standard,
        Upgraded,
        Elite,
    }

    public enum BotDifficultyTier
    {
        Recruit,
        Veteran,
        Elite,
        Nightmare,
    }

    [Serializable]
    public struct BotArchetypeEntry
    {
        public BotArchetype Archetype;

        [Tooltip("Relative weight of this archetype in the wave mix")]
        public int Weight;
    }

    /// <summary>
    /// Per-mission bot wave definition (docs/GAMEPLAY.md "Bot difficulty"). The values baked
    /// into an asset are the Veteran baseline; <see cref="BotDifficultyTier"/> scales them at
    /// spawn time so the lobby can offer Recruit / Veteran / Elite / Nightmare on top.
    /// </summary>
    [CreateAssetMenu(fileName = "BotDifficultyProfile", menuName = "FPS/Bot Difficulty Profile")]
    public class BotDifficultyProfile : ScriptableObject
    {
        [Header("Base prefabs")]
        [Tooltip("Prefab used for the mobile archetypes (Scout / Trooper / Heavy)")]
        public GameObject MobileBotPrefab;

        [Tooltip("Prefab used for the stationary archetype (Sniper)")]
        public GameObject TurretBotPrefab;

        [Header("Wave (Veteran baseline)")]
        [Tooltip("Total bot count for the round, including enemies already placed in the scene")]
        public int BotCount = 4;

        [Tooltip("Archetype mix, cycled in order while spawning the wave")]
        public BotArchetypeEntry[] ArchetypeMix;

        [Header("Stat multipliers (Veteran baseline = 1)")]
        public float HealthMultiplier = 1f;

        public float DamageMultiplier = 1f;

        [Tooltip("Higher = more accurate (scales bullet spread down)")]
        public float AccuracyMultiplier = 1f;

        [Tooltip("Higher = slower to open fire after acquiring a target")]
        public float ReactionTimeMultiplier = 1f;

        [Tooltip("Higher = faster fire (scales the delay between shots down)")]
        public float FireRateMultiplier = 1f;

        public float MoveSpeedMultiplier = 1f;

        public BotWeaponTier WeaponTier = BotWeaponTier.Standard;

        public int GetBotCount(BotDifficultyTier tier)
        {
            if (BotCount <= 0)
                return 0;

            BotTierScaling.Get(tier, out float countScale, out _, out _, out _, out _, out _);
            return Mathf.Max(1, Mathf.RoundToInt(BotCount * countScale));
        }

        public float GetHealthMultiplier(BotDifficultyTier tier)
        {
            BotTierScaling.Get(tier, out _, out float scale, out _, out _, out _, out _);
            return HealthMultiplier * scale;
        }

        public float GetDamageMultiplier(BotDifficultyTier tier)
        {
            BotTierScaling.Get(tier, out _, out _, out float scale, out _, out _, out _);
            return DamageMultiplier * scale * GetWeaponTierMultiplier();
        }

        public float GetAccuracyMultiplier(BotDifficultyTier tier)
        {
            BotTierScaling.Get(tier, out _, out _, out _, out float scale, out _, out _);
            return AccuracyMultiplier * scale;
        }

        public float GetReactionTimeMultiplier(BotDifficultyTier tier)
        {
            BotTierScaling.Get(tier, out _, out _, out _, out _, out float scale, out _);
            return ReactionTimeMultiplier * scale;
        }

        public float GetFireRateMultiplier(BotDifficultyTier tier)
        {
            BotTierScaling.Get(tier, out _, out _, out _, out _, out _, out float scale);
            return FireRateMultiplier * scale;
        }

        public float GetMoveSpeedMultiplier(BotDifficultyTier tier)
        {
            // Movement speed is not scaled by the difficulty tier: only the profile tunes it.
            return MoveSpeedMultiplier;
        }

        public float GetWeaponTierMultiplier() => WeaponTier switch
        {
            BotWeaponTier.Upgraded => 1.5f,
            BotWeaponTier.Elite => 2f,
            _ => 1f,
        };

        /// <summary>
        /// The archetype assigned to spawn slot <paramref name="slot"/>. The mix is expanded
        /// into a bag of weighted entries and cycled, so every peer derives the same
        /// composition from the same asset without any random state.
        /// </summary>
        public BotArchetype GetArchetype(int slot)
        {
            if (ArchetypeMix == null || ArchetypeMix.Length == 0)
                return BotArchetype.Trooper;

            int totalWeight = 0;
            for (int i = 0; i < ArchetypeMix.Length; i++)
                totalWeight += Mathf.Max(0, ArchetypeMix[i].Weight);

            if (totalWeight <= 0)
                return ArchetypeMix[0].Archetype;

            int pick = slot % totalWeight;
            for (int i = 0; i < ArchetypeMix.Length; i++)
            {
                int weight = Mathf.Max(0, ArchetypeMix[i].Weight);
                if (pick < weight)
                    return ArchetypeMix[i].Archetype;
                pick -= weight;
            }

            return ArchetypeMix[ArchetypeMix.Length - 1].Archetype;
        }
    }

    /// <summary>
    /// Tier scaling applied on top of the Veteran baseline baked into a profile.
    /// </summary>
    public static class BotTierScaling
    {
        public static void Get(BotDifficultyTier tier, out float count, out float health,
            out float damage, out float accuracy, out float reaction, out float fireRate)
        {
            switch (tier)
            {
                case BotDifficultyTier.Recruit:
                    count = 0.75f;
                    health = 0.7f;
                    damage = 0.7f;
                    accuracy = 0.7f;
                    reaction = 1.5f;
                    fireRate = 0.8f;
                    break;
                case BotDifficultyTier.Elite:
                    count = 1.25f;
                    health = 1.3f;
                    damage = 1.3f;
                    accuracy = 1.3f;
                    reaction = 0.75f;
                    fireRate = 1.2f;
                    break;
                case BotDifficultyTier.Nightmare:
                    count = 1.5f;
                    health = 1.75f;
                    damage = 1.5f;
                    accuracy = 1.5f;
                    reaction = 0.5f;
                    fireRate = 1.4f;
                    break;
                default: // Veteran is the baseline
                    count = 1f;
                    health = 1f;
                    damage = 1f;
                    accuracy = 1f;
                    reaction = 1f;
                    fireRate = 1f;
                    break;
            }
        }
    }
}
