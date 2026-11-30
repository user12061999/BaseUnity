using BaseUnity.Core;
using UnityEngine;
namespace BaseUnity.EconomyModules
{
    public sealed class QuestService : ObjectiveService
    {
        public QuestService(EconomyStore store,ObjectiveDefinition[] definitions,EventBus events=null,System.Func<long> utcSeconds=null,System.Func<bool> trusted=null)
            : base(store,"quests",definitions,true,events,utcSeconds,trusted) { }
    }
    public sealed class QuestModule : ModuleInstaller
    {
        public QuestCatalog catalog;
        private QuestService quests;
        private ITrustedTimeNotifications notifications;
        public override int Priority => -60;
        public override void Install(ModuleBootstrap bootstrap)
        {
            bootstrap.Services.TryGet(out IUtcClock clock);
            quests = new QuestService(bootstrap.Services.Get<EconomyStore>(), catalog ? catalog.objectives : new ObjectiveDefinition[0],
                bootstrap.Services.Get<EventBus>(), UtcClock.Resolve(bootstrap.Services), () => clock != null && clock.IsTrusted);
            bootstrap.Services.Register(quests);
            notifications = clock as ITrustedTimeNotifications;
            if (notifications != null) notifications.TrustedTimeApplied += Reconcile;
        }

        private void Reconcile()
        {
            try { quests.ReconcileDay(); }
            catch (System.Exception error) { Debug.LogException(error, this); }
        }

        private void OnDestroy()
        {
            if (notifications != null) notifications.TrustedTimeApplied -= Reconcile;
        }
    }
}
