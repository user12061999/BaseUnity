using System;
using UnityEngine;

namespace BaseUnity.Demo
{
    /// <summary>A replaceable objective in the playable demo. Only accept input or simulate while CanInteract.</summary>
    public abstract class DemoGameplay : MonoBehaviour
    {
        private PlayableDemoController session;
        public int Level { get; private set; }
        public int Progress { get; private set; }
        public int Goal { get; private set; }
        public bool Failed { get; private set; }
        protected bool CanInteract => isActiveAndEnabled && session && session.AcceptsGameplayInput;

        public virtual void ValidateSetup() { }

        internal void Begin(PlayableDemoController owner, int level, int goal, int progress, bool failed, Func<string, long> read)
        {
            session = owner;
            Level = level;
            Goal = goal;
            Progress = Mathf.Clamp(progress, 0, goal);
            Failed = failed;
            OnBegin(read);
        }

        // A null reader denotes a new run. Missing keys on an older checkpoint return zero.
        protected virtual void OnBegin(Func<string, long> read) { }
        public virtual void WriteCheckpoint(Action<string, long> write) { }

        protected void ReportProgress(int value)
        {
            if (!CanInteract) return;
            Progress = Mathf.Clamp(value, 0, Goal);
            session.GameplayChanged();
        }

        protected void ReportLoss()
        {
            if (!CanInteract) return;
            Failed = true;
            session.GameplayChanged();
        }

#if UNITY_EDITOR
        internal void SetPreviewProgress(int value) => Progress = Mathf.Clamp(value, 0, Goal);
#endif
    }
}
