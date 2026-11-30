using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BaseUnity.EconomyModules;
using UnityEngine;

namespace BaseUnity.Purchasing
{
    public enum ProductKind { Consumable, NonConsumable }

    [Serializable] public sealed class PurchaseProduct
    {
        public string id = "coins_small";
        [Tooltip("Store product IDs; empty uses id.")] public string androidId, iosId;
        public ProductKind kind;
        public EconomyReward[] rewards = { new EconomyReward { id = "coin", amount = 1000 } };
        [Tooltip("Optional flag such as remove_ads; check with PurchaseService.HasEntitlement.")] public string entitlement;

        public string StoreId(bool ios) { string value = ios ? iosId : androidId; return string.IsNullOrWhiteSpace(value) ? id : value; }

        public PurchaseProduct Copy() => new PurchaseProduct
        {
            id = id, androidId = androidId, iosId = iosId, kind = kind, entitlement = entitlement,
            rewards = (rewards ?? Array.Empty<EconomyReward>()).Select(r => r?.Copy()).ToArray()
        };

        public void Validate()
        {
            EconomyStore.ValidateId(id);
            if (!Enum.IsDefined(typeof(ProductKind), kind)) throw new ArgumentException("Invalid product kind: " + id);
            if (rewards == null) throw new ArgumentException("Rewards array is required: " + id);
            foreach (var reward in rewards) { if (reward == null) throw new ArgumentException("Null reward: " + id); reward.Validate(); }
            if (!string.IsNullOrEmpty(entitlement)) EconomyStore.ValidateId(entitlement);
            if (rewards.Length == 0 && string.IsNullOrEmpty(entitlement)) throw new ArgumentException("Product grants nothing: " + id);
        }
    }

    public sealed class StoreProductInfo { public string id, title, price; public bool available; }

    [Serializable] public sealed class StorePurchase
    {
        public string transactionId, productId, receipt, store;
        public string receiptFormat, storeProductId, applicationId, originalTransactionId;
        /// <summary>False for already-confirmed non-consumables reported by a restore.</summary>
        public bool requiresConfirmation = true;
    }

    /// <summary>Store SDK adapter. Callbacks must be raised on the Unity main thread.</summary>
    public interface IPurchaseBackend : IDisposable
    {
        event Action<StorePurchase> Pending;
        event Action<string> Failed;
        Task InitializeAsync(IReadOnlyList<PurchaseProduct> products, CancellationToken cancellation);
        IReadOnlyList<StoreProductInfo> Products { get; }
        void Purchase(string productId);
        void Confirm(StorePurchase purchase);
        Task<bool> RestoreAsync(CancellationToken cancellation);
    }

    /// <summary>Stores that acknowledge confirmation through a later callback implement this alongside IPurchaseBackend.</summary>
    public interface IAsyncPurchaseConfirmation
    {
        Task ConfirmAsync(StorePurchase purchase, CancellationToken cancellation);
    }

    public abstract class PurchaseProvider : ScriptableObject { public abstract IPurchaseBackend Create(); }

    /// <summary>Checks a receipt with a trusted party (your server). Rewards are only granted after it returns true.</summary>
    public interface IPurchaseVerifier : IDisposable { Task<bool> VerifyAsync(StorePurchase purchase, CancellationToken cancellation); }

    public abstract class PurchaseVerifierProvider : ScriptableObject { public abstract IPurchaseVerifier Create(); }

    public enum PurchaseStatus { Disabled, MissingProvider, Initializing, Ready, Failed }

    internal static class PurchaseTasks
    {
        public static async Task<T> Wait<T>(Task<T> task, CancellationToken cancellation)
        {
            var cancelled = new TaskCompletionSource<bool>();
            using (cancellation.Register(() => cancelled.TrySetResult(true)))
            {
                if (await Task.WhenAny(task, cancelled.Task) != task)
                {
                    _ = task.ContinueWith(t => { var ignored = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                    throw new OperationCanceledException(cancellation);
                }
            }
            return await task;
        }

        public static async Task Wait(Task task, CancellationToken cancellation)
        {
            await Wait(task.ContinueWith(t => { t.GetAwaiter().GetResult(); return true; }, TaskScheduler.Default), cancellation);
        }
    }
}
