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
        private const string ProgressVersion = "levels.progress:1";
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
            bool numericSave = index < 0;
            bool migrate = store.Read(ProgressVersion) == 0;
            long best = migrate ? LegacyBestWin() : 0;
            if (numericSave) index = LegacyIndex(best);
            InitializeProgress(index, numericSave, migrate, best);
            index = SavedIndex();
            if (!flow.RestoreLevel(index + 1, catalog.levels.Length)) throw new InvalidOperationException("Install Level Catalog before starting gameplay.");
            bridge.ApplyLevelOutcome = ApplyOutcome;
            flow.Changed += RestoreHomeSelection;
            bootstrap.Services.Register(catalog);
            bootstrap.Services.Register(this);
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
            return -1;
        }

        private long LegacyBestWin()
        {
            long best = store.Read(FlowEconomyBridge.BestWonLevelKey);
            foreach (string key in store.Keys("flow:").Where(k => k.EndsWith(":level", StringComparison.Ordinal)))
                if (store.Read(key.Substring(0, key.Length - 6) + ":won") == 1) best = Math.Max(best, store.Read(key));
            return best;
        }

        private int LegacyIndex(long best)
        {
            long entry = store.Read("demo:level");
            int selected = 0;
            if (entry > 0 || best > 0)
            {
                int last = catalog.levels.Max(level => level.legacyLevel);
                long legacy = Math.Max(entry, best >= last ? best : best + 1);
                selected = Array.FindIndex(catalog.levels, level => level.legacyLevel == legacy);
                if (selected < 0) throw new InvalidOperationException("Map legacy level " + legacy + " before upgrading this save.");
            }
            return selected;
        }

        private void Select(EconomyTransaction tx, int index)
        {
            foreach (string key in tx.Keys(Selection)) tx.Delete(key);
            tx.Write(Selection + catalog.levels[index].id, 1);
        }

        private static string Unlocked(string id) => "levels.open:" + id;
        private static string Won(string id) => "levels.won:" + id;
        private static string Best(string id) => "levels.best_ms:" + id;
        public bool IsUnlocked(string id) => store.Read(Unlocked(id)) != 0;
        public bool IsWon(string id) => store.Read(Won(id)) != 0;
        public long BestMilliseconds(string id) => store.Read(Best(id));

        public System.Threading.Tasks.Task<bool> PlayUnlockedAsync(int number)
        {
            if (number < 1 || number > catalog.levels.Length || !IsUnlocked(catalog.levels[number - 1].id))
                return System.Threading.Tasks.Task.FromResult(false);
            return flow.PlayAsync(number);
        }

#if UNITY_EDITOR
        // Seed a previously completed campaign for the temporary final-victory preview.
        public bool EditorPrepareFinalReplay(long previousBestMilliseconds)
        {
            if (flow.Phase != GamePhase.Home || previousBestMilliseconds <= 0) return false;
            int last = catalog.levels.Length - 1;
            var result = store.Transact("levels.editor:" + Guid.NewGuid().ToString("N"), tx => {
                foreach (var level in catalog.levels)
                {
                    tx.Write(Unlocked(level.id), 1);
                    tx.Write(Won(level.id), 1);
                }
                tx.Write(Best(catalog.levels[last].id), previousBestMilliseconds);
                Select(tx, last);
                return true;
            }, ReceiptRetention.Recent);
            if (result != TransactionResult.Success) return false;
            RestoreHomeSelection();
            return true;
        }

        public bool EditorUnlockAndSelect(int number)
        {
            if (flow.Phase != GamePhase.Home || number < 1 || number > catalog.levels.Length) return false;
            int index = number - 1;
            var result = store.Transact("levels.editor:" + Guid.NewGuid().ToString("N"), tx => {
                tx.Write(Unlocked(catalog.levels[index].id), 1);
                Select(tx, index);
                return true;
            }, ReceiptRetention.Recent);
            if (result != TransactionResult.Success) return false;
            RestoreHomeSelection();
            return true;
        }
#endif

        private void InitializeProgress(int selected, bool numericSave, bool migrate, long best)
        {
            var levels = catalog.levels;
            bool ShouldOpen(int i) => i == 0 || i == selected || (i > 0 && IsWon(levels[i - 1].id));
            if (!numericSave && !migrate && !Enumerable.Range(0, levels.Length).Any(i => ShouldOpen(i) && !IsUnlocked(levels[i].id))) return;
            var result = store.Transact("levels.unlock:" + Guid.NewGuid().ToString("N"), tx =>
            {
                if (numericSave) Select(tx, selected);
                for (int i = 0; i < levels.Length; i++)
                {
                    int previousNumber = numericSave ? levels[i].legacyLevel : i + 1;
                    if (migrate && previousNumber > 0 && previousNumber <= best) tx.Write(Won(levels[i].id), 1);
                    if (ShouldOpen(i) || tx.Read(Won(levels[i].id)) != 0 || (i > 0 && tx.Read(Won(levels[i - 1].id)) != 0))
                        tx.Write(Unlocked(levels[i].id), 1);
                }
                // A catalog update may append a level after the previously completed final level.
                if (tx.Read(Won(levels[selected].id)) != 0)
                {
                    int next = selected;
                    while (next + 1 < levels.Length && tx.Read(Won(levels[next].id)) != 0) next++;
                    if (next != selected) Select(tx, next);
                }
                tx.Write(ProgressVersion, 1);
                return true;
            }, ReceiptRetention.Recent);
            if (result != TransactionResult.Success) throw new InvalidOperationException("Could not initialize level progress.");
        }

        private void ApplyOutcome(EconomyTransaction tx, GameOutcome outcome)
        {
            var level = catalog.levels[outcome.level - 1];
            tx.Grant(outcome.won ? level.winRewards : level.loseRewards);
            if (!outcome.won) return;
            if (tx.Read(Won(level.id)) == 0 && level.firstWinBonus != null) tx.Grant(level.firstWinBonus);
            tx.Write(Won(level.id), 1);
            tx.Write(Unlocked(level.id), 1);
            long best = tx.Read(Best(level.id));
            if (outcome.elapsedMilliseconds > 0 && (best == 0 || outcome.elapsedMilliseconds < best))
                tx.Write(Best(level.id), outcome.elapsedMilliseconds);
            int next = Math.Min(outcome.level, catalog.levels.Length - 1);
            tx.Write(Unlocked(catalog.levels[next].id), 1);
            if (tx.Read(Selection + level.id) != 0) Select(tx, next);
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
