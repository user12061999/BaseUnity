using System.Collections.Generic;
using System.Threading.Tasks;
using BaseUnity.AdPlacements;
using BaseUnity.Popups;
using BaseUnity.RatePrompt;
using NUnit.Framework;

namespace BaseUnity.ModuleTests.Engagement
{
    public sealed class InterstitialPolicyTests
    {
        private double session = 1000;
        private long utc = 1_700_000_000;

        private InterstitialPolicy Create(InterstitialRules rules, MemorySave save = null) =>
            new InterstitialPolicy(rules, () => session, () => utc, save);

        private static InterstitialRules Open() => new InterstitialRules
        { firstLevelsFree = 0, everyNthCompletion = 1, minSecondsBetween = 0, secondsAfterRewarded = 0, sessionGraceSeconds = 0 };

        [Test] public void FirstLevelsAndEveryNth()
        {
            var rules = Open(); rules.firstLevelsFree = 2; rules.everyNthCompletion = 3;
            var policy = Create(rules);
            policy.RecordCompletion();
            Assert.AreEqual(InterstitialDecision.FirstLevels, policy.Evaluate());
            policy.RecordCompletion();
            Assert.AreEqual(InterstitialDecision.Allowed, policy.Evaluate(), "first eligible completion may show");
            policy.RecordInterstitialShown();
            policy.RecordCompletion(); policy.RecordCompletion();
            Assert.AreEqual(InterstitialDecision.NotThisCompletion, policy.Evaluate());
            policy.RecordCompletion();
            Assert.AreEqual(InterstitialDecision.Allowed, policy.Evaluate());
        }

        [Test] public void SpacingGraceAndRewardedQuietTime()
        {
            var rules = Open(); rules.minSecondsBetween = 60; rules.secondsAfterRewarded = 90; rules.sessionGraceSeconds = 30;
            session = 10;
            var policy = Create(rules);
            policy.RecordCompletion();
            Assert.AreEqual(InterstitialDecision.SessionGrace, policy.Evaluate());
            session = 100;
            policy.RecordInterstitialShown();
            policy.RecordCompletion();
            session = 130;
            Assert.AreEqual(InterstitialDecision.TooSoon, policy.Evaluate());
            session = 200;
            policy.RecordRewardedShown();
            session = 250;
            Assert.AreEqual(InterstitialDecision.AfterRewarded, policy.Evaluate());
            session = 300;
            Assert.AreEqual(InterstitialDecision.Allowed, policy.Evaluate());
        }

        [Test] public void SessionAndDailyCapsPersistPerDay()
        {
            var save = new MemorySave();
            var rules = Open(); rules.maxPerSession = 2; rules.maxPerDay = 3;
            var policy = Create(rules, save);
            for (int i = 0; i < 2; i++) { policy.RecordCompletion(); policy.RecordInterstitialShown(); }
            policy.RecordCompletion();
            Assert.AreEqual(InterstitialDecision.SessionLimit, policy.Evaluate());

            var nextSession = Create(rules, save);
            nextSession.RecordCompletion(); nextSession.RecordInterstitialShown();
            nextSession.RecordCompletion();
            Assert.AreEqual(InterstitialDecision.DailyLimit, nextSession.Evaluate());
            utc += 86400;
            Assert.AreEqual(InterstitialDecision.Allowed, nextSession.Evaluate());
            Assert.AreEqual(5, nextSession.Completions, "completions survive restarts");
        }

        [Test] public void SuppressionAndRemoteOverrides()
        {
            var policy = Create(Open());
            policy.RecordCompletion();
            bool noAds = true;
            using (policy.AddSuppression(() => noAds))
                Assert.AreEqual(InterstitialDecision.Suppressed, policy.Evaluate());
            Assert.AreEqual(InterstitialDecision.Allowed, policy.Evaluate());

            var remote = new Dictionary<string, string> { { "ads_first_levels_free", "10" }, { "ads_every_nth_completion", "0" }, { "ads_max_per_day", "bad" } };
            var applied = Open().Apply(k => remote.TryGetValue(k, out var v) ? v : null);
            Assert.AreEqual(10, applied.firstLevelsFree);
            Assert.AreEqual(1, applied.everyNthCompletion, "never below 1");
            Assert.AreEqual(0, applied.maxPerDay, "invalid value keeps default");
        }
    }

    public sealed class RatePromptTests
    {
        private sealed class Reviews : IReviewProvider
        {
            public int requests;
            public Task RequestReviewAsync() { requests++; return Task.CompletedTask; }
        }

        private long utc = 1_700_000_000;
        private static RatePromptRules Rules() => new RatePromptRules { positiveEvents = 2, minSessions = 1, minDaysSinceInstall = 1, daysAfterDecline = 7, maxDeclines = 2 };

        [Test] public async Task WaitsForRulesThenAsksOnce()
        {
            var save = new MemorySave(); var reviews = new Reviews();
            var service = new RatePromptService(Rules(), save, reviews, new PopupQueue(), () => utc);
            service.RecordSession();
            service.RecordPositive(); service.RecordPositive();
            Assert.IsFalse(service.IsEligible, "too soon after install");
            utc += 86400;
            Assert.IsTrue(service.IsEligible);

            var popups = new PopupQueue();
            service = new RatePromptService(Rules(), save, reviews, popups, () => utc);
            using (popups.AttachPresenter())
            {
                var prompt = service.TryPromptAsync();
                Assert.AreEqual("rate_prompt", popups.Active.Id);
                popups.Resolve("rate_prompt", true);
                Assert.AreEqual(RatePromptOutcome.Reviewed, await prompt);
            }
            Assert.AreEqual(1, reviews.requests);
            Assert.IsFalse(new RatePromptService(Rules(), save, reviews, popups, () => utc).IsEligible, "never again after reviewing");
        }

        [Test] public async Task DeclineWaitsAndStopsAfterLimit()
        {
            var save = new MemorySave(); var reviews = new Reviews(); var popups = new PopupQueue();
            var service = new RatePromptService(Rules(), save, reviews, popups, () => utc);
            utc += 2 * 86400;
            using (popups.AttachPresenter())
            {
                for (int round = 0; round < 2; round++)
                {
                    service.RecordSession(); service.RecordPositive(); service.RecordPositive();
                    Assert.IsTrue(service.IsEligible, "round " + round);
                    var prompt = service.TryPromptAsync();
                    popups.Resolve("rate_prompt", false);
                    Assert.AreEqual(RatePromptOutcome.Declined, await prompt);
                    service.RecordPositive(); service.RecordPositive();
                    Assert.IsFalse(service.IsEligible, "cooldown after decline");
                    utc += 8 * 86400;
                }
            }
            Assert.IsFalse(service.IsEligible, "max declines reached");
            Assert.AreEqual(0, reviews.requests);
        }

        [Test] public async Task NoPresenterMeansUnavailableWithoutSpendingTheAsk()
        {
            var service = new RatePromptService(new RatePromptRules { positiveEvents = 0, minSessions = 0, minDaysSinceInstall = 0 }, new MemorySave(), new Reviews(), new PopupQueue(), () => utc);
            Assert.AreEqual(RatePromptOutcome.Unavailable, await service.TryPromptAsync());
            Assert.IsTrue(service.IsEligible);
        }
    }
}
