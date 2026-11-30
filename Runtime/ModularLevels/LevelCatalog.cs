using System;
using System.Collections.Generic;
using BaseUnity.EconomyModules;
using UnityEngine;

namespace BaseUnity.Levels
{
    [Serializable]
    public sealed class LevelDefinition
    {
        [Tooltip("Permanent save ID. Keep this ID when reordering a released level.")]
        public string id;
        [Tooltip("Position in the old numeric save. Use 0 for new levels.")]
        [Min(0)] public int legacyLevel;
        [Min(1)] public int targets = 5;
        [Range(1, 3600)] public float seconds = 30;
        [Min(0)] public int energyCost = 1;
        [Tooltip("Granted on every win, including replays.")] public EconomyReward[] winRewards = { new EconomyReward { amount = 100 } };
        [Tooltip("Additional rewards granted only on the first win.")] public EconomyReward[] firstWinBonus = Array.Empty<EconomyReward>();
        public EconomyReward[] loseRewards = Array.Empty<EconomyReward>();
    }

    [CreateAssetMenu(menuName = "BaseUnity/Modules/Level Catalog")]
    public sealed class LevelCatalog : ScriptableObject
    {
        public LevelDefinition[] levels = DefaultLevels();

        private static LevelDefinition[] DefaultLevels()
        {
            var levels = new LevelDefinition[10];
            for (int i = 0; i < levels.Length; i++)
                levels[i] = new LevelDefinition { id = "level_" + (i + 1), legacyLevel = i + 1, targets = 5 + i };
            return levels;
        }

        public void Validate()
        {
            if (levels == null || levels.Length == 0) throw new ArgumentException("Level Catalog is empty.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var legacy = new HashSet<int>();
            foreach (var level in levels)
            {
                if (level == null) throw new ArgumentException("Empty level in catalog.");
                EconomyStore.ValidateId(level.id);
                if (!ids.Add(level.id)) throw new ArgumentException("Duplicate level ID: " + level.id);
                if (level.legacyLevel < 0 || (level.legacyLevel > 0 && !legacy.Add(level.legacyLevel)))
                    throw new ArgumentException("Invalid or duplicate legacy level: " + level.legacyLevel);
                if (level.targets < 1 || level.targets > 10000 || !(level.seconds >= 1 && level.seconds <= 3600) || level.energyCost < 0)
                    throw new ArgumentException("Invalid gameplay settings for " + level.id);
                ValidateRewards(level.winRewards);
                if (level.firstWinBonus != null) ValidateRewards(level.firstWinBonus);
                ValidateRewards(level.loseRewards);
            }
        }

        private static void ValidateRewards(EconomyReward[] rewards)
        {
            if (rewards == null) throw new ArgumentException("Missing level reward list.");
            foreach (var reward in rewards)
            {
                if (reward == null) throw new ArgumentException("Empty level reward.");
                reward.Validate();
            }
        }
    }
}
