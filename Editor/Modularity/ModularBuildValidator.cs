using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
namespace BaseUnity.Modularity
{
    public sealed class ModuleValidationIssue
    {
        public readonly bool error;
        public readonly string message;
        public readonly UnityEngine.Object context;
        public ModuleValidationIssue(bool error, string message, UnityEngine.Object context = null) { this.error = error; this.message = message; this.context = context; }
    }

    /// <summary>
    /// Reflection-only, read-only validation of bootstrap roots in the build scenes. Never initializes a native SDK.
    /// Modules are matched by full type name, so this editor assembly needs no reference to any runtime module.
    /// </summary>
    public static class ModularBuildValidator
    {
        private delegate void Add(bool error, string message, UnityEngine.Object context);

        private sealed class Context
        {
            public Component[] components;
            public BuildTarget target;
            public bool development;
            public Add add;
            public void Require(Component owner, string type) => ModularBuildValidator.Require(components, owner, type, add);
            public bool Has(Component owner, string type) => components.Any(c => c.gameObject == owner.gameObject && Kind(c, type) && (!(c is Behaviour b) || b.enabled));
        }

        // ---- Reflection helpers ----------------------------------------------------------------------------------------

        private static object Get(object target, string field)
        {
            if (target == null) return null;
            var t = target.GetType();
            return t.GetField(field)?.GetValue(target) ?? t.GetProperty(field)?.GetValue(target, null);
        }

        private static bool Kind(object value, string name)
        {
            for (var t = value?.GetType(); t != null; t = t.BaseType) if (t.FullName == name) return true;
            return false;
        }

        private static bool Id(object value) => value is string id && !string.IsNullOrWhiteSpace(id) && id.Length <= 64 && id.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-');
        private static object[] Items(object value) => value is IEnumerable list ? list.Cast<object>().ToArray() : new object[0];
        private static bool Assigned(object value) => value is UnityEngine.Object o && o;

        /// <summary>Calls the config's own Validate() and reports its message.</summary>
        private static void ValidateConfig(UnityEngine.Object config, string method, Component owner, Add add)
        {
            try { config.GetType().GetMethod(method).Invoke(config, null); }
            catch (Exception error) { add(true, error.InnerException?.Message ?? error.Message, owner); }
        }

        // ---- Entry points ----------------------------------------------------------------------------------------------

        public static List<ModuleValidationIssue> ValidateRoots(GameObject[] roots, BuildTarget target, bool? development = null)
        {
            var issues = new List<ModuleValidationIssue>();
            var ctx = new Context
            {
                components = roots.SelectMany(r => r.GetComponentsInChildren<Component>(true)).Where(c => c).ToArray(),
                target = target,
                development = development ?? EditorUserBuildSettings.development,
                add = (error, message, context) => issues.Add(new ModuleValidationIssue(error, message, context))
            };

            foreach (var tr in roots.SelectMany(r => r.GetComponentsInChildren<Transform>(true)))
                if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(tr.gameObject) > 0) ctx.add(true, "Missing script: " + tr.name, tr);
            var bootstraps = ctx.components.Where(c => Kind(c, "BaseUnity.Core.ModuleBootstrap")).ToArray();
            if (bootstraps.Length > 1) ctx.add(true, "Multiple ModuleBootstrap roots in the same scene", bootstraps[0]);

            foreach (var component in ctx.components)
            {
                string name = component.GetType().FullName;
                bool installer = Kind(component, "BaseUnity.Core.ModuleInstaller");
                if (installer && component is Behaviour disabled && !disabled.enabled) continue;
                if (installer && !component.GetComponents<Component>().Any(c => Kind(c, "BaseUnity.Core.ModuleBootstrap")))
                    ctx.add(true, "Installer must share its root with ModuleBootstrap: " + name, component);
                if (Kind(component, "BaseUnity.Core.ModuleBootstrap") && component.transform.parent) ctx.add(true, "ModuleBootstrap must be a scene root", component);
                MissingReferences(component, name, ctx.add);
                if (name.StartsWith("BaseUnity.EconomyModules.UI.", StringComparison.Ordinal)) EconomyView(component, name, ctx.add);
                if (Validators.TryGetValue(name, out var validate)) validate(component, ctx);
                if (IsSdkIntegration(name)) ValidateIntegration(component, ctx.target, ctx.development, ctx.add);
            }
            return issues;
        }

        public static List<ModuleValidationIssue> ValidateBuildScenes(BuildTarget target, bool? development = null)
        {
            var issues = new List<ModuleValidationIssue>();
            foreach (var scene in EditorBuildSettings.scenes.Where(s => s.enabled))
            {
                if (!File.Exists(scene.path)) { issues.Add(new ModuleValidationIssue(true, "Build scene does not exist: " + scene.path)); continue; }
                var preview = EditorSceneManager.OpenPreviewScene(scene.path);
                try { issues.AddRange(ValidateRoots(preview.GetRootGameObjects(), target, development).Select(i => new ModuleValidationIssue(i.error, scene.path + ": " + i.message))); }
                finally { EditorSceneManager.ClosePreviewScene(preview); }
            }
            return issues;
        }

        [MenuItem("Tools/BaseUnity/Validate Modular Build")]
        public static void ValidateMenu()
        {
            var issues = ValidateBuildScenes(EditorUserBuildSettings.activeBuildTarget);
            foreach (var i in issues)
                if (i.error) Debug.LogError(i.message);
                else Debug.LogWarning(i.message);
            if (issues.Count == 0) Debug.Log("BaseUnity modular configuration: no issues found");
        }

        // ---- Generic checks --------------------------------------------------------------------------------------------

        private static void MissingReferences(Component component, string name, Add add)
        {
            using (var serialized = new SerializedObject(component))
            {
                var property = serialized.GetIterator();
                while (property.NextVisible(true))
                    if (property.propertyType == SerializedPropertyType.ObjectReference && property.objectReferenceValue == null && property.objectReferenceInstanceIDValue != 0)
                        add(true, "Missing reference: " + name + "." + property.propertyPath, component);
            }
        }

        private static void EconomyView(Component component, string name, Add add)
        {
            string button = name.EndsWith("ShopItemView", StringComparison.Ordinal) ? "buyButton"
                : name.EndsWith("DailyRewardView", StringComparison.Ordinal) || name.EndsWith("QuestItemView", StringComparison.Ordinal) || name.EndsWith("AchievementItemView", StringComparison.Ordinal) ? "claimButton"
                : null;
            if (button != null && !Assigned(Get(component, button))) add(true, "UI view missing button: " + name + "." + button, component);
        }

        private static void Require(Component[] all, Component owner, string type, Add add)
        {
            if (!all.Any(c => c.gameObject == owner.gameObject && Kind(c, type) && (!(c is Behaviour b) || b.enabled)))
                add(true, owner.GetType().Name + " requires enabled " + type + " on the same bootstrap", owner);
        }

        private static void Rewards(object value, Component context, Add add, bool empty)
        {
            var rewards = Items(value);
            if (value == null || (!empty && rewards.Length == 0)) add(true, "Empty reward definition", context);
            foreach (var reward in rewards)
                if (reward == null || !Id(Get(reward, "id")) || Convert.ToInt64(Get(reward, "amount")) <= 0 || Convert.ToInt32(Get(reward, "kind")) < 0 || Convert.ToInt32(Get(reward, "kind")) > 1)
                    add(true, "Invalid reward ID/amount/kind", context);
        }

        // ---- Per-module checks -----------------------------------------------------------------------------------------

        private static readonly Dictionary<string, Action<Component, Context>> Validators = new Dictionary<string, Action<Component, Context>>
        {
            ["BaseUnity.Flow.GameFlowModule"] = GameFlow,
            ["BaseUnity.FlowUI.GameFlowView"] = (c, ctx) =>
            {
                foreach (string field in new[] { "home", "ingame", "loading", "pause", "win", "lose" })
                    if (!Assigned(Get(c, field))) ctx.add(true, "GameFlowView missing panel: " + field, c);
            },
            ["BaseUnity.EconomyModules.WalletModule"] = (c, ctx) =>
            {
                string slot = Get(c, "saveSlot") as string;
                if (!System.Text.RegularExpressions.Regex.IsMatch(slot ?? "", @"\A[a-zA-Z0-9_-]{1,64}\z")) ctx.add(true, "Wallet save slot is invalid", c);
                ctx.Require(c, "BaseUnity.Save.SaveModule");
            },
            ["BaseUnity.Localization.LocalizationModule"] = Localization,
            ["BaseUnity.FlowEconomy.FlowEconomyModule"] = (c, ctx) =>
            {
                var config = Get(c, "config");
                if (!Assigned(config)) ctx.add(true, "Assign FlowRewardConfig", c);
                else { Rewards(Get(config, "winRewards"), c, ctx.add, true); Rewards(Get(config, "loseRewards"), c, ctx.add, true); }
                ctx.Require(c, "BaseUnity.EconomyModules.WalletModule");
                ctx.Require(c, "BaseUnity.Flow.GameFlowModule");
            },
            ["BaseUnity.EconomyModules.ShopModule"] = Catalog,
            ["BaseUnity.EconomyModules.QuestModule"] = Catalog,
            ["BaseUnity.EconomyModules.AchievementModule"] = Catalog,
            ["BaseUnity.EconomyModules.DailyRewardModule"] = (c, ctx) =>
            {
                var schedule = Get(c, "schedule");
                if (!Assigned(schedule)) ctx.add(true, "Assign DailyRewardSchedule", c);
                else
                {
                    var days = Items(Get(schedule, "days"));
                    if (!Id(Get(schedule, "id")) || Convert.ToInt32(Get(schedule, "cooldownSeconds")) < 1 || days.Length == 0) ctx.add(true, "Invalid daily schedule ID/cooldown/days", c);
                    foreach (var d in days) Rewards(Get(d, "rewards"), c, ctx.add, false);
                }
                ctx.Require(c, "BaseUnity.EconomyModules.WalletModule");
            },
            ["BaseUnity.Energy.EnergyModule"] = ConfigWithWallet,
            ["BaseUnity.Progression.PlayerProgressionModule"] = ConfigWithWallet,
            ["BaseUnity.ProgressionEvents.ProgressionEventsModule"] = (c, ctx) =>
            {
                ctx.Require(c, "BaseUnity.Progression.PlayerProgressionModule");
                if (Convert.ToInt64(Get(c, "experiencePerWin")) < 0 || Convert.ToInt64(Get(c, "experiencePerLoss")) < 0) ctx.add(true, "Progression event XP cannot be negative", c);
            },
            ["BaseUnity.Levels.LevelCatalogModule"] = (c, ctx) =>
            {
                ctx.Require(c, "BaseUnity.FlowEconomy.FlowEconomyModule");
                var catalog = Get(c, "catalog") as UnityEngine.Object;
                if (!catalog) ctx.add(true, "Assign LevelCatalog", c);
                else ValidateConfig(catalog, "Validate", c, ctx.add);
            },
            ["BaseUnity.Demo.PlayableDemoController"] = PlayableDemo,
            ["BaseUnity.IntegrationModules.AdsModule"] = (c, ctx) => ctx.Require(c, "BaseUnity.IntegrationModules.ConsentModule"),

            // v0.28 modules
            ["BaseUnity.TimeGuard.TimeGuardModule"] = (c, ctx) => ctx.Require(c, "BaseUnity.Save.SaveModule"),
            ["BaseUnity.ServerTime.ServerTimeModule"] = (c, ctx) =>
            {
                ctx.Require(c, "BaseUnity.TimeGuard.TimeGuardModule");
                string endpoint = Get(c, "endpoint") as string;
                if (string.IsNullOrWhiteSpace(endpoint)) ctx.add(false, "ServerTimeModule has no endpoint; time stays device-based", c);
                else if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) ctx.add(true, "Server time endpoint must be an absolute https:// URL", c);
            },
            ["BaseUnity.Purchasing.PurchaseModule"] = Purchasing,
            ["BaseUnity.RemoteConfig.RemoteConfigModule"] = (c, ctx) =>
            {
                var defaults = Get(c, "defaults");
                if (!Assigned(defaults)) { ctx.add(true, "Assign RemoteConfigDefaults", c); return; }
                var seen = new HashSet<string>();
                foreach (var value in Items(Get(defaults, "values")))
                {
                    string key = Get(value, "key") as string;
                    if (string.IsNullOrWhiteSpace(key) || key.Length > 128 || !seen.Add(key)) ctx.add(true, "Remote config defaults contain an empty, long or duplicate key", c);
                }
            },
            ["BaseUnity.AdPlacements.AdPlacementModule"] = (c, ctx) =>
            {
                ctx.Require(c, "BaseUnity.IntegrationModules.AdsModule");
                var rules = Get(c, "rules");
                if (rules == null) ctx.add(true, "Ad placement rules are missing", c);
                else try { rules.GetType().GetMethod("Validate").Invoke(rules, null); }
                    catch (Exception error) { ctx.add(true, error.InnerException?.Message ?? error.Message, c); }
            },
            ["BaseUnity.RatePrompt.RatePromptModule"] = (c, ctx) =>
            {
                ctx.Require(c, "BaseUnity.Save.SaveModule");
                var rules = Get(c, "rules");
                if (rules != null && Convert.ToBoolean(Get(rules, "usePrePrompt")) && !ctx.Has(c, "BaseUnity.Popups.PopupModule"))
                    ctx.add(true, "RatePromptModule pre-prompt needs PopupModule on the same bootstrap", c);
            },
            ["BaseUnity.Analytics.AnalyticsGameFlowModule"] = (c, ctx) =>
            {
                ctx.Require(c, "BaseUnity.Analytics.AnalyticsModule");
                ctx.Require(c, "BaseUnity.Flow.GameFlowModule");
            },
            ["BaseUnity.IntegrationModules.FirebaseBridgesModule"] = (c, ctx) => ctx.Require(c, "BaseUnity.IntegrationModules.FirebaseModule"),
        };

        private static void GameFlow(Component c, Context ctx)
        {
            if (Convert.ToInt32(Get(c, "levelCount")) < 1) ctx.add(true, "GameFlow levelCount must be positive", c);
            foreach (string field in new[] { "homeScene", "ingameScene" })
            {
                string scene = Get(c, field) as string;
                if (string.IsNullOrWhiteSpace(scene)) continue;
                if (!EditorBuildSettings.scenes.Any(s => s.enabled && (s.path == scene || Path.GetFileNameWithoutExtension(s.path) == scene)))
                    ctx.add(true, "GameFlow scene is not enabled in Build Settings: " + scene, c);
            }
        }

        private static void Localization(Component c, Context ctx)
        {
            string lang = Get(c, "defaultLanguage") as string;
            if (lang != "en" && lang != "vi") ctx.add(true, "Localization default language must be en or vi", c);
            var seen = new HashSet<string>();
            foreach (var e in Items(Get(Get(c, "table"), "entries")))
                if (e == null || string.IsNullOrWhiteSpace(Get(e, "key") as string) || !seen.Add(Get(e, "key") as string)
                    || string.IsNullOrEmpty(Get(e, "english") as string) || string.IsNullOrEmpty(Get(e, "vietnamese") as string))
                    ctx.add(true, "Localization table contains duplicate/empty entries", c);
            ctx.Require(c, "BaseUnity.Save.SaveModule");
        }

        private static void Catalog(Component c, Context ctx)
        {
            string name = c.GetType().FullName;
            var catalog = Get(c, "catalog");
            if (!Assigned(catalog)) ctx.add(true, "Assign catalog: " + name, c);
            else
            {
                bool shop = name.EndsWith("ShopModule", StringComparison.Ordinal);
                var seen = new HashSet<string>();
                foreach (var d in Items(Get(catalog, shop ? "offers" : "objectives")))
                {
                    if (d == null || !Id(Get(d, "id")) || !seen.Add(Get(d, "id") as string)) { ctx.add(true, "Duplicate/invalid catalog ID: " + name, c); continue; }
                    Rewards(Get(d, "rewards"), c, ctx.add, false);
                    if (shop)
                    {
                        if (!Id(Get(d, "currency")) || Convert.ToInt64(Get(d, "price")) < 0 || Convert.ToInt32(Get(d, "purchaseLimit")) < 0) ctx.add(true, "Invalid shop price/currency/limit", c);
                    }
                    else if (!Id(Get(d, "eventId")) || Convert.ToInt64(Get(d, "target")) <= 0 || (name.EndsWith("AchievementModule", StringComparison.Ordinal) && Convert.ToBoolean(Get(d, "dailyReset"))))
                        ctx.add(true, "Invalid objective event/target/reset", c);
                }
            }
            ctx.Require(c, "BaseUnity.EconomyModules.WalletModule");
        }

        private static void ConfigWithWallet(Component c, Context ctx)
        {
            var config = Get(c, "config") as UnityEngine.Object;
            if (!config) ctx.add(true, "Assign module config: " + c.GetType().FullName, c);
            else ValidateConfig(config, "Validate", c, ctx.add);
            ctx.Require(c, "BaseUnity.EconomyModules.WalletModule");
        }

        private static void PlayableDemo(Component c, Context ctx)
        {
            var config = Get(c, "config") as UnityEngine.Object;
            if (!config) ctx.add(true, "Assign PlayableDemoConfig", c);
            else ValidateConfig(config, "Validate", c, ctx.add);
            var gameplay = Get(c, "gameplay") as Component;
            if (!gameplay || Kind(gameplay, "BaseUnity.Demo.TapTargetGameplay"))
                foreach (string field in new[] { "board", "target" })
                    if (!Assigned(Get(gameplay ? gameplay : c, field))) ctx.add(true, "Tap gameplay missing " + field, c);
            var hud = Get(c, "hud") as Component;
            foreach (string field in hud ? new[] { "levelLabel", "progressLabel", "timerLabel", "countdownLabel" } : new[] { "scoreLabel", "timeLabel" })
                if (!Assigned(Get(hud ? hud : c, field))) ctx.add(true, "Gameplay HUD missing " + field, c);
            foreach (string dependency in new[] { "BaseUnity.Energy.EnergyModule", "BaseUnity.Progression.PlayerProgressionModule", "BaseUnity.ProgressionEvents.ProgressionEventsModule", "BaseUnity.FlowEconomy.FlowEconomyModule" })
                ctx.Require(c, dependency);
            var energyModule = ctx.components.FirstOrDefault(x => x.gameObject == c.gameObject && x.GetType().FullName == "BaseUnity.Energy.EnergyModule");
            var energyConfig = Get(energyModule, "config");
            if (energyConfig == null) return;
            int capacity = Convert.ToInt32(Get(energyConfig, "capacity"));
            var levels = ctx.components.OfType<Behaviour>().FirstOrDefault(x => x.enabled && x.gameObject == c.gameObject && x.GetType().FullName == "BaseUnity.Levels.LevelCatalogModule");
            if (levels)
            {
                foreach (var level in Items(Get(Get(levels, "catalog"), "levels")))
                    if (Convert.ToInt32(Get(level, "energyCost")) > capacity)
                        ctx.add(true, "Level energy cost exceeds capacity: " + Get(level, "id"), c);
            }
            else if (config && Convert.ToInt32(Get(config, "energyPerRun")) > capacity)
                ctx.add(true, "Demo run energy cost exceeds energy capacity", c);
        }

        private static void Purchasing(Component c, Context ctx)
        {
            ctx.Require(c, "BaseUnity.EconomyModules.WalletModule");
            var catalog = Get(c, "catalog") as UnityEngine.Object;
            if (!catalog) ctx.add(true, "Assign PurchaseCatalog", c);
            else ValidateConfig(catalog, "Snapshot", c, ctx.add);
            var provider = Get(c, "provider") as UnityEngine.Object;
            var verifier = Get(c, "verifier") as UnityEngine.Object;
            if (!provider) ctx.add(true, "Assign a purchase provider (store adapter or simulation)", c);
            if (!verifier) ctx.add(true, "Assign a purchase verifier; purchases are never granted without one", c);
            foreach (var item in new[] { provider, verifier })
                if (item && item.GetType().FullName.Contains("Simulated")) ctx.add(!ctx.development, "Simulation provider is development-only: " + item.GetType().FullName, c);
        }

        // ---- SDK integrations (Ads, Consent, Firebase) -----------------------------------------------------------------

        private static readonly HashSet<string> SdkIntegrationModules = new HashSet<string>
        {
            "BaseUnity.IntegrationModules.AdsModule", "BaseUnity.IntegrationModules.ConsentModule", "BaseUnity.IntegrationModules.FirebaseModule"
        };

        /// <summary>Modules that carry SDK settings and a provider asset. Bridges in the same namespace are not.</summary>
        private static bool IsSdkIntegration(string name) =>
            SdkIntegrationModules.Contains(name)
            || (name.StartsWith("BaseUnity.IntegrationModules.", StringComparison.Ordinal) && name.EndsWith("Module", StringComparison.Ordinal) && !name.EndsWith("BridgesModule", StringComparison.Ordinal));

        private static void ValidateIntegration(Component component, BuildTarget target, bool development, Add add)
        {
            var settings = Get(component, "settings");
            if (settings == null) { add(true, "Missing integration settings", component); return; }
            if (!Convert.ToBoolean(Get(settings, "enabled"))) return;
            string module = component.GetType().Name;
            if (module == "AdsModule" && !Convert.ToBoolean(Get(settings, "banner")) && !Convert.ToBoolean(Get(settings, "interstitial")) && !Convert.ToBoolean(Get(settings, "rewarded"))) return;
            if (module == "FirebaseModule" && !Convert.ToBoolean(Get(settings, "analytics")) && !Convert.ToBoolean(Get(settings, "crashlytics")) && !Convert.ToBoolean(Get(settings, "remoteConfig"))) return;

            var provider = Get(component, "provider") as UnityEngine.Object;
            if (!provider) { add(true, "Assign integration provider: " + module, component); return; }
            string type = provider.GetType().FullName;
            if (type.Contains("Simulated")) { add(!development, "Simulation provider is development-only: " + type, component); return; }

            string sdk = type == "BaseUnity.Integrations.AdMobProvider" ? "GoogleMobileAds.Api.MobileAds"
                : type == "BaseUnity.Integrations.AppLovinMaxProvider" ? "MaxSdk"
                : type == "BaseUnity.Integrations.GoogleUmpProvider" ? "GoogleMobileAds.Ump.Api.ConsentInformation"
                : type == "BaseUnity.Integrations.FirebaseSdkProvider" ? "Firebase.FirebaseApp"
                : null;
            if (sdk != null && !AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetType(sdk) != null)) add(true, "SDK missing: " + sdk, component);

            bool mobile = target == BuildTarget.Android || target == BuildTarget.iOS;
            bool ios = target == BuildTarget.iOS;
            if (type.EndsWith("FirebaseSdkProvider", StringComparison.Ordinal)) FirebaseFiles(component, target, add);
            if ((type.EndsWith("AdMobProvider", StringComparison.Ordinal) || type.EndsWith("GoogleUmpProvider", StringComparison.Ordinal)) && mobile) AdMobSettings(component, settings, ios, add);
            if (type.EndsWith("AppLovinMaxProvider", StringComparison.Ordinal) && mobile) MaxSettings(component, settings, add);
            if (module == "AdsModule" && mobile) AdUnits(component, settings, type, ios, add);
        }

        private static void FirebaseFiles(Component component, BuildTarget target, Add add)
        {
            string pattern = target == BuildTarget.iOS ? "GoogleService-Info.plist" : "google-services.json";
            if (AssetDatabase.FindAssets(Path.GetFileNameWithoutExtension(pattern)).Select(AssetDatabase.GUIDToAssetPath).All(p => Path.GetFileName(p) != pattern))
                add(true, "Firebase app configuration missing: " + pattern, component);
            if (target == BuildTarget.Android && !Directory.GetFiles(Application.dataPath, "AndroidManifest.xml", SearchOption.AllDirectories).Any(p => File.ReadAllText(p).Contains("firebase_analytics_collection_enabled")))
                add(false, "Verify Firebase automatic collection is disabled by the adapter's Android library manifest", component);
        }

        private static void AdMobSettings(Component component, object settings, bool ios, Add add)
        {
            string field = ios ? "adMobIOSAppId" : "adMobAndroidAppId";
            var assets = AssetDatabase.FindAssets("t:GoogleMobileAdsSettings").Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadMainAssetAtPath).Where(o => o).ToArray();
            if (assets.Length == 0) add(true, "Configure an official GoogleMobileAdsSettings asset and AdMob App ID for ads/UMP", component);
            foreach (var asset in assets)
                using (var data = new SerializedObject(asset))
                {
                    string actual = data.FindProperty(field)?.stringValue;
                    if (string.IsNullOrWhiteSpace(actual)) add(true, "Official Google Mobile Ads App ID is empty", component);
                    else if (component.GetType().Name == "AdsModule" && actual != (Get(settings, ios ? "iosAppId" : "androidAppId") as string))
                        add(true, "Module App ID differs from official Google Mobile Ads settings", component);
                }
        }

        private static void MaxSettings(Component component, object settings, Add add)
        {
            var assets = AssetDatabase.FindAssets("t:AppLovinSettings").Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadMainAssetAtPath).Where(o => o).ToArray();
            if (assets.Length == 0) add(true, "Configure the official AppLovinSettings asset and MAX SDK key", component);
            foreach (var asset in assets)
                using (var data = new SerializedObject(asset))
                {
                    string actual = data.FindProperty("sdkKey")?.stringValue;
                    if (string.IsNullOrWhiteSpace(actual) || actual != (Get(settings, "maxSdkKey") as string))
                        add(true, "Module MAX key is empty or differs from official AppLovin settings", component);
                }
        }

        private static void AdUnits(Component component, object settings, string type, bool ios, Add add)
        {
            bool max = type.EndsWith("AppLovinMaxProvider", StringComparison.Ordinal);
            bool admob = type.EndsWith("AdMobProvider", StringComparison.Ordinal);
            if (max && Convert.ToInt32(Get(settings, "network")) != 1) add(true, "Select AppLovinMax network for MAX provider", component);
            if (admob && Convert.ToInt32(Get(settings, "network")) != 0) add(true, "Select AdMob network for AdMob provider", component);
            if (admob && string.IsNullOrWhiteSpace(Get(settings, ios ? "iosAppId" : "androidAppId") as string)) add(true, "Ads App ID is missing; configure the official SDK settings too", component);
            if (max && string.IsNullOrWhiteSpace(Get(settings, "maxSdkKey") as string)) add(true, "MAX SDK key is missing; configure official MAX settings too", component);
            if (!Convert.ToBoolean(Get(settings, "testMode")))
                foreach (string format in new[] { "Banner", "Interstitial", "Rewarded" })
                    if (Convert.ToBoolean(Get(settings, format.ToLowerInvariant())) && string.IsNullOrWhiteSpace(Get(settings, (ios ? "ios" : "android") + format) as string))
                        add(true, "Ad unit ID missing: " + format, component);
        }
    }

    public sealed class ModularBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => -900;

        public void OnPreprocessBuild(BuildReport report)
        {
            var issues = ModularBuildValidator.ValidateBuildScenes(report.summary.platform, (report.summary.options & BuildOptions.Development) != 0);
            foreach (var i in issues.Where(i => !i.error)) Debug.LogWarning(i.message);
            var errors = issues.Where(i => i.error).ToArray();
            if (errors.Length > 0) throw new BuildFailedException(string.Join("\n", errors.Select(i => i.message)));
        }
    }
}
