using UnityEngine;

namespace BaseUnity.RemoteConfig
{
    [CreateAssetMenu(menuName = "BaseUnity/Remote Config Defaults")]
    public sealed class RemoteConfigDefaults : ScriptableObject
    {
        [Tooltip("Every key the game reads, with the value used before the first successful fetch.")]
        public RemoteValue[] values = new RemoteValue[0];
    }
}
