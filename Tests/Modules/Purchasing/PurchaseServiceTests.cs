using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BaseUnity.EconomyModules;
using BaseUnity.Purchasing;
using NUnit.Framework;

namespace BaseUnity.ModuleTests.Purchasing
{
    public sealed class PurchaseServiceTests
    {
        private sealed class FakeStore : IPurchaseBackend
        {
            public event Action<StorePurchase> Pending;
            public event Action<string> Failed;
            public readonly List<string> confirmed = new List<string>();
            public IReadOnlyList<StoreProductInfo> Products { get; private set; } = Array.Empty<StoreProductInfo>();
            public bool autoDeliver = true;
            public int purchases;

            public Task InitializeAsync(IReadOnlyList<PurchaseProduct> products, CancellationToken cancellation)
            {
                Products = products.Select(p => new StoreProductInfo { id = p.id, available = true, price = "$1" }).ToArray();
                return Task.CompletedTask;
            }

            public void Purchase(string productId) { purchases++; if (autoDeliver) Deliver(productId, "t" + purchases); }
            public void Deliver(string productId, string transaction, bool confirm = true) =>
                Pending?.Invoke(new StorePurchase { productId = productId, transactionId = transaction, receipt = "r", requiresConfirmation = confirm });
            public void Fail(string error) => Failed?.Invoke(error);
            public void Confirm(StorePurchase purchase) => confirmed.Add(purchase.transactionId);
            public Task<bool> RestoreAsync(CancellationToken cancellation) => Task.FromResult(true);
            public void Dispose() { }
        }

        private sealed class FakeVerifier : IPurchaseVerifier
        {
            public bool valid = true;
            public int calls;
            public Task<bool> VerifyAsync(StorePurchase purchase, CancellationToken cancellation) { calls++; return Task.FromResult(valid); }
            public void Dispose() { }
        }

        private static PurchaseProduct[] Catalog() => new[]
        {
            new PurchaseProduct { id = "coins", kind = ProductKind.Consumable, rewards = new[] { new EconomyReward { id = "coin", amount = 500 } } },
            new PurchaseProduct { id = "no_ads", kind = ProductKind.NonConsumable, rewards = new[] { new EconomyReward { id = "gem", amount = 10 } }, entitlement = "remove_ads" },
        };

        private MemorySave save;
        private EconomyStore wallet;
        private FakeStore store;
        private FakeVerifier verifier;
        private PurchaseService service;

        [SetUp] public void SetUp()
        {
            save = new MemorySave();
            wallet = new EconomyStore(save);
            store = new FakeStore();
            verifier = new FakeVerifier();
            service = new PurchaseService(wallet, Catalog(), () => store, () => verifier);
        }

        [TearDown] public void TearDown() => service.Dispose();

        [Test] public async Task ConsumableGrantsAndConfirms()
        {
            Assert.IsTrue(await service.BuyAsync("coins"));
            Assert.AreEqual(500, wallet.Balance("coin"));
            CollectionAssert.AreEqual(new[] { "t1" }, store.confirmed);
            Assert.AreEqual(0, service.PendingCount);
            Assert.IsFalse(service.IsBusy);
        }

        [Test] public async Task RedeliveredOrderIsConfirmedWithoutSecondGrant()
        {
            await service.InitializeAsync();
            store.Deliver("coins", "same");
            store.Deliver("coins", "same");
            await service.RetryPendingAsync();
            Assert.AreEqual(500, wallet.Balance("coin"));
            Assert.AreEqual(2, store.confirmed.Count(x => x == "same"));
            Assert.AreEqual(1, verifier.calls, "already-granted orders skip verification");
        }

        [Test] public async Task FailedVerificationKeepsOrderPendingUntilRetry()
        {
            verifier.valid = false;
            await service.BuyAsync("coins");
            Assert.AreEqual(0, wallet.Balance("coin"));
            Assert.AreEqual(1, service.PendingCount);
            Assert.IsEmpty(store.confirmed);
            StringAssert.Contains("verification", service.LastError);

            verifier.valid = true;
            await service.RetryPendingAsync();
            Assert.AreEqual(500, wallet.Balance("coin"));
            Assert.AreEqual(0, service.PendingCount);
        }

        [Test] public async Task SaveFailureDoesNotConfirm()
        {
            await service.InitializeAsync();
            save.fail = true;
            store.Deliver("coins", "x");
            await service.RetryPendingAsync();
            Assert.IsEmpty(store.confirmed);
            Assert.AreEqual(1, service.PendingCount);
            save.fail = false;
            await service.RetryPendingAsync();
            CollectionAssert.AreEqual(new[] { "x" }, store.confirmed);
        }

        [Test] public async Task NonConsumableSetsEntitlementOnceEvenWhenRestoredUnderNewTransaction()
        {
            await service.BuyAsync("no_ads");
            Assert.IsTrue(service.Owns("no_ads"));
            Assert.IsTrue(service.HasEntitlement("remove_ads"));
            Assert.IsFalse(service.CanBuy("no_ads"));
            Assert.IsFalse(await service.BuyAsync("no_ads"));

            store.Deliver("no_ads", "restored-elsewhere", confirm: false);
            await service.RetryPendingAsync();
            Assert.AreEqual(10, wallet.Balance("gem"));
            Assert.AreEqual(1, store.confirmed.Count, "restored orders are not confirmed again");
        }

        [Test] public async Task RestoredConsumableIsRejected()
        {
            await service.InitializeAsync();
            store.Deliver("coins", "old", confirm: false);
            Assert.AreEqual(0, wallet.Balance("coin"));
            Assert.AreEqual(1, service.PendingCount);
        }

        [Test] public async Task StoreFailureClearsBusyState()
        {
            store.autoDeliver = false;
            Assert.IsTrue(await service.BuyAsync("coins"));
            Assert.IsTrue(service.IsBusy);
            store.Fail("cancelled");
            Assert.IsFalse(service.IsBusy);
            Assert.AreEqual("cancelled", service.LastError);
        }

        [Test] public async Task MissingVerifierBlocksPurchases()
        {
            var unverified = new PurchaseService(wallet, Catalog(), () => store, null);
            Assert.AreEqual(PurchaseStatus.MissingProvider, unverified.Status);
            Assert.IsFalse(await unverified.BuyAsync("coins"));
            Assert.AreEqual(0, store.purchases);
        }

        [Test] public void InvalidCatalogIsRejected()
        {
            Assert.Throws<ArgumentException>(() => new PurchaseService(wallet, new[] { new PurchaseProduct { id = "a" }, new PurchaseProduct { id = "a" } }, null, null));
            Assert.Throws<ArgumentException>(() => new PurchaseService(wallet, new[] { new PurchaseProduct { id = "empty", rewards = new EconomyReward[0] } }, null, null));
        }
    }
}
