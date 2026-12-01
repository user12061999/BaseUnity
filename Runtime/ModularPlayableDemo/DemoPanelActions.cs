using UnityEngine;

namespace BaseUnity.Demo
{
    // Prefab buttons keep local UnityEvent targets when the popup is saved or instantiated separately.
    public sealed class DemoPanelActions : MonoBehaviour
    {
        private PlayableDemoController Controller => GetComponentInParent<PlayableDemoController>();
        public void Acknowledge() => Controller?.AcknowledgeTutorial();
        public void Recover() => Controller?.PrimaryRecoveryAction();
        public void Discard() => Controller?.DiscardRun();
        public void Home() => Controller?.Home();
        public void Retry() => Controller?.Retry();
        public void Next() => Controller?.Next();
        public void Resume() => Controller?.Resume();
    }
}
