using UnityEngine;
namespace BaseUnity.Demo
{
    public sealed class TapTargetView : MonoBehaviour
    {
        public PlayableDemoController controller;
        public void Hit()
        {
            if (controller) { controller.HitTarget(); return; }
            var game = GetComponentInParent<TapTargetGameplay>();
            if (game) game.Hit();
            else GetComponentInParent<PlayableDemoController>()?.HitTarget();
        }
    }
}
