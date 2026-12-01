using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using static BaseUnity.Modularity.ModularGameSampleBuilder;
namespace BaseUnity.Modularity
{
    /// <summary>
    /// Composes the GameFlow and Economy samples into one persistent root with one shared save profile, then adds the
    /// tap-target gameplay, energy bar and player progression bar. The source samples are generated into Flow/ and
    /// Economy/ subfolders and left untouched.
    /// </summary>
    public static class PlayableDemoBuilder
    {
        // ---- Helpers ---------------------------------------------------------------------------------------------------

        private static object Field(object value, string name) => value.GetType().GetField(name).GetValue(value);
        private static Component Get(GameObject go, string type) => go.GetComponent(Need(type));
        private static Component Ensure(GameObject go, string type) => Get(go, type) ?? Add(go, type);

        private static bool IsKind(Component value, string type)
        {
            for (var t = value.GetType(); t != null; t = t.BaseType) if (t.FullName == type) return true;
            return false;
        }

        private static Component[] Components(Component scope, string type) =>
            scope.GetComponentsInChildren<Component>(true).Where(c => c && c.GetType().FullName == type).ToArray();

        private static Component[] Components(GameObject scope, string type) => Components(scope.transform, type);

        /// <summary>Replaces every persistent onClick listener with one call to <paramref name="method"/>.</summary>
        private static void Rewire(Component button, Component target, string method)
        {
            var evt = (UnityEventBase)button.GetType().GetProperty("onClick").GetValue(button, null);
            for (int i = evt.GetPersistentEventCount() - 1; i >= 0; i--) UnityEventTools.RemovePersistentListener(evt, i);
            UnityEventTools.AddVoidPersistentListener(evt, (UnityAction)Delegate.CreateDelegate(typeof(UnityAction), target, method));
        }

        private static void Position(Component c, float y, float height = .08f) { Rect(c.gameObject, new Vector2(.1f, y), new Vector2(.9f, y + height), Vector2.zero, Vector2.zero); }

        private static ScriptableObject Config(string type, string path)
        {
            var asset = ScriptableObject.CreateInstance(Need(type));
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        // ---- Entry points ----------------------------------------------------------------------------------------------

        [MenuItem("Tools/BaseUnity/Create Complete Playable Demo")]
        public static void Create()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) throw new InvalidOperationException("Stop Play mode and wait for compilation");
            if (Find("BaseUnity.Features.FeatureServices") != null) throw new InvalidOperationException("Use a clean modular project");
            Need("BaseUnity.Demo.PlayableDemoController");
            string folder = EditorUtility.SaveFilePanel("Name a NEW complete demo folder under Assets", Application.dataPath, "PlayableDemo", "");
            if (folder.Length > 0) CreateAt(folder);
        }

        public static void CreateAt(string absoluteFolder)
        {
            Need("BaseUnity.Demo.PlayableDemoController");
            string folder = Path.GetFullPath(absoluteFolder).TrimEnd(Path.DirectorySeparatorChar);
            string assets = Path.GetFullPath(Application.dataPath).TrimEnd(Path.DirectorySeparatorChar);
            if (!folder.StartsWith(assets + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || Directory.Exists(folder) || File.Exists(folder))
                throw new IOException("Choose a new folder inside Assets; existing content is never overwritten");
            if (EditorSceneManager.GetActiveScene().isDirty) throw new InvalidOperationException("Save the current scene first");
            string output = "Assets/" + folder.Substring(assets.Length + 1).Replace('\\', '/');

            ModularGameSampleBuilder.CreateAt(Path.Combine(folder, "Flow"));
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
            ModularEconomySampleBuilder.CreateAt(Path.Combine(folder, "Economy"));

            // 1. Start from the flow sample's bootstrap and point it at the new scenes and shared save slot.
            var scene = EditorSceneManager.OpenScene(output + "/Flow/Bootstrap.unity");
            var root = scene.GetRootGameObjects().Single(go => go.GetComponent(Need("BaseUnity.Core.ModuleBootstrap")));
            PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            root.name = "Complete Playable Demo";
            root.SetActive(false);
            UnityEngine.Object.DestroyImmediate(Get(root, "BaseUnity.Save.SaveModule"));
            Add(root, "BaseUnity.Demo.DemoSaveModule");
            var flow = Get(root, "BaseUnity.Flow.GameFlowModule");
            Set(flow, "homeScene", output + "/Home.unity");
            Set(flow, "ingameScene", output + "/Ingame.unity");
            Set(Get(root, "BaseUnity.EconomyModules.WalletModule"), "saveSlot", "baseunity_complete_demo");
            var flowView = Components(root, "BaseUnity.FlowUI.GameFlowView").Single();
            var gameCanvas = flowView.gameObject;
            var oldHome = (Component)Field(flowView, "home");
            UnityEngine.Object.DestroyImmediate(oldHome.gameObject);

            // 2. Move the economy canvas in; its home panel becomes the game's Home.
            var home = MergeEconomyCanvas(root, flowView, output, out var economyCanvas);
            foreach (string name in new[] { "Shop", "DailyReward", "Quest", "Achievement" })
            {
                string type = "BaseUnity.EconomyModules." + name + "Module";
                var component = Ensure(root, type);
                string field = name == "DailyReward" ? "schedule" : "catalog";
                string asset = output + "/Economy/" + (name == "DailyReward" ? "DailyRewardSchedule" : name + "Catalog") + ".asset";
                Set(component, field, AssetDatabase.LoadMainAssetAtPath(asset));
            }

            // 3. Energy, XP and the demo controller.
            var energyConfig = Config("BaseUnity.Energy.EnergyConfig", output + "/EnergyConfig.asset");
            Set(Ensure(root, "BaseUnity.Energy.EnergyModule"), "config", energyConfig);
            var progressionConfig = Config("BaseUnity.Progression.PlayerProgressionConfig", output + "/PlayerProgressionConfig.asset");
            Set(Ensure(root, "BaseUnity.Progression.PlayerProgressionModule"), "config", progressionConfig);
            Ensure(root, "BaseUnity.ProgressionEvents.ProgressionEventsModule");
            Ensure(root, "BaseUnity.TimeGuard.TimeGuardModule");
            var levelCatalog = Config("BaseUnity.Levels.LevelCatalog", output + "/LevelCatalog.asset");
            Set(Ensure(root, "BaseUnity.Levels.LevelCatalogModule"), "catalog", levelCatalog);
            var controller = Add(root, "BaseUnity.Demo.PlayableDemoController");
            Set(controller, "config", Config("BaseUnity.Demo.PlayableDemoConfig", output + "/PlayableDemoConfig.asset"));

            // 4. One theme for both canvases; drop sample-only buttons.
            var theme = AssetDatabase.LoadAssetAtPath<ScriptableObject>(output + "/Flow/Theme.asset");
            foreach (var binding in Components(root, "BaseUnity.UI.UIThemeBinding"))
            {
                Set(binding, "theme", theme);
                binding.GetType().GetMethod("Apply").Invoke(binding, null);
            }
            // Only one pair of language buttons is needed; both canvases share the same LocalizationService.
            foreach (var tr in gameCanvas.transform.Cast<Transform>().Where(t => t.name == "EN" || t.name == "VI").ToArray()) UnityEngine.Object.DestroyImmediate(tr.gameObject);
            foreach (var button in Components(home, "UnityEngine.UI.Button").Where(c => c.name == "Demo starter (once)")) UnityEngine.Object.DestroyImmediate(button.gameObject);
            foreach (var button in Components(economyCanvas, "UnityEngine.UI.Button").Where(c => c.name == "Demo win +1")) UnityEngine.Object.DestroyImmediate(button.gameObject);

            // 5. Home and Ingame layout.
            var (wallet, energyBar, progressBar) = LayoutHome(home, theme);
            var preview = CreateLevelPreview(home.transform, controller, theme);
            CreateLevelSelect(economyCanvas.transform, controller, theme, output);
            var target = LayoutIngame(flowView, gameCanvas, controller, theme, output);
            CreateSessionPanels(preview.transform, (Component)Field(flowView, "ingame"), controller, theme, output);

            // 6. Save prefabs, scenes and build settings.
            PrefabUtility.SaveAsPrefabAssetAndConnect(wallet.gameObject, output + "/WalletBar.prefab", InteractionMode.AutomatedAction);
            PrefabUtility.SaveAsPrefabAssetAndConnect(energyBar, output + "/EnergyBar.prefab", InteractionMode.AutomatedAction);
            PrefabUtility.SaveAsPrefabAssetAndConnect(progressBar, output + "/PlayerProgressionBar.prefab", InteractionMode.AutomatedAction);
            PrefabUtility.SaveAsPrefabAssetAndConnect(preview, output + "/LevelPreviewCard.prefab", InteractionMode.AutomatedAction);
            PrefabUtility.SaveAsPrefabAssetAndConnect(target, output + "/TapTarget.prefab", InteractionMode.AutomatedAction);
            foreach (var panel in Components(root, "BaseUnity.UI.UIPanel"))
                PrefabUtility.SaveAsPrefabAssetAndConnect(panel.gameObject, output + "/" + panel.name + ".prefab", InteractionMode.AutomatedAction);
            root.SetActive(true);
            PrefabUtility.SaveAsPrefabAssetAndConnect(root, output + "/CompleteGameRoot.prefab", InteractionMode.AutomatedAction);
            EditorSceneManager.SaveScene(scene, output + "/Bootstrap.unity");
            foreach (string name in new[] { "Home", "Ingame" })
            {
                var content = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                new GameObject(name + " Content");
                EditorSceneManager.SaveScene(content, output + "/" + name + ".unity");
            }
            // The intermediate Flow/Economy scenes stay for reference but leave the build.
            var entries = EditorBuildSettings.scenes
                .Where(s => !s.path.StartsWith(output + "/Flow/", StringComparison.Ordinal) && !s.path.StartsWith(output + "/Economy/", StringComparison.Ordinal))
                .ToList();
            foreach (string name in new[] { "Bootstrap", "Home", "Ingame" }) entries.Add(new EditorBuildSettingsScene(output + "/" + name + ".unity", true));
            EditorBuildSettings.scenes = entries.ToArray();
            AssetDatabase.SaveAssets();
            EditorSceneManager.OpenScene(output + "/Bootstrap.unity");
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<GameObject>(output + "/CompleteGameRoot.prefab");
        }

        // ---- Steps -----------------------------------------------------------------------------------------------------

        /// <summary>
        /// Instantiates the economy sample, strips its bootstrap/installers/EventSystem, reparents its canvas under
        /// <paramref name="root"/> and makes its home panel the GameFlowView Home. Returns that panel.
        /// </summary>
        private static Component MergeEconomyCanvas(GameObject root, Component flowView, string output, out GameObject economyCanvas)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(output + "/Economy/EconomyRoot.prefab");
            var economy = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            PrefabUtility.UnpackPrefabInstance(economy, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            economy.SetActive(false);
            foreach (var component in economy.GetComponents<Component>().Where(c => c && (IsKind(c, "BaseUnity.Core.ModuleInstaller") || IsKind(c, "BaseUnity.Core.ModuleBootstrap"))).ToArray())
                UnityEngine.Object.DestroyImmediate(component);
            foreach (var tr in economy.GetComponentsInChildren<Transform>(true).Where(t => t.GetComponent(Need("UnityEngine.EventSystems.EventSystem"))).ToArray())
                UnityEngine.Object.DestroyImmediate(tr.gameObject);
            var menu = Components(economy, "BaseUnity.EconomyModules.UI.EconomyMenuView").Single();
            economyCanvas = menu.gameObject;
            economyCanvas.transform.SetParent(root.transform, false);
            var home = (Component)Field(menu, "home");
            home.gameObject.name = "Home";
            Set(flowView, "home", home);
            UnityEngine.Object.DestroyImmediate(economy);
            return home;
        }

        /// <summary>Title, wallet, energy bar with refill, XP bar, Play and the feature buttons.</summary>
        private static (Transform wallet, GameObject energyBar, GameObject progressBar) LayoutHome(Component home, ScriptableObject theme)
        {
            var title = Components(home, "UnityEngine.UI.Text").FirstOrDefault(c => (string)c.GetType().GetProperty("text").GetValue(c, null) == "ECONOMY SAMPLE");
            if (title) { Set(title, "text", "MOBILE DEMO"); Position(title, .9f, .07f); }
            var wallet = home.transform.Find("WalletBar");
            Rect(wallet.gameObject, new Vector2(.05f, .81f), new Vector2(.95f, .89f), Vector2.zero, Vector2.zero);

            var energyBar = Node("EnergyBar", home.transform);
            Rect(energyBar, new Vector2(.05f, .74f), new Vector2(.95f, .81f), Vector2.zero, Vector2.zero);
            var energyView = Add(energyBar, "BaseUnity.Energy.UI.EnergyBarView");
            var energyLabel = Label("Energy", energyBar.transform, 0, theme);
            Rect(energyLabel.gameObject, new Vector2(0, .42f), Vector2.one, Vector2.zero, Vector2.zero);
            Set(energyLabel, "fontSize", 24);
            Set(energyView, "energyLabel", energyLabel);
            var refillTimer = Label("Energy full", energyBar.transform, 0, theme);
            Rect(refillTimer.gameObject, Vector2.zero, new Vector2(1, .42f), Vector2.zero, Vector2.zero);
            Set(energyView, "timerLabel", refillTimer);


            var progressBar = Node("PlayerProgressionBar", home.transform);
            Rect(progressBar, new Vector2(.05f, .67f), new Vector2(.95f, .74f), Vector2.zero, Vector2.zero);
            var progressView = Add(progressBar, "BaseUnity.Progression.UI.PlayerProgressionBarView");
            var level = Label("Level", progressBar.transform, 0, theme);
            Rect(level.gameObject, Vector2.zero, new Vector2(.5f, 1), Vector2.zero, Vector2.zero);
            Set(level, "fontSize", 24);
            Set(progressView, "levelLabel", level);
            var xp = Label("EXP", progressBar.transform, 0, theme);
            Rect(xp.gameObject, new Vector2(.5f, 0), Vector2.one, Vector2.zero, Vector2.zero);
            Set(xp, "fontSize", 24);
            Set(progressView, "experienceLabel", xp);

            var shortcuts = new[] { "Shop", "Daily Reward", "Quests", "Achievements" };
            for (int i = 0; i < shortcuts.Length; i++)
            {
                var button = Components(home, "UnityEngine.UI.Button").First(c => c.name == shortcuts[i]);
                float x = i % 2 == 0 ? .06f : .52f;
                float y = i < 2 ? .23f : .10f;
                Rect(button.gameObject, new Vector2(x, y), new Vector2(x + .42f, y + .09f), Vector2.zero, Vector2.zero);
            }
            return (wallet, energyBar, progressBar);
        }

        private static GameObject CreateLevelPreview(Transform home, Component controller, ScriptableObject theme)
        {
            var card = Node("LevelPreviewCard", home);
            Rect(card, new Vector2(.05f,.35f), new Vector2(.95f,.66f), Vector2.zero, Vector2.zero);
            Add(card, "UnityEngine.UI.Image");
            BindTheme(card, theme, true);
            var view = Add(card, "BaseUnity.Demo.LevelPreviewCard");
            Set(controller, "preview", view);
            var content = Node("Level details", card.transform);
            Full(content);
            Set(view, "standardContent", content);
            var title = Label("Level", content.transform, 0, theme);
            Position(title, .84f, .15f);
            Set(view, "title", title);
            var details = Label("Targets", content.transform, 0, theme);
            Position(details, .68f, .15f);
            Set(view, "details", details);
            var reward = Label("Rewards", content.transform, 0, theme);
            Position(reward, .52f, .16f);
            Set(reward, "resizeTextForBestFit", true);
            Set(view, "rewardLabel", reward);
            var wait = Label("Ready", content.transform, 0, theme);
            Position(wait, .40f, .12f);
            Set(view, "waitLabel", wait);
            var play = Button("Play", content.transform, 0, theme, view, "Play");
            var refill = Button("Refill", content.transform, 0, theme, view, "Refill");
            Rect(play.gameObject, new Vector2(.05f,.21f), new Vector2(.48f,.39f), Vector2.zero, Vector2.zero);
            Rect(refill.gameObject, new Vector2(.52f,.21f), new Vector2(.95f,.39f), Vector2.zero, Vector2.zero);
            var choose = Button("Choose level", content.transform, 0, theme, view, "ChooseLevel");
            var resume = Button("Continue", content.transform, 0, theme, view, "Continue");
            Rect(choose.gameObject, new Vector2(.05f,.01f), new Vector2(.48f,.19f), Vector2.zero, Vector2.zero);
            Rect(resume.gameObject, new Vector2(.52f,.01f), new Vector2(.95f,.19f), Vector2.zero, Vector2.zero);
            var continueLabel = Components(resume, "UnityEngine.UI.Text").Single();
            Set(continueLabel, "resizeTextForBestFit", true);
            Set(view, "continueLabel", continueLabel);
            Set(view, "continueButton", resume);
            Set(view, "playButton", play);
            Set(view, "refillButton", refill);
            Set(view, "refillLabel", Components(refill, "UnityEngine.UI.Text").Single());
            return card;
        }

        private static void CreateLevelSelect(Transform canvas, Component controller, ScriptableObject theme, string output)
        {
            var popup = Node("LevelSelectPopup", canvas);
            Full(popup);
            Add(popup, "UnityEngine.UI.Image");
            BindTheme(popup, theme, true);
            Add(popup, "BaseUnity.UI.UIPanel");
            var view = Add(popup, "BaseUnity.Demo.LevelSelectPopup");
            Set(controller, "levelSelect", view);
            Label("Choose level", popup.transform, .87f, theme);

            var tile = Node("LevelTile", popup.transform);
            var tileView = Add(tile, "BaseUnity.Demo.LevelTile");
            var pick = Button("Level", tile.transform, 0, theme, tileView, "Select");
            Full(pick.gameObject);
            var title = Components(pick, "UnityEngine.UI.Text").Single();
            Set(tileView, "button", pick);
            Set(tileView, "title", title);
            Position(title, .62f, .34f);
            var state = Label("Locked", pick.transform, 0, theme);
            Position(state, .32f, .3f);
            Set(tileView, "status", state);
            var best = Label("Best", pick.transform, 0, theme);
            Position(best, .02f, .29f);
            Set(best, "resizeTextForBestFit", true);
            Set(tileView, "best", best);

            var prefab = PrefabUtility.SaveAsPrefabAssetAndConnect(tile, output + "/LevelTile.prefab", InteractionMode.AutomatedAction);
            var tiles = Array.CreateInstance(tileView.GetType(), 6);
            for (int i = 0; i < tiles.Length; i++)
            {
                var instance = i == 0 ? tile : (GameObject)PrefabUtility.InstantiatePrefab(prefab, popup.transform);
                instance.name = "Slot " + (i + 1);
                float x = .06f + .46f * (i % 2), y = .66f - .19f * (i / 2);
                Rect(instance, new Vector2(x, y), new Vector2(x + .42f, y + .16f), Vector2.zero, Vector2.zero);
                PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
                tiles.SetValue(instance.GetComponent(tileView.GetType()), i);
            }
            Set(view, "tiles", tiles);
            var prev = Button("Previous", popup.transform, 0, theme, view, "Previous");
            var next = Button("Next", popup.transform, 0, theme, view, "Next");
            Rect(prev.gameObject, new Vector2(.06f,.16f), new Vector2(.37f,.24f), Vector2.zero, Vector2.zero);
            Rect(next.gameObject, new Vector2(.63f,.16f), new Vector2(.94f,.24f), Vector2.zero, Vector2.zero);
            var page = Label("1 / 1", popup.transform, .16f, theme);
            Rect(page.gameObject, new Vector2(.38f,.16f), new Vector2(.62f,.24f), Vector2.zero, Vector2.zero);
            Set(view, "previous", prev);
            Set(view, "next", next);
            Set(view, "pageLabel", page);
            Button("Close", popup.transform, .04f, theme, view, "Close");
            popup.SetActive(false);
        }

        private static void CreateSessionPanels(Component card, Component ingame, Component controller, ScriptableObject theme, string output)
        {
            GameObject Overlay(string name, Component parent)
            {
                var panel = Node(name, parent.transform);
                Full(panel);
                Add(panel, "UnityEngine.UI.Image");
                BindTheme(panel, theme, true);
                return panel;
            }

            var tutorial = Overlay("FirstPlayTutorial", ingame);
            var tutorialActions = Add(tutorial, "BaseUnity.Demo.DemoPanelActions");
            var body = Label("Tap the target before time runs out.", tutorial.transform, .52f, theme);
            Position(body, .46f, .23f);
            Set(body, "resizeTextForBestFit", true);
            Button("Got it", tutorial.transform, .31f, theme, tutorialActions, "Acknowledge");
            Set(controller, "tutorialPanel", tutorial);
            Set(controller, "tutorialBody", body);

            var recovery = Overlay("InterruptedRun", card);
            var recoveryActions = Add(recovery, "BaseUnity.Demo.DemoPanelActions");
            Position(Label("Unfinished run", recovery.transform, 0, theme), .73f, .21f);
            var summary = Label("Run progress", recovery.transform, 0, theme);
            Position(summary, .41f, .30f);
            Set(summary, "resizeTextForBestFit", true);
            var resume = Button("Resume run", recovery.transform, 0, theme, recoveryActions, "Recover");
            var discard = Button("Discard run", recovery.transform, 0, theme, recoveryActions, "Discard");
            Rect(resume.gameObject, new Vector2(.04f,.07f), new Vector2(.59f,.34f), Vector2.zero, Vector2.zero);
            Rect(discard.gameObject, new Vector2(.63f,.07f), new Vector2(.96f,.34f), Vector2.zero, Vector2.zero);
            var primary = Components(resume, "UnityEngine.UI.Text").Single();
            var secondary = Components(discard, "UnityEngine.UI.Text").Single();
            Set(primary, "resizeTextForBestFit", true);
            Set(secondary, "resizeTextForBestFit", true);
            Set(controller, "recoveryPrimaryLabel", primary);
            Set(controller, "recoverySecondaryLabel", secondary);
            Set(controller, "recoveryPanel", recovery);
            Set(controller, "recoverySummary", summary);
            Set(controller, "recoverButton", resume);

            foreach (var panel in new[] { tutorial, recovery })
            {
                panel.SetActive(false);
                PrefabUtility.SaveAsPrefabAssetAndConnect(panel, output + "/" + panel.name + ".prefab", InteractionMode.AutomatedAction);
            }
        }

        private static void CreateGameplayHUD(Component flowView, Component ingame, Component controller, ScriptableObject theme, string output)
        {
            var root = Node("GameplayHUD", ingame.transform);
            Full(root);
            var hud = Add(root, "BaseUnity.Demo.GameplayHUD");
            var level = (Component)Field(flowView, "levelLabel");
            level.transform.SetParent(root.transform, false);
            Position(level, .87f, .07f);
            Set(hud, "levelLabel", level);
            Set(hud, "progressLabel", Label("Targets", root.transform, .77f, theme));
            Set(hud, "timerLabel", Label("Time", root.transform, .66f, theme));

            var pause = Components(ingame, "UnityEngine.UI.Button").Single(button => button.name == "Pause");
            pause.transform.SetParent(root.transform, false);
            Position(pause, .05f);
            Rewire(pause, hud, "Pause");
            var overlay = Node("Resume countdown", root.transform);
            Full(overlay);
            Set(Add(overlay, "UnityEngine.UI.Image"), "color", new Color(0, 0, 0, .28f));
            pause.transform.SetAsLastSibling();
            var countdown = Label("3", overlay.transform, .45f, theme);
            Position(countdown, .35f, .22f);
            Set(countdown, "resizeTextForBestFit", true);
            Set(countdown, "resizeTextMaxSize", 120);
            Set(hud, "countdownLabel", countdown);
            Set(hud, "countdownPanel", overlay);
            overlay.SetActive(false);
            Set(controller, "hud", hud);
            PrefabUtility.SaveAsPrefabAssetAndConnect(root, output + "/GameplayHUD.prefab", InteractionMode.AutomatedAction);
        }

        /// <summary>Builds the target board, gameplay HUD and result screens. Returns the tap target.</summary>
        private static GameObject LayoutIngame(Component flowView, GameObject gameCanvas, Component controller, ScriptableObject theme, string output)
        {
            var ingame = (Component)Field(flowView, "ingame");
            foreach (var button in Components(ingame, "UnityEngine.UI.Button"))
            {
                if (button.name == "Demo Win" || button.name == "Demo Lose") UnityEngine.Object.DestroyImmediate(button.gameObject);
            }
            var heading = ingame.transform.Find("Ingame");
            if (heading) UnityEngine.Object.DestroyImmediate(heading.gameObject);

            var board = Node("TargetBoard", ingame.transform);
            Rect(board, new Vector2(.08f, .14f), new Vector2(.92f, .6f), Vector2.zero, Vector2.zero);
            Add(board, "UnityEngine.UI.Image");
            BindTheme(board, theme, true);
            var gameplay = Add(board, "BaseUnity.Demo.TapTargetGameplay");
            Set(gameplay, "board", board.transform);
            Set(controller, "gameplay", gameplay);

            var target = Node("TapTarget", board.transform);
            var targetView = Add(target, "BaseUnity.Demo.TapTargetView");
            var image = Add(target, "UnityEngine.UI.Image");
            BindTheme(target, theme);
            var targetButton = Add(target, "UnityEngine.UI.Button");
            Set(targetButton, "targetGraphic", image);
            Rewire(targetButton, targetView, "Hit");
            Add(target, "BaseUnity.UI.UIButtonFeedback");
            var targetRect = (RectTransform)target.transform;
            targetRect.anchorMin = targetRect.anchorMax = new Vector2(.5f, .5f);
            targetRect.sizeDelta = new Vector2(128, 128);
            targetRect.anchoredPosition = Vector2.zero;
            var tap = Label("Tap", target.transform, 0, theme);
            Full(tap.gameObject);
            Set(gameplay, "target", targetRect);
            CreateGameplayHUD(flowView, ingame, controller, theme, output);

            // Result/pause buttons go through the controller so it can charge energy and restore state.
            foreach (var button in Components(gameCanvas, "UnityEngine.UI.Button"))
            {
                string method = button.name == "Next Level" ? "Next" : button.name == "Retry" ? "Retry" : button.name == "Home" ? "Home" : button.name == "Resume" ? "Resume" : null;
                if (method != null)
                {
                    var panel = button.GetComponentInParent(Need("BaseUnity.UI.UIPanel"), true);
                    Rewire(button, Ensure(panel.gameObject, "BaseUnity.Demo.DemoPanelActions"), method);
                }
            }
            var status = Label("", gameCanvas.transform, .94f, theme);
            Position(status, .94f, .05f);
            Set(controller, "statusLabel", status);
            var win = ((Component)Field(flowView, "win")).transform;
            var lose = ((Component)Field(flowView, "lose")).transform;
            var title = Get(win.Find("Win").gameObject, "UnityEngine.UI.Text");
            Set(controller, "winTitle", title);
            Position(title, .87f, .08f);
            Set(controller, "winTimeLabel", Label("", win, .78f, theme));
            Set(controller, "previousBestLabel", Label("", win, .70f, theme));
            var record = Label("New record", win, .62f, theme);
            Set(controller, "newRecordLabel", record);
            record.gameObject.SetActive(false);
            Set(controller, "nextLevelButton", Field(flowView, "nextButton"));
            Set(controller, "nextCostLabel", Label("", win, .42f, theme));
            Position((Component)Field(flowView, "nextButton"), .32f);
            Position(Components(win, "UnityEngine.UI.Button").Single(c => c.name == "Retry"), .22f);
            Position(Components(win, "UnityEngine.UI.Button").Single(c => c.name == "Home"), .12f);
            Set(controller, "loseProgressLabel", Label("", lose, .55f, theme));
            var retry = Components(lose, "UnityEngine.UI.Button").Single(c => c.name == "Retry");
            var retryLabel = Components(retry, "UnityEngine.UI.Text").Single();
            Set(retryLabel, "resizeTextForBestFit", true);
            Set(controller, "loseRetryButton", retry);
            Set(controller, "loseRetryLabel", retryLabel);
            var winSummary = Label("", win, .65f, theme);
            var loseSummary = Label("", lose, .65f, theme);
            winSummary.name = "Win Rewards";
            loseSummary.name = "Loss Rewards";
            Set(winSummary, "resizeTextForBestFit", true);
            Set(loseSummary, "resizeTextForBestFit", true);
            Position(winSummary, .51f, .10f);
            Position(loseSummary, .64f, .15f);
            Set(controller, "winSummary", winSummary);
            Set(controller, "loseSummary", loseSummary);
            var resultStatus = (Component)Field(flowView, "resultStatus");
            if (resultStatus) Position(resultStatus, .03f);
            return target;
        }
    }
}
