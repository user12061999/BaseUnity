using UnityEngine;
using UnityEngine.UI;

namespace BaseUnity.Demo
{
    public sealed class LevelPreviewCard : MonoBehaviour
    {
        public GameObject standardContent;
        public Text title, details, waitLabel;
        public Button playButton, refillButton, continueButton;
        public Text refillLabel, rewardLabel, continueLabel;
        public void ChooseLevel() => GetComponentInParent<PlayableDemoController>()?.OpenLevels();
        public void Continue() => GetComponentInParent<PlayableDemoController>()?.Continue();

        public void Show(int level, int count, int targets, float seconds, int energy, long wait, long price, bool canRefill)
            => Show(level, count, targets, seconds, energy, wait, price, canRefill, true);

        public void Show(int level, int count, int targets, float seconds, int energy, long wait, long price, bool canRefill, bool timed)
        {
            if (title) title.text = $"Level {level} / {count}";
            if (details) details.text = timed ? $"{targets} targets · {seconds:0.##}s · {energy} energy" : $"{targets} targets · {energy} energy";
            if (waitLabel) waitLabel.text = wait > 0 ? $"Ready in {wait / 60}:{wait % 60:00}" : "";
            if (playButton) playButton.interactable = wait == 0;
            if (refillButton) refillButton.interactable = canRefill;
            if (refillLabel) refillLabel.text = $"Refill {price} coin";
        }

        public void Play() => GetComponentInParent<PlayableDemoController>()?.Play();
        public void Refill() => GetComponentInParent<PlayableDemoController>()?.BuyEnergy();
    }
}
