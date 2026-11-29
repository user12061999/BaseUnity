using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BaseUnity.Analytics;
using BaseUnity.Flow;
using BaseUnity.RemoteConfig;
using BaseUnity.ServerTime;
using BaseUnity.TimeGuard;
using NUnit.Framework;

namespace BaseUnity.ModuleTests.Services
{
    public sealed class RemoteConfigTests
    {
        private sealed class Source : IRemoteConfigSource
        {
            public Dictionary<string, string> values = new Dictionary<string, string>();
            public bool fail;
            public int calls;
            public TaskCompletionSource<bool> gate;
            public async Task<IDictionary<string, string>> FetchAsync(IReadOnlyCollection<string> keys, CancellationToken cancellation)
            {
                calls++;
                if (gate != null) await gate.Task;
                if (fail) throw new InvalidOperationException("offline");
                return new Dictionary<string, string>(values);
            }
        }

        private static RemoteValue[] Defaults() => new[]
        {
            new RemoteValue { key = "interstitial_every", value = "3" },
            new RemoteValue { key = "event_on", value = "false" },
            new RemoteValue { key = "multiplier", value = "1.5" },
        };

        [Test] public void DefaultsAndTypedGetters()
        {
            var config = new RemoteConfigService(Defaults());
            Assert.AreEqual(3, config.GetLong("interstitial_every"));
            Assert.IsFalse(config.GetBool("event_on"));
            Assert.AreEqual(1.5, config.GetDouble("multiplier"), 1e-9);
            Assert.Throws<KeyNotFoundException>(() => config.GetString("unknown"));
        }

        [Test] public async Task NextLaunchActivationKeepsSessionStableAndCachesForOffline()
        {
            var save = new MemorySave();
            var source = new Source { values = { ["interstitial_every"] = "5", ["typo_key"] = "x" } };
            var config = new RemoteConfigService(Defaults(), save, "rc", RemoteConfigActivation.NextLaunch, source);
            Assert.IsTrue(await config.FetchAsync());
            Assert.AreEqual(3, config.GetLong("interstitial_every"), "unchanged this session");

            var nextLaunch = new RemoteConfigService(Defaults(), save, "rc");
            Assert.AreEqual(5, nextLaunch.GetLong("interstitial_every"));
            Assert.IsNotNull(nextLaunch.LastFetch);
        }

        [Test] public async Task ImmediateActivationNotifiesAndBadValuesFallBack()
        {
            var source = new Source { values = { ["interstitial_every"] = "not a number", ["event_on"] = "true" } };
            var config = new RemoteConfigService(Defaults(), null, "rc", RemoteConfigActivation.Immediate, source);
            int changes = 0;
            config.Changed += () => changes++;
            await config.FetchAsync();
            Assert.AreEqual(1, changes);
            Assert.IsTrue(config.GetBool("event_on"));
            Assert.AreEqual(3, config.GetLong("interstitial_every"), "unparsable remote value uses the default");
        }

        [Test] public async Task FailuresKeepCacheAndConcurrentFetchesShareOneRequest()
        {
            var source = new Source { gate = new TaskCompletionSource<bool>() };
            var config = new RemoteConfigService(Defaults(), null, "rc", RemoteConfigActivation.Immediate, source);
            var a = config.FetchAsync();
            var b = config.FetchAsync();
            Assert.AreSame(a, b);
            source.fail = true;
            source.gate.SetResult(true);
            Assert.IsFalse(await a);
            Assert.AreEqual(1, source.calls);
            Assert.AreEqual("offline", config.LastError);
            Assert.AreEqual(3, config.GetLong("interstitial_every"));
        }

        [Test] public void OverridesWinAndCanBeCleared()
        {
            var config = new RemoteConfigService(Defaults());
            config.SetOverride("event_on", "true");
            Assert.IsTrue(config.GetBool("event_on"));
            config.ClearOverrides();
            Assert.IsFalse(config.GetBool("event_on"));
        }
    }

    public sealed class AnalyticsTests
    {
        private sealed class Sink : IAnalyticsSink
        {
            public readonly List<(string name, Dictionary<string, string> values)> events = new List<(string, Dictionary<string, string>)>();
            public void Log(string name, IReadOnlyDictionary<string, string> parameters) => events.Add((name, parameters.ToDictionary(p => p.Key, p => p.Value)));
            public void SetUserProperty(string name, string value) { }
        }

        [Test] public void BuffersUntilSinkThenDelivers()
        {
            var analytics = new AnalyticsService();
            analytics.LevelStart(1);
            Assert.AreEqual(1, analytics.Buffered);
            var sink = new Sink();
            analytics.AddSink(sink);
            Assert.AreEqual(0, analytics.Buffered);
            Assert.AreEqual("level_start", sink.events.Single().name);
            Assert.AreEqual("1", sink.events.Single().values["level"]);
        }

        [Test] public void NamesAreValidated()
        {
            var analytics = new AnalyticsService();
            Assert.Throws<ArgumentException>(() => analytics.Log("1bad"));
            Assert.Throws<ArgumentException>(() => analytics.Log("firebase_x"));
            Assert.Throws<ArgumentException>(() => analytics.Log(new string('a', 41)));
            Assert.Throws<ArgumentException>(() => analytics.Log("ok", new Dictionary<string, object> { { "bad-name", 1 } }));
            Assert.IsTrue(analytics.Log("ok_event"));
        }

        [Test] public void ConsentOffDropsEventsAndBuffer()
        {
            var analytics = new AnalyticsService();
            analytics.Log("early");
            analytics.SetCollectionEnabled(false);
            Assert.AreEqual(0, analytics.Buffered);
            Assert.IsFalse(analytics.Log("late"));
            var sink = new Sink();
            analytics.AddSink(sink);
            Assert.IsEmpty(sink.events);
        }

        [Test] public void FailingSinkDoesNotBreakOthersAndValuesAreInvariantAndTrimmed()
        {
            var analytics = new AnalyticsService();
            var errors = 0;
            analytics.SinkError += _ => errors++;
            analytics.AddSink(new ThrowingSink());
            var sink = new Sink();
            analytics.AddSink(sink);
            analytics.Log("e", new Dictionary<string, object> { { "ratio", 1.5 }, { "text", new string('x', 150) } });
            Assert.AreEqual(1, errors);
            Assert.AreEqual("1.5", sink.events[0].values["ratio"]);
            Assert.AreEqual(100, sink.events[0].values["text"].Length);
        }

        private sealed class ThrowingSink : IAnalyticsSink
        {
            public void Log(string name, IReadOnlyDictionary<string, string> parameters) => throw new InvalidOperationException();
            public void SetUserProperty(string name, string value) { }
        }

        [Test] public async Task GameFlowBridgeSendsLevelStartAndEnd()
        {
            var analytics = new AnalyticsService();
            var sink = new Sink();
            analytics.AddSink(sink);
            double now = 0;
            var flow = new GameFlowService();
            using (new AnalyticsGameFlowBridge(flow, analytics, () => now))
            {
                await flow.HomeAsync();
                await flow.PlayAsync();
                flow.Pause(); flow.Resume();
                now = 42;
                flow.Win();
            }
            CollectionAssert.AreEqual(new[] { "level_start", "level_end" }, sink.events.Select(e => e.name).ToArray());
            Assert.AreEqual("1", sink.events[1].values["success"]);
            Assert.AreEqual("42", sink.events[1].values["duration_sec"]);
        }
    }

    public sealed class ServerTimeTests
    {
        private sealed class Source : IServerTimeSource
        {
            public long value;
            public bool fail;
            public Action during;
            public Task<long> FetchUtcSecondsAsync(CancellationToken cancellation)
            {
                during?.Invoke();
                if (fail) return Task.FromException<long>(new InvalidOperationException("offline"));
                return Task.FromResult(value);
            }
        }

        [Test] public async Task SyncAppliesServerTimePlusHalfRoundTrip()
        {
            long device = 2_000_000_000; // device clock pushed far ahead
            double mono = 0;
            var clock = new GuardedUtcClock(new MemorySave(), "t", () => device, () => mono);
            var source = new Source { value = 1_700_000_000, during = () => mono += 4 };
            var service = new ServerTimeService(clock, source, () => mono);
            Assert.IsTrue(await service.SyncAsync());
            Assert.IsTrue(service.Synced);
            Assert.AreEqual(1_700_000_002, clock.UtcSeconds);
        }

        [Test] public async Task FailureKeepsLocalClock()
        {
            long device = 1_800_000_000;
            var clock = new GuardedUtcClock(new MemorySave(), "t", () => device, () => 0);
            var service = new ServerTimeService(clock, new Source { fail = true }, () => 0);
            Assert.IsFalse(await service.SyncAsync());
            Assert.AreEqual("offline", service.LastError);
            Assert.IsFalse(clock.IsTrusted);
            Assert.AreEqual(device, clock.UtcSeconds);
        }

        [Test] public void HttpSourceRequiresHttpsAndParsesDates()
        {
            Assert.Throws<ArgumentException>(() => new HttpDateTimeSource("http://example.com"));
            Assert.AreEqual(784111777, HttpDateTimeSource.ParseHttpDate("Sun, 06 Nov 1994 08:49:37 GMT"));
        }
    }
}
