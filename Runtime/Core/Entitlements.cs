namespace BaseUnity.Core
{
    /// <summary>
    /// Owned unlocks such as "remove_ads" or "vip". Registered by the purchasing module (or your own code) so other modules,
    /// for example ad placements, can react without depending on the store.
    /// </summary>
    public interface IEntitlements
    {
        bool HasEntitlement(string entitlement);
    }
}
