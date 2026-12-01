using System;
using UnityEngine;

namespace BaseUnity.Demo
{
    public sealed class TapTargetGameplay : DemoGameplay
    {
        public RectTransform board, target;
        [Min(0)] public float edgePadding = 12;
        private Vector2 position;
        private bool placed;

        public override void ValidateSetup()
        {
            if (!board || !target) throw new InvalidOperationException("Assign a board and target to TapTargetGameplay.");
        }

        protected override void OnBegin(Func<string, long> read)
        {
            long x = read?.Invoke("tap.x") ?? 0, y = read?.Invoke("tap.y") ?? 0;
            if (x >= 1 && x <= 1000001 && y >= 1 && y <= 1000001)
                Place(new Vector2((x - 1) / 1000000f, (y - 1) / 1000000f));
            else Randomize();
        }

        public void Hit()
        {
            if (!CanInteract) return;
            if (Progress + 1 < Goal) Randomize();
            ReportProgress(Progress + 1);
        }

        public override void WriteCheckpoint(Action<string, long> write)
        {
            write("tap.x", 1 + Mathf.RoundToInt(position.x * 1000000));
            write("tap.y", 1 + Mathf.RoundToInt(position.y * 1000000));
        }

        private void Randomize() => Place(new Vector2(UnityEngine.Random.value, UnityEngine.Random.value));

        private void Place(Vector2 normalized)
        {
            position = normalized;
            placed = true;
            ApplyPosition();
        }

        private void OnEnable() { if (placed) ApplyPosition(); }
        private void OnRectTransformDimensionsChange() { if (placed) ApplyPosition(); }

        private void ApplyPosition()
        {
            var range = Vector2.Max(Vector2.zero, (board.rect.size - target.rect.size) * .5f - Vector2.one * edgePadding);
            target.anchoredPosition = Vector2.Scale(position * 2 - Vector2.one, range);
        }
    }
}
