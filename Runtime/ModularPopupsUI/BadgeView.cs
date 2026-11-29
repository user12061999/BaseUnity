using BaseUnity.Core;
using UnityEngine;
using UnityEngine.UI;

namespace BaseUnity.Popups.UI
{
    /// <summary>Red dot bound to one <see cref="BadgeBoard"/> ID.</summary>
    public sealed class BadgeView : MonoBehaviour
    {
        public string badgeId = "quests";
        public GameObject dot;
        [Tooltip("Optional count; hidden when 1 or less.")] public Text count;
        private BadgeBoard board;

        private void OnEnable() { Bind(); Render(badgeId); }
        private void Update() { if (board == null) { Bind(); Render(badgeId); } }

        private void Bind()
        {
            var root = ModuleBootstrap.Instance;
            if (board != null || !root || !root.IsReady || !root.Services.TryGet(out BadgeBoard found)) return;
            board = found;
            board.Changed += Render;
        }

        private void OnDisable() { if (board != null) board.Changed -= Render; board = null; }

        private void Render(string id)
        {
            if (id != badgeId) return;
            int value = board?.Count(badgeId) ?? 0;
            if (dot) dot.SetActive(value > 0);
            if (count) { count.gameObject.SetActive(value > 1); count.text = value > 99 ? "99+" : value.ToString(); }
        }
    }
}
