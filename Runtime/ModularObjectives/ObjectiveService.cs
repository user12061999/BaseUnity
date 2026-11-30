using System;
using System.Linq;
using BaseUnity.Core;
using UnityEngine;
namespace BaseUnity.EconomyModules
{
    public readonly struct GameplayProgressEvent
    {
        public readonly string eventId,receipt;
        public readonly long amount;
        public GameplayProgressEvent(string eventId,long amount,string receipt) { this.eventId=eventId;this.amount=amount;this.receipt=receipt; }
    }
    [Serializable] public sealed class ObjectiveDefinition
    {
        public string id="win_3",title="Win 3 games",eventId="win";
        public long target=3;
        public bool dailyReset;
        public EconomyReward[] rewards={new EconomyReward { amount=100 }};
    }
    public abstract class ObjectiveCatalog : ScriptableObject { public ObjectiveDefinition[] objectives=new ObjectiveDefinition[0]; }
    public sealed class ObjectiveStatus
    {
        public string id,title;
        public long progress,target;
        public bool claimed;
        public EconomyReward[] rewards;
        public bool CanClaim => progress>=target&&!claimed;
    }
    public abstract class ObjectiveService : IDisposable
    {
        private readonly EconomyStore store;
        private readonly string group;
        private readonly ObjectiveDefinition[] definitions;
        private readonly Func<long> clock;
        private readonly IDisposable subscription;
        private readonly Func<bool> trusted;
        protected ObjectiveService(EconomyStore store,string group,ObjectiveDefinition[] definitions,bool allowDaily,EventBus events=null,Func<long> utcSeconds=null,Func<bool> trusted=null)
        {
            this.trusted = trusted;
            this.store=store??throw new ArgumentNullException(nameof(store));this.group=group;clock=utcSeconds??(()=>DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            this.definitions=(definitions??throw new ArgumentNullException(nameof(definitions))).Select(x=> {
                if(x==null)throw new ArgumentException("Null objective");EconomyStore.ValidateId(x.id);EconomyStore.ValidateId(x.eventId);
                if(x.target<=0||(!allowDaily&&x.dailyReset)||x.rewards==null||x.rewards.Length==0)throw new ArgumentException("Invalid objective");foreach(var r in x.rewards)r.Validate();
                return new ObjectiveDefinition { id=x.id,title=x.title,eventId=x.eventId,target=x.target,dailyReset=x.dailyReset,rewards=x.rewards.Select(r=>r.Copy()).ToArray() };
            }).ToArray();
            if(this.definitions.Select(x=>x.id).Distinct().Count()!=this.definitions.Length)throw new ArgumentException("Duplicate objective ID");
            if (allowDaily) PreserveLegacyClaims();
            if(events!=null)subscription=events.Subscribe<GameplayProgressEvent>(e=>Record(e.eventId,e.amount,e.receipt));
        }
        private void PreserveLegacyClaims()
        {
            var claims = new System.Collections.Generic.List<(ObjectiveDefinition objective, long day)>();
            var recent = store.SnapshotRecentReceipts();
            long activeDay = store.Read(group + ":day");
            foreach (var d in definitions.Where(d => d.dailyReset))
            {
                void Remember(long day)
                {
                    if ((store.Read(ClaimBucket(d, day)) & (1L << (int)(day % 63))) == 0)
                        claims.Add((d, day));
                }
                if (store.Read(Key(d, activeDay) + ":claimed") != 0) Remember(activeDay);
                string prefix = group + ":" + d.id + ":";
                foreach (string receipt in recent)
                {
                    if (!receipt.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    var parts = receipt.Substring(prefix.Length).Split(':');
                    if (parts.Length == 2 && parts[1] == "reward" && long.TryParse(parts[0], out long day) && day >= 0) Remember(day);
                }
            }
            if (claims.Count == 0) return;
            var result = store.Transact(group + ":claim-history:" + Guid.NewGuid().ToString("N"), tx =>
            {
                foreach (var claim in claims) MarkClaim(tx, claim.objective, claim.day);
                return true;
            }, ReceiptRetention.Recent);
            if (result != TransactionResult.Success) throw new InvalidOperationException("Could not preserve daily claim history.");
        }

        public long ReconcileDay()
        {
            long today = Math.Max(0, clock()) / 86400;
            long previous = store.Read(group + ":day");
            if (previous <= today || trusted == null || !trusted()) return Math.Max(today, previous);

            // Move the active quest period without paying a second reward during the correction.
            var result = store.Transact(group + ":correct:" + Guid.NewGuid().ToString("N"), tx =>
            {
                foreach (var d in definitions.Where(d => d.dailyReset))
                {
                    string oldKey = Key(d, previous), key = Key(d, today);
                    tx.Write(key + ":progress", Math.Max(tx.Read(key + ":progress"), tx.Read(oldKey + ":progress")));
                    bool previousClaimed = Claimed(d, previous);
                    if (previousClaimed || Claimed(d, today))
                    {
                        MarkClaim(tx, d, today);
                        if (previousClaimed) MarkClaim(tx, d, previous);
                        tx.Write(key + ":claimed", 1);
                    }
                }
                PruneOtherDays(tx, today);
                tx.Write(group + ":day", today);
                return true;
            }, ReceiptRetention.Recent);
            return result == TransactionResult.Success ? today : previous;
        }

        // One positive long holds 63 UTC claim days. Pruning daily progress preserves this history.
        private string ClaimBucket(ObjectiveDefinition d, long day) => group + ".claims:" + day / 63 + ":" + d.id;
        private void MarkClaim(EconomyTransaction tx, ObjectiveDefinition d, long day)
        {
            string bucket = ClaimBucket(d, day);
            tx.Write(bucket, tx.Read(bucket) | (1L << (int)(day % 63)));
        }
        private bool Claimed(ObjectiveDefinition d, long day)
        {
            string key = Key(d, day);
            return store.Read(key + ":claimed") != 0 || store.HasReceipt(key + ":reward") ||
                   (d.dailyReset && (store.Read(ClaimBucket(d, day)) & (1L << (int)(day % 63))) != 0);
        }
        private string Key(ObjectiveDefinition d,long day) => group+":"+d.id+(d.dailyReset?":"+day:"");
        public ObjectiveStatus[] Statuses
        {
            get
            {
                long day = ReconcileDay();
                return definitions.Select(d => new ObjectiveStatus { id=d.id, title=d.title, target=d.target,
                    progress=store.Read(Key(d,day)+":progress"), claimed=Claimed(d,day), rewards=d.rewards.Select(r=>r.Copy()).ToArray() }).ToArray();
            }
        }
        public TransactionResult Record(string eventId,long amount,string receipt)
        {
            EconomyStore.ValidateId(eventId);EconomyStore.ValidateKey(receipt);if(amount<=0)throw new ArgumentOutOfRangeException(nameof(amount));
            var matches=definitions.Where(d=>d.eventId==eventId).ToArray();if(matches.Length==0)return TransactionResult.Rejected;
            long day=ReconcileDay();
            return store.Transact(group+":event:"+receipt,tx=> {
                PruneOtherDays(tx,day);tx.Write(group+":day",day);
                foreach(var d in matches) { string key=Key(d,day)+":progress";long previous=tx.Read(key);tx.Write(key,previous>=d.target?previous:previous+Math.Min(amount,d.target-previous)); }
                return true;
            },ReceiptRetention.Recent);
        }
        public TransactionResult Claim(string id)
        {
            var d=definitions.FirstOrDefault(x=>x.id==id)??throw new ArgumentException("Unknown objective");long day=ReconcileDay();string key=Key(d,day);
            if (Claimed(d,day)) return TransactionResult.Duplicate;
            return store.Transact(key+":reward",tx=> {
                if(tx.Read(key+":progress")<d.target||tx.Read(key+":claimed")!=0)return false;
                PruneOtherDays(tx,day);tx.Grant(d.rewards);tx.Write(key+":claimed",1);tx.Write(group+":day",day);
                if (d.dailyReset) MarkClaim(tx,d,day);
                return true;
            },ReceiptRetention.Recent);
        }
        /// <summary>Daily objectives keep only the current day's keys so the save does not grow every day.</summary>
        private void PruneOtherDays(EconomyTransaction tx,long day)
        {
            string current=":"+day+":";
            foreach(var d in definitions)
            {
                if(!d.dailyReset)continue;
                string prefix=group+":"+d.id+":";
                foreach(string key in tx.Keys(prefix))
                    if(string.CompareOrdinal(key,prefix.Length-1,current,0,current.Length)!=0)tx.Delete(key);
            }
        }
        public void Dispose() { subscription?.Dispose(); }
    }
}
