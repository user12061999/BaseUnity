using System;

namespace BaseUnity.Core
{
    /// <summary>Wall-clock time in Unix seconds. Register one in the ServiceRegistry to replace the device clock everywhere.</summary>
    public interface IUtcClock
    {
        long UtcSeconds { get; }
        /// <summary>True once the time was confirmed by a trusted source (for example a server).</summary>
        bool IsTrusted { get; }
    }

    public interface ITrustedTimeNotifications
    {
        event Action TrustedTimeApplied;
    }

    public sealed class SystemUtcClock : IUtcClock
    {
        public long UtcSeconds => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        public bool IsTrusted => false;
    }

    public static class UtcClock
    {
        /// <summary>Returns the registered clock as a delegate, or null so services fall back to the device clock.</summary>
        public static Func<long> Resolve(ServiceRegistry services)
        {
            if (services == null || !services.TryGet<IUtcClock>(out var clock)) return null;
            return () => clock.UtcSeconds;
        }
    }
}
