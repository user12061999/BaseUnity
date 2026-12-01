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
    public sealed partial class PlayableDemoController : MonoBehaviour
    {
        public PlayableDemoConfig config;
        public DemoGameplay gameplay;
        public GameplayHUD hud;
        // References on demos generated before 0.34.
        [HideInInspector] public RectTransform board,target;
        public Text scoreLabel,timeLabel,statusLabel,winSummary,loseSummary;
        public Button refillButton;
        public LevelPreviewCard preview;
        public LevelSelectPopup levelSelect;
        public Text winTitle, nextCostLabel, loseProgressLabel;
        public Button nextLevelButton, loseRetryButton;
        public Text winTimeLabel, previousBestLabel, newRecordLabel, loseRetryLabel;
        private long previousBest;
        private long ElapsedMilliseconds => Math.Max(1L, (long)Math.Round(elapsedSeconds * 1000));
        private static string Seconds(long ms) => (ms / 1000m).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        private readonly SortedDictionary<string,long> rewardTotals = new SortedDictionary<string,long>(StringComparer.Ordinal);
        private string resultReward;
        private GameFlowService flow;
        private EconomyStore store;
        private EnergyService energy;
        private LevelCatalog catalog;
        private LevelCatalogModule levels;
        private int previewLevel;
        private double elapsedSeconds;

        private bool ready,busy,paid;
        private string activeRun;
        private int goal,cost,firstTarget,step,refillAmount;
        private int score => gameplay ? gameplay.Progress : 0;
        private bool timed;
        private float countdown;
        private int countdownStartFrame;
        private GamePhase previousPhase;
        private bool RunEnded => gameplay.Failed || score >= goal || (timed && remaining <= 0);
        internal bool AcceptsGameplayInput => ready && isActiveAndEnabled && paid && flow.CanPlay &&
            !waitingForTutorial && countdown <= 0 && !RunEnded;
        private float remaining,seconds,nextRefresh;
        private long refillPrice;
        private void OnEnable() { Bind(); }
        private void Bind()
        {
            if(ready)return;var root=ModuleBootstrap.Instance;if(!root||!root.IsReady)return;
            try {
                if (!config) throw new InvalidOperationException("Assign the demo config.");
                config.Validate();
                if (!gameplay && board && target)
                {
                    var tap = board.GetComponent<TapTargetGameplay>() ?? board.gameObject.AddComponent<TapTargetGameplay>();
                    tap.board = board;
                    tap.target = target;
                    gameplay = tap;
                }
                if (!gameplay) throw new InvalidOperationException("Assign the gameplay component.");
                gameplay.ValidateSetup();
                flow=root.Services.Get<GameFlowService>();store=root.Services.Get<EconomyStore>();energy=root.Services.Get<EnergyService>();
                cost=config.energyPerRun;firstTarget=config.firstTargetCount;step=config.additionalTargetsPerLevel;seconds=config.roundSeconds;refillAmount=config.refillAmount;refillPrice=config.refillCoinPrice;
                root.Services.TryGet(out catalog);
                root.Services.TryGet(out levels);
                if (recoveryPanel) bridge = root.Services.Get<BaseUnity.FlowEconomy.FlowEconomyBridge>();
                BindRecoveryLabels();
                if (catalog ? catalog.levels.Any(level => level.energyCost > energy.Capacity) : cost > energy.Capacity)
                    throw new InvalidOperationException("Run energy cost exceeds capacity");
                if (!catalog && (flow.Phase==GamePhase.Bootstrap||flow.Phase==GamePhase.Home)) {
                    long highest=Math.Max(store.Read("flow.stats:best_won_level"),store.Keys("flow:").Where(k=>k.EndsWith(":level",StringComparison.Ordinal)&&store.Read(k.Substring(0,k.Length-6)+":won")==1).Select(store.Read).DefaultIfEmpty(0).Max());
                    int level=(int)Math.Min(flow.LevelCount,Math.Max(store.Read("demo:level"),highest>=flow.LevelCount?flow.LevelCount:highest+1));
                    flow.RestoreLevel(Math.Max(1,level));
                }
                if (bridge != null)
                {
                    bridge.OutcomeCommitting -= OnOutcomeCommitting;
                    bridge.OutcomeCommitting += OnOutcomeCommitting;
                }
                ready=true;flow.Changed+=FlowChanged;store.Changed+=Refresh;store.Committed+=RecordRewards;FlowChanged();
            } catch(Exception error) { if(statusLabel)statusLabel.text=error.Message;Debug.LogException(error,this);enabled=false; }
        }
        private void OnDisable()
        {
            Checkpoint();
            if (flow != null) flow.Changed -= FlowChanged;
            if (store != null) { store.Changed -= Refresh; store.Committed -= RecordRewards; }
            ready = false;
        }
        private void OnDestroy() { if (bridge != null) bridge.OutcomeCommitting -= OnOutcomeCommitting; }
        private void Update()
        {
            if(!ready) { Bind();return; }
#if UNITY_EDITOR
            if (!presetStarted && flow.Phase == GamePhase.Home) StartEditorPreset();
#endif
            if (flow.CanPlay && paid && !waitingForTutorial)
            {
                if (countdown > 0)
                {
                    if (UnityEngine.Time.frameCount != countdownStartFrame)
                        countdown = Mathf.Max(0, countdown - UnityEngine.Time.unscaledDeltaTime);
                    DrawCountdown();
                }
                else
                {
                    if (!RunEnded)
                    {
                        elapsedSeconds += UnityEngine.Time.deltaTime;
                        if (timed) remaining = Mathf.Max(0, remaining - UnityEngine.Time.deltaTime);
                        dirty = true;
                        DrawClock();
                    }
                    if (RunEnded) FinishRun();
                    else if (UnityEngine.Time.unscaledTime >= nextCheckpoint && !Checkpoint()) flow.Pause();
                }
            }
            if(UnityEngine.Time.unscaledTime>=nextRefresh) { nextRefresh=UnityEngine.Time.unscaledTime+.5f;Refresh(); }
        }
        private void FlowChanged()
        {
            bool resumed = previousPhase == GamePhase.Paused && flow.CanPlay;
            previousPhase = flow.Phase;
            if (!flow.CanPlay) countdown = 0;
            if (flow.Phase == GamePhase.Home) { activeRun = null; paid = false; dirty = false; }
            if (flow.Phase == GamePhase.Playing) previewLevel = 0;
            if(flow.Phase==GamePhase.Playing||flow.Phase==GamePhase.Paused) {
                if(activeRun!=flow.RunId) {
                    activeRun=flow.RunId;paid=false;
                    elapsedSeconds = 0;
                    resultReward = null;
                    rewardTotals.Clear();
                    var level = catalog ? catalog.levels[flow.Level - 1] : null;
                    previousBest = levels && level != null ? levels.BestMilliseconds(level.id) : 0;
                    timed = !config.unlimitedTime;
                    remaining = level?.seconds ?? seconds;
                    goal = level?.targets ?? (int)Math.Min(10000,(long)firstTarget+(long)(flow.Level-1)*step);
                    cost = level?.energyCost ?? config.energyPerRun;
                    dirty = false;
                    nextCheckpoint = UnityEngine.Time.unscaledTime + 5f;
                    if (recoveryPanel && store.Read(RunPrefix + activeRun) != 0)
                    {
                        RestoreProgress();
                        resumed = flow.CanPlay;
                    }
                    else gameplay.Begin(this, flow.Level, goal, 0, false, null);
                    if(statusLabel)statusLabel.text="";
                }
                if (flow.CanPlay)
                {
                    if (!paid && !PayEntry()) { flow.Pause(); return; }
                    if (resumed && !RunEnded)
                    {
                        countdown = 3;
                        countdownStartFrame = UnityEngine.Time.frameCount;
                    }
                }
                else Checkpoint();
                DrawClock();
            }
            Refresh();
        }
        private bool PayEntry()
        {
            try {
                var result = store.Transact("demo.entry:" + activeRun, tx => {
                    if (cost > 0 && !energy.ConsumeInto(tx, cost)) return false;
                    tx.Write("demo:level", flow.Level);
                    if (recoveryPanel) CreateSession(tx);
                    return true;
                }, ReceiptRetention.Recent);
                if(result==TransactionResult.Rejected) { if(statusLabel)statusLabel.text="Not enough energy";return false; }
                paid=true;return true;
            } catch(Exception error) { if(statusLabel)statusLabel.text="Could not save. Please retry.";Debug.LogException(error,this);return false; }
        }
        private void Refresh()
        {
            if(!ready)return;
            RefreshSessionUI();
            if (hud) hud.ShowProgress(flow.Level, flow.LevelCount, score, Math.Max(1, goal));
            DrawCountdown();
            if(refillButton) {
                refillButton.interactable=flow.Phase==GamePhase.Home&&energy.Current<energy.Capacity&&store.Balance("coin")>=refillPrice;
                var label=refillButton.GetComponentInChildren<Text>();if(label)label.text="Refill "+refillPrice+" coin";
            }
            if (preview && flow.Phase == GamePhase.Home && !(recoveryPanel && recoveryPanel.activeSelf))
            {
                int number = previewLevel == 0 ? flow.Level : previewLevel;
                var level = catalog ? catalog.levels[number - 1] : null;
                int required = level?.energyCost ?? config.energyPerRun;
                int targets = level?.targets ?? (int)Math.Min(10000, (long)firstTarget + (long)(flow.Level - 1) * step);
                if (levels && preview.rewardLabel)
                {
                    bool first = !levels.IsWon(level.id);
                    var rewards = first ? level.winRewards.Concat(level.firstWinBonus ?? Array.Empty<EconomyReward>()) : level.winRewards;
                    string amounts = string.Join(", ", rewards.GroupBy(x => (x.kind, x.id))
                        .Select(group => $"+{group.Sum(x => (decimal)x.amount)} {group.Key.id}"));
                    preview.rewardLabel.text = amounts.Length == 0 ? "No rewards" : (first ? "First win: " : "Replay: ") + amounts;
                }
                if (preview.continueLabel) preview.continueLabel.text = $"Continue · Level {flow.Level}";
                if (preview.continueButton)
                {
                    int continueCost = catalog ? catalog.levels[flow.Level - 1].energyCost : config.energyPerRun;
                    preview.continueButton.interactable = energy.Current >= continueCost;
                }
                preview.Show(number, flow.LevelCount, targets, level?.seconds ?? seconds, required,
                    energy.SecondsUntil(required), refillPrice, energy.Current < energy.Capacity && store.Balance("coin") >= refillPrice, !config.unlimitedTime);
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
                if (winTimeLabel) winTimeLabel.text = $"Finish time: {Seconds(ElapsedMilliseconds)}s";
                if (previousBestLabel) previousBestLabel.text = !levels ? "" : previousBest == 0 ? "No previous best" :
                    $"Previous best: {Seconds(previousBest)}s";
                if (newRecordLabel) newRecordLabel.gameObject.SetActive(levels && flow.CanLeaveResult &&
                    previousBest > 0 && ElapsedMilliseconds < previousBest &&
                    levels.BestMilliseconds(catalog.levels[flow.Level - 1].id) == ElapsedMilliseconds);
                if (nextLevelButton) nextLevelButton.gameObject.SetActive(!last);
                if (nextCostLabel) nextCostLabel.text = last ? "" :
                    $"Next level: {(catalog ? catalog.levels[flow.Level].energyCost : config.energyPerRun)} energy";
            }
            else
            {
                if (loseProgressLabel) loseProgressLabel.text = $"Targets remaining: {Math.Max(0, goal - score)}";
                if (loseRetryLabel) loseRetryLabel.text = $"Retry · {cost} energy";
                if (loseRetryButton) loseRetryButton.interactable = flow.CanLeaveResult && energy.Current >= cost;
            }
        }
        private void DrawClock()
        {
            if (hud) hud.ShowClock(timed, remaining);
            else if (timeLabel)
            {
                timeLabel.gameObject.SetActive(timed);
                if (timed) timeLabel.text = $"Time: {Math.Ceiling(remaining)}s";
            }
        }

        private void DrawCountdown()
        {
            int digit = waitingForTutorial ? 0 : Mathf.CeilToInt(countdown);
            if (hud) hud.ShowCountdown(digit);
            else if (scoreLabel) scoreLabel.text = digit > 0 ? digit.ToString() : $"Targets: {score} / {Math.Max(1, goal)}";
        }

        // UnityEvents from earlier generated targets can still call this entry point.
        public void HitTarget() { if (gameplay is TapTargetGameplay tap) tap.Hit(); }
        public void Pause() { if (ready && flow.CanPlay) flow.Pause(); }

        internal void GameplayChanged()
        {
            dirty = true;
            if (RunEnded) FinishRun();
            else if (Checkpoint()) Refresh();
            else flow.Pause();
        }

        private void FinishRun()
        {
            if (!Checkpoint()) { flow.Pause(); return; }
            if (!gameplay.Failed && score >= goal) flow.Win(ElapsedMilliseconds);
            else flow.Lose();
        }
        private async void StartRun(Func<Task<bool>> command, int level)
        {
            if(!ready||busy)return;
            if (flow.Phase == GamePhase.Home && recoveryPanel && SavedRun != null) return;
            if(!flow.CanLeaveResult) { if(statusLabel)statusLabel.text="Saving rewards... retrying";return; }
            int required = catalog ? catalog.levels[level - 1].energyCost : config.energyPerRun;
            if(energy.Current<required) { if(statusLabel)statusLabel.text="Not enough energy";return; }
            busy=true;try { await command(); }catch(Exception error) { if(statusLabel)statusLabel.text=error.Message;Debug.LogException(error); }finally { busy=false; }
        }
        public void OpenLevels()
        {
            if (ready && levels && levelSelect && flow.Phase == GamePhase.Home)
                levelSelect.Open(levels, previewLevel == 0 ? flow.Level : previewLevel);
        }
        public bool PreviewLevel(int number)
        {
            if (!ready || busy || flow.Phase != GamePhase.Home || !levels || number < 1 || number > flow.LevelCount ||
                !levels.IsUnlocked(catalog.levels[number - 1].id)) return false;
            previewLevel = number;
            Refresh();
            return true;
        }
        public void Play()
        {
            if (!ready || flow.Phase != GamePhase.Home) return;
            int number = previewLevel == 0 ? flow.Level : previewLevel;
            StartRun(() => levels ? levels.PlayUnlockedAsync(number) : flow.PlayAsync(number), number);
        }
        public void Continue()
        {
            if (!ready || flow.Phase != GamePhase.Home) return;
            previewLevel = 0;
            Refresh();
            Play();
        }
        public void Retry() { if(ready)StartRun(flow.RetryAsync,flow.Level); }
        public void Next() { if(ready && flow.CanNext)StartRun(flow.NextAsync,flow.Level+1); }
        public void Resume() { if(ready&&flow.Phase==GamePhase.Paused&&(paid||PayEntry()))flow.Resume(); }
        public async void Home()
        {
            if (!ready || busy || !Checkpoint()) return;
            try { await flow.HomeAsync(); } catch(Exception error) { Debug.LogException(error); }
        }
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
