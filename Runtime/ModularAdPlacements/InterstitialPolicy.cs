using System;
using System.Collections.Generic;
using System.Globalization;
using BaseUnity.Save;

namespace BaseUnity.AdPlacements
{
    [Serializable] public sealed class InterstitialRules
    {
        [UnityEngine.Tooltip("No interstitials until the player has completed this many levels.")] public int firstLevelsFree = 3;
        [UnityEngine.Tooltip("Show at most once every N completions (1 = every completion).")] public int everyNthCompletion = 2;
        public int minSecondsBetween = 60;
        [UnityEngine.Tooltip("Quiet time after a rewarded ad, which the player chose to watch.")] public int secondsAfterRewarded = 90;
        [UnityEngine.Tooltip("Quiet time at the start of every session.")] public int sessionGraceSeconds = 30;
        [UnityEngine.Tooltip("0 = unlimited.")] public int maxPerSession = 0, maxPerDay = 0;

        public InterstitialRules Copy() => (InterstitialRules)MemberwiseClone();

        public void Validate()
        {
            if (firstLevelsFree < 0 || everyNthCompletion < 1 || minSecondsBetween < 0 || secondsAfterRewarded < 0 || sessionGraceSeconds < 0 || maxPerSession < 0 || maxPerDay < 0)
                throw new ArgumentException("Invalid interstitial rules");
        }

        /// <summary>Remote config keys understood by <see cref="Apply"/>.</summary>
        public static readonly string[] RemoteKeys =
        {
            "ads_first_levels_free", "ads_every_nth_completion", "ads_min_seconds_between", "ads_seconds_after_rewarded",
            "ads_session_grace_seconds", "ads_max_per_session", "ads_max_per_day"
        };

        /// <summary>Overrides fields from string values (for example remote config). Unknown or invalid values are ignored.</summary>
        public InterstitialRules Apply(Func<string, string> lookup)
        {
            var copy = Copy();
            if (lookup == null) return copy;
            int Read(string key, int fallback) => int.TryParse(lookup(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : fallback;
            copy.firstLevelsFree = Read(RemoteKeys[0], firstLevelsFree);
            copy.everyNthCompletion = Math.Max(1, Read(RemoteKeys[1], everyNthCompletion));
            copy.minSecondsBetween = Read(RemoteKeys[2], minSecondsBetween);
            copy.secondsAfterRewarded = Read(RemoteKeys[3], secondsAfterRewarded);
            copy.sessionGraceSeconds = Read(RemoteKeys[4], sessionGraceSeconds);
            copy.maxPerSession = Read(RemoteKeys[5], maxPerSession);
            copy.maxPerDay = Read(RemoteKeys[6], maxPerDay);
            return copy;
        }
    }

    public enum InterstitialDecision { Allowed, Suppressed, FirstLevels, NotThisCompletion, SessionGrace, TooSoon, AfterRewarded, SessionLimit, DailyLimit }

    /// <summary>
    /// Decides whether an interstitial may be shown. Pure logic: time comes from delegates, persistence is optional.
    /// Session-relative times use a monotonic clock; the daily counter uses UTC days.
    /// </summary>
    public sealed class InterstitialPolicy
    {
        [Serializable] private sealed class State { public long completions, day, shownToday; }

        private readonly Func<double> sessionSeconds;
        private readonly Func<long> utcSeconds;
        private readonly ISaveStore saves;
        private readonly string slot;
        private readonly List<Func<bool>> suppressions = new List<Func<bool>>();
        private State state;
        private double lastShown = double.NegativeInfinity, lastRewarded = double.NegativeInfinity;
        private int shownThisSession, completionsSinceShown;

        public InterstitialRules Rules { get; private set; }
        public long Completions => state.completions;

        public InterstitialPolicy(InterstitialRules rules, Func<double> sessionSeconds, Func<long> utcSeconds, ISaveStore saves = null, string slot = "baseunity_ad_policy")
        {
            SetRules(rules);
            this.sessionSeconds = sessionSeconds ?? throw new ArgumentNullException(nameof(sessionSeconds));
            this.utcSeconds = utcSeconds ?? throw new ArgumentNullException(nameof(utcSeconds));
            this.saves = saves;
            this.slot = slot;
            if (saves == null || !saves.TryLoad(slot, out state) || state == null) state = new State();
            completionsSinceShown = int.MaxValue / 2; // first eligible completion may show
        }

        public void SetRules(InterstitialRules rules)
        {
            var copy = (rules ?? throw new ArgumentNullException(nameof(rules))).Copy();
            copy.Validate();
            Rules = copy;
        }

        /// <summary>Any suppression returning true blocks interstitials (remove_ads entitlement, tutorial, VIP).</summary>
        public IDisposable AddSuppression(Func<bool> suppressed)
        {
            suppressions.Add(suppressed ?? throw new ArgumentNullException(nameof(suppressed)));
            return new Removal(() => suppressions.Remove(suppressed));
        }

        private long Today => Math.Max(0, utcSeconds()) / 86400;
        private long ShownToday => state.day == Today ? state.shownToday : 0;

        /// <summary>Call once per finished level (win or lose), before asking <see cref="Evaluate"/>.</summary>
        public void RecordCompletion()
        {
            state.completions++;
            completionsSinceShown++;
            Persist();
        }

        public void RecordRewardedShown() => lastRewarded = sessionSeconds();

        public InterstitialDecision Evaluate()
        {
            foreach (var suppressed in suppressions.ToArray()) if (suppressed()) return InterstitialDecision.Suppressed;
            double now = sessionSeconds();
            if (state.completions < Rules.firstLevelsFree || state.completions == 0) return InterstitialDecision.FirstLevels;
            if (completionsSinceShown < Rules.everyNthCompletion) return InterstitialDecision.NotThisCompletion;
            if (now < Rules.sessionGraceSeconds) return InterstitialDecision.SessionGrace;
            if (now - lastShown < Rules.minSecondsBetween) return InterstitialDecision.TooSoon;
            if (now - lastRewarded < Rules.secondsAfterRewarded) return InterstitialDecision.AfterRewarded;
            if (Rules.maxPerSession > 0 && shownThisSession >= Rules.maxPerSession) return InterstitialDecision.SessionLimit;
            if (Rules.maxPerDay > 0 && ShownToday >= Rules.maxPerDay) return InterstitialDecision.DailyLimit;
            return InterstitialDecision.Allowed;
        }

        /// <summary>Call after an interstitial was actually shown.</summary>
        public void RecordInterstitialShown()
        {
            lastShown = sessionSeconds();
            shownThisSession++;
            completionsSinceShown = 0;
            long today = Today;
            if (state.day != today) { state.day = today; state.shownToday = 0; }
            state.shownToday++;
            Persist();
        }

        private void Persist()
        {
            try { saves?.Save(slot, state, 1); }
            catch (Exception error) { UnityEngine.Debug.LogWarning("Ad policy state not saved: " + error.Message); }
        }

        private sealed class Removal : IDisposable
        {
            private Action action;
            public Removal(Action action) { this.action = action; }
            public void Dispose() { var a = action; action = null; a?.Invoke(); }
        }
    }
}
