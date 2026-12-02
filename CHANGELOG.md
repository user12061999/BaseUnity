# Changelog

## 0.35.0

- Install the Editor-only Module Manager from the submodule as a local Unity package. Start new projects with a short Core setup guide and a timer example. The full legacy bundle guide lives in LEGACY.md.
- Simplify Module Manager around feature selection, preview and scene setup. Search individual modules or add a preset without replacing other selections. Group maintenance, SDK and sample tools under a foldout.
- Read the catalog once on window load and recalculate dependencies when the selection changes. Select an existing scene bootstrap on repeated setup.
- Avoid temporary allocations in the idle Core timer tick. Source review only.

## 0.34.0

- Extract the tap objective into a replaceable gameplay component with progress, failure and checkpoint hooks.
- Generate an editable portrait GameplayHUD prefab with level, progress, timer warning and Pause. Add an untimed mode.
- Hold input and active play time during a 3–2–1 countdown after Pause or Home recovery. Remember the target position relative to the board in the paid-run checkpoint.
- Source review only.

## 0.33.0

- Show unfinished runs inside the Home level card. Keep Shop and Quests accessible and require confirmation before discarding a paid run.
- Show finish time, previous best and a badge for an improved saved record. Show remaining targets and the retry energy cost on loss.
- Add four fresh Play Mode previews to Demo Profile: new player, low energy, interrupted run and final victory.
- Source review only.

## 0.32.0

- Add an editable first-play tutorial to the complete playable demo. Acknowledgement starts the clock and is saved per tutorial ID.
- Restore or discard unfinished paid runs from Home. Save hits, remaining time and elapsed play time, and retire the checkpoint with the outcome reward.
- Add an isolated Editor demo profile with controls for campaign selection, energy and tutorial acknowledgement.
- Source review only.

## 0.31.0

- Persist unlocked levels, wins and fastest timed wins by catalog ID. Commit first-win bonuses, records and unlocks with the outcome reward.
- Generate editable six-tile paged level selection and preview the selected level without spending energy. Continue uses the saved campaign level even after a replay.
- Preview the applicable win rewards and edit the optional first-win bonus in the catalog window. Existing win rewards still apply to every victory.
- Source review only.

## 0.30.0

- Generate a nested LevelPreviewCard prefab with level requirements, time until entry, Play and paid energy refill.
- Show committed wallet, item and XP gains for the current run, targets hit on loss, next level energy cost and final-level replay or home actions.
- Ship a Level Catalog editor with draggable rows, reward summaries, independent duplicates, Undo, duplicate ID diagnostics and confirmation before changing an existing save ID.
- Source review only for this release.

## 0.29.0

- Restore Purchases waits for the initial inventory fetch, then uses Unity IAP's restore-triggered fetch and waits for pending orders. Overlapping retries share the pending store operation.
- Daily Quests reconcile a future saved day against trusted UTC. Packed per-day claim flags survive pruning and include recoverable claims from older saves.
- Optional Level Catalog provides stable save IDs, legacy level mapping, per-level targets, time, energy cost and win/loss rewards. The complete demo generator creates a ten-level catalog.
- Source review only. Unity tests and builds were not run.

## 0.28.1

- Wait for Unity IAP confirmation by transaction ID. Failed or timed-out confirmations remain available for retry after the wallet grant.
- The product card offers Retry after store initialization fails. Restore and app focus can also reconnect.
- Keep receipts for new direct XP grants permanently by default. The gameplay event bridge explicitly uses recent receipts.
- Buffer up to 100 Firebase analytics events and property changes during initialization. Clear queued data when collection is disabled. Forward user properties to the SDK and simulation providers.
- Source review only for this patch.

## 0.28.0

- Bound EconomyStore save growth: receipts are now Permanent (one-time grants, store purchases) or Recent (high-volume events, last 512 kept). Objectives, Energy, XP, Daily, Flow rewards and the demo use Recent receipts. Reads and transactions use dictionaries/hash sets instead of list scans. Old saves load unchanged.
- Add `EconomyTransaction.Delete/Keys`. Daily objectives drop previous days' keys; delivered GameFlow runs are folded into `flow.stats:*` (runs, wins, best won level) and existing v0.27 run keys are compacted once on startup.
- Add `IUtcClock` to Core and the **time-guard** module: a clock that ignores device rollbacks, advances on a monotonic timer inside a session and persists its high-water mark. Daily, Energy, Quests and Achievements use it automatically when installed.
- Add **server-time**: syncs Time Guard from the Date header of your HTTPS endpoint (with half round-trip correction) at start and on resume, stopping forward clock cheats.
- Add **purchasing** (+ **purchasing-simulation**, **purchasing-unity-iap**): store order -> server receipt verification -> atomic Wallet grant with permanent `iap:<transaction>` receipt -> confirm. Consumables, non-consumables, entitlements (`remove_ads`), restore, retry on resume; redelivered orders are confirmed without a second grant.
- Add **popups** and **popups-ui**: priority popup queue with scopes, suspension and dedupe, red-dot `BadgeBoard`, and a Unity UI presenter.
- Add **remote-config** (typed values over a defaults asset, cached for offline launches, Immediate or NextLaunch activation, debug overrides), **analytics** (Firebase-safe validation, consent switch, buffering, standard events), **analytics-gameflow** (automatic level_start/level_end) and **firebase-bridges** (Analytics sink and Remote Config source on top of the Firebase module).
- Mobile Offline preset and Complete Playable Demo include Time Guard; Module Manager bootstraps add the new installers when present.
- Add **purchasing-ui**: IAP product card (store title, localized price, owned state, busy indicator) and Restore Purchases button.
- Add `IEntitlements` to Core; PurchaseService registers it so other modules can react to `remove_ads` without depending on the store.
- Add **ad-placements**: interstitial policy (free first levels, every Nth completion, spacing, session grace, quiet time after rewarded, per-session/per-day caps, suppression by `remove_ads`), remote-overridable `ads_*` keys, and AdPlacementService on top of AdsService.
- Add **rate-prompt**: asks for a store rating after enough positive moments, sessions and days since install, with a pre-prompt popup, decline cooldown, decline limit, native iOS review and store URL fallback.
- Reformat ModulePackageStore, ModularBuildValidator and the three sample builders (GameFlow, Economy, Complete Playable Demo) for readability, splitting long methods into named steps. Generated packages are byte-identical to the previous code; the samples produce identical hierarchies, components, serialized values and references (77,595-line structural signature). The validator checks the new modules (IAP catalog/provider/verifier, server time HTTPS, Time Guard/Save, Remote Config keys, ad rules, rate prompt popups, bridges) and no longer reports Firebase bridges as an SDK integration with missing settings.
- Split ScriptableObject/MonoBehaviour classes into files named after them (PurchaseCatalog, RemoteConfigDefaults, SimulatedPurchaseVerifier, RestorePurchasesView, FirebaseBridgesModule) so Unity can serialize them.
- Verified with Unity 6000.3.26f1 batchmode: modular project with every non-vendor module plus the Unity IAP adapter, **105/105 EditMode** (47 new) and **4/4 PlayMode**; legacy bundle compiles and its EditMode suite passes except 12 package-tool tests that need the repository as project root (they pass in the modular project).

## 0.27.0

- Add independent Energy and Player Progression modules with optional UI, UTC regeneration, capped XP and atomic level-up rewards; add an optional win/lose XP event bridge.
- Add Complete Playable Demo preset/generator: portrait tap-target rounds, timer, pause/retry/next, shared wallet/catalogs, energy entry costs/refills and result XP/coin feedback.
- Add saved level restoration and continue selection from completed outcomes without changing the save envelope schema.
- Add module version/change review with local-edit detection, side-by-side file content, explicit downgrade/replacement choices, full backups and restoration of original local-edit markers.
- Cache EconomyStore reads to avoid repeatedly scanning journal entries during UI/outbox refresh.
- Code-only release: Unity execution, tests, Android builds and device validation were deliberately not run at the user's request.

## 0.26.0

- Add Minimal/GameFlow UI/Mobile Offline/SDK simulation presets with dependency/script-count previews.
- Add reflection-only modular configuration validation, read-only preview scene checks and automatic pre-build failure for invalid configuration/release simulation.
- Add independent Localization and Localization UI modules: persisted EN/VI, custom tables, locale formatting and dynamic sample text.
- Add per-run GameFlow outcomes and a configurable economy bridge with atomic reward journal, durable progress outbox, idempotent replay and result navigation guards.
- Split Ads/Consent/Firebase contracts/facades, separate development simulation providers and selectively export AdMob/MAX/UMP/Firebase SDK adapters; require native SDK types before installation.
- Add modular integration setup window with conditional fields, SDK editor/assets export and localized GameFlow/Economy sample integration.

## 0.25.0

- Add independently selectable Wallet/Rewards, Shop, Daily Reward, Quests and Achievements, with a shared optional objective engine.
- Commit balances, inventory, progress, claim markers and receipts together; preserve state on failed saves, reject duplicate rewards and overflows.
- Add per-feature UI packages and an optional sample generator: wallet, shop, daily, quest and achievement prefabs, editable catalogs/theme and a demo scene. Generate only installed UI features.
- Persist daily reward cooldown/cycle and UTC daily quests; support receipt-based gameplay progress events and separate lifetime achievements.
- Make missing-save deletion idempotent and ignore externally hidden popups in Back navigation; sample popup Close buttons work without the demo menu.

## 0.24.0

- Add standalone GameFlow package: guarded Home/Playing/Pause/Win/Lose/Retry/Next, scene loading, failure recovery and final-level bounds; no UI/Save/economy dependency.
- Add standalone UI package: screens/popups, theme, button feedback and optional local audio, independent of GameFlow.
- Add optional GameFlow UI bridge and separate portrait sample generator: 3 scenes, 7 editable nested prefabs, theme and persistent button wiring.
- Extend Module Manager bootstrap generation and dependency catalog while preserving the legacy demo.

## 0.23.0

- Add standalone Core/Save/Audio/Pooling/MobileInput package catalog and dependency-aware selective source export.
- Add minimal ModuleBootstrap and explicit module installers without creating legacy FeatureServices.
- Add standalone touch controls/context independent of GameFlow, profile, Ads and Firebase.
- Add independent Editor Module Manager for install/update/remove/restore, ownership/hash checks, staging and backup. Embedded packages preserve the game manifest.
- Keep the legacy demo intact; reject duplicate installation over BaseUnity.Runtime. Document the first-phase scope and clean-project migration workflow.

## 0.22.0

- Add energy details/out-of-energy entry point, refill countdown and verified rewarded-ad energy with durable receipt deduplication and save retry without another ad.
- Add saved player name/avatar preferences, EXP bar and cosmetic level-up reward popup; extend existing prefabs with project-owned nested ProfilePanel/LevelUpPopup assets.
- Show gift conditions/cooldowns/claimed states and achievement readiness; play reward feedback after successful claims.
- Localize new menus, statuses and settings into Vietnamese with user catalog overrides.
- Persist mobile size/sensitivity/dead zone/handedness/position presets and apply layouts while releasing stale input.
- Upgrade offline profile additively to schema 6 for energy-ad receipts; reserve the independent player-preference slot.

## 0.21.0

- Add configurable gameplay energy, player XP/levels and welcome/return/playtime/periodic gifts; commit rewards and claim state with the wallet profile, upgraded additively to schema 5.
- Reuse achievements, feedback and haptics; add derived in-game badges and a player menu for gifts, achievements and advanced preferences.
- Add saved FPS/quality/battery/reduced-motion/gameplay-effect preferences and apply them at runtime.
- Add gated joystick/held-button/swipe components, tap/collect/UI drag/drop interactions and bounded pooled floating/flying text plus hit flash/punch feedback.
- Generate 11 project-owned prefabs and an optional playground LevelData without replacing existing levels; integrate generation, feature toggles and prebuild validation.
- Add energy/time/save-failure/reward/preference and mobile interaction regression coverage.

## 0.20.0

- Add per-store sequential save migrations, validation before atomic persistence, optional SHA-256 envelope checksums, slot inspection and explicit backup restore. Preserve legacy saves and reject overwriting future versions.
- Add interruptible two-source music crossfades driven by unscaled time, bounded SFX voices, per-clip limits/cooldown and independent per-voice volume.
- Add optional Preparing/Countdown/Finishing session phases, input flushing, background stage suspension and restart without rewards for an abandoned run. Existing configs retain immediate gameplay by default.
- Add project-owned SessionOverlay prefab, Pause Restart action and Home/InGame audio profile with replaceable generated demo music. Repeat generation preserves authored assets and creates backups before assigning references.
- Add prebuild checks, save/audio/lifecycle regression coverage and integration guide.

## 0.19.1

- Fix slider/loading/quest progress endpoints: align fill to the track interior and clip full-size nine-sliced artwork instead of shrinking or stretching button sprites.
- Keep the existing Image.fillAmount/Slider API, values and callbacks; use a solid full-rectangle stencil to render exact zero and full progress.
- Add independent BarTrack/BarFill theme roles and a backed-up repair menu for existing owned UI assets.
- Generate the fix in new sample prefabs too; add geometry, callback and rendered 0/50/100-percent endpoint checks.

## 0.19.0

- Add semantic UIThemeConfig/Binding for common fonts, colors, sprites, selectable states and baseline text scaling.
- Add six shared component prefabs and link currency/item/quest presentations to the sample; support runtime theme switching for dynamic clones.
- Add an Editor Theme/Preview Workbench with 18 screens, English/Vietnamese/long text, safe area, phone/tablet presets and PNG export.
- Add 144-case layout reports covering safe bounds, small touch targets, missing sample glyphs and truncated text.
- Add project-scoped dependency application, pre-apply backups, Wizard integration and prebuild theme/library checks.
- Expand Settings touch targets without changing slider track appearance; add isolated preview/role/serialization/rendering tests.

## 0.18.0

- Remove sample booster catalog, runtime effects, HUD slots, use confirmation, generator and tests.
- Generate project-owned nested prefabs for Home, InGame, Loading, Settings, Pause, Result and Error without replacing the original UI.
- Add editable level-selection/cell, More menu/templates, queued popup, tutorial, toast/loading, ad waiting and result-reward prefabs.
- Reuse Store/Quest/Daily/Inventory prefabs; preserve runtime content binding, services, UI sound and effects.
- Preserve authored Result positions/colors and bind the privacy button from the Settings prefab.
- Add Wizard generation, reference checks and PlayMode coverage for prefab-backed flows.

## 0.17.0

- Add editable InGame HUD, goal progress, timer and inventory-backed booster slots.
- Add Extra Time and Tap Target Hint examples with a reusable reversible booster interface.
- Confirm use, pause only the owned dialog, and offer a coin Store purchase when inventory is empty.
- Roll back transient effects when inventory debit fails; reject unsupported/expired sessions and track per-level limits/scaled cooldowns.
- Keep purchase and activation separate; reuse existing wallet, inventory, localization and UI feedback services.
- Add non-destructive HUD/catalog/slot generation, Wizard options and prebuild binding/catalog checks.

## 0.16.0

- Add configurable UI cue profiles, custom clips and quiet generated fallback tones; honor AudioService Master/Effects/Mute.
- Add automatic button press/release, click ripple, optional desktop hover and slider/toggle/dropdown ticks.
- Add unscaled panel entry/close feedback and bounded pooled reward/win/lose/success/error particles.
- Emit balance deltas only after committed saves; animate currency grants without replaying loaded state or granting rewards from presentation.
- Add independent sound/motion/hover/reduced-motion controls to Feature Manager and a project-owned profile generator.
- Restore authored button scales on disable and avoid duplicate pointer/onClick feedback; reuse scan buffers and particle instances.

## 0.15.0

- Add an editable portrait Home hub with wallet, player card, level, Play/Levels/Settings and feature shortcuts.
- Add nested Store/Quest/card prefabs, optional Layer Lab styling and a separate presentation ScriptableObject catalog.
- Add game-currency purchase confirmation, affordability/limit/owned states and verified IAP purchase/restore/pending delivery UI.
- Add daily quest and lifetime achievement tabs with progress, transactional claims and live reward badges.
- Upgrade offline payload schema to 4 for durable achievement claims and cumulative score; preserve older progress and purchase receipts.
- Add optional hub generation to Setup Wizard and preserve existing generated prefabs/presentation assets.
- Coordinate hub overlays with settings, legacy daily/inventory UI, tutorials, popups and mobile settings.

## 0.14.0

- Add portable mobile Development/Release build presets with independent scene lists, APK/AAB selection, forced validation and build summaries.
- Keep Release free of development/debugger/profiler-connect flags; restore Android bundle/export settings after each build.
- Separate Editor and Development saves from the existing production directory, without migrating or overwriting production data.
- Add a portrait, safe-area Game Flow debug panel compiled only for Editor/Development players.
- Show SDK status/errors, FPS/memory/GC, asset leases, popup state and weakly tracked pool counters.
- Test win/lose/next/retry/home through normal Game Flow APIs; preserve pause ownership.
- Add confirmed test-save reset that cancels owned notifications, disposes services, archives test saves and reloads Bootstrap.
- Add regression coverage for build flags, save isolation/archival, pool diagnostics and debug flow controls.

## 0.13.0

- Add scoped asset leases, an optional Addressables provider and addressable level prefabs.
- Add durable tutorial steps, matching UI action targets, highlighting, skip/reset and optional Home startup.
- Add bounded priority/FIFO popup scheduling, deduplication, scope cancellation and presenter lifetimes.
- Add toast, nested loading scopes and shared confirmation UI.
- Add native Android/iOS haptics, throttling and saved player preferences.
- Add explicit notification permission, UTC/daily scheduling and owned-ID-only cancellation.
- Add Unity IAP 5 purchase/restore, metadata, pending retries and trusted HTTPS verification adapter.
- Save verified purchases atomically with wallet rewards/entitlements before store confirmation; upgrade Offline schema to 3.
- Honor Remove Ads for banners/interstitials while preserving optional rewarded ads.
- Add module controls to Feature Manager/Wizard, package installers and pre-build checks.
- Add portable Game Flow UI, usage sample and lifecycle/transaction regression coverage.

## 0.12.0

- Add Google UMP consent gathering, privacy options and retry/reset APIs with an optional SDK adapter.
- Gate AdMob/MAX initialization, loads and shows on UMP permission without delaying gameplay.
- Invalidate cached ads and suppress late rewards when privacy choices change; prevent overlapping native forms.
- Add hidden-when-disabled consent configuration, development-only testing and build validation.
- Add privacy options/retry buttons to fallback and Layer Lab sample Settings without rebuilding prefabs.
- Forward TFUA to AdMob requests and conservatively block MAX for the configured under-age audience.
- Verify AdMob adapter compilation against Google Mobile Ads Unity 11.6.0, including its new AdFormat type.
- Add consent lifecycle and validation regression tests.

## 0.11.0

- Setup Wizard for module switches, missing scenes/LevelData/UI, optional UniTask installation and post-setup validation.
- Persist pending setup work across script compilation and reload; redirect the original sample installer to the Wizard.
- Track installed Game Flow source baselines, show file states and line diffs, and preserve local/untracked changes by default.
- Apply reviewed updates with stale-preview/path checks, backups and rollback on write failure.
- Restore backups only when newer changes are preserved; keep existing GUIDs and protect generated game assets from code updates.
- Use portable project-relative manifests, capture setup/build-scene changes and expose backup review in the Editor.
- Add scoped scene generation and save only owned config assets.
- Add updater regression coverage including conflicts, deletions, failures, restoration, traversal and project relocation.

## 0.10.0

- Add an optional UniTask assembly with scene, Ads/Firebase and feature initialization adapters.
- Install pinned UniTask 2.5.11 from an Editor menu without vendoring SDK files into the library.
- Add UniTask timed pool returns, per-rental IDs to reject stale timers, pool counters and a disposal cancellation token.
- Preserve existing PrefabPool and Task-based service APIs.
- Add a cancelable pooling sample and PlayMode regression coverage for reuse, pause, cancellation and verified ad results.
- Include actual phase/focus details when sample flow tests time out.

## 0.9.0

- Run automatic validation before player builds using the actual BuildPlayerOptions scene list.
- Inspect saved scenes in temporary preview scenes and validate only referenced Bootstrap/GameFlow configs.
- Block errors, optionally treat warnings as errors, and reject test ads in Release by default.
- Project settings UI, Feature Manager shortcut and JSON report under Library/BaseUnity.
- Check Bootstrap order/root placement, missing scene scripts, invalid GameFlow levels/save slots and existing feature/UI rules.
- Add nine EditMode regression tests for build scope, policy, reports and preserving open scenes.

## 0.8.0

- Migrate legacy progress once into the offline profile; save level progress, rewards and missions in one transaction.
- Persist unacknowledged results and verified rewarded receipts; restore results and finish recorded bonuses once after restart.
- Validate valuable saves, recover from backup without overwriting the good backup, preserve corrupt files and reject future schemas.
- Keep unified progression when economy is disabled; block gameplay on unreadable startup data.
- Generate editable menu, Shop, Daily Reward, Missions, Inventory and item-row prefabs without overwriting existing project assets.
- Selected tabs, saving blocker, success/error feedback and unscaled popup animations; retain the code-built UI fallback.
- Validate prefab bindings and expand save fault/restart/UI regression coverage.

## 0.7.0

- Optional offline wallet, inventory, transactional shop, first-win rewards, daily rewards and daily missions.
- English/Vietnamese localization, custom text overrides and saved language selection.
- Portrait Home menu and result reward controls, reusing project-owned Layer Lab button art when available.
- Verified rewarded-ad multiplier, preloaded interstitial cadence, Home banner, flow analytics and optional Remote Config fetch.
- Retry failed progress/reward saves before leaving results; prevent duplicate completion/reward callbacks.
- Feature Manager tabs and validation for offline, localization and flow integration settings.
- Firebase Editor missing-config guard keeps offline gameplay usable without native configuration errors.
- Economy/localization tests and PlayMode coverage for UI transactions, rewards and save retries.

## 0.6.4

- Supply Unity's configured JDK as process-local JAVA_HOME when it is missing, so Android Resolver's Gradle wrapper can locate Java.
- Preserve explicit JAVA_HOME values and leave system/user environment variables unchanged; include a manual configuration menu.

## 0.6.3

- Read-only pre-build validation window, accessible from Feature Manager > Project Setup or the Tools menu.
- Platform-specific checks for enabled Ads/Firebase modules, providers, SDK types, ad IDs, test settings and Firebase app configuration.
- Checks enabled build scenes, selected GameFlow Home/InGame/level overrides and FeatureConfig assignment.
- EditMode regression coverage for disabled modules/formats, platform selection, demo ads and missing build scenes.

## 0.6.2

- Feature Manager hides disabled Ads/Firebase settings while preserving saved values.
- Ad-unit IDs, interstitial cooldown, MAX test devices and Remote Config settings follow their feature switches.
- MAX tab includes guidance for adding AdMob through mediation; stale notices clear when editing or switching contexts.

## 0.6.1

- Feature Manager utility window with Ads, Firebase and Project Setup tabs; config save and Undo support.
- AdMob/MAX selection, app IDs, ad-unit IDs, SDK key and provider creation/assignment without editing source.
- Optional sync of non-empty app IDs/SDK key into installed vendor settings, with App ID validation.
- Validated Firebase JSON/plist import, matching application identifiers, ID preview and replacement backups.
- Five EditMode tests for Firebase parsing/client selection and App ID validation.

## 0.6.0

- Optional Ads/Firebase services with per-feature config, SDK-independent core and non-blocking initialization.
- Ads facade for banner/interstitial/rewarded, cooldown, request timeout, duplicate-show guards and cancellation-safe rewards.
- Optional AdMob and AppLovin MAX adapter source, installed only after the corresponding SDK is present.
- Firebase Analytics, Crashlytics and Remote Config adapter with local defaults and bounded fetch operations.
- Feature config editor/creation menu, GameFlow integration and SDK setup documentation.
- Tests cover disabled/missing providers, feature flags, reward gating, shutdown races and remote defaults.

## 0.5.0

- LevelData assets and a non-destructive generator for ordered level definitions and gameplay prefabs.
- LevelManager instantiates scene-local gameplay, resets it on Retry/Next and cleans up on Home.
- Session-scoped LevelContext connects prefab score/Win/Lose callbacks and rejects stale or paused input.
- Portrait level selection with locked/completed states, six levels per page and replay of unlocked levels.
- Playable tap-target/trap sample; the HUD automatically hides legacy demo controls when a gameplay prefab is present.
- PlayMode coverage for prefab lifecycle, stale callbacks and paginated selection.

## 0.4.0

- Portrait 900×1600 UI, level/target/timer HUD and distinct Win/Lose result states.
- Configurable ordered levels with score targets, optional timers and scene overrides.
- Win, Lose, Retry and Next Level APIs; only wins unlock levels, final level cannot advance past the list.
- Persistent unlocked/completed level and win/loss counts, compatible with older score/session saves.
- PlayMode coverage for duplicate finish calls, locked levels, timer pause/timeout, restart persistence and legacy saves.

## 0.3.0

- Optional Layer Lab UI builder creates a project-owned editable prefab using installed CasualGame sprites/fonts.
- Home, gameplay HUD, Settings sliders, Pause, Result and Loading with modal input blocking.
- Safe-area layout and full-screen background; original code-built UI remains available without the art pack.

## 0.2.0

- Game Flow sample: Bootstrap → Home → InGame → Result, Settings, Pause/Resume, Retry, Loading.
- Editor installer copies editable source and generates scenes/config without overwriting game changes.
- Best score/session persistence, scene validation, transition input guard and gameplay event hooks.
- PlayMode integration test for scene and button flows.

## 0.1.0

- Repository thư viện cho Git submodule và UPM, tách khỏi Unity sandbox.
- Bootstrap, service registry, event bus, state machine, timer và logging.
- Scene loading, JSON save/backup/version, audio, UI stack, prefab pooling.
- Manual input và adapter Unity Input System tùy chọn.
- Editor menu, quick-start sample và EditMode/PlayMode tests.
