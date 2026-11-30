using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BaseUnity.Purchasing;
using UnityEngine;
using UnityEngine.Purchasing;

namespace BaseUnity.Purchasing.UnityIap
{
    [CreateAssetMenu(menuName = "BaseUnity/Purchasing/Unity IAP Store")]
    public sealed class UnityIapPurchaseProvider : PurchaseProvider
    {
        public override IPurchaseBackend Create() => new Backend();
        private sealed class Backend : IPurchaseBackend, IAsyncPurchaseConfirmation
        {
            private StoreController store;
            private IReadOnlyList<PurchaseProduct> catalog;
            private bool disposed;
            private readonly SynchronizationContext context = SynchronizationContext.Current;
            private readonly Dictionary<string, PendingOrder> pending = new Dictionary<string, PendingOrder>();
            private readonly Dictionary<string, TaskCompletionSource<bool>> confirmations = new Dictionary<string, TaskCompletionSource<bool>>();
            private TaskCompletionSource<bool> productsReady, purchasesFetched;
            public event Action<StorePurchase> Pending;
            public event Action<string> Failed;
            private void Dispatch(Action action) { if (context == null) throw new InvalidOperationException("Create IAP backend on Unity main thread."); context.Post(_ => { if (!disposed) action(); }, null); }
            public IReadOnlyList<StoreProductInfo> Products => store == null ? Array.Empty<StoreProductInfo>() : store.GetProducts().Select(p => new StoreProductInfo {
                id = p.definition.id, title = p.metadata.localizedTitle, price = p.metadata.localizedPriceString, available = p.availableToPurchase }).ToArray();
            public async Task InitializeAsync(IReadOnlyList<PurchaseProduct> products, CancellationToken cancellation)
            {
                if (Application.isEditor || !Application.isMobilePlatform) throw new PlatformNotSupportedException("Real IAP requires Android/iOS. Editor fake-store purchases are not granted.");
                catalog = products; store = UnityIAPServices.StoreController();
                store.OnPurchaseConfirmed += PurchaseConfirmed;
                store.OnPurchasePending += PurchasePending; store.OnPurchaseFailed += PurchaseFailed; store.OnPurchaseDeferred += PurchaseDeferred;
                store.OnPurchasesFetched += PurchasesFetched; store.OnPurchasesFetchFailed += PurchasesFailed;
                store.OnProductsFetched += ProductsFetched; store.OnProductsFetchFailed += ProductsFailed; store.OnStoreDisconnected += Disconnected;
                productsReady = new TaskCompletionSource<bool>(); Observe(productsReady.Task);
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(30));
                    using (timeout.Token.Register(() => productsReady.TrySetCanceled()))
                    {
                        var connect = store.Connect(); Observe(connect);
                        var cancelled = new TaskCompletionSource<bool>();
                        using (timeout.Token.Register(() => cancelled.TrySetCanceled())) { await Task.WhenAny(connect, cancelled.Task); timeout.Token.ThrowIfCancellationRequested(); await connect; }
                        var definitions = catalog.Select(p => new ProductDefinition(p.id,
                            p.StoreId(Application.platform == RuntimePlatform.IPhonePlayer),
                            p.kind == ProductKind.Consumable ? ProductType.Consumable : ProductType.NonConsumable)).ToList();
                        store.FetchProductsWithNoRetries(definitions); await productsReady.Task;
                    }
                }
                store.FetchPurchases();
            }
            private void ProductsFetched(List<Product> products) => Dispatch(() => productsReady.TrySetResult(true));
            private void ProductsFailed(ProductFetchFailed failure) => Dispatch(() => productsReady.TrySetException(new InvalidOperationException(failure.FailureReason)));
            private void Disconnected(StoreConnectionFailureDescription failure) => Dispatch(() => { productsReady?.TrySetException(new InvalidOperationException(failure.Message)); Failed?.Invoke(failure.Message); });
            private void PurchaseFailed(FailedOrder order) => Dispatch(() => Failed?.Invoke(order.FailureReason + ": " + order.Details));
            private void PurchaseDeferred(DeferredOrder order) => Dispatch(() => Failed?.Invoke("Purchase deferred. Waiting for store approval."));
            private void PurchasePending(PendingOrder order) => Dispatch(() => Forward(order, true));
            private void Forward(Order order, bool confirm)
            {
                var items = order.CartOrdered.Items().ToArray();
                if (items.Length != 1 || items[0].Quantity != 1) { Failed?.Invoke("Only single-product, single-quantity orders are supported; order remains pending."); return; }
                string id = items[0].Product.definition.id;
                if (!confirm && !catalog.Any(x => x.id == id && x.kind == ProductKind.NonConsumable)) return;
                string transaction = order.Info.TransactionID;
                if (string.IsNullOrWhiteSpace(transaction)) { Failed?.Invoke("Store transaction ID is missing."); return; }
                if (confirm) pending[transaction] = (PendingOrder)order;
                string jws = order.Info.Apple?.jwsRepresentation;
                Pending?.Invoke(new StorePurchase { transactionId = transaction, productId = id,
                    receipt = string.IsNullOrWhiteSpace(jws) ? order.Info.Receipt : jws,
                    receiptFormat = string.IsNullOrWhiteSpace(jws) ? "unity-unified" : "apple-jws",
                    originalTransactionId = order.Info.Apple?.OriginalTransactionID,
                    storeProductId = items[0].Product.definition.storeSpecificId, applicationId = Application.identifier,
                    store = Application.platform == RuntimePlatform.IPhonePlayer ? "AppleAppStore" : "GooglePlay", requiresConfirmation = confirm });
            }
            private void PurchasesFetched(Orders orders) => Dispatch(() => {
                foreach (var order in orders.PendingOrders) Forward(order, true);
                foreach (var order in orders.ConfirmedOrders) Forward(order, false);
                purchasesFetched?.TrySetResult(true);
            });
            private void PurchasesFailed(PurchasesFetchFailureDescription failure) => Dispatch(() => { purchasesFetched?.TrySetException(new InvalidOperationException(failure.Message)); Failed?.Invoke(failure.Message); });
            public void Purchase(string productId) { if (disposed) throw new ObjectDisposedException(nameof(Backend)); store.PurchaseProduct(store.GetProducts().First(p => p.definition.id == productId)); }
            public void Confirm(StorePurchase purchase)
            {
                if (disposed) throw new ObjectDisposedException(nameof(Backend));
                if (!pending.TryGetValue(purchase.transactionId, out var order)) throw new InvalidOperationException("Pending store order not found.");
                if (order != null) store.ConfirmPurchase(order);
            }
            private void PurchaseConfirmed(Order result) => Dispatch(() =>
            {
                string id = result.Info.TransactionID;
                if (string.IsNullOrEmpty(id) || !pending.ContainsKey(id)) return;
                confirmations.TryGetValue(id, out var waiting);
                if (result is ConfirmedOrder)
                {
                    // Keep a late acknowledgement for a retry after a timeout.
                    pending[id] = null;
                    waiting?.TrySetResult(true);
                }
                else if (result is FailedOrder failure)
                    waiting?.TrySetException(new InvalidOperationException(failure.FailureReason + ": " + failure.Details));
            });

            public async Task ConfirmAsync(StorePurchase purchase, CancellationToken cancellation)
            {
                cancellation.ThrowIfCancellationRequested();
                string id = purchase.transactionId;
                if (pending.TryGetValue(id, out var order) && order == null)
                {
                    pending.Remove(id);
                    return;
                }

                var waiting = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                confirmations.Add(id, waiting);
                try
                {
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                    using (timeout.Token.Register(() => waiting.TrySetCanceled()))
                    {
                        timeout.CancelAfter(TimeSpan.FromSeconds(30));
                        Confirm(purchase);
                        await waiting.Task;
                        pending.Remove(id);
                    }
                }
                catch (OperationCanceledException) when (!cancellation.IsCancellationRequested && !disposed)
                {
                    throw new TimeoutException("Store confirmation timed out. Retry the pending order.");
                }
                finally { confirmations.Remove(id); }
            }

            public async Task<bool> RestoreAsync(CancellationToken cancellation)
            {
                if (purchasesFetched != null && !purchasesFetched.Task.IsCompleted) return false;
                var restored = new TaskCompletionSource<bool>(); purchasesFetched = new TaskCompletionSource<bool>(); Observe(restored.Task); Observe(purchasesFetched.Task);
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    timeout.CancelAfter(TimeSpan.FromSeconds(60));
                    using (timeout.Token.Register(() => { restored.TrySetCanceled(); purchasesFetched.TrySetCanceled(); }))
                    {
                        store.RestoreTransactions((success, error) => Dispatch(() => { if (success) restored.TrySetResult(true); else restored.TrySetException(new InvalidOperationException(error)); }));
                        await restored.Task; store.FetchPurchases(); return await purchasesFetched.Task;
                    }
                }
            }
            private static void Observe(Task task) { _ = task.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted); }
            public void Dispose()
            {
                if (disposed) return; disposed = true;
                if (store == null) return;
                store.OnPurchasePending -= PurchasePending; store.OnPurchaseFailed -= PurchaseFailed; store.OnPurchaseDeferred -= PurchaseDeferred;
                store.OnPurchasesFetched -= PurchasesFetched; store.OnPurchasesFetchFailed -= PurchasesFailed; store.OnProductsFetched -= ProductsFetched; store.OnProductsFetchFailed -= ProductsFailed; store.OnStoreDisconnected -= Disconnected;
                store.OnPurchaseConfirmed -= PurchaseConfirmed;
                foreach (var waiting in confirmations.Values) waiting.TrySetCanceled();
                productsReady?.TrySetCanceled(); purchasesFetched?.TrySetCanceled(); Pending = null; Failed = null;
            }
        }
    }
}
