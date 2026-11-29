using BaseUnity.Core;
using BaseUnity.Save;
using UnityEngine;

namespace BaseUnity.TimeGuard
{
    /// <summary>Registers <see cref="GuardedUtcClock"/> as the IUtcClock used by Daily, Energy and Quests.</summary>
    public sealed class TimeGuardModule : ModuleInstaller
    {
        public string saveSlot = "baseunity_time_guard";
        [Min(0)] public long rollbackToleranceSeconds = GuardedUtcClock.DefaultRollbackToleranceSeconds;
        [Min(1)] public float persistIntervalSeconds = 30;
        private GuardedUtcClock clock;
        private float untilPersist;

        // After Save (-100), before Wallet (-80) and every service that reads the clock.
        public override int Priority => -90;

        public override void Install(ModuleBootstrap bootstrap)
        {
            clock = new GuardedUtcClock(bootstrap.Services.Get<ISaveStore>(), saveSlot, null, null, rollbackToleranceSeconds);
            clock.RollbackObserved += seconds => Debug.LogWarning($"Device clock is {seconds}s behind game time; ignoring rollback.", this);
            bootstrap.Services.Register<IUtcClock>(clock);
            bootstrap.Services.Register(clock);
            untilPersist = persistIntervalSeconds;
        }

        public override void Tick(float deltaTime, float unscaledDeltaTime)
        {
            untilPersist -= unscaledDeltaTime;
            if (untilPersist > 0 || clock == null) return;
            untilPersist = persistIntervalSeconds;
            Save();
        }

        public override void Focus(bool focused)
        {
            if (clock == null) return;
            if (focused) clock.Reanchor();
            Save();
        }

        private void Save()
        {
            try { clock.Persist(); }
            catch (System.Exception error) { Debug.LogException(error, this); }
        }
    }
}
