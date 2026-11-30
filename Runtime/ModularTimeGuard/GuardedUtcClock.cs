using System;
using BaseUnity.Core;
using BaseUnity.Save;

namespace BaseUnity.TimeGuard
{
    [Serializable] public sealed class TimeGuardState
    {
        /// <summary>Latest time handed out; the clock never returns less.</summary>
        public long highWater;
        /// <summary>Trusted time minus device time from the last server sync.</summary>
        public long trustedOffset;
    }

    /// <summary>
    /// Clock that never moves backwards. Inside a session it advances with a monotonic timer, so changing the
    /// device clock while playing has no effect. Between sessions it accepts forward jumps (real time passes while
    /// the app is closed) and ignores rollbacks. Forward cheating across restarts can only be stopped with a trusted
    /// source: call <see cref="ApplyTrustedTime"/> with server time.
    /// </summary>
    public sealed class GuardedUtcClock : IUtcClock, ITrustedTimeNotifications
    {
        public const long DefaultRollbackToleranceSeconds = 300;

        private readonly Func<long> device;
        private readonly Func<double> monotonic;
        private readonly ISaveStore saves;
        private readonly string slot;
        private readonly long tolerance;
        private TimeGuardState state;
        private long anchorUtc;
        private double anchorMono;
        private long persistedHighWater, persistedOffset;

        public bool IsTrusted { get; private set; }
        /// <summary>The device clock was found earlier than time already used by the game.</summary>
        public bool RollbackDetected { get; private set; }
        public event Action<long> RollbackObserved;
        public event Action TrustedTimeApplied;

        public GuardedUtcClock(ISaveStore saves, string slot = "baseunity_time_guard", Func<long> deviceUtcSeconds = null,
            Func<double> monotonicSeconds = null, long rollbackToleranceSeconds = DefaultRollbackToleranceSeconds)
        {
            this.saves = saves ?? throw new ArgumentNullException(nameof(saves));
            this.slot = slot;
            device = deviceUtcSeconds ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            monotonic = monotonicSeconds ?? (() => UnityEngine.Time.realtimeSinceStartupAsDouble);
            if (rollbackToleranceSeconds < 0) throw new ArgumentOutOfRangeException(nameof(rollbackToleranceSeconds));
            tolerance = rollbackToleranceSeconds;

            if (!saves.TryLoad(slot, out state) || state == null || state.highWater < 0) state = new TimeGuardState();
            persistedHighWater = state.highWater;
            persistedOffset = state.trustedOffset;
            anchorUtc = state.highWater;
            anchorMono = monotonic();
            Reanchor();
        }

        private long DeviceAdjusted => device() + state.trustedOffset;
        private long Estimate => anchorUtc + (long)Math.Max(0, monotonic() - anchorMono);

        public long UtcSeconds
        {
            get
            {
                long value = Math.Max(Estimate, state.highWater);
                state.highWater = value;
                return value;
            }
        }

        /// <summary>Call when the app resumes: the device clock may legitimately be ahead after time in background.</summary>
        public void Reanchor()
        {
            long current = Math.Max(Estimate, state.highWater);
            long deviceNow = DeviceAdjusted;
            if (deviceNow < current - tolerance)
            {
                RollbackDetected = true;
                RollbackObserved?.Invoke(current - deviceNow);
            }
            anchorUtc = IsTrusted ? current : Math.Max(deviceNow, current);
            anchorMono = monotonic();
            state.highWater = anchorUtc;
        }

        /// <summary>Adopts server time. May move time backwards to undo an earlier forward cheat.</summary>
        public void ApplyTrustedTime(long trustedUtcSeconds)
        {
            if (trustedUtcSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(trustedUtcSeconds));
            state.trustedOffset = trustedUtcSeconds - device();
            anchorUtc = trustedUtcSeconds;
            anchorMono = monotonic();
            state.highWater = trustedUtcSeconds;
            IsTrusted = true;
            RollbackDetected = false;
            Persist();
            TrustedTimeApplied?.Invoke();
        }

        /// <summary>Writes the high-water mark if it changed. Cheap to call often.</summary>
        public void Persist()
        {
            _ = UtcSeconds;
            if (state.highWater == persistedHighWater && state.trustedOffset == persistedOffset) return;
            saves.Save(slot, new TimeGuardState { highWater = state.highWater, trustedOffset = state.trustedOffset }, 1);
            persistedHighWater = state.highWater;
            persistedOffset = state.trustedOffset;
        }
    }
}
