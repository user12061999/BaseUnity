using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BaseUnity.Modularity
{
    public sealed class ModuleManagerWindow : EditorWindow
    {
        [SerializeField] private string repository;
        private readonly HashSet<string> selected = new HashSet<string>();
        private readonly HashSet<string> required = new HashSet<string>();
        private readonly Dictionary<string, string> installed = new Dictionary<string, string>();
        private readonly ModulePreset[] presets = ModulePresets.All;
        private string[] presetNames, missingSdk;
        private string selectionSummary, sourceVersion, lastBackup, notice;
        private string search = "";
        private int preset;
        private bool showRepository, showModules, showTools;
        private ModuleCatalog catalog;
        private ModulePlan plan;
        private Vector2 scroll;
        private string Project => ModulePackageStore.Root(Path.Combine(Application.dataPath, ".."));
        private string BackupKey => "BaseUnity.Modules.LastBackup." + Project;

        [MenuItem("Tools/BaseUnity/Module Manager")]
        public static void Open() => GetWindow<ModuleManagerWindow>("BaseUnity Modules").Show();

        private void OnEnable()
        {
            minSize = new Vector2(410, 410);
            presetNames = presets.Select(item => item.name).ToArray();
            if (string.IsNullOrEmpty(repository))
            {
                var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ModuleManagerWindow).Assembly);
                if (package != null && package.name == "com.baseunity.module-manager")
                    repository = Path.GetFullPath(Path.Combine(package.resolvedPath, "..", ".."));
                else
                    repository = File.Exists(Path.Combine(Project, "Modules~/catalog.json")) ? Project : Path.Combine(Project, "Tools/BaseUnity");
            }
            LoadRepository();
        }

        private void LoadRepository()
        {
            plan = null;
            notice = null;
            try
            {
                catalog = ModulePackageStore.ReadCatalog(repository);
                sourceVersion = ModulePackageStore.SourceVersion(repository);
                installed.Clear();
                selected.Clear();
                string project = Project;
                foreach (var module in catalog.modules)
                {
                    string version = ModulePackageStore.InstalledVersion(project, module);
                    if (version == null) continue;
                    installed.Add(module.id, version);
                    selected.Add(module.id);
                }
                if (selected.Count == 0) selected.Add("core");
                string backup = EditorPrefs.GetString(BackupKey, "");
                lastBackup = Directory.Exists(backup) ? backup : null;
                SelectionChanged();
            }
            catch (Exception error)
            {
                catalog = null;
                showRepository = true;
                notice = error.Message;
            }
        }

        private void SelectionChanged()
        {
            plan = null;
            notice = null;
            var modules = ModulePackageStore.Resolve(catalog, selected);
            required.Clear();
            foreach (var module in modules)
                if (module.requires != null) required.UnionWith(module.requires);
            if (modules.Length > 1) required.Add("core");
            missingSdk = ModulePackageStore.MissingSdkTypes(modules);
            selectionSummary = modules.Length + " packages selected, including dependencies. " + installed.Count + " installed.";
        }

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            showRepository = EditorGUILayout.Foldout(showRepository, catalog == null ? "Choose the BaseUnity repository" : "Source repository · " + sourceVersion, true);
            if (showRepository) DrawRepository();
            if (catalog != null)
            {
                EditorGUILayout.LabelField("Choose features", EditorStyles.boldLabel);
                EditorGUILayout.LabelField("Start with Minimal for Core only. You can add features later.", EditorStyles.wordWrappedLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    preset = EditorGUILayout.Popup(preset, presetNames);
                    if (GUILayout.Button("Add preset", GUILayout.Width(95)))
                    {
                        selected.UnionWith(presets[preset].modules);
                        SelectionChanged();
                    }
                }
                EditorGUILayout.LabelField(selectionSummary, EditorStyles.wordWrappedLabel);
                showModules = EditorGUILayout.Foldout(showModules, "Choose individual modules", true);
                if (showModules) DrawModules();

                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling))
                {
                    DrawInstall();
                    EditorGUILayout.Space();
                    EditorGUILayout.LabelField("Set up your scene", EditorStyles.boldLabel);
                    EditorGUILayout.LabelField("After installation, open your starting scene and create its bootstrap (the object that starts BaseUnity). Save the scene.", EditorStyles.wordWrappedLabel);
                    using (new EditorGUI.DisabledScope(!installed.ContainsKey("core")))
                        if (GUILayout.Button("Create or select bootstrap")) Run(CreateBootstrap);

                    showTools = EditorGUILayout.Foldout(showTools, "Maintenance, integrations and samples", true);
                    if (showTools) DrawTools();
                }
            }
            if (!string.IsNullOrEmpty(notice)) EditorGUILayout.HelpBox(notice, MessageType.Info);
            EditorGUILayout.EndScrollView();
        }

        private void DrawRepository()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                string path = EditorGUILayout.TextField(repository);
                if (path != repository) { repository = path; catalog = null; plan = null; notice = null; }
                if (GUILayout.Button("Browse", GUILayout.Width(65)))
                {
                    string folder = EditorUtility.OpenFolderPanel("Choose the BaseUnity repository root", repository, "");
                    if (folder.Length > 0) { repository = folder; LoadRepository(); }
                }
                if (GUILayout.Button("Load", GUILayout.Width(48))) LoadRepository();
            }
            if (catalog == null)
                EditorGUILayout.HelpBox("Select the folder containing Modules~/catalog.json, usually Tools/BaseUnity inside your game project.", MessageType.Info);
        }

        private void DrawModules()
        {
            search = EditorGUILayout.TextField("Find a module", search);
            bool found = false;
            foreach (var module in catalog.modules)
            {
                if (module.name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 &&
                    module.id.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                found = true;
                bool dependency = required.Contains(module.id);
                bool chosen = dependency || selected.Contains(module.id);
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUI.DisabledScope(dependency))
                    {
                        string label = module.name + (dependency ? " (required)" : "");
                        if (installed.TryGetValue(module.id, out string version)) label += " · installed " + version;
                        if (EditorGUILayout.ToggleLeft(label, chosen, EditorStyles.boldLabel) != chosen)
                        {
                            if (chosen) selected.Remove(module.id); else selected.Add(module.id);
                            SelectionChanged();
                        }
                    }
                    EditorGUILayout.LabelField(module.description, EditorStyles.wordWrappedLabel);
                }
            }
            if (!found) EditorGUILayout.LabelField("No matching modules.");
        }

        private void DrawInstall()
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Install packages", EditorStyles.boldLabel);
            if (missingSdk.Length > 0)
                EditorGUILayout.HelpBox("Install the required SDK before applying: " + string.Join(", ", missingSdk), MessageType.Warning);
            if (GUILayout.Button("Preview changes"))
                Run(() => { plan = null; plan = ModulePackageStore.Preview(repository, Project, selected); });
            if (plan == null) return;
            EditorGUILayout.LabelField(plan.Summary, EditorStyles.wordWrappedLabel);
            using (new EditorGUI.DisabledScope(missingSdk.Length > 0 || (plan.selected.Length == 0 && plan.removed.Length == 0)))
                if (GUILayout.Button("Apply changes")) Run(() => Apply());
        }

        private void Apply(string restore = null)
        {
            string backup = ModulePackageStore.Apply(repository, Project, selected, restore);
            EditorPrefs.SetString(BackupKey, backup);
            LoadRepository();
            if (catalog != null) notice = (restore == null ? "Applied. " : "Restored. ") + "Backup: " + backup;
            AssetDatabase.Refresh();
            Client.Resolve();
        }

        private void DrawTools()
        {
            if (GUILayout.Button("Replace selection with preset"))
            {
                selected.Clear();
                selected.UnionWith(presets[preset].modules);
                SelectionChanged();
            }
            if (GUILayout.Button("Select none")) { selected.Clear(); SelectionChanged(); }
            if (GUILayout.Button("Export only")) Run(() =>
            {
                string folder = EditorUtility.OpenFolderPanel("Export packages into an empty folder", Project, "");
                if (folder.Length == 0) return;
                ModulePackageStore.Export(repository, folder, selected);
                notice = "Exported packages to " + folder;
            });
            if (lastBackup != null)
            {
                if (GUILayout.Button("Restore last module backup")) Run(() => Apply(lastBackup));
                if (GUILayout.Button("Show last backup")) EditorUtility.RevealInFinder(lastBackup);
            }
            if (GUILayout.Button("Review versions, changes and local edits")) Run(() => ModuleUpdateWindow.Open(repository));
            if (GUILayout.Button("Configure integrations on selected bootstrap")) Run(IntegrationSetupWindow.Open);
            if (GUILayout.Button("Validate enabled build scenes")) Run(ModularBuildValidator.ValidateMenu);
            if (GUILayout.Button("Create complete playable demo")) Run(PlayableDemoBuilder.Create);
            if (GUILayout.Button("Create optional portrait GameFlow/UI sample")) Run(ModularGameSampleBuilder.Create);
            if (GUILayout.Button("Create optional Economy UI sample")) Run(ModularEconomySampleBuilder.Create);
        }

        private void Run(Action action)
        {
            try { notice = null; action(); }
            catch (Exception error) { notice = error.Message; Debug.LogWarning("BaseUnity Module Manager: " + error.Message); }
            Repaint();
        }

        private static readonly string[] BootstrapInstallers =
        {
            "BaseUnity.Save.SaveModule",
            "BaseUnity.TimeGuard.TimeGuardModule",
            "BaseUnity.ServerTime.ServerTimeModule",
            "BaseUnity.RemoteConfig.RemoteConfigModule",
            "BaseUnity.Analytics.AnalyticsModule",
            "BaseUnity.Popups.PopupModule",
            "BaseUnity.RatePrompt.RatePromptModule",
            "BaseUnity.Audio.AudioModule",
            "BaseUnity.MobileInput.MobileInputModule",
            "BaseUnity.Flow.GameFlowModule",
            "BaseUnity.UI.UIModule",
            "BaseUnity.EconomyModules.WalletModule",
            "BaseUnity.EconomyModules.ShopModule",
            "BaseUnity.EconomyModules.DailyRewardModule",
            "BaseUnity.EconomyModules.QuestModule",
            "BaseUnity.EconomyModules.AchievementModule",
            "BaseUnity.Purchasing.PurchaseModule",
            "BaseUnity.Localization.LocalizationModule",
            "BaseUnity.FlowEconomy.FlowEconomyModule",
            "BaseUnity.IntegrationModules.ConsentModule",
            "BaseUnity.IntegrationModules.AdsModule",
            "BaseUnity.AdPlacements.AdPlacementModule",
            "BaseUnity.IntegrationModules.FirebaseModule",
            "BaseUnity.IntegrationModules.FirebaseBridgesModule",
            "BaseUnity.Analytics.AnalyticsGameFlowModule",
            "BaseUnity.Energy.EnergyModule",
            "BaseUnity.Progression.PlayerProgressionModule",
            "BaseUnity.ProgressionEvents.ProgressionEventsModule"
        };

        private static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).FirstOrDefault(t => t != null);

        private void CreateBootstrap()
        {
            var core = Find("BaseUnity.Core.ModuleBootstrap");
            if (core == null) throw new InvalidOperationException("Wait for Core to finish compiling.");
            if (AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "BaseUnity.Runtime"))
                throw new InvalidOperationException("Open the project that uses the modular packages. This project contains the legacy bundle.");

            var scene = SceneManager.GetActiveScene();
            foreach (var obj in scene.GetRootGameObjects())
            {
                var existing = obj.GetComponentInChildren(core, true);
                if (!existing) continue;
                Selection.activeGameObject = existing.gameObject;
                notice = "Selected the existing bootstrap in " + scene.name + ".";
                return;
            }
            var root = new GameObject("BaseUnity Module Bootstrap");
            Undo.RegisterCreatedObjectUndo(root, "Create modular bootstrap");
            foreach (string name in BootstrapInstallers)
            {
                var type = Find(name);
                if (type != null) Undo.AddComponent(root, type);
            }
            Undo.AddComponent(root, core);
            Selection.activeGameObject = root;
            notice = "Bootstrap created. Assign any feature settings in the Inspector and save the scene.";
        }
    }
}
