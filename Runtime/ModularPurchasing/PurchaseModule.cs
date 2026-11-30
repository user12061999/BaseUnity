using BaseUnity.Core;
using BaseUnity.EconomyModules;
using UnityEngine;

namespace BaseUnity.Purchasing
{
    public sealed class PurchaseModule : ModuleInstaller
    {
        public PurchaseCatalog catalog;
        public PurchaseProvider provider;
        [Tooltip("Required. Use a server verifier in release builds.")] public PurchaseVerifierProvider verifier;
        public bool initializeOnStart = true;
        private PurchaseService service;
        private bool started;

        // After Wallet (-80) and feature services (-60).
        public override int Priority => -50;

        public override void Install(ModuleBootstrap bootstrap)
        {
            if (!catalog) throw new System.InvalidOperationException("Assign a PurchaseCatalog to PurchaseModule");
            service = new PurchaseService(bootstrap.Services.Get<EconomyStore>(), catalog.Snapshot(),
                provider ? (System.Func<IPurchaseBackend>)provider.Create : null,
                verifier ? (System.Func<IPurchaseVerifier>)verifier.Create : null);
            bootstrap.Services.Register(service);
            if (!bootstrap.Services.TryGet(out IEntitlements _)) bootstrap.Services.Register<IEntitlements>(service);
        }

        public override void Tick(float deltaTime, float unscaledDeltaTime)
        {
            if (started || !initializeOnStart || service == null) return;
            started = true;
            Initialize();
        }

        public override void Focus(bool focused)
        {
            if (!focused || service == null) return;
            if (initializeOnStart && service.Status == PurchaseStatus.Failed) Initialize();
            else if (service.Status == PurchaseStatus.Ready && service.PendingCount > 0) _ = service.RetryPendingAsync();
        }

        private async void Initialize()
        {
            if (!await service.InitializeAsync() && service.LastError != null) Debug.LogWarning("IAP: " + service.LastError, this);
        }
    }
}
