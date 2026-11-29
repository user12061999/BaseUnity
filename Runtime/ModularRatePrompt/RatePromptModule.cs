using BaseUnity.Core;
using BaseUnity.Popups;
using BaseUnity.Save;
using UnityEngine;

namespace BaseUnity.RatePrompt
{
    public sealed class RatePromptModule : ModuleInstaller
    {
        public RatePromptRules rules = new RatePromptRules();
        [Tooltip("Empty uses market://details?id=<bundle id>.")] public string androidStoreUrl = "";
        [Tooltip("Used when the native iOS review sheet is unavailable, e.g. https://apps.apple.com/app/id<number>?action=write-review")] public string iosStoreUrl = "";
        public string saveSlot = "baseunity_rate_prompt";
        // After Save, Time Guard and Popups.
        public override int Priority => -20;

        public override void Install(ModuleBootstrap bootstrap)
        {
            bootstrap.Services.TryGet(out PopupQueue popups);
            var service = new RatePromptService(rules, bootstrap.Services.Get<ISaveStore>(), new DefaultReviewProvider(androidStoreUrl, iosStoreUrl),
                popups, UtcClock.Resolve(bootstrap.Services), saveSlot);
            service.RecordSession();
            bootstrap.Services.Register(service);
        }
    }
}
