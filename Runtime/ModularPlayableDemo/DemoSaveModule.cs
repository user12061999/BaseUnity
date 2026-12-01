using BaseUnity.Save;

namespace BaseUnity.Demo
{
    public sealed class DemoSaveModule : SaveModule
    {
#if UNITY_EDITOR
        internal const string ProfilePreference = "BaseUnity.PlayableDemo.DeveloperProfile";
        internal bool IsDeveloperProfile { get; private set; }

        protected override string SaveDirectory
        {
            get
            {
                IsDeveloperProfile = UnityEditor.SessionState.GetBool(ProfilePreference, false);
                return IsDeveloperProfile ? System.IO.Path.Combine(base.SaveDirectory, "PlayableDemoDev") : base.SaveDirectory;
            }
        }
#endif
    }
}
