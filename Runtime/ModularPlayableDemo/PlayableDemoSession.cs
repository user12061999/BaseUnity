using System;
using System.Linq;
using BaseUnity.EconomyModules;
using BaseUnity.Flow;
using BaseUnity.FlowEconomy;
using UnityEngine;
using UnityEngine.UI;

namespace BaseUnity.Demo
{
    public sealed partial class PlayableDemoController
    {
        public GameObject tutorialPanel, recoveryPanel;
        public Text tutorialBody, recoverySummary;
        public Button recoverButton;
        public Text recoveryPrimaryLabel, recoverySecondaryLabel;
        private string discardCandidate;
        private const string SessionPrefix = "demo.session:";
        private const string RunPrefix = SessionPrefix + "run:";
        private const string LevelPrefix = SessionPrefix + "level:";
        private FlowEconomyBridge bridge;
        private float nextCheckpoint;
        private bool dirty, waitingForTutorial;
        private string TutorialKey => "demo.tutorial:" + config.tutorialId;
        private string SavedRun => store.Keys(RunPrefix).FirstOrDefault()?.Substring(RunPrefix.Length);

        private int SavedLevel(string run)
        {
            string key = store.Keys(LevelPrefix).FirstOrDefault();
            if (key != null && catalog)
                return Array.FindIndex(catalog.levels, level => LevelPrefix + level.id == key) + 1;
            long number = store.Read(RunPrefix + run);
            return number >= 1 && number <= flow.LevelCount ? (int)number : 0;
        }

        private static void ClearSession(EconomyTransaction tx)
        {
            foreach (string key in tx.Keys(SessionPrefix)) tx.Delete(key);
        }

        private static void OnOutcomeCommitting(EconomyTransaction tx, GameOutcome outcome)
        {
            if (tx.Read(RunPrefix + outcome.runId) != 0) ClearSession(tx);
        }

        private void WriteProgress(EconomyTransaction tx)
        {
            tx.Write(SessionPrefix + "timer_mode", timed ? 1 : 2);
            tx.Write(SessionPrefix + "failed", gameplay.Failed ? 1 : 0);
            const string gamePrefix = SessionPrefix + "game:";
            foreach (string key in tx.Keys(gamePrefix)) tx.Delete(key);
            gameplay.WriteCheckpoint((key, value) => tx.Write(gamePrefix + key, value));
            tx.Write(SessionPrefix + "score", score);
            tx.Write(SessionPrefix + "goal", goal);
            tx.Write(SessionPrefix + "remaining_ms", (long)Math.Ceiling(remaining * 1000.0));
            tx.Write(SessionPrefix + "elapsed_ms", (long)Math.Round(elapsedSeconds * 1000));
        }

        private void CreateSession(EconomyTransaction tx)
        {
            ClearSession(tx);
            tx.Write(RunPrefix + activeRun, flow.Level);
            if (catalog) tx.Write(LevelPrefix + catalog.levels[flow.Level - 1].id, 1);
            WriteProgress(tx);
        }

        private void RestoreProgress()
        {
            timed = store.Read(SessionPrefix + "timer_mode") != 2;
            goal = (int)store.Read(SessionPrefix + "goal");
            remaining = store.Read(SessionPrefix + "remaining_ms") / 1000f;
            elapsedSeconds = store.Read(SessionPrefix + "elapsed_ms") / 1000.0;
            gameplay.Begin(this, flow.Level, goal, (int)store.Read(SessionPrefix + "score"), store.Read(SessionPrefix + "failed") != 0,
                key => store.Read(SessionPrefix + "game:" + key));
            paid = true;
            dirty = true;
        }

        private bool SaveChange(string action, Func<EconomyTransaction, bool> change)
        {
            try
            {
                if (store.Transact("demo." + action + ":" + Guid.NewGuid().ToString("N"), change, ReceiptRetention.Recent)
                    == TransactionResult.Success) return true;
            }
            catch (Exception error) { Debug.LogException(error, this); }
            if (statusLabel) statusLabel.text = "Could not save. Please retry.";
            return false;
        }

        private bool Checkpoint()
        {
            if (!ready || !paid || !dirty || !recoveryPanel) return true;
            if (!SaveChange("checkpoint", tx => {
                if (tx.Read(RunPrefix + activeRun) == 0) return false;
                WriteProgress(tx);
                return true;
            })) return false;
            dirty = false;
            nextCheckpoint = UnityEngine.Time.unscaledTime + 5f;
            return true;
        }

        private void OnApplicationPause(bool paused) { if (paused) Checkpoint(); }
        private void OnApplicationFocus(bool focused) { if (!focused) Checkpoint(); }

        private void RefreshSessionUI()
        {
            if (tutorialPanel)
            {
                waitingForTutorial = flow.CanPlay && paid && config.tutorialEnabled && store.Read(TutorialKey) == 0;
                if (waitingForTutorial && tutorialBody) tutorialBody.text = config.tutorialText;
                tutorialPanel.SetActive(waitingForTutorial);
            }
            if (!recoveryPanel) return;
            string run = flow.Phase == GamePhase.Home ? SavedRun : null;
            recoveryPanel.SetActive(run != null);
            if (preview && preview.standardContent) preview.standardContent.SetActive(run == null);
            if (run != discardCandidate) discardCandidate = null;
            if (run == null) return;
            bool confirming = discardCandidate == run;
            int level = SavedLevel(run);
            if (recoverButton) recoverButton.interactable = (confirming || level > 0) && !busy;
            if (recoveryPrimaryLabel) recoveryPrimaryLabel.text = confirming ? "Confirm discard" : "Resume run";
            if (recoverySecondaryLabel) recoverySecondaryLabel.text = confirming ? "Keep run" : "Discard run";
            if (recoverySummary)
                recoverySummary.text = confirming ? "Discard this run? Spent energy will not be returned." :
                    level == 0 ? "Saved level unavailable" :
                    store.Read(SessionPrefix + "timer_mode") == 2 ?
                    $"Level {level} · {store.Read(SessionPrefix + "score")} / {store.Read(SessionPrefix + "goal")} targets" :
                    $"Level {level} · {store.Read(SessionPrefix + "score")} / {store.Read(SessionPrefix + "goal")} targets · {Math.Ceiling(store.Read(SessionPrefix + "remaining_ms") / 1000.0)}s";
        }

        public void AcknowledgeTutorial()
        {
            if (!ready || !flow.CanPlay || !paid || !waitingForTutorial) return;
            SaveChange("tutorial", tx => { tx.Write(TutorialKey, 1); return true; });
        }

        public async void RecoverRun()
        {
            if (!ready || busy || flow.Phase != GamePhase.Home || !flow.CanLeaveResult) return;
            string run = SavedRun;
            if (run == null) return;
            int level = SavedLevel(run);
            if (level == 0) return;
            busy = true;
            try { await flow.ResumeRunAsync(level, run); }
            catch (Exception error) { if (statusLabel) statusLabel.text = error.Message; Debug.LogException(error, this); }
            finally { busy = false; }
        }

#if UNITY_EDITOR
        private bool presetStarted;

        private async void StartEditorPreset()
        {
            presetStarted = true;
            var saves = GetComponent<DemoSaveModule>();
            if (!saves || !saves.IsDeveloperProfile) return;
            var preset = saves.StartingPreset;
            if (preset == DemoProfilePreset.SavedDeveloperProfile || preset == DemoProfilePreset.NewPlayer) return;
            busy = true;
            try
            {
                if (preset == DemoProfilePreset.LowEnergy)
                {
                    if (!energy.EditorSetCurrent(energy.Capacity > 1 ? 1 : 0))
                        throw new InvalidOperationException("Could not set preview energy.");
                    return;
                }

                bool final = preset == DemoProfilePreset.FinalVictory;
                if (!levels || (!final && !recoveryPanel))
                    throw new InvalidOperationException("Use a generated Complete Playable Demo for this preview.");
                int number = final ? flow.LevelCount : Math.Min(3, flow.LevelCount);
                var level = catalog.levels[number - 1];
                bool selected = final
                    ? levels.EditorPrepareFinalReplay((long)Math.Round(level.seconds * 800))
                    : levels.EditorUnlockAndSelect(number);
                if (!selected || (energy.Current < level.energyCost && !energy.EditorSetCurrent(level.energyCost)))
                    throw new InvalidOperationException("Could not prepare the preview level.");
                if (config.tutorialEnabled && !SaveChange("editor.intro", tx => { tx.Write(TutorialKey, 1); return true; }))
                    throw new InvalidOperationException("Could not prepare the tutorial state.");

                if (!await levels.PlayUnlockedAsync(number) || !paid || !flow.CanPlay)
                    throw new InvalidOperationException("Could not start the preview run.");
                elapsedSeconds = level.seconds * .4;
                remaining = level.seconds - (float)elapsedSeconds;
                gameplay.SetPreviewProgress(final ? goal : goal / 2);
                dirty = true;
                if (!Checkpoint()) throw new InvalidOperationException("Could not save the preview run.");
                if (final) FinishRun();
                else if (!await flow.HomeAsync()) throw new InvalidOperationException("Could not open the Home preview.");
            }
            catch (Exception error)
            {
                if (statusLabel) statusLabel.text = error.Message;
                Debug.LogException(error, this);
            }
            finally { busy = false; if (ready) Refresh(); }
        }

        internal bool CanEditDemoProfile => ready && !busy && flow.Phase == GamePhase.Home
            && GetComponent<DemoSaveModule>() is DemoSaveModule saves && saves.IsDeveloperProfile;
        internal int EditorLevelCount => flow.LevelCount;
        internal int EditorEnergyCapacity => energy.Capacity;
        internal bool CanSelectEditorLevel => levels && SavedRun == null;

        internal bool SelectEditorLevel(int number)
        {
            if (!CanEditDemoProfile || !CanSelectEditorLevel || !levels.EditorUnlockAndSelect(number)) return false;
            previewLevel = 0;
            Refresh();
            return true;
        }

        internal bool SetEditorEnergy(int amount)
            => CanEditDemoProfile && energy.EditorSetCurrent(amount);

        internal bool ResetEditorTutorial()
            => CanEditDemoProfile && config.tutorialEnabled &&
               SaveChange("editor.tutorial", tx => { tx.Delete(TutorialKey); return true; });
#endif

        // The second action is on the other button so a double tap cannot delete a run.
        public void DiscardRun()
        {
            if (!ready || busy || flow.Phase != GamePhase.Home) return;
            string run = SavedRun;
            discardCandidate = run == discardCandidate ? null : run;
            RefreshSessionUI();
        }

        public void PrimaryRecoveryAction()
        {
            if (!ready || busy || flow.Phase != GamePhase.Home) return;
            if (discardCandidate == null) { RecoverRun(); return; }
            string run = discardCandidate;
            if (run == SavedRun)
                SaveChange("discard", tx => {
                    if (tx.Read(RunPrefix + run) == 0) return false;
                    ClearSession(tx);
                    return true;
                });
            RefreshSessionUI();
        }

        // Older generated panels only serialized the Resume button.
        private void BindRecoveryLabels()
        {
            if (!recoveryPanel || !recoverButton) return;
            if (!recoveryPrimaryLabel) recoveryPrimaryLabel = recoverButton.GetComponentInChildren<Text>(true);
            if (!recoverySecondaryLabel)
            {
                var other = recoveryPanel.GetComponentsInChildren<Button>(true).FirstOrDefault(button => button != recoverButton);
                if (other) recoverySecondaryLabel = other.GetComponentInChildren<Text>(true);
            }
        }
    }
}
