using System;
using System.Linq;
using System.Threading.Tasks;
using BaseUnity.Core;
using BaseUnity.EconomyModules;
using BaseUnity.Flow;
using BaseUnity.FlowEconomy;
using NUnit.Framework;
using UnityEngine;

namespace BaseUnity.ModuleTests
{
    public sealed class EconomyRetentionTests
    {
        private static EconomyReward Coin(long amount) => new EconomyReward { id = "coin", amount = amount };

        [Test] public void RecentReceiptsAreBoundedAndPermanentReceiptsAreKept()
        {
            var save = new MemorySave();
            var store = new EconomyStore(save, recentReceiptCapacity: 3);
            Assert.AreEqual(TransactionResult.Success, store.Grant("starter", Coin(1)));
            for (int i = 0; i < 10; i++)
                Assert.AreEqual(TransactionResult.Success, store.Transact("event:" + i, tx => { tx.Grant(new[] { Coin(1) }); return true; }, ReceiptRetention.Recent));

            Assert.AreEqual(3, store.RecentReceiptCount);
            Assert.AreEqual(1, store.PermanentReceiptCount);
            Assert.AreEqual(TransactionResult.Duplicate, store.Transact("event:9", tx => true, ReceiptRetention.Recent));
            Assert.IsFalse(store.HasReceipt("event:0"));
            Assert.AreEqual(TransactionResult.Duplicate, store.Grant("starter", Coin(1)));

            var reloaded = new EconomyStore(save, recentReceiptCapacity: 3);
            Assert.AreEqual(11, reloaded.Balance("coin"));
            Assert.IsTrue(reloaded.HasReceipt("event:7"));
            Assert.IsTrue(reloaded.HasReceipt("starter"));
        }

        [Test] public void SavesWithoutRecentListStillLoad()
        {
            var save = new MemorySave { data = "{\"values\":[{\"key\":\"money:coin\",\"value\":5}],\"receipts\":[\"old\"]}" };
            var store = new EconomyStore(save);
            Assert.AreEqual(5, store.Balance("coin"));
            Assert.IsTrue(store.HasReceipt("old"));
            Assert.AreEqual(TransactionResult.Success, store.Transact("new", tx => true, ReceiptRetention.Recent));
        }

        [Test] public void DuplicateReceiptAcrossListsIsRejectedOnLoad()
        {
            var save = new MemorySave { data = "{\"values\":[],\"receipts\":[\"a\"],\"recentReceipts\":[\"a\"]}" };
            Assert.Throws<InvalidOperationException>(() => new EconomyStore(save));
        }

        [Test] public void DeleteRemovesKeysAndRetainedTransactionCannotMutateState()
        {
            var store = new EconomyStore(new MemorySave());
            EconomyTransaction leaked = null;
            store.Transact("w", tx => { tx.Write("a:1", 3); tx.Write("a:2", 4); leaked = tx; return true; });
            store.Transact("d", tx => tx.Delete("a:1"));
            CollectionAssert.AreEqual(new[] { "a:2" }, store.Keys("a:"));
            leaked.Write("a:2", 99);
            Assert.AreEqual(4, store.Read("a:2"));
        }

        [Test] public void FailedSaveKeepsReceiptsAndValues()
        {
            var save = new MemorySave();
            var store = new EconomyStore(save, recentReceiptCapacity: 2);
            store.Transact("r1", tx => true, ReceiptRetention.Recent);
            save.fail = true;
            Assert.Throws<System.IO.IOException>(() => store.Transact("r2", tx => { tx.Grant(new[] { Coin(9) }); return true; }, ReceiptRetention.Recent));
            Assert.AreEqual(0, store.Balance("coin"));
            Assert.IsFalse(store.HasReceipt("r2"));
            Assert.AreEqual(1, store.RecentReceiptCount);
        }

        [Test] public void DailyObjectivesDropPreviousDays()
        {
            var clock = new ManualClock();
            var store = new EconomyStore(new MemorySave());
            var quest = new QuestService(store, new[] { new ObjectiveDefinition { id = "win_1", eventId = "win", target = 1, dailyReset = true } }, null, clock.Now);
            for (int day = 0; day < 5; day++)
            {
                Assert.AreEqual(TransactionResult.Success, quest.Record("win", 1, "run:" + day));
                Assert.AreEqual(TransactionResult.Success, quest.Claim("win_1"));
                clock.now += 86400;
            }
            var dailyKeys = store.Keys("quest").Where(k => k.Contains(":win_1:")).ToArray();
            Assert.LessOrEqual(dailyKeys.Length, 2, string.Join(",", dailyKeys));
            Assert.AreEqual(500, store.Balance("coin") - 0, "100 coin default reward per day");
        }

        [Test] public async Task DeliveredRunsAreFoldedIntoStats()
        {
            var store = new EconomyStore(new MemorySave());
            var flow = new GameFlowService();
            var config = ScriptableObject.CreateInstance<FlowRewardConfig>();
            try
            {
                using (var bridge = new FlowEconomyBridge(flow, store, new EventBus(), config))
                {
                    await flow.HomeAsync(); await flow.PlayAsync(); flow.Win();
                    await flow.RetryAsync(); flow.Lose();
                    Assert.IsFalse(bridge.HasPending);
                }
                Assert.IsEmpty(store.Keys("flow:"));
                Assert.AreEqual(2, store.Read(FlowEconomyBridge.RunsKey));
                Assert.AreEqual(1, store.Read(FlowEconomyBridge.WinsKey));
                Assert.AreEqual(1, store.Read(FlowEconomyBridge.BestWonLevelKey));
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }

        [Test] public void LegacyDeliveredRunsAreCompactedOnStartup()
        {
            var save = new MemorySave
            {
                data = "{\"values\":[" +
                       "{\"key\":\"flow:a:pending\",\"value\":0},{\"key\":\"flow:a:won\",\"value\":1},{\"key\":\"flow:a:level\",\"value\":4},{\"key\":\"flow:a:progress\",\"value\":1}," +
                       "{\"key\":\"flow:b:pending\",\"value\":0},{\"key\":\"flow:b:won\",\"value\":0},{\"key\":\"flow:b:level\",\"value\":5},{\"key\":\"flow:b:progress\",\"value\":1}" +
                       "],\"receipts\":[]}"
            };
            var store = new EconomyStore(save);
            var config = ScriptableObject.CreateInstance<FlowRewardConfig>();
            try
            {
                using (new FlowEconomyBridge(new GameFlowService(), store, new EventBus(), config)) { }
                Assert.IsEmpty(store.Keys("flow:"));
                Assert.AreEqual(4, store.Read(FlowEconomyBridge.BestWonLevelKey));
                Assert.AreEqual(2, store.Read(FlowEconomyBridge.RunsKey));
            }
            finally { UnityEngine.Object.DestroyImmediate(config); }
        }
    }
}
