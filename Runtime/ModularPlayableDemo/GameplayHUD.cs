using System;
using UnityEngine;
using UnityEngine.UI;

namespace BaseUnity.Demo
{
    public sealed class GameplayHUD : MonoBehaviour
    {
        public Text levelLabel, progressLabel, timerLabel, countdownLabel;
        public GameObject countdownPanel;
        public string progressCaption = "Targets";
        [Min(0)] public float warningSeconds = 5;
        public Color warningColor = new Color(1f, .36f, .22f);
        private Color normalColor;
        private bool warning;
        private int lastSecond = -1;

        internal void ShowProgress(int level, int count, int score, int goal)
        {
            if (levelLabel) levelLabel.text = $"Level {level} / {count}";
            if (progressLabel) progressLabel.text = string.IsNullOrEmpty(progressCaption)
                ? $"{score} / {goal}" : $"{progressCaption}: {score} / {goal}";
        }

        internal void ShowClock(bool timed, float remaining)
        {
            if (!timerLabel) return;
            timerLabel.gameObject.SetActive(timed);
            if (!timed) return;
            int second = (int)Math.Ceiling(remaining);
            if (second != lastSecond)
            {
                timerLabel.text = $"Time: {second}s";
                lastSecond = second;
            }
            bool low = warningSeconds > 0 && remaining <= warningSeconds;
            if (low && !warning) normalColor = timerLabel.color;
            if (low) timerLabel.color = warningColor;
            else if (warning) timerLabel.color = normalColor;
            warning = low;
        }

        internal void ShowCountdown(int digit)
        {
            if (!countdownLabel) return;
            (countdownPanel ? countdownPanel : countdownLabel.gameObject).SetActive(digit > 0);
            if (digit > 0) countdownLabel.text = digit.ToString();
        }

        public void Pause() => GetComponentInParent<PlayableDemoController>()?.Pause();
    }
}
