using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace BaseUnity.Analytics
{
    /// <summary>Destination for events (Firebase, your backend, a debug log). Called on the main thread.</summary>
    public interface IAnalyticsSink
    {
        void Log(string name, IReadOnlyDictionary<string, string> parameters);
        void SetUserProperty(string name, string value);
    }

    /// <summary>
    /// Provider-independent analytics. Names follow the strictest common rules (Firebase): letters, digits and underscores,
    /// starting with a letter, at most 40 characters, at most 25 parameters, values at most 100 characters.
    /// Events logged before a sink is attached are buffered (up to <see cref="BufferCapacity"/>), and dropped when collection is off.
    /// </summary>
    public sealed class AnalyticsService
    {
        public const int BufferCapacity = 100, MaxParameters = 25, MaxNameLength = 40, MaxValueLength = 100;
        private static readonly Regex Name = new Regex(@"\A[A-Za-z][A-Za-z0-9_]{0,39}\z");
        private static readonly string[] ReservedPrefixes = { "firebase_", "google_", "ga_" };

        private readonly List<IAnalyticsSink> sinks = new List<IAnalyticsSink>();
        private readonly Queue<KeyValuePair<string, Dictionary<string, string>>> buffer = new Queue<KeyValuePair<string, Dictionary<string, string>>>();
        private bool collectionEnabled = true;

        public bool CollectionEnabled => collectionEnabled;
        public int Buffered => buffer.Count;
        public event Action<Exception> SinkError;
        public event Action CollectionDisabled;

        public static bool IsValidName(string name) => name != null && Name.IsMatch(name) && !ReservedPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal));

        public IDisposable AddSink(IAnalyticsSink sink)
        {
            if (sink == null) throw new ArgumentNullException(nameof(sink));
            sinks.Add(sink);
            while (buffer.Count > 0) { var item = buffer.Dequeue(); Send(item.Key, item.Value); }
            return new Removal(() => sinks.Remove(sink));
        }

        /// <summary>Turn off for players who refused analytics consent. Clears buffered events.</summary>
        public void SetCollectionEnabled(bool enabled)
        {
            collectionEnabled = enabled;
            if (!enabled)
            {
                buffer.Clear();
                CollectionDisabled?.Invoke();
            }
        }

        public bool Log(string name, IDictionary<string, object> parameters = null)
        {
            if (!collectionEnabled) return false;
            if (!IsValidName(name)) throw new ArgumentException("Invalid analytics event name: " + name);
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            if (parameters != null)
            {
                if (parameters.Count > MaxParameters) throw new ArgumentException("Too many analytics parameters for " + name);
                foreach (var pair in parameters)
                {
                    if (!IsValidName(pair.Key)) throw new ArgumentException("Invalid analytics parameter name: " + pair.Key);
                    values[pair.Key] = Format(pair.Value);
                }
            }
            if (sinks.Count == 0)
            {
                if (buffer.Count >= BufferCapacity) buffer.Dequeue();
                buffer.Enqueue(new KeyValuePair<string, Dictionary<string, string>>(name, values));
                return true;
            }
            Send(name, values);
            return true;
        }

        private static string Format(object value)
        {
            string text = value is IFormattable formattable ? formattable.ToString(null, CultureInfo.InvariantCulture) : value?.ToString() ?? "";
            return text.Length > MaxValueLength ? text.Substring(0, MaxValueLength) : text;
        }

        private void Send(string name, Dictionary<string, string> values)
        {
            foreach (var sink in sinks.ToArray())
                try { sink.Log(name, values); }
                catch (Exception error) { SinkError?.Invoke(error); }
        }

        public void SetUserProperty(string name, string value)
        {
            if (!collectionEnabled) return;
            if (!IsValidName(name) || name.Length > 24) throw new ArgumentException("Invalid user property name: " + name);
            foreach (var sink in sinks.ToArray())
                try { sink.SetUserProperty(name, value == null ? null : value.Length > 36 ? value.Substring(0, 36) : value); }
                catch (Exception error) { SinkError?.Invoke(error); }
        }

        // Standard events. Names match GA4 recommended events where one exists.
        public bool LevelStart(int level) => Log("level_start", new Dictionary<string, object> { { "level", level } });
        public bool LevelEnd(int level, bool success, float seconds) => Log("level_end", new Dictionary<string, object> { { "level", level }, { "success", success ? 1 : 0 }, { "duration_sec", Mathf.RoundToInt(seconds) } });
        public bool EarnCurrency(string currency, long amount, string source) => Log("earn_virtual_currency", new Dictionary<string, object> { { "virtual_currency_name", currency }, { "value", amount }, { "source", source } });
        public bool SpendCurrency(string currency, long amount, string item) => Log("spend_virtual_currency", new Dictionary<string, object> { { "virtual_currency_name", currency }, { "value", amount }, { "item_name", item } });
        public bool Purchase(string productId, string transactionId) => Log("in_app_purchase_granted", new Dictionary<string, object> { { "product_id", productId }, { "transaction_id", transactionId } });
        public bool AdImpression(string format, string placement) => Log("ad_impression_custom", new Dictionary<string, object> { { "ad_format", format }, { "placement", placement } });

        private sealed class Removal : IDisposable
        {
            private Action action;
            public Removal(Action action) { this.action = action; }
            public void Dispose() { var a = action; action = null; a?.Invoke(); }
        }
    }

    /// <summary>Prints events to the console; handy in the Editor before a real backend is connected.</summary>
    public sealed class DebugLogAnalyticsSink : IAnalyticsSink
    {
        public void Log(string name, IReadOnlyDictionary<string, string> parameters) =>
            Debug.Log("[Analytics] " + name + (parameters.Count == 0 ? "" : " " + string.Join(", ", parameters.Select(p => p.Key + "=" + p.Value))));
        public void SetUserProperty(string name, string value) => Debug.Log("[Analytics] user." + name + " = " + value);
    }
}
