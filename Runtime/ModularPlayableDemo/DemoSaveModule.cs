using BaseUnity.Save;

namespace BaseUnity.Demo
{
#if UNITY_EDITOR
    internal enum DemoProfilePreset { SavedDeveloperProfile, NewPlayer, LowEnergy, InterruptedRun, FinalVictory }
#endif
    public sealed class DemoSaveModule : SaveModule
    {
#if UNITY_EDITOR
        internal const string ProfilePreference = "BaseUnity.PlayableDemo.DeveloperProfile";
        internal const string PresetPreference = "BaseUnity.PlayableDemo.StartingPreset";
        internal DemoProfilePreset StartingPreset { get; private set; }
        internal bool IsDeveloperProfile { get; private set; }

        protected override string SaveDirectory
        {
            get
            {
                IsDeveloperProfile = UnityEditor.SessionState.GetBool(ProfilePreference, false);
                if (!IsDeveloperProfile) return base.SaveDirectory;
                StartingPreset = (DemoProfilePreset)UnityEditor.SessionState.GetInt(PresetPreference, 0);
                if (StartingPreset == DemoProfilePreset.SavedDeveloperProfile)
                    return System.IO.Path.Combine(base.SaveDirectory, "PlayableDemoDev");
                // Each preview starts before any service reads its slot and uses Unity's project Temp.
                return System.IO.Path.Combine(UnityEngine.Application.dataPath, "..", "Temp", "BaseUnityDemoProfiles",
                    System.Guid.NewGuid().ToString("N"));
            }
        }
#endif
    }
}
