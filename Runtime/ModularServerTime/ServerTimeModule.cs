using BaseUnity.Core;
using BaseUnity.TimeGuard;
using UnityEngine;

namespace BaseUnity.ServerTime
{
    /// <summary>Corrects the Time Guard clock from your server at start and on every resume.</summary>
    public sealed class ServerTimeModule : ModuleInstaller
    {
        [Tooltip("HTTPS endpoint whose Date header is trusted (your API). Leave empty and set ServerTimeService.Source from code to use another source.")]
        public string endpoint = "";
        [Min(1)] public int timeoutSeconds = 10;
        [Tooltip("Minimum seconds between syncs on resume.")] [Min(0)] public float resyncSeconds = 300;
        private ServerTimeService service;
        private bool started;
        private float lastSync = float.NegativeInfinity;

        // After Time Guard (-90), before Wallet (-80).
        public override int Priority => -88;

        public override void Install(ModuleBootstrap bootstrap)
        {
            if (string.IsNullOrWhiteSpace(endpoint)) { Debug.LogWarning("ServerTimeModule has no endpoint; time stays device-based.", this); return; }
            service = new ServerTimeService(bootstrap.Services.Get<GuardedUtcClock>(), new HttpDateTimeSource(endpoint, timeoutSeconds));
            bootstrap.Services.Register(service);
        }

        public override void Tick(float deltaTime, float unscaledDeltaTime)
        {
            if (started || service == null) return;
            started = true;
            Sync();
        }

        public override void Focus(bool focused)
        {
            if (focused && service != null && UnityEngine.Time.realtimeSinceStartup - lastSync >= resyncSeconds) Sync();
        }

        private async void Sync()
        {
            lastSync = UnityEngine.Time.realtimeSinceStartup;
            if (!await service.SyncAsync() && service.LastError != null) Debug.LogWarning("Server time: " + service.LastError, this);
        }
    }
}
