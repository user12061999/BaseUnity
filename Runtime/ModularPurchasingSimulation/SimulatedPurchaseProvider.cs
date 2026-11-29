using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace BaseUnity.Purchasing.Simulation
{
    /// <summary>Editor/development store: every purchase succeeds instantly. Throws in release builds.</summary>
    [CreateAssetMenu(menuName = "BaseUnity/Simulation/Purchasing Store")]
    public sealed class SimulatedPurchaseProvider : PurchaseProvider
    {
        public const string ReceiptPrefix = "simulated:";
        [Tooltip("Simulate a user cancelling the store sheet.")] public bool failPurchases;

        public override IPurchaseBackend Create()
        {
            if (!Application.isEditor && !Debug.isDebugBuild) throw new InvalidOperationException("Simulation is development-only");
            return new Backend(failPurchases);
        }

        internal sealed class Backend : IPurchaseBackend
        {
            private readonly bool fail;
            private readonly List<StorePurchase> owned = new List<StorePurchase>();
            private IReadOnlyList<PurchaseProduct> catalog = Array.Empty<PurchaseProduct>();
            public event Action<StorePurchase> Pending;
            public event Action<string> Failed;
            public IReadOnlyList<StoreProductInfo> Products { get; private set; } = Array.Empty<StoreProductInfo>();
            public readonly List<string> confirmed = new List<string>();

            public Backend(bool fail) { this.fail = fail; }

            public Task InitializeAsync(IReadOnlyList<PurchaseProduct> products, CancellationToken cancellation)
            {
                cancellation.ThrowIfCancellationRequested();
                catalog = products;
                Products = products.Select(p => new StoreProductInfo { id = p.id, title = p.id + " (simulated)", price = "$0.99", available = true }).ToArray();
                return Task.CompletedTask;
            }

            public void Purchase(string productId)
            {
                if (fail) { Failed?.Invoke("Simulated: user cancelled"); return; }
                var product = catalog.First(p => p.id == productId);
                var order = new StorePurchase
                {
                    transactionId = Guid.NewGuid().ToString("N"), productId = productId, receipt = ReceiptPrefix + productId,
                    store = "Simulated", receiptFormat = "simulated", applicationId = Application.identifier, requiresConfirmation = true
                };
                if (product.kind == ProductKind.NonConsumable) owned.Add(order);
                Pending?.Invoke(order);
            }

            public void Confirm(StorePurchase purchase) { confirmed.Add(purchase.transactionId); }

            public Task<bool> RestoreAsync(CancellationToken cancellation)
            {
                foreach (var order in owned.ToArray())
                    Pending?.Invoke(new StorePurchase { transactionId = order.transactionId, productId = order.productId, receipt = order.receipt, store = order.store, receiptFormat = order.receiptFormat, requiresConfirmation = false });
                return Task.FromResult(true);
            }

            public void Dispose() { Pending = null; Failed = null; }
        }
    }
}
