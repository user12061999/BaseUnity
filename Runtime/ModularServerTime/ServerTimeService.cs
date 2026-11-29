using System;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using BaseUnity.TimeGuard;

namespace BaseUnity.ServerTime
{
    /// <summary>Returns trusted Unix seconds, or throws.</summary>
    public interface IServerTimeSource
    {
        Task<long> FetchUtcSecondsAsync(CancellationToken cancellation);
    }

    /// <summary>
    /// Reads the HTTP <c>Date</c> header from an HTTPS endpoint you trust (your API or CDN). One-second precision, which is plenty
    /// for daily rewards and energy. HTTPS matters: a plain HTTP response is trivially faked by a proxy.
    /// </summary>
    public sealed class HttpDateTimeSource : IServerTimeSource, IDisposable
    {
        private readonly Uri endpoint;
        private readonly HttpClient client;

        public HttpDateTimeSource(string url, int timeoutSeconds = 10)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out endpoint) || endpoint.Scheme != Uri.UriSchemeHttps)
                throw new ArgumentException("Server time endpoint must be an absolute https:// URL", nameof(url));
            client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(Math.Max(1, timeoutSeconds)) };
        }

        public async Task<long> FetchUtcSecondsAsync(CancellationToken cancellation)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Head, endpoint))
            using (var response = await client.SendAsync(request, cancellation))
            {
                var date = response.Headers.Date;
                if (date == null) throw new InvalidOperationException("Server response has no Date header");
                return date.Value.ToUnixTimeSeconds();
            }
        }

        public static long ParseHttpDate(string value) =>
            DateTimeOffset.ParseExact(value, "r", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal).ToUnixTimeSeconds();

        public void Dispose() => client.Dispose();
    }

    /// <summary>Syncs <see cref="GuardedUtcClock"/> with a trusted source, adding half the round trip to the server time.</summary>
    public sealed class ServerTimeService : IDisposable
    {
        private readonly GuardedUtcClock clock;
        private readonly IServerTimeSource source;
        private readonly Func<double> monotonic;
        private Task<bool> syncing;
        private bool disposed;

        public bool Synced => clock.IsTrusted;
        public string LastError { get; private set; }
        public event Action Synchronized;

        public ServerTimeService(GuardedUtcClock clock, IServerTimeSource source, Func<double> monotonicSeconds = null)
        {
            this.clock = clock ?? throw new ArgumentNullException(nameof(clock));
            this.source = source ?? throw new ArgumentNullException(nameof(source));
            monotonic = monotonicSeconds ?? (() => UnityEngine.Time.realtimeSinceStartupAsDouble);
        }

        public Task<bool> SyncAsync(CancellationToken cancellation = default)
        {
            if (disposed) return Task.FromResult(false);
            if (syncing != null && !syncing.IsCompleted) return syncing;
            return syncing = Sync(cancellation);
        }

        private async Task<bool> Sync(CancellationToken cancellation)
        {
            try
            {
                double sent = monotonic();
                long server = await source.FetchUtcSecondsAsync(cancellation);
                double roundTrip = Math.Max(0, monotonic() - sent);
                if (disposed) return false;
                clock.ApplyTrustedTime(server + (long)Math.Round(roundTrip / 2));
                LastError = null;
                Synchronized?.Invoke();
                return true;
            }
            catch (Exception error) when (!(error is OperationCanceledException) || !cancellation.IsCancellationRequested)
            {
                LastError = error.Message;
                return false;
            }
        }

        public void Dispose() { disposed = true; (source as IDisposable)?.Dispose(); Synchronized = null; }
    }
}
