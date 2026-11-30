using BaseUnity.Core;
using UnityEngine;
using UnityEngine.UI;

namespace BaseUnity.Purchasing.UI
{
    /// <summary>Restore button (required on iOS for non-consumables) and pending-order retry.</summary>
    public sealed class RestorePurchasesView : MonoBehaviour
    {
        public Button restoreButton;
        public Text message;
        private PurchaseService purchases;

        private void Update()
        {
            if (purchases == null)
            {
                var root = ModuleBootstrap.Instance;
                if (!root || !root.IsReady || !root.Services.TryGet(out purchases)) return;
            }
            if (restoreButton) restoreButton.interactable = !purchases.IsBusy &&
                (purchases.Status == PurchaseStatus.Ready || purchases.Status == PurchaseStatus.Failed);
        }

        public async void Restore()
        {
            if (purchases == null) return;
            bool ok = await purchases.RestoreAsync();
            if (message) message.text = ok ? "Purchases restored" : purchases.LastError ?? "Restore failed";
        }
    }
}
