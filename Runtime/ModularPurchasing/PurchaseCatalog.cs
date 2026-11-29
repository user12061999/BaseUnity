using System;
using System.Linq;
using UnityEngine;

namespace BaseUnity.Purchasing
{
    [CreateAssetMenu(menuName = "BaseUnity/Purchasing/Catalog")]
    public sealed class PurchaseCatalog : ScriptableObject
    {
        public PurchaseProduct[] products = new PurchaseProduct[0];

        /// <summary>Validated deep copy; runtime edits to the asset cannot change what a purchase grants.</summary>
        public PurchaseProduct[] Snapshot()
        {
            var copy = (products ?? Array.Empty<PurchaseProduct>()).Select(p => p?.Copy() ?? throw new ArgumentException("Null product")).ToArray();
            foreach (var product in copy) product.Validate();
            if (copy.Select(p => p.id).Distinct().Count() != copy.Length) throw new ArgumentException("Duplicate product ID");
            return copy;
        }
    }
}
