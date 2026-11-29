using BaseUnity.Core;
using UnityEngine;

namespace BaseUnity.Popups
{
    /// <summary>Registers <see cref="PopupQueue"/> and <see cref="BadgeBoard"/>. Add a PopupView (popups-ui) or your own presenter.</summary>
    public sealed class PopupModule : ModuleInstaller
    {
        [Min(1)] public int capacity = 8;
        public override int Priority => -70;

        public override void Install(ModuleBootstrap bootstrap)
        {
            bootstrap.Services.Register(new PopupQueue(capacity));
            bootstrap.Services.Register(new BadgeBoard());
        }
    }
}
