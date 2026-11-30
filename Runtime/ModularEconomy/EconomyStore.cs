using System;
using System.Collections.Generic;
using System.Linq;
using BaseUnity.Save;
using UnityEngine;
namespace BaseUnity.EconomyModules
{
    [Serializable] public sealed class EconomyEntry { public string key; public long value; }

    [Serializable] public sealed class EconomyState
    {
        public List<EconomyEntry> values = new List<EconomyEntry>();
        /// <summary>Receipts kept forever: one-time grants, store purchases.</summary>
        public List<string> receipts = new List<string>();
        /// <summary>High-volume receipts, oldest first; trimmed to the store's capacity.</summary>
        public List<string> recentReceipts = new List<string>();
    }

    public readonly struct EconomyCommit
    {
        public readonly string Receipt;
        private readonly Dictionary<string, long> before, after;
        internal EconomyCommit(string receipt, Dictionary<string, long> before, Dictionary<string, long> after)
        { Receipt = receipt; this.before = before; this.after = after; }

        public IEnumerable<KeyValuePair<string, long>> Gains()
        {
            foreach (var entry in after)
            {
                before.TryGetValue(entry.Key, out long old);
                if (entry.Value > old) yield return new KeyValuePair<string,long>(entry.Key, entry.Value - old);
            }
        }
    }

    public enum TransactionResult { Success, Duplicate, Rejected }
    public enum RewardKind { Currency, Item }

    /// <summary>
    /// Permanent receipts block a replay forever. Recent receipts only block replays among the newest
    /// <see cref="EconomyStore.RecentReceiptCapacity"/> transactions; use them for high-volume events whose
    /// transaction also checks state (cooldowns, claimed flags, unique run IDs).
    /// </summary>
    public enum ReceiptRetention { Permanent, Recent }

    [Serializable] public sealed class EconomyReward
    {
        public RewardKind kind;
        public string id = "coin";
        public long amount = 1;

        public void Validate()
        {
            EconomyStore.ValidateId(id);
            if (amount <= 0 || !Enum.IsDefined(typeof(RewardKind), kind)) throw new ArgumentException("Invalid reward");
        }

        public EconomyReward Copy() => new EconomyReward { kind = kind, id = id, amount = amount };
    }

    /// <summary>A transaction is a private working copy; retaining it cannot mutate committed state.</summary>
    public sealed class EconomyTransaction
    {
        private readonly Dictionary<string, long> values;
        internal EconomyTransaction(Dictionary<string, long> values) { this.values = values; }

        public long Read(string key)
        {
            EconomyStore.ValidateKey(key);
            return values.TryGetValue(key, out var value) ? value : 0;
        }

        public void Write(string key, long value)
        {
            EconomyStore.ValidateKey(key);
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            values[key] = value;
        }

        /// <summary>Removes a key; reading it afterwards returns 0.</summary>
        public bool Delete(string key)
        {
            EconomyStore.ValidateKey(key);
            return values.Remove(key);
        }

        public string[] Keys(string prefix)
        {
            EconomyStore.ValidateKey(prefix);
            return values.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        }

        public long Balance(string currency) { EconomyStore.ValidateId(currency); return Read("money:" + currency); }
        public long Owned(string item) { EconomyStore.ValidateId(item); return Read("item:" + item); }

        public bool Spend(string currency, long amount)
        {
            if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
            long current = Balance(currency);
            if (current < amount) return false;
            Write("money:" + currency, current - amount);
            return true;
        }

        public void Grant(IEnumerable<EconomyReward> rewards)
        {
            if (rewards == null) throw new ArgumentNullException(nameof(rewards));
            foreach (var reward in rewards)
            {
                reward.Validate();
                string key = (reward.kind == RewardKind.Currency ? "money:" : "item:") + reward.id;
                Write(key, checked(Read(key) + reward.amount));
            }
        }
    }

    /// <summary>Main thread only. Currency, items, progress and receipts are committed in one save.</summary>
    public sealed class EconomyStore : IDisposable
    {
        public const int DefaultRecentReceiptCapacity = 512;

        private readonly ISaveStore saves;
        private readonly string slot;
        private Dictionary<string, long> values;
        private HashSet<string> permanent;
        private HashSet<string> recentSet;
        private Queue<string> recent;
        private bool busy, disposed;

        public event Action Changed;
        public event Action<EconomyCommit> Committed;
        public event Action<Exception> ObserverError;
        public int RecentReceiptCapacity { get; }
        public int PermanentReceiptCount => permanent.Count;
        public int RecentReceiptCount => recent.Count;
        public string[] SnapshotRecentReceipts() => recent.ToArray();

        public EconomyStore(ISaveStore saves, string slot = "baseunity_modular_economy", int recentReceiptCapacity = DefaultRecentReceiptCapacity)
        {
            this.saves = saves ?? throw new ArgumentNullException(nameof(saves));
            this.slot = slot;
            if (recentReceiptCapacity < 1) throw new ArgumentOutOfRangeException(nameof(recentReceiptCapacity));
            RecentReceiptCapacity = recentReceiptCapacity;

            EconomyState state;
            if (saves is JsonSaveStore json)
            {
                if (json.LoadVersioned(slot, out state, 1, Valid) == SaveLoadState.Missing) state = new EconomyState();
            }
            else if (!saves.TryLoad(slot, out state)) state = new EconomyState();
            if (!Valid(state)) throw new InvalidOperationException("Invalid economy save; refusing to overwrite");
            Apply(state);
        }

        private void Apply(EconomyState state)
        {
            values = state.values.ToDictionary(e => e.key, e => e.value, StringComparer.Ordinal);
            permanent = new HashSet<string>(state.receipts, StringComparer.Ordinal);
            recent = new Queue<string>(state.recentReceipts ?? new List<string>());
            recentSet = new HashSet<string>(recent, StringComparer.Ordinal);
        }

        private static bool Valid(EconomyState value)
        {
            if (value == null || value.values == null || value.receipts == null) return false;
            // Saves written before v0.28 have no recent list.
            var recentList = value.recentReceipts ?? new List<string>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in value.values)
                if (entry == null || !Safe(entry.key, 512) || entry.value < 0 || !keys.Add(entry.key)) return false;
            var receipts = new HashSet<string>(StringComparer.Ordinal);
            foreach (var receipt in value.receipts.Concat(recentList))
                if (!Safe(receipt, 512) || !receipts.Add(receipt)) return false;
            return true;
        }

        private static bool Safe(string id, int length) => !string.IsNullOrWhiteSpace(id) && id.Length <= length && !id.Any(char.IsControl);

        public static void ValidateId(string id)
        {
            if (!Safe(id, 64) || id.Any(c => !(char.IsLetterOrDigit(c) || c == '_' || c == '-')))
                throw new ArgumentException("ID: 1-64 letters, digits, underscore or hyphen");
        }

        public static void ValidateKey(string key) { if (!Safe(key, 512)) throw new ArgumentException("Invalid transaction key/receipt"); }

        public string[] Keys(string prefix)
        {
            ValidateKey(prefix);
            return values.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        }

        public long Read(string key) { ValidateKey(key); return values.TryGetValue(key, out var value) ? value : 0; }
        public long Balance(string currency) { ValidateId(currency); return Read("money:" + currency); }
        public long Owned(string item) { ValidateId(item); return Read("item:" + item); }
        public bool HasReceipt(string receipt) { ValidateKey(receipt); return permanent.Contains(receipt) || recentSet.Contains(receipt); }

        public TransactionResult Spend(string currency, long amount, string receipt)
        {
            if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
            return Transact(receipt, tx => tx.Spend(currency, amount));
        }

        public TransactionResult Grant(string receipt, params EconomyReward[] rewards) => Transact(receipt, tx => { tx.Grant(rewards); return true; });

        public TransactionResult Transact(string receipt, Func<EconomyTransaction, bool> change) => Transact(receipt, change, ReceiptRetention.Permanent);

        public TransactionResult Transact(string receipt, Func<EconomyTransaction, bool> change, ReceiptRetention retention)
        {
            if (disposed) throw new ObjectDisposedException(nameof(EconomyStore));
            ValidateKey(receipt);
            if (change == null) throw new ArgumentNullException(nameof(change));
            if (!Enum.IsDefined(typeof(ReceiptRetention), retention)) throw new ArgumentOutOfRangeException(nameof(retention));
            if (busy) return TransactionResult.Rejected;
            if (HasReceipt(receipt)) return TransactionResult.Duplicate;

            var previous = values;
            busy = true;
            try
            {
                var working = new Dictionary<string, long>(values, StringComparer.Ordinal);
                try { if (!change(new EconomyTransaction(working))) return TransactionResult.Rejected; }
                catch (OverflowException) { return TransactionResult.Rejected; }

                var nextPermanent = permanent;
                var nextRecent = recent;
                if (retention == ReceiptRetention.Permanent) nextPermanent = new HashSet<string>(permanent, StringComparer.Ordinal) { receipt };
                else
                {
                    nextRecent = new Queue<string>(recent);
                    nextRecent.Enqueue(receipt);
                    while (nextRecent.Count > RecentReceiptCapacity) nextRecent.Dequeue();
                }

                // The callback's transaction keeps a reference to 'working'; snapshot again for the committed state.
                var committed = new Dictionary<string, long>(working, StringComparer.Ordinal);
                saves.Save(slot, ToState(committed, nextPermanent, nextRecent), 1);
                values = committed;
                permanent = nextPermanent;
                if (!ReferenceEquals(nextRecent, recent)) { recent = nextRecent; recentSet = new HashSet<string>(recent, StringComparer.Ordinal); }
            }
            finally { busy = false; }

            if (Committed != null)
            {
                var commit = new EconomyCommit(receipt, previous, values);
                foreach (Action<EconomyCommit> observer in Committed.GetInvocationList())
                    try { observer(commit); }
                    catch (Exception error) { try { ObserverError?.Invoke(error); } catch { } }
            }
            if (Changed != null)
                foreach (Action observer in Changed.GetInvocationList())
                    try { observer(); }
                    catch (Exception error) { try { ObserverError?.Invoke(error); } catch { } }
            return TransactionResult.Success;
        }

        private static EconomyState ToState(Dictionary<string, long> values, HashSet<string> permanent, Queue<string> recent) => new EconomyState
        {
            values = values.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new EconomyEntry { key = x.Key, value = x.Value }).ToList(),
            receipts = permanent.OrderBy(x => x, StringComparer.Ordinal).ToList(),
            recentReceipts = recent.ToList()
        };

        public void Dispose() { disposed = true; Changed = null; Committed = null; ObserverError = null; }
    }
}
