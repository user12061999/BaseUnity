using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BaseUnity.Core;
using BaseUnity.EconomyModules;

namespace BaseUnity.Purchasing
{
    /// <summary>
    /// Store order -> receipt verification -> atomic wallet grant (permanent receipt "iap:&lt;transaction&gt;") -> store confirm.
    /// A button click never grants anything. If the app dies after the grant but before confirm, the store redelivers the
    /// order and the receipt makes the grant a no-op, so it is confirmed without paying out twice.
    /// </summary>
    public sealed class PurchaseService : IEntitlements, IDisposable
    {
        public const string ReceiptPrefix = "iap:", OwnedPrefix = "iap.owned:", EntitlementPrefix = "entitlement:";

        private readonly EconomyStore store;
        private readonly Dictionary<string, PurchaseProduct> products;
        private readonly Func<IPurchaseBackend> backendFactory;
        private readonly Func<IPurchaseVerifier> verifierFactory;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly SemaphoreSlim serial = new SemaphoreSlim(1, 1);
        private readonly Dictionary<string, StorePurchase> pending = new Dictionary<string, StorePurchase>();
        private readonly Dictionary<string, Task> processing = new Dictionary<string, Task>();
        private IPurchaseBackend backend;
        private IPurchaseVerifier verifier;
        private Task<bool> initialization;
        private bool disposed, storeBusy, restoring;
        private string buyingProduct;

        public PurchaseStatus Status { get; private set; }
        public string LastError { get; private set; }
        public bool IsBusy => storeBusy || restoring || processing.Count > 0;
        public int PendingCount => pending.Count;
        public IReadOnlyList<StoreProductInfo> StoreProducts => backend?.Products ?? Array.Empty<StoreProductInfo>();
        public IReadOnlyList<PurchaseProduct> Catalog => products.Values.Select(p => p.Copy()).ToArray();
        public event Action Changed;
        /// <summary>Raised after a purchase was granted (not raised for duplicates).</summary>
        public event Action<string> Granted;

        public PurchaseService(EconomyStore store, IEnumerable<PurchaseProduct> catalog, Func<IPurchaseBackend> backendFactory, Func<IPurchaseVerifier> verifierFactory)
        {
            this.store = store ?? throw new ArgumentNullException(nameof(store));
            var list = (catalog ?? throw new ArgumentNullException(nameof(catalog))).Select(p => p?.Copy() ?? throw new ArgumentException("Null product")).ToArray();
            foreach (var product in list) product.Validate();
            if (list.Select(p => p.id).Distinct().Count() != list.Length) throw new ArgumentException("Duplicate product ID");
            products = list.ToDictionary(p => p.id, StringComparer.Ordinal);
            this.backendFactory = backendFactory;
            this.verifierFactory = verifierFactory;
            Status = backendFactory == null || verifierFactory == null ? PurchaseStatus.MissingProvider : PurchaseStatus.Initializing;
        }

        public bool Owns(string productId) { EconomyStore.ValidateId(productId); return store.Read(OwnedPrefix + productId) > 0; }
        public bool HasEntitlement(string entitlement) { EconomyStore.ValidateId(entitlement); return store.Read(EntitlementPrefix + entitlement) > 0; }

        public bool CanBuy(string productId) =>
            Status == PurchaseStatus.Ready && !IsBusy && products.TryGetValue(productId ?? "", out var product) &&
            !(product.kind == ProductKind.NonConsumable && Owns(productId)) && StoreProducts.Any(x => x.id == productId && x.available);

        public Task<bool> InitializeAsync()
        {
            if (disposed) return Task.FromResult(false);
            if (backendFactory == null || verifierFactory == null)
            {
                LastError = "Assign a store provider and a trusted receipt verifier.";
                return Task.FromResult(false);
            }
            if (initialization != null && initialization.IsCompleted && !initialization.Result)
            {
                if (IsBusy) return Task.FromResult(false);
                ReleaseBackend();
                initialization = null;
            }
            return initialization ?? (initialization = Initialize());
        }

        private async Task<bool> Initialize()
        {
            try
            {
                Status = PurchaseStatus.Initializing;
                if (products.Count == 0) throw new InvalidOperationException("Purchase catalog is empty.");
                backend = backendFactory();
                verifier = verifierFactory();
                if (backend == null || verifier == null) throw new InvalidOperationException("Missing store backend or verifier.");
                backend.Pending += OnPending;
                backend.Failed += OnFailed;
                await PurchaseTasks.Wait(backend.InitializeAsync(products.Values.Select(p => p.Copy()).ToArray(), lifetime.Token), lifetime.Token);
                lifetime.Token.ThrowIfCancellationRequested();
                Status = PurchaseStatus.Ready;
                LastError = null;
                Changed?.Invoke();
                return true;
            }
            catch (Exception error)
            {
                if (!disposed) { LastError = error.Message; Status = PurchaseStatus.Failed; Changed?.Invoke(); }
                return false;
            }
        }

        /// <summary>Starts a store purchase. True means the store sheet was opened, not that anything was granted.</summary>
        public async Task<bool> BuyAsync(string productId)
        {
            if (disposed || IsBusy || !await InitializeAsync()) return false;
            if (!CanBuy(productId)) return false;
            try
            {
                storeBusy = true;
                buyingProduct = productId;
                Changed?.Invoke();
                backend.Purchase(productId);
                return true;
            }
            catch (Exception error) { OnFailed(error.Message); return false; }
        }

        public async Task<bool> RestoreAsync()
        {
            if (disposed || IsBusy || !await InitializeAsync() || IsBusy) return false;
            try
            {
                restoring = true;
                Changed?.Invoke();
                bool restored = await PurchaseTasks.Wait(backend.RestoreAsync(lifetime.Token), lifetime.Token);
                await RetryPendingAsync();
                return restored && pending.Count == 0;
            }
            catch (Exception error) { if (!disposed) LastError = error.Message; return false; }
            finally { if (!disposed) { restoring = false; Changed?.Invoke(); } }
        }

        /// <summary>Retries orders whose verification or save failed (for example offline). Call on resume or from a UI.</summary>
        public async Task RetryPendingAsync()
        {
            foreach (string id in pending.Keys.ToArray())
                if (pending.TryGetValue(id, out var order)) await Process(order);
        }

        private void OnFailed(string error)
        {
            if (disposed) return;
            storeBusy = false;
            buyingProduct = null;
            LastError = error;
            Changed?.Invoke();
        }

        private void OnPending(StorePurchase purchase)
        {
            if (disposed || purchase == null || string.IsNullOrWhiteSpace(purchase.transactionId) || string.IsNullOrWhiteSpace(purchase.productId)) return;
            if (pending.TryGetValue(purchase.transactionId, out var existing) && existing.productId != purchase.productId) { OnFailed("Store transaction/product mismatch."); return; }
            // Snapshot so a backend cannot mutate the order while verification is in flight.
            var copy = UnityEngine.JsonUtility.FromJson<StorePurchase>(UnityEngine.JsonUtility.ToJson(purchase));
            pending[copy.transactionId] = copy;
            if (buyingProduct == copy.productId) { storeBusy = false; buyingProduct = null; }
            _ = Process(copy);
        }

        private Task Process(StorePurchase purchase)
        {
            if (disposed) return Task.CompletedTask;
            if (processing.TryGetValue(purchase.transactionId, out var running)) return running;
            var task = ProcessCore(purchase);
            if (!task.IsCompleted) processing[purchase.transactionId] = task;
            return task;
        }

        private async Task ProcessCore(StorePurchase purchase)
        {
            bool entered = false;
            try
            {
                await serial.WaitAsync(lifetime.Token);
                entered = true;
                if (!products.TryGetValue(purchase.productId, out var product)) throw new InvalidOperationException("Unknown product: " + purchase.productId);
                if (!purchase.requiresConfirmation && product.kind != ProductKind.NonConsumable) throw new InvalidOperationException("Consumables cannot be restored.");
                string receipt = ReceiptPrefix + purchase.transactionId;
                if (!store.HasReceipt(receipt))
                {
                    if (string.IsNullOrWhiteSpace(purchase.receipt)) throw new InvalidOperationException("Store receipt is missing. Order remains pending.");
                    if (!await PurchaseTasks.Wait(verifier.VerifyAsync(purchase, lifetime.Token), lifetime.Token))
                        throw new InvalidOperationException("Receipt verification failed. Order remains pending.");
                    lifetime.Token.ThrowIfCancellationRequested();
                    var result = store.Transact(receipt, tx => Grant(tx, product), ReceiptRetention.Permanent);
                    if (result == TransactionResult.Rejected) throw new InvalidOperationException("Wallet rejected the purchase grant.");
                    if (result == TransactionResult.Success) Granted?.Invoke(product.id);
                }
                lifetime.Token.ThrowIfCancellationRequested();
                if (purchase.requiresConfirmation)
                {
                    if (backend is IAsyncPurchaseConfirmation confirmations)
                        await PurchaseTasks.Wait(confirmations.ConfirmAsync(purchase, lifetime.Token), lifetime.Token);
                    else
                        backend.Confirm(purchase);
                }
                pending.Remove(purchase.transactionId);
                LastError = null;
            }
            catch (Exception error) { if (!disposed) LastError = error.Message; }
            finally
            {
                if (entered) serial.Release();
                processing.Remove(purchase.transactionId);
                if (!disposed) Changed?.Invoke();
            }
        }

        private static bool Grant(EconomyTransaction tx, PurchaseProduct product)
        {
            if (product.kind == ProductKind.NonConsumable)
            {
                // A restore on a new device re-delivers the same entitlement under a new transaction: grant flags, not currency twice.
                if (tx.Read(OwnedPrefix + product.id) > 0) return true;
                tx.Write(OwnedPrefix + product.id, 1);
            }
            tx.Grant(product.rewards);
            if (!string.IsNullOrEmpty(product.entitlement)) tx.Write(EntitlementPrefix + product.entitlement, 1);
            return true;
        }

        private void ReleaseBackend()
        {
            if (backend != null) { backend.Pending -= OnPending; backend.Failed -= OnFailed; backend.Dispose(); backend = null; }
            verifier?.Dispose();
            verifier = null;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            lifetime.Cancel();
            ReleaseBackend();
            Status = PurchaseStatus.Disabled;
            Changed = null;
            Granted = null;
        }
    }
}
