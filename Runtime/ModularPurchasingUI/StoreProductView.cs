using System.Linq;
using BaseUnity.Core;
using BaseUnity.EconomyModules.UI;
using UnityEngine;
using UnityEngine.UI;

namespace BaseUnity.Purchasing.UI
{
    /// <summary>One IAP product card: store title and localized price, owned state and a Buy button.</summary>
    public sealed class StoreProductView : EconomyViewBase
    {
        public string productId = "coins_small";
        public Text titleLabel, priceLabel, ownedLabel;
        public Button buyButton;
        [Tooltip("Optional label on the Buy button. On older prefabs the child Text is used.")]
        public Text buyLabel;
        public string retryLabel = "Retry";
        private bool retryDisplayed;
        private string previousBuyLabel;
        [Tooltip("Shown while the store is busy with this or another order.")] public GameObject busyIndicator;
        private PurchaseService purchases;

        protected override bool Bind(ServiceRegistry services)
        {
            if (!services.TryGet(out purchases)) return false;
            purchases.Changed -= RefreshView;
            purchases.Changed += RefreshView;
            return true;
        }

        private void OnDestroy() { if (purchases != null) purchases.Changed -= RefreshView; }

        protected override void RefreshView()
        {
            if (purchases == null) return;
            var product = purchases.Catalog.FirstOrDefault(x => x.id == productId);
            var info = purchases.StoreProducts.FirstOrDefault(x => x.id == productId);
            bool owned = product != null && product.kind == ProductKind.NonConsumable && purchases.Owns(productId);
            if (titleLabel) titleLabel.text = product == null ? "Unknown product: " + productId : string.IsNullOrEmpty(info?.title) ? productId : info.title;
            if (priceLabel) priceLabel.text = owned ? "" : purchases.Status != PurchaseStatus.Ready ? "..." : info?.price ?? "-";
            if (ownedLabel) ownedLabel.text = owned ? "Owned" : "";
            bool retry = purchases.Status == PurchaseStatus.Failed;
            if (retry != retryDisplayed)
            {
                if (!buyLabel && buyButton) buyLabel = buyButton.GetComponentInChildren<Text>(true);
                if (buyLabel)
                {
                    if (retry) previousBuyLabel = buyLabel.text;
                    buyLabel.text = retry ? retryLabel : previousBuyLabel;
                }
                retryDisplayed = retry;
            }
            if (buyButton) buyButton.interactable = retry || purchases.CanBuy(productId);
            if (busyIndicator) busyIndicator.SetActive(purchases.IsBusy);
            if (message) message.text = purchases.LastError ?? "";
        }

        public async void Buy()
        {
            if (purchases == null) return;
            if (retryDisplayed || purchases.Status == PurchaseStatus.Failed)
            {
                await purchases.InitializeAsync();
                return;
            }
            if (!await purchases.BuyAsync(productId) && message) message.text = purchases.LastError ?? "Store not available";
        }
    }
}
