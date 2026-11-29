using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BaseUnity.Save;
using UnityEngine;

namespace BaseUnity.RemoteConfig
{
    [Serializable] public sealed class RemoteValue { public string key, value; }

    /// <summary>Fetches values from a backend (Firebase, your server). Must not throw for a missing key; just omit it.</summary>
    public interface IRemoteConfigSource
    {
        Task<IDictionary<string, string>> FetchAsync(IReadOnlyCollection<string> keys, CancellationToken cancellation);
    }

    public enum RemoteConfigActivation
    {
        /// <summary>Fetched values replace current ones at once (fine for flags read at the moment of use).</summary>
        Immediate,
        /// <summary>Fetched values are saved and used from the next launch, so numbers never change mid-session.</summary>
        NextLaunch
    }

    /// <summary>
    /// Typed remote values with three layers: defaults asset &lt; last fetched values (saved, so offline launches keep them) &lt; overrides
    /// (debug menus, tests). Only keys present in the defaults are accepted, so a backend typo cannot create new settings.
    /// </summary>
    public sealed class RemoteConfigService : IDisposable
    {
        [Serializable] private sealed class Cache { public List<RemoteValue> values = new List<RemoteValue>(); public long fetchedAt; }

        private readonly Dictionary<string, string> defaults;
        private readonly Dictionary<string, string> overrides = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly ISaveStore saves;
        private readonly string slot;
        private readonly RemoteConfigActivation activation;
        private Dictionary<string, string> active;
        private Task<bool> fetching;
        private bool disposed;

        public IRemoteConfigSource Source { get; set; }
        public DateTimeOffset? LastFetch { get; private set; }
        public string LastError { get; private set; }
        public IReadOnlyCollection<string> Keys => defaults.Keys;
        public event Action Changed;

        public RemoteConfigService(IEnumerable<RemoteValue> defaults, ISaveStore saves = null, string slot = "baseunity_remote_config",
            RemoteConfigActivation activation = RemoteConfigActivation.NextLaunch, IRemoteConfigSource source = null)
        {
            this.defaults = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var item in defaults ?? Array.Empty<RemoteValue>())
            {
                if (item == null || string.IsNullOrWhiteSpace(item.key) || item.key.Length > 128) throw new ArgumentException("Remote config keys must be 1-128 characters");
                if (this.defaults.ContainsKey(item.key)) throw new ArgumentException("Duplicate remote config key: " + item.key);
                this.defaults.Add(item.key, item.value ?? "");
            }
            this.saves = saves;
            this.slot = slot;
            this.activation = activation;
            Source = source;
            active = new Dictionary<string, string>(StringComparer.Ordinal);
            if (saves != null && saves.TryLoad(slot, out Cache cache) && cache?.values != null)
            {
                active = Filter(cache.values.Where(v => v != null).GroupBy(v => v.key).ToDictionary(g => g.Key, g => g.Last().value));
                if (cache.fetchedAt > 0) LastFetch = DateTimeOffset.FromUnixTimeSeconds(cache.fetchedAt);
            }
        }

        private Dictionary<string, string> Filter(IDictionary<string, string> values) =>
            values.Where(x => x.Key != null && defaults.ContainsKey(x.Key) && x.Value != null).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);

        public string GetString(string key)
        {
            if (!defaults.TryGetValue(key ?? "", out var fallback)) throw new KeyNotFoundException("Add '" + key + "' to RemoteConfigDefaults first.");
            if (overrides.TryGetValue(key, out var forced)) return forced;
            return active.TryGetValue(key, out var value) ? value : fallback;
        }

        public bool GetBool(string key) => bool.TryParse(GetString(key), out var value) ? value : bool.TryParse(defaults[key], out var d) && d;
        public long GetLong(string key) => long.TryParse(GetString(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : long.TryParse(defaults[key], NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? d : 0;
        public double GetDouble(string key) => double.TryParse(GetString(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : double.TryParse(defaults[key], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;

        /// <summary>Parses a JSON object value into T; returns null when the value is not valid JSON for T.</summary>
        public T GetJson<T>(string key) where T : class
        {
            try { return JsonUtility.FromJson<T>(GetString(key)); }
            catch (ArgumentException) { return null; }
        }

        public void SetOverride(string key, string value)
        {
            if (!defaults.ContainsKey(key ?? "")) throw new KeyNotFoundException(key);
            if (value == null) overrides.Remove(key); else overrides[key] = value;
            Changed?.Invoke();
        }

        public void ClearOverrides() { overrides.Clear(); Changed?.Invoke(); }

        /// <summary>Fetches and saves values. Concurrent calls share one request. Returns false when offline or misconfigured.</summary>
        public Task<bool> FetchAsync(CancellationToken cancellation = default)
        {
            if (disposed || Source == null) { LastError = disposed ? "Disposed" : "No remote config source"; return Task.FromResult(false); }
            if (fetching != null && !fetching.IsCompleted) return fetching;
            return fetching = Fetch(cancellation);
        }

        private async Task<bool> Fetch(CancellationToken cancellation)
        {
            try
            {
                var result = await Source.FetchAsync(defaults.Keys.ToArray(), cancellation);
                if (disposed) return false;
                var fetched = Filter(result ?? new Dictionary<string, string>());
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                saves?.Save(slot, new Cache { values = fetched.Select(x => new RemoteValue { key = x.Key, value = x.Value }).ToList(), fetchedAt = now }, 1);
                LastFetch = DateTimeOffset.FromUnixTimeSeconds(now);
                LastError = null;
                if (activation == RemoteConfigActivation.Immediate) { active = fetched; Changed?.Invoke(); }
                return true;
            }
            catch (Exception error)
            {
                LastError = error.Message;
                return false;
            }
        }

        public void Dispose() { disposed = true; Changed = null; }
    }
}
