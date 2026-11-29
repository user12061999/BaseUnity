using BaseUnity.TimeGuard;
using NUnit.Framework;

namespace BaseUnity.ModuleTests.TimeGuard
{
    public sealed class GuardedUtcClockTests
    {
        private long device = 1_700_000_000;
        private double mono;
        private GuardedUtcClock Create(MemorySave save) => new GuardedUtcClock(save, "time", () => device, () => mono, 60);

        [Test] public void DeviceChangesDuringSessionAreIgnored()
        {
            var clock = Create(new MemorySave());
            long start = clock.UtcSeconds;
            mono += 10; device += 86400;
            Assert.AreEqual(start + 10, clock.UtcSeconds);
            device -= 2 * 86400; mono += 5;
            Assert.AreEqual(start + 15, clock.UtcSeconds);
        }

        [Test] public void RollbackAcrossRestartIsDetectedAndTimeNeverGoesBack()
        {
            var save = new MemorySave();
            var clock = Create(save);
            mono += 100;
            long used = clock.UtcSeconds;
            clock.Persist();

            device -= 86400; mono = 0;
            var restarted = Create(save);
            Assert.IsTrue(restarted.RollbackDetected);
            Assert.GreaterOrEqual(restarted.UtcSeconds, used);
        }

        [Test] public void ForwardJumpWhileClosedIsAccepted()
        {
            var save = new MemorySave();
            Create(save).Persist();
            device += 3600; mono = 0;
            var restarted = Create(save);
            Assert.IsFalse(restarted.RollbackDetected);
            Assert.AreEqual(device, restarted.UtcSeconds);
        }

        [Test] public void ResumeAcceptsTimeSpentInBackground()
        {
            var clock = Create(new MemorySave());
            device += 600;
            clock.Reanchor();
            Assert.AreEqual(device, clock.UtcSeconds);
        }

        [Test] public void TrustedTimeOverridesForwardCheatAndPersistsOffset()
        {
            var save = new MemorySave();
            device += 10 * 86400; // player skipped ahead before first launch
            var clock = Create(save);
            long server = device - 10 * 86400;
            clock.ApplyTrustedTime(server);
            Assert.IsTrue(clock.IsTrusted);
            Assert.AreEqual(server, clock.UtcSeconds);

            mono = 0;
            var restarted = Create(save);
            Assert.AreEqual(server, restarted.UtcSeconds, "offset keeps the device clock corrected after restart");
        }

        [Test] public void PersistOnlyWritesWhenChanged()
        {
            var save = new MemorySave();
            var clock = Create(save);
            clock.Persist();
            int writes = save.writes;
            clock.Persist();
            Assert.AreEqual(writes, save.writes);
            mono += 1;
            clock.Persist();
            Assert.AreEqual(writes + 1, save.writes);
        }
    }
}
