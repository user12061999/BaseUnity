using System;
using BaseUnity.Core;
using UnityEngine;
using UnityEngine.UI;

namespace BaseUnity.Popups.UI
{
    /// <summary>Shows the active <see cref="PopupQueue"/> entry. One per scene is enough; it stays inactive-looking while the queue is empty.</summary>
    public sealed class PopupView : MonoBehaviour
    {
        [Tooltip("Root shown while a popup is active (usually a full-screen blocker + panel).")] public GameObject panel;
        public Text title, message, acceptLabel, cancelLabel;
        public Button accept, cancel;
        private PopupQueue queue;
        private IDisposable presenter;
        private string shown;

        private void OnEnable()
        {
            if (accept) accept.onClick.AddListener(Accept);
            if (cancel) cancel.onClick.AddListener(Dismiss);
            Bind();
            Render();
        }

        private void Update() { if (queue == null) { Bind(); Render(); } }

        private void Bind()
        {
            var root = ModuleBootstrap.Instance;
            if (queue != null || !root || !root.IsReady || !root.Services.TryGet(out PopupQueue found)) return;
            queue = found;
            queue.Changed += Render;
            presenter = queue.AttachPresenter();
        }

        private void OnDisable()
        {
            if (accept) accept.onClick.RemoveListener(Accept);
            if (cancel) cancel.onClick.RemoveListener(Dismiss);
            if (queue != null) queue.Changed -= Render;
            presenter?.Dispose();
            presenter = null;
            queue = null;
            shown = null;
        }

        private void Render()
        {
            var active = queue?.Active;
            bool visible = active != null && !queue.IsSuspended;
            if (panel) panel.SetActive(visible);
            if (!visible) { shown = null; return; }
            if (shown == active.Id) return;
            shown = active.Id;
            var content = active.Content;
            if (title) title.text = content.title ?? "";
            if (message) message.text = content.message ?? "";
            if (acceptLabel) acceptLabel.text = content.accept ?? "OK";
            if (cancelLabel) cancelLabel.text = content.cancel ?? "Cancel";
            if (cancel) cancel.gameObject.SetActive(!content.acceptOnly);
        }

        public void Accept() { if (queue != null && shown != null) queue.Resolve(shown, true); }
        public void Dismiss() { if (queue != null && shown != null) queue.Resolve(shown, false); }
    }
}
