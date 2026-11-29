using System;
using System.Threading.Tasks;
using BaseUnity.Popups;
using BaseUnity.Save;
using UnityEngine;

namespace BaseUnity.RatePrompt
{
    [Serializable] public sealed class RatePromptRules
    {
        [Tooltip("Positive moments (wins, level-ups) needed before the first ask.")] public int positiveEvents = 5;
        public int minSessions = 3;
        public int minDaysSinceInstall = 2;
        [Tooltip("Days to wait after the player says 'Not now'.")] public int daysAfterDecline = 14;
        [Tooltip("Stop asking after this many declines.")] public int maxDeclines = 2;
        [Tooltip("Ask 'Enjoying the game?' first; only happy players see the store review.")] public bool usePrePrompt = true;
        public string title = "Enjoying the game?", message = "A quick rating helps us a lot!", accept = "Rate now", cancel = "Not now";

        public RatePromptRules Copy() => (RatePromptRules)MemberwiseClone();
        public void Validate()
        {
            if (positiveEvents < 0 || minSessions < 0 || minDaysSinceInstall < 0 || daysAfterDecline < 0 || maxDeclines < 1) throw new ArgumentException("Invalid rate prompt rules");
        }
    }

    /// <summary>Opens the platform review UI. Platforms may silently decide not to show it.</summary>
    public interface IReviewProvider { Task RequestReviewAsync(); }

    /// <summary>iOS: native SKStoreReviewController. Elsewhere: opens the store page URL.</summary>
    public sealed class DefaultReviewProvider : IReviewProvider
    {
        private readonly string androidUrl, iosUrl;
        public DefaultReviewProvider(string androidUrl, string iosUrl) { this.androidUrl = androidUrl; this.iosUrl = iosUrl; }

        public Task RequestReviewAsync()
        {
#if UNITY_IOS && !UNITY_EDITOR
            if (UnityEngine.iOS.Device.RequestStoreReview()) return Task.CompletedTask;
#endif
            string url = Application.platform == RuntimePlatform.IPhonePlayer ? iosUrl : androidUrl;
            if (string.IsNullOrWhiteSpace(url)) url = "market://details?id=" + Application.identifier;
            Application.OpenURL(url);
            return Task.CompletedTask;
        }
    }

    public enum RatePromptOutcome { NotEligible, Unavailable, Declined, Reviewed }

    /// <summary>
    /// Asks for a store rating at a good moment. Count positive moments with <see cref="RecordPositive"/> and call
    /// <see cref="TryPromptAsync"/> at a calm point (Home after a win). State is saved, so the rules span sessions.
    /// </summary>
    public sealed class RatePromptService
    {
        [Serializable] private sealed class State { public long installedAt, lastDeclinedAt; public int sessions, positives, declines; public bool reviewed; }

        private readonly RatePromptRules rules;
        private readonly ISaveStore saves;
        private readonly string slot;
        private readonly Func<long> utc;
        private readonly PopupQueue popups;
        private readonly IReviewProvider reviews;
        private readonly State state;
        private bool prompting;

        public bool Reviewed => state.reviewed;
        public int Declines => state.declines;

        public RatePromptService(RatePromptRules rules, ISaveStore saves, IReviewProvider reviews, PopupQueue popups = null, Func<long> utcSeconds = null, string slot = "baseunity_rate_prompt")
        {
            this.rules = (rules ?? throw new ArgumentNullException(nameof(rules))).Copy();
            this.rules.Validate();
            this.saves = saves ?? throw new ArgumentNullException(nameof(saves));
            this.reviews = reviews ?? throw new ArgumentNullException(nameof(reviews));
            this.popups = popups;
            this.slot = slot;
            utc = utcSeconds ?? (() => DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            if (!saves.TryLoad(slot, out state) || state == null) state = new State();
            if (state.installedAt <= 0) state.installedAt = utc();
        }

        /// <summary>Call once per app launch.</summary>
        public void RecordSession() { state.sessions++; Persist(); }

        /// <summary>Call on a happy moment: a win, a level up, a big reward.</summary>
        public void RecordPositive() { state.positives++; Persist(); }

        public bool IsEligible
        {
            get
            {
                if (state.reviewed || state.declines >= rules.maxDeclines || prompting) return false;
                long now = utc();
                if (state.positives < rules.positiveEvents || state.sessions < rules.minSessions) return false;
                if (now - state.installedAt < rules.minDaysSinceInstall * 86400L) return false;
                if (state.declines > 0 && now - state.lastDeclinedAt < rules.daysAfterDecline * 86400L) return false;
                return true;
            }
        }

        public async Task<RatePromptOutcome> TryPromptAsync()
        {
            if (!IsEligible) return RatePromptOutcome.NotEligible;
            prompting = true;
            try
            {
                if (rules.usePrePrompt)
                {
                    if (popups == null) return RatePromptOutcome.Unavailable;
                    var answer = await popups.Enqueue("rate_prompt", new PopupContent { title = rules.title, message = rules.message, accept = rules.accept, cancel = rules.cancel }, 10, "home");
                    if (answer == PopupResult.Unavailable || answer == PopupResult.Cancelled) return RatePromptOutcome.Unavailable;
                    if (answer == PopupResult.Dismissed)
                    {
                        state.declines++;
                        state.lastDeclinedAt = utc();
                        state.positives = 0;
                        Persist();
                        return RatePromptOutcome.Declined;
                    }
                }
                // Platforms never tell whether a review was written; asking once is the polite limit.
                state.reviewed = true;
                Persist();
                await reviews.RequestReviewAsync();
                return RatePromptOutcome.Reviewed;
            }
            finally { prompting = false; }
        }

        private void Persist()
        {
            try { saves.Save(slot, state, 1); }
            catch (Exception error) { Debug.LogWarning("Rate prompt state not saved: " + error.Message); }
        }
    }
}
