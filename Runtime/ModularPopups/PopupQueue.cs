using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BaseUnity.Popups
{
    public enum PopupResult { Accepted, Dismissed, Cancelled, Unavailable }

    public sealed class PopupContent
    {
        public string title, message, accept = "OK", cancel = "Cancel";
        /// <summary>Hide the cancel button (information popups).</summary>
        public bool acceptOnly;
        public PopupContent Copy() => new PopupContent { title = title, message = message, accept = accept, cancel = cancel, acceptOnly = acceptOnly };
    }

    public sealed class PopupRequest
    {
        public string Id { get; internal set; }
        public string Scope { get; internal set; }
        public int Priority { get; internal set; }
        public PopupContent Content { get; internal set; }
    }

    /// <summary>
    /// Main-thread queue shared by every feature that needs to ask the player something (rewards, rate-us, errors).
    /// Priority orders waiting entries and never preempts the popup on screen. Requests fail fast with
    /// <see cref="PopupResult.Unavailable"/> while no presenter is attached, so features never wait on a missing UI.
    /// </summary>
    public sealed class PopupQueue : IDisposable
    {
        private sealed class Entry
        {
            public PopupRequest request;
            public long sequence;
            public readonly TaskCompletionSource<PopupResult> completion = new TaskCompletionSource<PopupResult>();
            public CancellationTokenRegistration cancellation;
        }

        private sealed class Scope : IDisposable
        {
            private Action release;
            public Scope(Action release) { this.release = release; }
            public void Dispose() { var action = release; release = null; action?.Invoke(); }
        }

        private readonly int capacity;
        private readonly List<Entry> pending = new List<Entry>();
        private readonly SynchronizationContext context = SynchronizationContext.Current;
        private Entry active;
        private int presenters, suspensions;
        private long sequence;
        private bool disposed;

        public PopupRequest Active => active?.request;
        public bool IsSuspended => suspensions > 0;
        public bool HasPresenter => presenters > 0;
        public int PendingCount => pending.Count;
        public event Action Changed;

        public PopupQueue(int capacity = 8)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            this.capacity = capacity;
        }

        /// <summary>Called by a popup view while it is alive. When the last presenter leaves, queued popups are cancelled.</summary>
        public IDisposable AttachPresenter()
        {
            if (disposed) return new Scope(null);
            presenters++;
            Changed?.Invoke();
            return new Scope(() => { if (--presenters == 0) CancelAll(); });
        }

        /// <summary>Holds popups back (loading screens, tutorials). Queued entries show after every suspension is disposed.</summary>
        public IDisposable Suspend()
        {
            suspensions++;
            Changed?.Invoke();
            return new Scope(() => { suspensions = Math.Max(0, suspensions - 1); Pump(); Changed?.Invoke(); });
        }

        public Task<PopupResult> Enqueue(string id, PopupContent content, int priority = 0, string scope = "game", CancellationToken cancellation = default)
        {
            if (disposed || presenters == 0 || content == null || string.IsNullOrWhiteSpace(id) || cancellation.IsCancellationRequested)
                return Task.FromResult(PopupResult.Unavailable);
            var existing = active?.request.Id == id ? active : pending.FirstOrDefault(x => x.request.Id == id);
            if (existing != null) return existing.completion.Task;
            if (pending.Count + (active == null ? 0 : 1) >= capacity) return Task.FromResult(PopupResult.Unavailable);

            var entry = new Entry
            {
                sequence = sequence++,
                request = new PopupRequest { Id = id, Scope = scope, Priority = priority, Content = content.Copy() }
            };
            pending.Add(entry);
            entry.cancellation = cancellation.Register(() =>
            {
                if (context != null && SynchronizationContext.Current != context) context.Post(_ => Cancel(entry), null);
                else Cancel(entry);
            });
            Pump();
            return entry.completion.Task;
        }

        private void Pump()
        {
            if (disposed || active != null || IsSuspended || pending.Count == 0) return;
            active = pending.OrderByDescending(x => x.request.Priority).ThenBy(x => x.sequence).First();
            pending.Remove(active);
            Changed?.Invoke();
        }

        /// <summary>Presenter reports the player's choice for the popup on screen.</summary>
        public bool Resolve(string id, bool accepted)
        {
            if (active == null || active.request.Id != id || IsSuspended) return false;
            Finish(active, accepted ? PopupResult.Accepted : PopupResult.Dismissed);
            return true;
        }

        private void Cancel(Entry entry) { if (entry == active || pending.Contains(entry)) Finish(entry, PopupResult.Cancelled); }

        private void Finish(Entry entry, PopupResult result)
        {
            if (active == entry) active = null; else pending.Remove(entry);
            entry.cancellation.Dispose();
            Pump();
            Changed?.Invoke();
            entry.completion.TrySetResult(result);
        }

        /// <summary>Cancels everything opened for one scope, for example "ingame" when leaving the level.</summary>
        public void CancelScope(string scope)
        {
            var entries = pending.Where(x => x.request.Scope == scope).ToList();
            if (active?.request.Scope == scope) entries.Add(active);
            foreach (var entry in entries) Cancel(entry);
        }

        public void CancelAll()
        {
            var entries = pending.ToList();
            pending.Clear();
            if (active != null) entries.Add(active);
            active = null;
            foreach (var entry in entries) { entry.cancellation.Dispose(); entry.completion.TrySetResult(PopupResult.Cancelled); }
            Changed?.Invoke();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            CancelAll();
            Changed = null;
        }
    }

    /// <summary>Red-dot counters keyed by ID ("shop", "quests"). In-game only; never sends OS notifications.</summary>
    public sealed class BadgeBoard
    {
        public const int Capacity = 128;
        private readonly Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
        public event Action<string> Changed;

        public int Count(string id) => id != null && counts.TryGetValue(id, out var count) ? count : 0;

        public void Set(string id, int count)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 80) throw new ArgumentException("A short badge ID is required", nameof(id));
            count = Math.Max(0, count);
            if (Count(id) == count) return;
            if (count == 0) counts.Remove(id);
            else
            {
                if (!counts.ContainsKey(id) && counts.Count >= Capacity) throw new InvalidOperationException("Badge capacity reached");
                counts[id] = count;
            }
            Changed?.Invoke(id);
        }
    }
}
