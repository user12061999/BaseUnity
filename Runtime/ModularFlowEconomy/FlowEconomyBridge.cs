using System;
using System.Collections.Generic;
using System.Linq;
using BaseUnity.Core;
using BaseUnity.Flow;
using BaseUnity.EconomyModules;
namespace BaseUnity.FlowEconomy
{
    public sealed class FlowEconomyBridge : IDisposable
    {
        private readonly GameFlowService flow;
        private readonly EconomyStore store;
        private readonly EventBus events;
        private readonly EconomyReward[] win,lose;
        private readonly bool progress;
        private readonly Dictionary<string,GameOutcome> memory=new Dictionary<string,GameOutcome>();
        private readonly IDisposable guard;
        private bool busy,disposed;
        /// <summary>Optional level-specific rewards and progress, committed together with the outcome receipt.</summary>
        public Action<EconomyTransaction, GameOutcome> ApplyLevelOutcome { get; set; }
        // Subscribers may retire durable run state in the same transaction as its rewards.
        public event Action<EconomyTransaction, GameOutcome> OutcomeCommitting;
        public string LastError { get; private set; }
        public bool HasPending => memory.Count>0||store.Keys("flow:").Any(k=>k.EndsWith(":pending",StringComparison.Ordinal)&&store.Read(k)>0);
        public FlowEconomyBridge(GameFlowService flow,EconomyStore store,EventBus events,FlowRewardConfig config)
        {
            this.flow=flow??throw new ArgumentNullException(nameof(flow));this.store=store??throw new ArgumentNullException(nameof(store));this.events=events??throw new ArgumentNullException(nameof(events));
            if(!config)throw new ArgumentNullException(nameof(config));
            win=Clone(config.winRewards);lose=Clone(config.loseRewards);progress=config.publishProgress;
            CompactDeliveredRuns();
            guard=flow.GuardResults(()=>!HasPending);flow.Completed+=Complete;
        }
        public const string BestWonLevelKey="flow.stats:best_won_level",RunsKey="flow.stats:runs",WinsKey="flow.stats:wins";
        /// <summary>Folds a delivered run into aggregate stats and removes its per-run keys.</summary>
        private static void Archive(EconomyTransaction tx,string key)
        {
            bool won=tx.Read(key+":won")==1;long level=tx.Read(key+":level");
            tx.Write(RunsKey,checked(tx.Read(RunsKey)+1));
            if(won) { tx.Write(WinsKey,checked(tx.Read(WinsKey)+1));tx.Write(BestWonLevelKey,Math.Max(tx.Read(BestWonLevelKey),level)); }
            foreach(string suffix in new[]{":pending",":won",":level",":progress"})tx.Delete(key+suffix);
        }
        /// <summary>Saves from v0.27 kept every delivered run; fold them once so lookups stay small.</summary>
        private void CompactDeliveredRuns()
        {
            bool Delivered(string k) => k.EndsWith(":pending",StringComparison.Ordinal)&&store.Read(k)==0;
            if(!store.Keys("flow:").Any(Delivered))return;
            store.Transact("flow.compact:"+Guid.NewGuid().ToString("N"),tx=> {
                foreach(string pending in tx.Keys("flow:").Where(k=>k.EndsWith(":pending",StringComparison.Ordinal)&&tx.Read(k)==0))
                    Archive(tx,pending.Substring(0,pending.Length-8));
                return true;
            },ReceiptRetention.Recent);
        }
        private static EconomyReward[] Clone(EconomyReward[] rewards)
        { if(rewards==null)throw new ArgumentException("Reward array is required");foreach(var r in rewards) { if(r==null)throw new ArgumentException("Null reward");r.Validate(); }return rewards.Select(r=>r.Copy()).ToArray(); }
        private void Complete(GameOutcome outcome) { memory[outcome.runId]=outcome;RetryPending(); }
        public bool RetryPending()
        {
            if(disposed||busy)return false;busy=true;bool success=false;
            try {
                foreach(var outcome in memory.Values.ToArray()) {
                    string key="flow:"+outcome.runId;
                    var result=store.Transact(key+":reward",tx=> {
                        if (ApplyLevelOutcome == null) tx.Grant(outcome.won?win:lose);
                        else ApplyLevelOutcome(tx, outcome);
                        OutcomeCommitting?.Invoke(tx, outcome);
                        tx.Write(key+":pending",1);tx.Write(key+":won",outcome.won?1:0);tx.Write(key+":level",outcome.level);tx.Write(key+":progress",progress?1:0);return true;
                    },ReceiptRetention.Recent);
                    if(result==TransactionResult.Rejected)throw new InvalidOperationException("Outcome transaction rejected");memory.Remove(outcome.runId);
                }
                foreach(string pending in store.Keys("flow:").Where(k=>k.EndsWith(":pending",StringComparison.Ordinal)&&store.Read(k)>0)) {
                    string key=pending.Substring(0,pending.Length-8);
                    if(store.Read(key+":progress")!=0) {
                        events.Publish(new GameplayProgressEvent("play",1,key+":play"));
                        events.Publish(new GameplayProgressEvent(store.Read(key+":won")==1?"win":"lose",1,key+":result"));
                    }
                    var result=store.Transact(key+":delivered",tx=> { Archive(tx,key);return true; },ReceiptRetention.Recent);
                    if(result==TransactionResult.Rejected)throw new InvalidOperationException("Outcome acknowledgement rejected");
                }
                LastError=null;success=!HasPending;return success;
            } catch(Exception error) { LastError=error.Message;return false; }
            finally { busy=false;if(success)flow.RefreshNavigation(); }
        }
        public void Dispose() { if(disposed)return;disposed=true;flow.Completed-=Complete;guard.Dispose(); }
    }
}
