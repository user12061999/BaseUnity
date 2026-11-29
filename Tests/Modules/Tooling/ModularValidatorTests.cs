using System.Linq;
using BaseUnity.Core;
using BaseUnity.EconomyModules;
using BaseUnity.IntegrationModules;
using BaseUnity.Modularity;
using BaseUnity.Purchasing;
using BaseUnity.Save;
using BaseUnity.ServerTime;
using BaseUnity.TimeGuard;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace BaseUnity.ModuleTests.Tooling
{
    public sealed class ModularValidatorTests
    {
        private GameObject root;

        [SetUp] public void SetUp()
        {
            root = new GameObject("Bootstrap");
            root.AddComponent<ModuleBootstrap>();
            root.AddComponent<SaveModule>();
        }

        [TearDown] public void TearDown() => Object.DestroyImmediate(root);

        private string[] Errors(bool development = false) =>
            ModularBuildValidator.ValidateRoots(new[] { root }, BuildTarget.Android, development).Where(i => i.error).Select(i => i.message).ToArray();

        [Test] public void PurchaseModuleNeedsCatalogProviderVerifierAndWallet()
        {
            root.AddComponent<PurchaseModule>();
            var errors = Errors();
            Assert.That(errors, Has.Some.Contains("Assign PurchaseCatalog"));
            Assert.That(errors, Has.Some.Contains("purchase verifier"));
            Assert.That(errors, Has.Some.Contains("WalletModule"));
        }

        [Test] public void InvalidPurchaseCatalogIsReported()
        {
            root.AddComponent<WalletModule>();
            var module = root.AddComponent<PurchaseModule>();
            module.catalog = ScriptableObject.CreateInstance<PurchaseCatalog>();
            module.catalog.products = new[] { new PurchaseProduct { id = "a" }, new PurchaseProduct { id = "a" } };
            try { Assert.That(Errors(), Has.Some.Contains("Duplicate product ID")); }
            finally { Object.DestroyImmediate(module.catalog); }
        }

        [Test] public void BridgeModuleIsNotTreatedAsSdkIntegration()
        {
            var firebase = root.AddComponent<FirebaseModule>();
            firebase.settings.enabled = false;
            root.AddComponent<FirebaseBridgesModule>();
            var errors = Errors();
            Assert.That(errors, Has.None.Contains("Missing integration settings"), string.Join("\n", errors));
            Assert.That(errors, Has.None.Contains("FirebaseBridgesModule"));
        }

        [Test] public void ServerTimeNeedsTimeGuardAndHttps()
        {
            var server = root.AddComponent<ServerTimeModule>();
            server.endpoint = "http://example.com";
            var errors = Errors();
            Assert.That(errors, Has.Some.Contains("TimeGuardModule"));
            Assert.That(errors, Has.Some.Contains("https://"));
            root.AddComponent<TimeGuardModule>();
            server.endpoint = "https://example.com";
            Assert.IsEmpty(Errors());
        }
    }
}
