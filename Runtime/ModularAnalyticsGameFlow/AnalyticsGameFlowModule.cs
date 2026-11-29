using System;
using BaseUnity.Core;
using BaseUnity.Flow;

namespace BaseUnity.Analytics
{
    /// <summary>Sends level_start / level_end from GameFlow without touching gameplay code.</summary>
    public sealed class AnalyticsGameFlowBridge : IDisposable
    {
        private readonly GameFlowService flow;
        private readonly AnalyticsService analytics;
        private readonly Func<double> clock;
        private string startedRun;
        private double startedAt;

        public AnalyticsGameFlowBridge(GameFlowService flow, AnalyticsService analytics, Func<double> clock = null)
        {
            this.flow = flow ?? throw new ArgumentNullException(nameof(flow));
            this.analytics = analytics ?? throw new ArgumentNullException(nameof(analytics));
            this.clock = clock ?? (() => UnityEngine.Time.realtimeSinceStartupAsDouble);
            flow.Changed += OnChanged;
            flow.Completed += OnCompleted;
        }

        private void OnChanged()
        {
            if (flow.Phase != GamePhase.Playing || flow.RunId == null || flow.RunId == startedRun) return;
            startedRun = flow.RunId;
            startedAt = clock();
            analytics.LevelStart(flow.Level);
        }

        private void OnCompleted(GameOutcome outcome)
        {
            float seconds = outcome.runId == startedRun ? (float)(clock() - startedAt) : 0;
            analytics.LevelEnd(outcome.level, outcome.won, seconds);
        }

        public void Dispose() { flow.Changed -= OnChanged; flow.Completed -= OnCompleted; }
    }

    public sealed class AnalyticsGameFlowModule : ModuleInstaller
    {
        // After GameFlow and Analytics are registered.
        public override int Priority => 10;
        public override void Install(ModuleBootstrap bootstrap) =>
            bootstrap.Services.Register(new AnalyticsGameFlowBridge(bootstrap.Services.Get<GameFlowService>(), bootstrap.Services.Get<AnalyticsService>()));
    }
}
