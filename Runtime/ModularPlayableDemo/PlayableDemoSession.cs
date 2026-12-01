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
            paid = true;
            score = (int)store.Read(SessionPrefix + "score");
            goal = (int)store.Read(SessionPrefix + "goal");
            remaining = store.Read(SessionPrefix + "remaining_ms") / 1000f;
            elapsedSeconds = store.Read(SessionPrefix + "elapsed_ms") / 1000.0;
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
            if (run == null) return;
            int level = SavedLevel(run);
            if (recoverButton) recoverButton.interactable = level > 0 && !busy;
            if (recoverySummary)
                recoverySummary.text = level == 0 ? "Saved level unavailable" :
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

        public void DiscardRun()
        {
            if (!ready || busy || flow.Phase != GamePhase.Home || SavedRun == null) return;
            SaveChange("discard", tx => { ClearSession(tx); return true; });
        }
    }
}
