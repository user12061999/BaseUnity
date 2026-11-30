using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BaseUnity.Analytics;
using BaseUnity.Core;
using BaseUnity.Features;
using BaseUnity.RemoteConfig;

namespace BaseUnity.IntegrationModules
{
    /// <summary>Forwards AnalyticsService events to Firebase Analytics.</summary>
    public sealed class FirebaseAnalyticsSink : IAnalyticsSink
    {
        private readonly FirebaseService firebase;
        public FirebaseAnalyticsSink(FirebaseService firebase) { this.firebase = firebase ?? throw new ArgumentNullException(nameof(firebase)); }
        public void Log(string name, IReadOnlyDictionary<string, string> parameters) => firebase.LogEventWhenReady(name, parameters);
        public void SetUserProperty(string name, string value) => firebase.SetUserPropertyWhenReady(name, value);
    }

    /// <summary>Reads RemoteConfigService keys from Firebase Remote Config.</summary>
    public sealed class FirebaseRemoteConfigSource : IRemoteConfigSource
    {
        private readonly FirebaseService firebase;
        public FirebaseRemoteConfigSource(FirebaseService firebase) { this.firebase = firebase ?? throw new ArgumentNullException(nameof(firebase)); }

        public async Task<IDictionary<string, string>> FetchAsync(IReadOnlyCollection<string> keys, CancellationToken cancellation)
        {
            if (!await firebase.InitializeAsync()) throw new InvalidOperationException(firebase.LastError ?? "Firebase is not ready");
            if (!await firebase.FetchRemoteConfigAsync()) throw new InvalidOperationException(firebase.LastError ?? "Remote config fetch failed");
            cancellation.ThrowIfCancellationRequested();
            // FirebaseService returns the fallback for unknown keys; a sentinel tells "missing" apart from an empty value.
            const string missing = "\u0000missing";
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string key in keys) { string value = firebase.GetString(key, missing); if (value != missing) result[key] = value; }
            return result;
        }
    }

    /// <summary>Connects Analytics and/or Remote Config to the Firebase module when both are installed.</summary>
    public sealed class FirebaseBridgesModule : ModuleInstaller
    {
        public bool analytics = true, remoteConfig = true;
        private AnalyticsService analyticsService;
        private FirebaseService firebase;
        private IDisposable analyticsSink;
        // After Firebase (-40); Remote Config fetches on its first Tick, after every Install.
        public override int Priority => -30;

        public override void Install(ModuleBootstrap bootstrap)
        {
            firebase = bootstrap.Services.Get<FirebaseService>();
            if (analytics && bootstrap.Services.TryGet(out analyticsService))
            {
                analyticsService.CollectionDisabled += firebase.ClearPendingAnalytics;
                analyticsSink = analyticsService.AddSink(new FirebaseAnalyticsSink(firebase));
            }
            if (remoteConfig && bootstrap.Services.TryGet(out RemoteConfigService config)) config.Source = new FirebaseRemoteConfigSource(firebase);
        }

        private void OnDestroy()
        {
            if (analyticsService == null) return;
            analyticsService.CollectionDisabled -= firebase.ClearPendingAnalytics;
            analyticsSink?.Dispose();
            firebase.ClearPendingAnalytics();
        }
    }
}
