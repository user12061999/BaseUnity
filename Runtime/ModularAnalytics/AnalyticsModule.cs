using BaseUnity.Core;
using UnityEngine;

namespace BaseUnity.Analytics
{
    public sealed class AnalyticsModule : ModuleInstaller
    {
        [Tooltip("Log events to the console in the Editor and development builds.")] public bool debugLogInDevelopment = true;
        public override int Priority => -95;

        public override void Install(ModuleBootstrap bootstrap)
        {
            var service = new AnalyticsService();
            service.SinkError += error => Debug.LogException(error, this);
            if (debugLogInDevelopment && BuildEnvironment.IsDevelopment) service.AddSink(new DebugLogAnalyticsSink());
            bootstrap.Services.Register(service);
        }
    }
}
