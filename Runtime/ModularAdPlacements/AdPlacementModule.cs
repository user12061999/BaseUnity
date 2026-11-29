using System;
using System.Threading.Tasks;
using BaseUnity.Core;
using BaseUnity.Features;
using BaseUnity.Save;
using UnityEngine;

namespace BaseUnity.AdPlacements
{
    /// <summary>Shows interstitials through AdsService only when <see cref="InterstitialPolicy"/> allows it.</summary>
    public sealed class AdPlacementService
    {
        private readonly AdsService ads;
        public InterstitialPolicy Policy { get; }
        public event Action<string, AdResult> Shown;

        public AdPlacementService(AdsService ads, InterstitialPolicy policy)
        {
            this.ads = ads ?? throw new ArgumentNullException(nameof(ads));
            Policy = policy ?? throw new ArgumentNullException(nameof(policy));
            Policy.AddSuppression(() => ads.NoAds);
        }

        /// <summary>Call at a natural break (result screen). Counts the completion, then shows an ad if the rules allow.</summary>
        public async Task<AdResult> OnLevelCompletedAsync(string placement = "level_end")
        {
            Policy.RecordCompletion();
            return await ShowIfAllowedAsync(placement);
        }

        public async Task<AdResult> ShowIfAllowedAsync(string placement)
        {
            if (Policy.Evaluate() != InterstitialDecision.Allowed) return AdResult.Cooldown;
            if (!ads.IsReady(AdFormat.Interstitial)) { _ = ads.LoadAsync(AdFormat.Interstitial); return AdResult.Unavailable; }
            var result = await ads.ShowAsync(AdFormat.Interstitial);
            if (result == AdResult.Closed || result == AdResult.Rewarded) Policy.RecordInterstitialShown();
            Shown?.Invoke(placement, result);
            return result;
        }

        /// <summary>Shows a rewarded ad and starts the quiet period after it. True only when the reward was earned.</summary>
        public async Task<bool> ShowRewardedAsync(string placement)
        {
            var result = await ads.ShowAsync(AdFormat.Rewarded);
            if (result == AdResult.Rewarded || result == AdResult.Closed) Policy.RecordRewardedShown();
            Shown?.Invoke(placement, result);
            return result == AdResult.Rewarded;
        }
    }

    public sealed class AdPlacementModule : ModuleInstaller
    {
        public InterstitialRules rules = new InterstitialRules();
        public string saveSlot = "baseunity_ad_policy";
        [Tooltip("Entitlement that turns interstitials off, checked through IEntitlements (purchasing module).")] public string removeAdsEntitlement = "remove_ads";
        // After Ads (-40).
        public override int Priority => -35;

        public override void Install(ModuleBootstrap bootstrap)
        {
            bootstrap.Services.TryGet(out ISaveStore saves);
            var utc = UtcClock.Resolve(bootstrap.Services) ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var policy = new InterstitialPolicy(rules, () => UnityEngine.Time.realtimeSinceStartupAsDouble, utc, saves, saveSlot);
            if (!string.IsNullOrEmpty(removeAdsEntitlement) && bootstrap.Services.TryGet(out IEntitlements entitlements))
                policy.AddSuppression(() => entitlements.HasEntitlement(removeAdsEntitlement));
            bootstrap.Services.Register(policy);
            bootstrap.Services.Register(new AdPlacementService(bootstrap.Services.Get<AdsService>(), policy));
        }
    }
}
