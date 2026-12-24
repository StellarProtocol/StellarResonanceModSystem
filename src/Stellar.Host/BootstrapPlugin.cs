using System;
using System.IO;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Stellar.Abstractions.Diagnostics;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Hosting;
using Stellar.Application.Services;
using Stellar.Infrastructure.BepInExAdapters;
using Stellar.Infrastructure.Configuration;
using Stellar.Infrastructure.Events;
using Stellar.Infrastructure.Game;
using Stellar.Infrastructure.Game.Protobuf;
using Stellar.Infrastructure.Hooks;
using Stellar.Infrastructure.UI;
using Stellar.Infrastructure.Unity;

namespace Stellar.Host;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed partial class BootstrapPlugin : BasePlugin
{
    public const string PluginGuid = "stellar.framework";
    public const string PluginName = "Stellar Framework";
    // Single source of truth lives in Stellar.Abstractions.Domain.FrameworkVersion —
    // forwarded here as a const so BepInEx's [BepInPlugin] attribute can read it
    // at compile time (attribute args must be constant expressions).
    public const string PluginVersion = Stellar.Abstractions.Domain.FrameworkVersion.Value;

    private const string GameTypeFullName = "Panda.Core.Game";
    // Routed through FrameworkPaths so the plugin-scan dir and the plugin-data dir
    // (Wiring.Core.cs) stay single-sourced and can never accidentally collide/nest.
    private const string UserPluginSubdirectory = Stellar.Infrastructure.Configuration.FrameworkPaths.PluginScanSubdir;

    private static readonly string[] ExpectedHotUpdateAssemblies =
    {
        "Panda.Script", "Panda.Hud", "Panda.Table", "Panda.Streaming",
        "Panda.ZRpcGen", "Panda.ZShowData", "Panda.ZCurve", "Panda.ZPathWay",
    };

    // NOTE: "Update" is deliberately NOT hooked. A per-frame Harmony postfix on Game.Update would
    // cross into the managed runtime every frame — the ~12-18 fps tax. The framework tick runs on
    // the throttled StellarTicker (InvokeRepeating @ UpdateRateHz) instead; the Game instance the
    // resolver probe needs is captured from Init/OnEnterScene (not per-frame).
    private static readonly string[] GameLifecycleMethods =
    {
        "Init", "OnLogin", "OnLogout", "OnEnterScene", "OnLeaveScene",
    };

    // ── Core services (Wiring.Core.cs) ──────────────────────────────────────
    private FrameworkService? _framework;
    private LuaService? _luaService;                                        // shared ILua bridge (tolua# mainState)
    private Stellar.Infrastructure.Game.HarmonyHostFactory? _harmonyHostFactory;   // mints per-plugin IHarmonyHost
    private Stellar.Abstractions.Services.IHarmonyHost? _frameworkHarmonyHost;      // framework-owned host for always-on interop patches (tone relay)
    private ClientStateService? _clientState;
    // Shared between CombatService (writes) and GameDataWorldService (reads attr-10 for GetMonsterByEntity).
    private CombatEntityTracker? _entityTracker;
    private GameEventsService? _gameEvents;
    private PlayerStateService? _playerState;
    private GameDataService? _gameDataService;
    private PlayerStatsService? _playerStatsService;
    // Shared between PlayerStatsService (Subscribe re-arms / ClearSession clears) and
    // PandaPlayerStatsProbe (reads + records each sampling pass).
    private AttrReadabilityMemo? _attrReadabilityMemo;
    private PluginConfigService? _pluginConfigService;
    private FileConfigStore? _configStore;
    private Stellar.Application.Abstractions.IPluginDataStoreFactory? _pluginDataStoreFactory;
    // Fix round 1 (Task 5): plugin-download progress hand-off to the main thread — drained from
    // Wiring.ServiceTick's RunGlobalRateWork, right next to the frame grabber's resume drain.
    private Stellar.Infrastructure.Net.MainThreadProgressQueue? _pluginDownloadProgress;
    private PandaPlayerStateProbe? _playerStateProbe;
    private PandaPlayerStatsProbe? _playerStatsProbe;
    private ChatService? _chatService;
    private CombatService? _combatService;
    private SocialDataCache? _socialDataCache;
    // Outbound port that originates the game's own social-data request via Lua. Promoted from a local in
    // BuildCombatSocialServices so BuildInfraServices can hand it to PlayerProfileService (avatar lookups
    // now ride the same SocialDataCache-fed pipeline, not a direct Social proxy call).
    private Stellar.Application.Abstractions.ISocialRefreshRequester? _socialRefresh;
    // IPlayerProfile: resolves a player's avatar URL via the game's Social.GetSocialData RPC. Built +
    // ticked in BuildInfraServices (Wiring.PluginHost.cs); fed to the PluginServices aggregator.
    private PlayerProfileService? _playerProfileService;
    // Generic profile-card action registry: write side → IPluginServices.ProfileCardActions (plugins
    // register buttons); read side (IProfileCardActionSource) → the native-card injector.
    private ProfileCardActionRegistry? _profileCardActions;
    private PartyService? _partyService;
    private DungeonStateService? _dungeonStateService;   // WorldNtf SyncDungeonData → IDungeonState
    private HarmonyEventBridge? _harmonyBridge;
    private MessagePipeContainerBridge? _messagePipeBridge;

    // ── Inventory services (Wiring.Inventory.cs) ────────────────────────────
    private PandaInventoryProbe? _inventoryProbe;
    private InventoryService? _inventoryService;
    private PandaModuleEquipProbe? _moduleEquipProbe;
    private ModuleEquipService? _moduleEquipService;
    private PandaTeamControlProbe? _teamControlProbe;
    private PartyControlService? _partyControlService;
    private ResonanceService? _resonanceService;   // self equipped Battle Imagines (Lua mirror via loadout probe — Wiring.Loadout.cs)
    private DeepSlumberService? _deepSlumberService;   // live Deep-Slumber Psychoscope (season cultivate)
    private double _inventoryAccumSeconds;   // time-based 1 Hz inventory poll (rate-independent)

    // ── GameData services (Wiring.GameData.cs / Wiring.GameData.Tick.cs) ───
    private PandaGameDataProbe? _gameDataProbe;
    private GameDataResonance? _gameDataResonance;  // Battle Imagine (Resonance Skill) lookup
    private PandaMLStringResolver? _mlStrings;       // shared MLString resolver (probe + resonance)
    private Stellar.Application.Services.ClientLanguageLatch? _clientLanguage;    // client UI language latch (unknown until the game sets it; follow + NameDesign gate)
    private BepInExPluginLog? _gameDataLog;       // captured so the deferred eager-load can log via the same sink
    private bool _gameDataEagerLoaded;
    private bool _gameDataAllLoaded;             // one-shot guard for "all tables loaded" log

    // ── Wire / stub probes (Wiring.Wire.cs) ─────────────────────────────────
    // Shared wire-position cache: written by the combat probe (AttrPos/AttrDir off the AOI stream),
    // read by EntityTransformsService as the zero-sentinel fallback. Field initializer so it exists
    // whenever either wiring method runs (BuildInfraServices vs InstallWireAndStubProbes — order-free).
    private readonly Stellar.Infrastructure.Game.WireEntityPositions _wirePositions = new();
    // Built in BuildInfraServices (Load(), before InstallWireAndStubProbes in OnHotUpdateReady) — the
    // ctor needs _combatService, unlike _wirePositions, so it can't be a field initializer. Order is
    // guaranteed (WireGameEventsAndPluginHost always precedes ApplyLifecyclePatches — see BootstrapPlugin's
    // Load()/OnHotUpdateReady() call-order doc), so this is non-null by the time InstallWireAndStubProbes reads it.
    private Stellar.Infrastructure.Game.EntityVitalsService? _entityVitals;
    private PandaWireTap? _wireTap;
    private PandaChatProbe? _chatProbe;
    private PandaCombatStubProbe? _combatStubProbe;
    private PandaPartyStubProbe? _partyStubProbe;
    private PandaSocialDataProbe? _socialDataProbe;
    // Outfit dye-hue rule (FashionTable → ColorGroupTable) shared by the combat + social probes. Built in
    // InstallWireAndStubProbes on the MAIN thread — it records that thread and only reflects on it.
    private FashionDyePaletteResolver? _dyePalette;
    private PandaReadyCheckProbe? _readyCheckProbe;
    private WorldNtfStubDispatcher? _worldNtfDispatcher;
    private PandaDungeonProbe? _dungeonProbe;
    private PandaWorldAttrProbe? _worldAttrProbe;   // wire-driven: scene attrs (WorldNtf 3 + 7) → AttrDeathCount(348) → Defeated
    // EntityCtrlDead.OnEnter / ZStateBreaking.OnEnter → CombatEvent.EntityStateChanged (2026-07-28
    // entity-state-death-signal spec) — the client's own death/break signal, not an HP-zero inference.
    private PandaEntityStateProbe? _entityStateProbe;
    private WorldNtfLuaStubDispatcher? _worldNtfLuaDispatcher;
    private GrpcTeamNtfStubDispatcher? _grpcTeamNtfDispatcher;
    // Injects the registered profile-card action buttons (IProfileCardActionSource) into the game's
    // native profile card. Ticked from the framework Update; lazy Lua-bridge resolve for the charId read.
    private PandaProfileCardActionInjector? _profileCardActionInjector;

    // ── Plugin host (Wiring.PluginHost.cs) ──────────────────────────────────
    private PluginHost? _pluginHost;
    private Stellar.Application.Services.NoticeTipService? _noticeTipService;

    // ── Resolver probe + UI (Wiring.Resolver.cs / Wiring.PluginRegistry.cs) ─
    private bool _gameRootProbed;
    private Stellar.Infrastructure.Game.ReflectionGameTypeRegistry? _gameTypeRegistry;
    private KeyboardInputGate? _keyboardGate;
    private UGuiInjectionService? _uguiInjection;
    // The uGUI canvas adapter — kept so its per-frame glow animation (TickGlow) can be driven UN-gated from
    // RunGlobalRateWork (so the login-sidebar star animates at the title screen, not only in-world).
    private Stellar.Infrastructure.Game.PandaUGuiAdapter? _uguiAdapter;

    // ── Perf overlay (constructed in SetupPerfOverlay) ──────────────────────
    private PerfOverlayWindow? _perfOverlay;
    private Stellar.Abstractions.Services.IWindowControl? _perfOverlayControl;

    // ── Menu state probe (Wiring.InputLayout.cs) ────────────────────────────
    private Stellar.Infrastructure.Game.PandaMenuStateProbe? _menuState;

    // ─────────────────────────────────────────────────────────────────────────
    // Load / Unload / OnHotUpdateReady — thin orchestrator.
    //
    // Wiring call order in Load():
    //   1. BuildCoreServices         — FrameworkService, ChatService, CombatService, etc.
    //   2. BuildConfigServices       — FileConfigStore, PluginConfigFactory
    //   3. BuildThemeAndColorStack   — NamedThemeService (B-04 first), ThemeRenderer
    //   4. BuildInputAndLayoutServices — UnityInputGateway, HotkeyService, LayoutStorage
    //   5. BuildNativeUiServices     — PerfPrefs, NativeUiService
    //   6. BuildWindowServices       — WindowRenderer, WindowService
    //   7. BuildLauncherServices     — LauncherRegistry
    //   8. BuildInventoryServices    — PandaInventoryProbe, ModuleEquipProbe
    //   8b. WireRenderQuality        — render quality + time-of-day arbiters (Wiring.RenderQuality.cs)
    //   8b'. WireReShade            — IReShade + the bridge add-on wrapper (Wiring.ReShade.cs)
    //   8c. WirePhotoStudio          — scene visibility, render look, screen capture, photo-mode state
    //   8d. WireFreeCamera          — camera override, input shield, freeze, emotes, combat state (Wiring.FreeCamera.cs)
    //   9. WireGameEventsAndPluginHost → BuildUGuiAdapters → ConstructPluginServices → WireFrameworkUpdateEvents
    //
    // Wiring call order in OnHotUpdateReady():
    //   1. SetupPerfOverlay
    //   2. WirePhase9Ui (RegisterSettingsHub, RegisterLauncher, DeclareSettingsHotkey, AttachOverlayLayout)
    //   3. _keyboardGate construction
    //   4. ApplyLifecyclePatches (InstallWireAndStubProbes, HookGameLifecycleMethods)
    //   5. ConstructGameDataProbe
    //   6. LoadUserPlugins
    //   7. ApplyAutoOpenEnvVar
    //   8. _tickHost install → RunFrameworkTick starts
    // ─────────────────────────────────────────────────────────────────────────

    public override void Load()
    {
        var log = new BepInExPluginLog(Log);
        log.Info($"=== {PluginName} v{PluginVersion} loaded ===");
        log.Info(DiagnosticsSwitchesLine());

        // Wire the SyncContainerDirtyData (method-22) delta discovery dump sink
        // to the BepInEx log. SetDiagnosticLog is a no-op unless
        // STELLAR_DIAGNOSTICS=1 — Infrastructure stays decoupled from IPluginLog
        // by accepting a plain Action<string> sink.
        ContainerDirtyDeltaReader.SetDiagnosticLog(log.Info);

        var typeRegistry = new ReflectionGameTypeRegistry();
        _gameTypeRegistry = typeRegistry;
        var watcher = new AppDomainHotUpdateWatcher(log);
        var hooker = new HarmonyGameMethodHooker(log, PluginGuid);

        BuildCoreServices(log, typeRegistry);
        var configFactory = BuildConfigServices(log);
        BuildGameEnvironment(log, typeRegistry);
        // B-04: theme stack first (NamedThemeService ctor is first inside BuildThemeAndColorStack)
        BuildThemeAndColorStack(log);
        BuildInputAndLayoutServices(log);
        BuildNativeUiServices(log);
        BuildNotificationServices(log);   // toast surface — self-owned animated ToastRenderer canvas
        BuildWindowServices(log);
        BuildLauncherServices(log);
        BuildInventoryServices(log, typeRegistry);
        BuildLoadoutServices(log, typeRegistry);
        BuildWardrobeServices(log, typeRegistry);   // fashion capture/apply — needs _inventoryService (merge event)
        BuildExchangeServices(log, typeRegistry);
        // Resonance lookup must exist before the plugin-services aggregator —
        // GameAssetsService takes IGameDataResonance via its constructor. Cheap +
        // idempotent; the post-hot-update ConstructGameDataProbe shares the result.
        ConstructResonanceData(log, typeRegistry);
        WireRenderQuality(log); // render quality + time of day; before WirePhotoStudio (capture takes the scale guard)
        WireReShade(log);       // IReShade + bridge; before WirePhotoStudio (capture draws through the bridge)
        WireVoiceInjection(log);// IVoiceInjection shared mixer; before WireGameEventsAndPluginHost (feeds the aggregator)
        WireChatLuaServices(log); // Lua-polled chat sources (system notices, friends); before the aggregator
        WirePhotoStudio(log);   // photo services feed the plugin-services aggregator; game types resolve lazily
        WireFreeCamera(log);    // free-camera services; needs _photoMode (release on the game's camera mode / cutscene)
        WireGameEventsAndPluginHost(log, configFactory);

        watcher.WaitForAll(ExpectedHotUpdateAssemblies, () => OnHotUpdateReady(log, typeRegistry, hooker));
    }

    private void OnHotUpdateReady(
        BepInExPluginLog log,
        ReflectionGameTypeRegistry typeRegistry,
        HarmonyGameMethodHooker hooker)
    {
        log.Info("[boot] all hot-update assemblies loaded; wiring services");
        typeRegistry.MarkHotUpdateReady();   // forget pre-ready misses; FindType memoizes from here on

        var gameType = typeRegistry.FindType(GameTypeFullName);
        if (gameType is null)
        {
            log.Error($"[boot] {GameTypeFullName} not found in any loaded assembly; aborting");
            return;
        }

        // Phase E: the IMGUI/OnGUI overlay path is gone — every Stellar surface is uGUI. All that
        // remains is the perf-overlay uGUI window + its Shift+End toggle.
        SetupPerfOverlay();
        WirePhase9Ui(log);
        // SP1 keyboard gate for uGUI windows (post-hot-update so game types resolve; ??= shares with the
        // spike). Driven per-frame from window field focus in the loop — stops the wasd leak while typing.
        _keyboardGate ??= new KeyboardInputGate(_gameTypeRegistry!, log);
        ApplyLifecyclePatches(log, typeRegistry, hooker, gameType);
        ConstructGameDataProbe(log, typeRegistry);
        // Arm the Steam Class::Init injection guard BEFORE any user plugin constructs — a plugin that injects an
        // IL2CPP type in its ctor (e.g. an enabled overlay) would otherwise hit the unguarded FindClassInit and
        // fatally crash on the StarSEA_STEAM build. Idempotent; the UnityTickHost.Install call below is now a backstop.
        Stellar.Infrastructure.Unity.Il2CppClassInitFix.EnsureSeeded(log);
        LoadUserPlugins(log);
        ApplyAutoOpenEnvVar(log);

        // Drive the framework's per-frame work from the throttled InvokeRepeating ticker (NOT a
        // per-frame Game.Update postfix) so most rendered frames have zero managed entry. All
        // services are wired by now, so the tick body (RunFrameworkTick) is safe to start.
        _tickHost = new Stellar.Infrastructure.Unity.UnityTickHost(this, log);
        if (_scheduler is not null)
            _scheduler.MasterRateChanged += hz => _tickHost?.Reschedule(hz);
        _tickHost.Install(RunFrameworkTick);
        // Il2CppInterop's injector hooks exist by now (StellarTicker / any plugin injection applied them):
        // put the native sign-check stubs in front of them so real game types stop round-tripping through managed code.
        Stellar.Infrastructure.Unity.Il2CppInteropFastPath.TryInstall(log);
    }

    // Phase E: the perf overlay is a uGUI window (registered in WirePhase9Ui once _windowService
    // exists). Here we just construct the readout object + declare its Shift+End toggle hotkey.
    // There is no longer any OnGUI sink, overlay host, or per-OnGUI ThemeRenderer.Initialise —
    // the uGUI theme assets (WindowThemeAssets / HudThemeAssets) bake themselves on demand.
    private void SetupPerfOverlay()
    {
        _perfOverlay = new PerfOverlayWindow(_clientState!);   // registered as a uGUI window in Phase 9 (needs _windowService)
        _hotkeyService?.DeclareAction(
            new HotkeyAction(
                Id: FrameworkHotkeyIds.PerfToggle,
                Description: "Toggle Perf overlay",   // English; relabelled in Settings → Hotkeys (FrameworkHotkeyLabels)
                SuggestedDefault: new KeyBinding(StellarKeyCode.End, ModifierKeys.Shift)),
            callback: TogglePerfOverlay);   // no-op unless developer mode is on (Wiring.Developer.cs)
    }

    private void ApplyLifecyclePatches(
        BepInExPluginLog log,
        ReflectionGameTypeRegistry typeRegistry,
        HarmonyGameMethodHooker hooker,
        Type gameType)
    {
        InstallWireAndStubProbes(log, typeRegistry);
        HookGameLifecycleMethods(log, hooker, gameType);
        HookClientLanguageSetter(log, hooker, typeRegistry);
        HookEntityStateSignals(log, typeRegistry, hooker);
        InstallPhotoModeHooks(hooker);
        InstallFreeCameraLeaveHook(hooker, gameType);   // Game.OnLeaveScene PREFIX: free camera + freeze released first
        InstallInstrumentToneRelay(log);
        InstallGamePressCheckShield(log);               // presses on Stellar windows don't reach game press-checks
        InstallImeKeepOnPatch(log);                     // Korean 한/영 works in Stellar fields (game HideMousePoint forces IME Off)
        InstallVoiceCaptureHook(log);                   // native DirectSound capture hook (before login's GCloudVoice_Init)
        InstallStickerAddressCapture(log);              // ⚠️ THROWAWAY diagnostic — remove after reading [StickerCap] log
    }

    // ⚠️ THROWAWAY DIAGNOSTIC (remove with StickerAddressCapturePatch.cs). PREFIXES on BOTH ZRawImage image setters
    // (SetImage = emoji panel, SetImageWithCallback = chat bubble) that log EVERY distinct address string (unfiltered,
    // dedup, capped) the GAME's own chat UI hands the resource pipeline, so we can compare them against our mod's
    // neutral ui/textures/chat_emoji/sticker_17_11 request. Pure logging.
    private void InstallStickerAddressCapture(BepInExPluginLog log)
    {
        _frameworkHarmonyHost ??= _harmonyHostFactory!.Create("stellar.framework");
        Stellar.Infrastructure.Game.StickerAddressCapturePatch.Install(_frameworkHarmonyHost, log.Info);
    }

    // Always-on band tone relay (2-repo feature; sender half is the Maestro plugin). Listener-side prefix on
    // InstrumentService.onInstrumentPlayEvent that reverse-maps our small-int (0..6) guitar/bass Tone codes
    // back to the real MusicalTimbre id (1000000+code) and applies it to the SERVER player so a remote
    // performer's distortion tone renders here. Harmless in vanilla (which only ever puts the raw 1000xxx id
    // in a Tone record — the server drops it — so 0..6 in a Tone record is exclusively our own signal).
    // Uses the framework's own IHarmonyHost so the patch id is namespaced and auto-unpatches on framework
    // teardown (no hand-rolled UnpatchSelf — see Framework-Interop-Foundation.md IHarmonyHost.Create).
    private void InstallInstrumentToneRelay(BepInExPluginLog log)
    {
        _frameworkHarmonyHost ??= _harmonyHostFactory!.Create("stellar.framework");
        Stellar.Infrastructure.Game.InstrumentToneRelayPatch.Install(_frameworkHarmonyHost, log.Info);
    }

    /// <summary>
    /// <c>STELLAR_AUTO_OPEN=&lt;id,id,…&gt;</c> — open these windows immediately
    /// after plugin discovery + window registration completes. Used by
    /// <c>tools/run-scenario.sh</c> visual capture scenarios to drive the UI
    /// into a captured state without hotkey simulation. Read once at boot;
    /// changing the env var mid-run has no effect — restart the game.
    /// Silent no-op when unset.
    /// </summary>
    private void ApplyAutoOpenEnvVar(BepInExPluginLog log)
    {
        var autoOpen = Environment.GetEnvironmentVariable("STELLAR_AUTO_OPEN");
        if (string.IsNullOrEmpty(autoOpen)) return;
        if (_windowService is null) return;

        var ids = autoOpen.Split(',', StringSplitOptions.RemoveEmptyEntries);
        foreach (var rawId in ids)
        {
            var id = rawId.Trim();
            if (string.IsNullOrEmpty(id)) continue;
            var handle = _windowService.Find(id);   // Phase E: windows are uGUI now
            if (handle is null)
            {
                log.Warning($"[Stellar] STELLAR_AUTO_OPEN: window '{id}' not found");
                continue;
            }
            if (!handle.IsShown) handle.SetVisible(true);
            log.Info($"[Stellar] STELLAR_AUTO_OPEN: opened '{id}'");
        }
    }

    /// <summary>
    /// Returns <paramref name="mockFactory"/>'s product when
    /// <paramref name="envVarName"/> equals <c>"1"</c>; otherwise returns the
    /// production <paramref name="production"/> instance. Logs once on the
    /// mock branch so the visual-capture toolkit can grep the BepInEx log to
    /// confirm activation. See Phase 9a.5 visual verification toolkit.
    /// </summary>
    /// <remarks>
    /// This method intentionally lives in the composition root (Host). Selecting
    /// which implementation to wire — real probe vs visual-capture mock, driven by
    /// an env var — is a composition-root concern. Moving this decision to an
    /// Infrastructure factory would invert the responsibility: Infrastructure would
    /// need to know about Host's env-var convention. Keep it here.
    /// </remarks>
    // Every diagnostics switch + where an ON came from. "diagnostics=OFF" alone was misleading: frame timing
    // ([Hitch]/[UiPerf], hook timing, canvas-rebuild/queue probes) is armed by HITCH too, and a persistent USER env var
    // STELLAR_HITCH=1 kept it running (11-10 raid log) while this line said OFF. PERFHUD = the separate [Perf] harness.
    private static string DiagnosticsSwitchesLine()
    {
        static string Sw(string name, bool on)
        {
            if (!on) return name.ToLowerInvariant() + "=OFF";
            var env = Environment.GetEnvironmentVariable("STELLAR_" + name);
            return name.ToLowerInvariant() + "=ON(" + (string.IsNullOrEmpty(env) ? "stellar_perf.flags" : "env STELLAR_" + name) + ")";
        }
        return $"[Stellar] {Sw("DIAGNOSTICS", StellarDiagnostics.IsEnabled)} {Sw("HITCH", PerfControls.Flag("HITCH"))}"
             + $" {Sw("PERFHUD", PerfProbe.IsEnabled)} frameTiming={(HitchProbe.IsEnabled ? "ON" : "OFF")}";
    }

    private static T SelectMockOrReal<T>(
        string envVarName,
        Func<T> mockFactory,
        T production,
        BepInExPluginLog log) where T : class
    {
        var value = Environment.GetEnvironmentVariable(envVarName);
        if (value != "1") return production;
        var mock = mockFactory();
        log.Info($"[Stellar] {envVarName}=1 — using {mock.GetType().Name}");
        return mock;
    }

    /// <summary>
    /// Host shutdown hook. Restores any mutated native UI elements to their
    /// original poses, disposes every live plugin via the registry, and
    /// destroys baked theme textures so a subsequent reload doesn't leak
    /// the Texture2D objects. Best-effort under BepInEx 6 IL2CPP + Wine —
    /// process hard-kill bypasses this entirely, but orderly shutdowns
    /// (game exit, BepInEx reload) reach it.
    /// </summary>
    public override bool Unload()
    {
        var log = new BepInExPluginLog(Log);
        try { DisposePhase9(); }
        catch (Exception ex) { log.Warning($"[Bootstrap] Phase9 dispose threw: {ex.GetType().Name}: {ex.Message}"); }
        try { _grpcTeamNtfDispatcher?.Uninstall(); }
        catch (Exception ex) { log.Warning($"[Bootstrap] GrpcTeamNtfDispatcher Uninstall threw: {ex.GetType().Name}: {ex.Message}"); }
        try { _wireTap?.DisposeCapture(); }
        catch (Exception ex) { log.Warning($"[Bootstrap] WireTap DisposeCapture threw: {ex.GetType().Name}: {ex.Message}"); }
        try { _pluginRegistry?.DisposeAll(); }
        catch (Exception ex) { log.Warning($"[Bootstrap] PluginRegistry DisposeAll threw: {ex.GetType().Name}: {ex.Message}"); }
        try { DisposePhotoStudio(); }
        catch (Exception ex) { log.Warning($"[Bootstrap] photo services (after plugins released their looks) dispose threw: {ex.GetType().Name}: {ex.Message}"); }
        try { _themeRenderer?.DestroyBakedTextures(); }
        catch (Exception ex) { log.Warning($"[Bootstrap] ThemeRenderer DestroyBakedTextures threw: {ex.GetType().Name}: {ex.Message}"); }
        return base.Unload();
    }
}
