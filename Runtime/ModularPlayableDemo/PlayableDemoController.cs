using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using BaseUnity.Core;
using BaseUnity.Flow;
using BaseUnity.EconomyModules;
using BaseUnity.Energy;
using BaseUnity.Levels;
using UnityEngine;
using UnityEngine.UI;
namespace BaseUnity.Demo
{
    /// <summary>Optional sample only: tap targets before the timer expires. Uses the same services as the Home popups.</summary>
    public sealed class PlayableDemoController : MonoBehaviour
    {
        public PlayableDemoConfig config;
        public RectTransform board,target;
        public Text scoreLabel,timeLabel,statusLabel,winSummary,loseSummary;
        public Button refillButton;
        public LevelPreviewCard preview;
        public Text winTitle, nextCostLabel, loseProgressLabel;
        public Button nextLevelButton;
        private readonly SortedDictionary<string,long> rewardTotals = new SortedDictionary<string,long>(StringComparer.Ordinal);
        private string resultReward;
        private GameFlowService flow;
        private EconomyStore store;
        private EnergyService energy;
        private LevelCatalog catalog;

        private bool ready,busy,paid;
        private string activeRun;
        private int score,goal,cost,firstTarget,step,refillAmount;
        private float remaining,seconds,nextRefresh;
        private long refillPrice;
        private void OnEnable() { Bind(); }
        private void Bind()
        {
            if(ready)return;var root=ModuleBootstrap.Instance;if(!root||!root.IsReady)return;
            try {
                if(!config||!board||!target)throw new InvalidOperationException("Assign demo config, board and target");config.Validate();
                flow=root.Services.Get<GameFlowService>();store=root.Services.Get<EconomyStore>();energy=root.Services.Get<EnergyService>();
                cost=config.energyPerRun;firstTarget=config.firstTargetCount;step=config.additionalTargetsPerLevel;seconds=config.roundSeconds;refillAmount=config.refillAmount;refillPrice=config.refillCoinPrice;
                root.Services.TryGet(out catalog);
                if (catalog ? catalog.levels.Any(level => level.energyCost > energy.Capacity) : cost > energy.Capacity)
                    throw new InvalidOperationException("Run energy cost exceeds capacity");
                if (!catalog && (flow.Phase==GamePhase.Bootstrap||flow.Phase==GamePhase.Home)) {
                    long highest=Math.Max(store.Read("flow.stats:best_won_level"),store.Keys("flow:").Where(k=>k.EndsWith(":level",StringComparison.Ordinal)&&store.Read(k.Substring(0,k.Length-6)+":won")==1).Select(store.Read).DefaultIfEmpty(0).Max());
                    int level=(int)Math.Min(flow.LevelCount,Math.Max(store.Read("demo:level"),highest>=flow.LevelCount?flow.LevelCount:highest+1));
                    flow.RestoreLevel(Math.Max(1,level));
                }
                ready=true;flow.Changed+=FlowChanged;store.Changed+=Refresh;store.Committed+=RecordRewards;FlowChanged();
            } catch(Exception error) { if(statusLabel)statusLabel.text=error.Message;Debug.LogException(error,this);enabled=false; }
        }
        private void OnDisable() { if(flow!=null)flow.Changed-=FlowChanged;if(store!=null) { store.Changed-=Refresh;store.Committed-=RecordRewards; }ready=false; }
        private void Update()
        {
            if(!ready) { Bind();return; }
            if(flow.CanPlay&&paid) {
                remaining=Math.Max(0,remaining-UnityEngine.Time.deltaTime);
                if(timeLabel)timeLabel.text="Time: "+Math.Ceiling(remaining)+"s";
                if(remaining<=0)flow.Lose();
            }
            if(UnityEngine.Time.unscaledTime>=nextRefresh) { nextRefresh=UnityEngine.Time.unscaledTime+.5f;Refresh(); }
        }
        private void FlowChanged()
        {
            if(flow.Phase==GamePhase.Playing||flow.Phase==GamePhase.Paused) {
                if(activeRun!=flow.RunId) {
                    activeRun=flow.RunId;score=0;paid=false;
                    resultReward = null;
                    rewardTotals.Clear();
                    var level = catalog ? catalog.levels[flow.Level - 1] : null;
                    remaining = level?.seconds ?? seconds;
                    goal = level?.targets ?? (int)Math.Min(10000,(long)firstTarget+(long)(flow.Level-1)*step);
                    cost = level?.energyCost ?? config.energyPerRun;
                    if(statusLabel)statusLabel.text="";
                }
                if(flow.Phase==GamePhase.Playing) { if(!paid&&!PayEntry()) { flow.Pause();return; }MoveTarget(); }
            }
            Refresh();
        }
        private bool PayEntry()
        {
            try {
                var result=store.Transact("demo.entry:"+activeRun,tx=> { if(cost > 0 && !energy.ConsumeInto(tx,cost))return false;tx.Write("demo:level",flow.Level);return true; },ReceiptRetention.Recent);
                if(result==TransactionResult.Rejected) { if(statusLabel)statusLabel.text="Not enough energy";return false; }
                paid=true;return true;
            } catch(Exception error) { if(statusLabel)statusLabel.text="Could not save. Please retry.";Debug.LogException(error,this);return false; }
        }
        private void Refresh()
        {
            if(!ready)return;
            if(scoreLabel)scoreLabel.text="Targets: "+score+" / "+Math.Max(1,goal);
            if(refillButton) {
                refillButton.interactable=flow.Phase==GamePhase.Home&&energy.Current<energy.Capacity&&store.Balance("coin")>=refillPrice;
                var label=refillButton.GetComponentInChildren<Text>();if(label)label.text="Refill "+refillPrice+" coin";
            }
            if (preview && flow.Phase == GamePhase.Home)
            {
                var level = catalog ? catalog.levels[flow.Level - 1] : null;
                int required = level?.energyCost ?? config.energyPerRun;
                int targets = level?.targets ?? (int)Math.Min(10000, (long)firstTarget + (long)(flow.Level - 1) * step);
                preview.Show(flow.Level, flow.LevelCount, targets, level?.seconds ?? seconds, required,
                    energy.SecondsUntil(required), refillPrice, energy.Current < energy.Capacity && store.Balance("coin") >= refillPrice);
            }
            if (flow.Phase == GamePhase.Won || flow.Phase == GamePhase.Lost) RefreshResult();
        }

        private void RecordRewards(EconomyCommit commit)
        {
            if (activeRun == null || resultReward != null) return;
            string run = "flow:" + activeRun;
            bool xp = commit.Receipt.StartsWith("progression:", StringComparison.Ordinal) &&
                      commit.Receipt.EndsWith(":xp:event:" + run + ":result", StringComparison.Ordinal);
            if (!xp && commit.Receipt != run + ":reward") return;
            foreach (var gain in commit.Gains())
            {
                string key = gain.Key;
                if (!key.StartsWith("money:", StringComparison.Ordinal) && !key.StartsWith("item:", StringComparison.Ordinal)
                    && !(xp && key.EndsWith(":xp", StringComparison.Ordinal))) continue;
                rewardTotals.TryGetValue(key, out long previous);
                rewardTotals[key] = previous + gain.Value;
            }
        }

        private string ReceivedRewards()
        {
            if (rewardTotals.Count == 0) return "No rewards";
            return "Rewards: " + string.Join(", ", rewardTotals.Select(pair =>
                $"+{pair.Value} " + (pair.Key.StartsWith("progression:", StringComparison.Ordinal) ? "XP" : pair.Key.Substring(pair.Key.IndexOf(':') + 1))));
        }

        private void RefreshResult()
        {
            bool won = flow.Phase == GamePhase.Won;
            bool last = flow.Level == flow.LevelCount;
            if (resultReward == null && flow.CanLeaveResult) resultReward = ReceivedRewards();
            var summary = won ? winSummary : loseSummary;
            if (summary) summary.text = resultReward ?? "Saving rewards... retrying";
            if (won)
            {
                if (winTitle) winTitle.text = last ? "All levels complete" : "LEVEL COMPLETE";
                if (nextLevelButton) nextLevelButton.gameObject.SetActive(!last);
                if (nextCostLabel) nextCostLabel.text = last ? "" :
                    $"Next level: {(catalog ? catalog.levels[flow.Level].energyCost : config.energyPerRun)} energy";
            }
            else if (loseProgressLabel) loseProgressLabel.text = $"Targets: {score} / {goal}";
        }
        private void MoveTarget()
        {
            if(!board||!target)return;
            float x=Math.Max(0,(board.rect.width-target.rect.width)*.5f-12),y=Math.Max(0,(board.rect.height-target.rect.height)*.5f-12);
            target.anchoredPosition=new Vector2(UnityEngine.Random.Range(-x,x),UnityEngine.Random.Range(-y,y));
        }
        public void HitTarget()
        {
            if(!ready||!paid||!flow.CanPlay)return;score++;Refresh();if(score>=goal)flow.Win();else MoveTarget();
        }
        private async void StartRun(Func<Task<bool>> command, int level)
        {
            if(!ready||busy)return;
            if(!flow.CanLeaveResult) { if(statusLabel)statusLabel.text="Saving rewards... retrying";return; }
            int required = catalog ? catalog.levels[level - 1].energyCost : config.energyPerRun;
            if(energy.Current<required) { if(statusLabel)statusLabel.text="Not enough energy";return; }
            busy=true;try { await command(); }catch(Exception error) { if(statusLabel)statusLabel.text=error.Message;Debug.LogException(error); }finally { busy=false; }
        }
        public void Play() { if(ready)StartRun(flow.PlayAsync,flow.Level); }
        public void Retry() { if(ready)StartRun(flow.RetryAsync,flow.Level); }
        public void Next() { if(ready && flow.CanNext)StartRun(flow.NextAsync,flow.Level+1); }
        public void Resume() { if(ready&&flow.Phase==GamePhase.Paused&&(paid||PayEntry()))flow.Resume(); }
        public async void Home() { if(ready&&!busy)try { await flow.HomeAsync(); }catch(Exception error) { Debug.LogException(error); } }
        public void BuyEnergy()
        {
            if(!ready||flow.Phase!=GamePhase.Home)return;
            try {
                var result=store.Transact("demo.refill:"+Guid.NewGuid().ToString("N"),tx=> {
                    if(!energy.GrantInto(tx,refillAmount))return false;return tx.Spend("coin",refillPrice);
                },ReceiptRetention.Recent);
                if(statusLabel)statusLabel.text=result==TransactionResult.Success?"Energy received":"Not available";
            } catch(Exception error) { if(statusLabel)statusLabel.text="Could not save. Please retry.";Debug.LogException(error,this); }
        }
    }
}
