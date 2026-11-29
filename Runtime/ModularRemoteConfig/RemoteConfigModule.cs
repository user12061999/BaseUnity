using BaseUnity.Core;
using BaseUnity.Save;
using UnityEngine;

namespace BaseUnity.RemoteConfig
{
    /// <summary>Registers <see cref="RemoteConfigService"/>. Attach a source (for example remote-config-firebase) to fetch real values.</summary>
    public sealed class RemoteConfigModule : ModuleInstaller
    {
        public RemoteConfigDefaults defaults;
        public RemoteConfigActivation activation = RemoteConfigActivation.NextLaunch;
        public string saveSlot = "baseunity_remote_config";
        [Tooltip("Fetch once the source is attached and the bootstrap is ready.")] public bool fetchOnStart = true;
        private RemoteConfigService service;
        private bool started;

        // Before every feature that reads tuning values (Wallet -80).
        public override int Priority => -85;

        public override void Install(ModuleBootstrap bootstrap)
        {
            if (!defaults) throw new System.InvalidOperationException("Assign RemoteConfigDefaults to RemoteConfigModule");
            bootstrap.Services.TryGet(out ISaveStore saves);
            service = new RemoteConfigService(defaults.values, saves, saveSlot, activation);
            bootstrap.Services.Register(service);
        }

        public override void Tick(float deltaTime, float unscaledDeltaTime)
        {
            if (started || !fetchOnStart || service?.Source == null) return;
            started = true;
            Fetch();
        }

        private async void Fetch()
        {
            if (!await service.FetchAsync() && service.LastError != null) Debug.LogWarning("Remote config: " + service.LastError, this);
        }
    }
}
