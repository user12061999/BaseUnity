using BaseUnity.Levels;
using UnityEngine;
using UnityEngine.UI;

namespace BaseUnity.Demo
{
    public sealed class LevelTile : MonoBehaviour
    {
        public Button button;
        public Text title, status, best;
        private int number;

        public void Bind(LevelCatalogModule progress, int level)
        {
            number = level;
            string id = progress.catalog.levels[level - 1].id;
            bool open = progress.IsUnlocked(id);
            title.text = $"Level {level}";
            status.text = progress.IsWon(id) ? "Completed" : open ? "Unlocked" : "Locked";
            long ms = progress.BestMilliseconds(id);
            best.text = ms > 0 ? $"Best: {ms / 1000}.{ms % 1000:000}s" : "";
            button.interactable = open;
        }

        public void Select() => GetComponentInParent<LevelSelectPopup>()?.Select(number);
    }
}
