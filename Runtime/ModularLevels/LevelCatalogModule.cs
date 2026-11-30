using System;
using System.Linq;
using BaseUnity.Core;
using BaseUnity.EconomyModules;
using BaseUnity.Flow;
using BaseUnity.FlowEconomy;

namespace BaseUnity.Levels
{
    public sealed class LevelCatalogModule : ModuleInstaller
    {
        private const string Selection = "levels.selected:";
        public LevelCatalog catalog;
        private GameFlowService flow;
        private EconomyStore store;
        private FlowEconomyBridge bridge;
        public override int Priority => 55;

        public override void Install(ModuleBootstrap bootstrap)
        {
            if (!catalog) throw new InvalidOperationException("Assign a Level Catalog.");
            catalog.Validate();
            flow = bootstrap.Services.Get<GameFlowService>();
            store = bootstrap.Services.Get<EconomyStore>();
            bridge = bootstrap.Services.Get<FlowEconomyBridge>();
            int index = SavedIndex();
            if (!flow.RestoreLevel(index + 1, catalog.levels.Length)) throw new InvalidOperationException("Install Level Catalog before starting gameplay.");
            bridge.ApplyLevelOutcome = ApplyOutcome;
            flow.Changed += RestoreHomeSelection;
            bootstrap.Services.Register(catalog);
        }

        private int SavedIndex()
        {
            var saved = store.Keys(Selection);
            if (saved.Length > 0)
            {
                int index = Array.FindIndex(catalog.levels, level => Selection + level.id == saved[0]);
                if (saved.Length != 1 || index < 0) throw new InvalidOperationException("Restore the catalog entry for saved level: " + saved[0]);
                return index;
            }
            long best = store.Read(FlowEconomyBridge.BestWonLevelKey);
            foreach (string key in store.Keys("flow:").Where(k => k.EndsWith(":level", StringComparison.Ordinal)))
                if (store.Read(key.Substring(0, key.Length - 6) + ":won") == 1) best = Math.Max(best, store.Read(key));
            long entry = store.Read("demo:level");
            int selected = 0;
            if (entry > 0 || best > 0)
            {
                int last = catalog.levels.Max(level => level.legacyLevel);
                long legacy = Math.Max(entry, best >= last ? best : best + 1);
                selected = Array.FindIndex(catalog.levels, level => level.legacyLevel == legacy);
                if (selected < 0) throw new InvalidOperationException("Map legacy level " + legacy + " before upgrading this save.");
            }
            var result = store.Transact("levels.migrate:1", tx => { Select(tx, selected); return true; });
            if (result != TransactionResult.Success) throw new InvalidOperationException("Could not migrate the saved level.");
            return selected;
        }

        private void Select(EconomyTransaction tx, int index)
        {
            foreach (string key in tx.Keys(Selection)) tx.Delete(key);
            tx.Write(Selection + catalog.levels[index].id, 1);
        }

        private void ApplyOutcome(EconomyTransaction tx, GameOutcome outcome)
        {
            var level = catalog.levels[outcome.level - 1];
            tx.Grant(outcome.won ? level.winRewards : level.loseRewards);
            if (outcome.won) Select(tx, Math.Min(outcome.level, catalog.levels.Length - 1));
        }

        private void RestoreHomeSelection()
        {
            if (flow.Phase != GamePhase.Home) return;
            int level = SavedIndex() + 1;
            if (flow.Level != level) flow.RestoreLevel(level);
        }

        private void OnDestroy()
        {
            if (flow != null) flow.Changed -= RestoreHomeSelection;
            if (bridge != null && bridge.ApplyLevelOutcome == ApplyOutcome) bridge.ApplyLevelOutcome = null;
        }
    }
}
