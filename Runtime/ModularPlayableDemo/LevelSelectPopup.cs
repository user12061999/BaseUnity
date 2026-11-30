using BaseUnity.Core;
using BaseUnity.Levels;
using BaseUnity.UI;
using UnityEngine;
using UnityEngine.UI;

namespace BaseUnity.Demo
{
    [RequireComponent(typeof(UIPanel))]
    public sealed class LevelSelectPopup : MonoBehaviour
    {
        public LevelTile[] tiles;
        public Button previous, next;
        public Text pageLabel;
        private LevelCatalogModule progress;
        private UIService ui;
        private int page;
        private int LastPage => (progress.catalog.levels.Length - 1) / tiles.Length;

        public void Open(LevelCatalogModule levels, int selected)
        {
            if (tiles == null || tiles.Length == 0 || !ModuleBootstrap.Instance.Services.TryGet(out ui)) return;
            progress = levels;
            page = (selected - 1) / tiles.Length;
            Render();
            ui.PushPopup(GetComponent<UIPanel>());
        }

        private void Render()
        {
            for (int i = 0; i < tiles.Length; i++)
            {
                int number = page * tiles.Length + i + 1;
                bool visible = number <= progress.catalog.levels.Length;
                tiles[i].gameObject.SetActive(visible);
                if (visible) tiles[i].Bind(progress, number);
            }
            previous.interactable = page > 0;
            next.interactable = page < LastPage;
            pageLabel.text = $"{page + 1} / {LastPage + 1}";
        }

        public void Previous() { if (page > 0) { page--; Render(); } }
        public void Next() { if (page < LastPage) { page++; Render(); } }
        public void Select(int number)
        {
            var controller = GetComponentInParent<PlayableDemoController>();
            if (controller && controller.PreviewLevel(number)) Close();
        }
        public void Close() => ui?.Back();
    }
}
