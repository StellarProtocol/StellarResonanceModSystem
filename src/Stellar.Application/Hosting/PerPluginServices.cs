using Stellar.Abstractions.Services;

namespace Stellar.Application.Hosting;

/// <summary>
/// Per-plugin <see cref="IPluginServices"/> view. Delegates every property
/// to the shared services bag except <see cref="Config"/> and <see cref="Data"/>,
/// which are unique to the plugin's GUID, <see cref="Framework"/>, which is
/// a per-plugin facade keyed by the plugin's GUID and driven by the
/// <see cref="Services.TickScheduler"/>, and <see cref="Hotkeys"/>, which tags
/// every declared action with the plugin's GUID.
/// PluginHost constructs one of these per loaded plugin and passes it to the
/// plugin's constructor so each plugin reads and writes its own
/// <c>&lt;pluginGuid&gt;.config.json</c> file, its own <c>&lt;pluginGuid&gt;.data/</c>
/// directory, and receives Update events at its own effective rate.
/// </summary>
internal sealed class PerPluginServices : IPluginServices
{
    private readonly IPluginServices _shared;
    private readonly IFramework _framework;
    // Null when the shared hotkey service doesn't expose the owner-tagged declaration
    // sink (a bare IHotkeys, e.g. in a test host). Falls back to the shared service,
    // and those actions group by id prefix exactly as they did before.
    private readonly IHotkeys? _hotkeys;
    // Per-plugin Harmony host (id-namespaced to this plugin, auto-unpatched on dispose). Null in a bare test
    // host that supplies no per-plugin host — falls back to the shared bag's host.
    private readonly IHarmonyHost? _harmony;
    // Per-plugin localization façade (namespaced to this plugin's GUID). Null in a bare test host — falls
    // back to the shared bag's façade (the framework's own).
    private readonly ILocalization? _localization;
    // Per-plugin scene-visibility façade (tokens + Changed handlers released on unload). Null in a bare test
    // host — falls back to the shared service.
    private readonly ISceneVisibility? _sceneVisibility;
    // Per-plugin look / photo-mode façades (live handles disposed + handlers dropped on unload). Null in a bare
    // test host — fall back to the shared services.
    private readonly IRenderLook? _renderLook;
    private readonly IPhotoModeState? _photoMode;
    // Per-plugin render-quality / time-of-day façades (tokens + pins released on unload). Null in a bare test
    // host — fall back to the shared services.
    private readonly IRenderQuality? _renderQuality;
    private readonly ITimeOfDay? _timeOfDay;
    private readonly FreeCameraScope? _freeCam;
    // Per-plugin download channel, backed by its own data folder + busy-gate. Null in a bare test host
    // that supplies no per-plugin factory — falls back to the shared bag's Downloads (the null-object fallback).
    private readonly IPluginDownloads? _downloads;
    // Per-plugin ReShade uniform overrides (removed on unload). Null in a bare test host — falls back to the shared.
    private readonly IReShadeUniforms? _reShadeUniforms;
    // Owner-tagged launcher (records which plugin registered which tile). Null in a bare test host — falls back
    // to the shared, untagged launcher.
    private readonly ILauncher? _launcher;
    // Per-plugin voice-injection façade (tracks sources this plugin created, disposes them on unload). Null in a
    // bare test host — falls back to the shared mixer service.
    private readonly IVoiceInjection? _voice;
    // Owner-tagged window host (records which plugin registered which window → the layout editor's per-plugin
    // filter). Null in a bare test host whose shared Windows doesn't expose the sink — falls back to the shared,
    // untagged host.
    private readonly IWindowHost? _windows;

    public PerPluginServices(IPluginServices shared, PerPluginScope scope)
    {
        _shared = shared;
        Config = scope.Config;
        _framework = scope.Framework;
        Data = scope.Data;
        _hotkeys = scope.Hotkeys;
        _harmony = scope.Harmony;
        _localization = scope.Localization;
        _sceneVisibility = scope.SceneVisibility;
        _renderLook = scope.RenderLook;
        _photoMode = scope.PhotoMode;
        _renderQuality = scope.RenderQuality;
        _timeOfDay = scope.TimeOfDay;
        _freeCam = scope.FreeCamera;
        _downloads = scope.Downloads;
        _reShadeUniforms = scope.ReShadeUniforms;
        _launcher = scope.Launcher;
        _voice = scope.Voice;
        _windows = scope.Windows;
    }

    public IPluginConfig Config { get; }
    public IPluginDataStore Data { get; }

    public IPluginLog Log => _shared.Log;
    public IFramework Framework => _framework;
    public IClientState ClientState => _shared.ClientState;
    public IGameData GameData => _shared.GameData;
    public IPlayerStats PlayerStats => _shared.PlayerStats;
    public IInventory Inventory => _shared.Inventory;
    public IModuleEquip ModuleEquip => _shared.ModuleEquip;
    public ILoadout Loadout => _shared.Loadout;
    public ILoadoutSave LoadoutSave => _shared.LoadoutSave;
    public IExchange Market => _shared.Market;
    public INotifications Notifications => _shared.Notifications;
    public IGameEvents GameEvents => _shared.GameEvents;
    public IPlayerState PlayerState => _shared.PlayerState;
    public IChat Chat => _shared.Chat;
    public ICombatSnapshot CombatSnapshot => _shared.CombatSnapshot;
    public ICombatLookup CombatLookup => _shared.CombatLookup;
    public ICombatEvents CombatEvents => _shared.CombatEvents;
    public ICombatSpec CombatSpec => _shared.CombatSpec;
    public IPartySnapshot PartySnapshot => _shared.PartySnapshot;
    public IPartyRoster PartyRoster => _shared.PartyRoster;
    public IPartyEvents PartyEvents => _shared.PartyEvents;
    public IPartyControl PartyControl => _shared.PartyControl;
    public ITheme Theme => _shared.Theme;
    public IHotkeys Hotkeys => _hotkeys ?? _shared.Hotkeys;
    public INamedTheme NamedTheme => _shared.NamedTheme;
    public INativeUiHost NativeUi => _shared.NativeUi;
    public IWindowHost Windows => _windows ?? _shared.Windows;
    public ILauncher Launcher => _launcher ?? _shared.Launcher;
    public IGameAssets GameAssets => _shared.GameAssets;
    public IResonanceState Resonance => _shared.Resonance;
    public IGameDataResonance ResonanceData => _shared.ResonanceData;
    public IEntityDetail EntityDetail => _shared.EntityDetail;
    public IWardrobe Wardrobe => _shared.Wardrobe;
    public IWardrobePreview WardrobePreview => _shared.WardrobePreview;
    public IEntityContextMenu EntityContextMenu => _shared.EntityContextMenu;
    public IEntityPortrait EntityPortrait => _shared.EntityPortrait;
    public IProfileCardActions ProfileCardActions => _shared.ProfileCardActions;
    public IPluginExchange Exchange => _shared.Exchange;
    public INoticeTips NoticeTips => _shared.NoticeTips;
    public IDungeonState Dungeon => _shared.Dungeon;
    public IRunTimer RunTimer => _shared.RunTimer;
    public IEntityTransforms EntityTransforms => _shared.EntityTransforms;
    public IGameEnvironment GameEnvironment => _shared.GameEnvironment;
    public ILua Lua => _shared.Lua;
    public IHarmonyHost Harmony => _harmony ?? _shared.Harmony;
    public ILocalization Localization => _localization ?? _shared.Localization;
    public IDeepSlumber DeepSlumber => _shared.DeepSlumber;
    public IBossVitals BossVitals => _shared.BossVitals;
    public IScreenCapture ScreenCapture => _shared.ScreenCapture;
    public ISceneVisibility SceneVisibility => _sceneVisibility ?? _shared.SceneVisibility;
    public IRenderLook RenderLook => _renderLook ?? _shared.RenderLook;
    public IPhotoModeState PhotoMode => _photoMode ?? _shared.PhotoMode;
    public IRenderQuality RenderQuality => _renderQuality ?? _shared.RenderQuality;
    public ITimeOfDay TimeOfDay => _timeOfDay ?? _shared.TimeOfDay;
    public ICameraOverride CameraOverride => (ICameraOverride?)_freeCam?.Camera ?? _shared.CameraOverride;
    public IInputShield InputShield => (IInputShield?)_freeCam?.Shield ?? _shared.InputShield;
    public ISceneFreeze SceneFreeze => (ISceneFreeze?)_freeCam?.Freeze ?? _shared.SceneFreeze;
    public IEmotes Emotes => (IEmotes?)_freeCam?.Emotes ?? _shared.Emotes;
    public ICombatState CombatState => (ICombatState?)_freeCam?.Combat ?? _shared.CombatState;
    public IEntityPicker EntityPicker => _shared.EntityPicker;
    public IPosing Posing => (IPosing?)_freeCam?.Posing ?? _shared.Posing;
    public ILights Lights => (ILights?)_freeCam?.Lights ?? _shared.Lights;
    public IPersonVisibility PersonVisibility => (IPersonVisibility?)_freeCam?.People ?? _shared.PersonVisibility;
    public ISummons Summons => (ISummons?)_freeCam?.Summons ?? _shared.Summons;
    public IPluginDownloads Downloads => _downloads ?? _shared.Downloads;
    public IReShade ReShade => _shared.ReShade;
    public IReShadeUniforms ReShadeUniforms => _reShadeUniforms ?? _shared.ReShadeUniforms;
    public IVoiceInjection Voice => _voice ?? _shared.Voice;
    public IPlayerProfile PlayerProfile => _shared.PlayerProfile;
    public IFriends Friends => _shared.Friends;
    public IGameText GameText => _shared.GameText;
}

/// <summary>
/// The per-plugin overrides bundled into one parameter so <see cref="PerPluginServices"/>'s constructor
/// stays within the STELLAR0004 dependency cap. Nullable members fall back to the shared services bag.
/// </summary>
internal readonly record struct PerPluginScope(
    IPluginConfig Config,
    IPluginDataStore Data,
    IFramework Framework,
    IHotkeys? Hotkeys,
    IHarmonyHost? Harmony,
    ILocalization? Localization,
    ISceneVisibility? SceneVisibility = null,
    IRenderLook? RenderLook = null,
    IPhotoModeState? PhotoMode = null,
    IRenderQuality? RenderQuality = null,
    ITimeOfDay? TimeOfDay = null,
    FreeCameraScope? FreeCamera = null,
    IPluginDownloads? Downloads = null,
    IReShadeUniforms? ReShadeUniforms = null,
    ILauncher? Launcher = null,
    IVoiceInjection? Voice = null,
    IWindowHost? Windows = null);
