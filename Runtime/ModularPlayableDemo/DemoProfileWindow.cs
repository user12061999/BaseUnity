#if UNITY_EDITOR
using System;
using BaseUnity.Core;
using UnityEditor;
using UnityEngine;

namespace BaseUnity.Demo
{
    public sealed class DemoProfileWindow : EditorWindow
    {
        private int level = 1, energy = 1;
        private string result;

        [MenuItem("Tools/BaseUnity/Demo Profile")]
        private static void Open() => GetWindow<DemoProfileWindow>("Demo Profile");

        private void OnInspectorUpdate() => Repaint();

        private void OnGUI()
        {
            bool enabled = SessionState.GetBool(DemoSaveModule.ProfilePreference, false);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                bool selected = EditorGUILayout.Toggle("Use developer profile", enabled);
                if (selected != enabled)
                {
                    SessionState.SetBool(DemoSaveModule.ProfilePreference, selected);
                    result = null;
                }
            }
            var root = ModuleBootstrap.Instance;
            var demo = root ? root.GetComponent<PlayableDemoController>() : null;
            if (!EditorApplication.isPlaying || !demo || !demo.CanEditDemoProfile)
            {
                EditorGUILayout.HelpBox("Enable the developer profile before Play Mode, then open Home in the complete playable demo.", MessageType.Info);
                return;
            }

            level = EditorGUILayout.IntSlider("Level", level, 1, demo.EditorLevelCount);
            using (new EditorGUI.DisabledScope(!demo.CanSelectEditorLevel))
                if (GUILayout.Button("Unlock and select level")) Apply(() => demo.SelectEditorLevel(level));
            if (!demo.CanSelectEditorLevel)
                EditorGUILayout.HelpBox("Resolve the unfinished run before selecting a different level.", MessageType.Info);

            energy = EditorGUILayout.IntSlider("Energy", energy, 0, demo.EditorEnergyCapacity);
            if (GUILayout.Button("Set energy")) Apply(() => demo.SetEditorEnergy(energy));
            using (new EditorGUI.DisabledScope(!demo.config.tutorialEnabled))
                if (GUILayout.Button("Show tutorial on next run")) Apply(demo.ResetEditorTutorial);
            if (!string.IsNullOrEmpty(result)) EditorGUILayout.HelpBox(result, MessageType.Info);
        }

        private void Apply(Func<bool> action)
        {
            try { result = action() ? "Developer profile updated." : "Change could not be saved."; }
            catch (Exception error) { result = error.Message; Debug.LogException(error); }
        }
    }
}
#endif
