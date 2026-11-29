using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace BaseUnity.Purchasing.Simulation
{
    /// <summary>Accepts only receipts made by <see cref="SimulatedPurchaseProvider"/>, and only in the Editor or development builds.</summary>
    [CreateAssetMenu(menuName = "BaseUnity/Simulation/Purchasing Verifier")]
    public sealed class SimulatedPurchaseVerifier : PurchaseVerifierProvider
    {
        public override IPurchaseVerifier Create()
        {
            if (!Application.isEditor && !Debug.isDebugBuild) throw new InvalidOperationException("Simulation is development-only");
            return new Verifier();
        }

        private sealed class Verifier : IPurchaseVerifier
        {
            public Task<bool> VerifyAsync(StorePurchase purchase, CancellationToken cancellation) =>
                Task.FromResult(purchase.receipt != null && purchase.receipt.StartsWith(SimulatedPurchaseProvider.ReceiptPrefix, StringComparison.Ordinal));
            public void Dispose() { }
        }
    }
}
