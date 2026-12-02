namespace Stellar.Abstractions.Services;

/// <summary>
/// The single object passed to every plugin's constructor. Plugins obtain all framework
/// capabilities by reading sub-services from here.
/// </summary>
public interface IPluginServices
{
    /// <summary>Plugin-scoped log sink; output is routed to the BepInEx log with the plugin name as prefix.</summary>
    IPluginLog Log { get; }
    /// <summary>Framework lifecycle events and the per-tick Update callback.</summary>
    IFramework Framework { get; }
    /// <summary>Player session state (logged-in, current scene, login/logout events).</summary>
    IClientState ClientState { get; }
    /// <summary>Read-only lookup over the game's static table data (skills, buffs, items, etc.).</summary>
    IGameData GameData { get; }
    /// <summary>Live character attribute snapshot (ATK, DEF, crit rate, etc.).</summary>
    IPlayerStats PlayerStats { get; }
    /// <summary>Player inventory — item stacks and currency.</summary>
    IInventory Inventory { get; }
    /// <summary>Module equip actions (install / uninstall equipment modules).</summary>
    IModuleEquip ModuleEquip { get; }
    /// <summary>Read and apply the player's saved in-game loadouts (class + gear + spec + modules).</summary>
    ILoadout Loadout { get; }
    /// <summary>Save the worn setup into another saved loadout (the game's own loadout Save). See <see cref="ILoadoutSave"/>.</summary>
    ILoadoutSave LoadoutSave { get; }
    /// <summary>Capture the rendered scene to a PNG/JPG file at 1×, 2× or 4× (clean: no game UI or overlay). See <see cref="IScreenCapture"/>.</summary>
    IScreenCapture ScreenCapture { get; }
    /// <summary>Reference-counted hiding of the game HUD, the Stellar overlay, nameplates and other players. Tokens a
    /// plugin still holds are released when it unloads. See <see cref="ISceneVisibility"/>.</summary>
    ISceneVisibility SceneVisibility { get; }
    /// <summary>Apply a camera look (depth of field, colour, LUT, bloom, vignette, grain) through the game's own
    /// renderer effects; one active look framework-wide. See <see cref="IRenderLook"/>.</summary>
    IRenderLook RenderLook { get; }
    /// <summary>The game's own photo / selfie mode and cutscene state. See <see cref="IPhotoModeState"/>.</summary>
    IPhotoModeState PhotoMode { get; }
    /// <summary>Raise render quality (supersampling + TAA, high shadows) while a token is held; reference-counted
    /// across plugins, the game's values restored when the last token goes. See <see cref="IRenderQuality"/>.</summary>
    IRenderQuality RenderQuality { get; }
    /// <summary>Pin the in-world time of day to an hour, then hand it back to the server. See <see cref="ITimeOfDay"/>.</summary>
    ITimeOfDay TimeOfDay { get; }
    /// <summary>Exclusive free-camera takeover of the game camera (60 m hard cap, framework-ended on zone change,
    /// cutscene, the game's camera mode, disconnect or unload). See <see cref="ICameraOverride"/>.</summary>
    ICameraOverride CameraOverride { get; }
    /// <summary>Blocks the game's movement/camera/combat input and every game key while held, and exposes raw key/mouse
    /// reads. See <see cref="IInputShield"/>.</summary>
    IInputShield InputShield { get; }
    /// <summary>Freezes the animation, effects and drawn positions of every entity on screen, including ones that appear
    /// while frozen (visual and local only). See <see cref="ISceneFreeze"/>.</summary>
    ISceneFreeze SceneFreeze { get; }
    /// <summary>The local player's unlocked emotes and playing one through the game's own emote action. See <see cref="IEmotes"/>.</summary>
    IEmotes Emotes { get; }
    /// <summary>Whether the local player is in combat (event-driven). See <see cref="ICombatState"/>.</summary>
    ICombatState CombatState { get; }
    /// <summary>The character drawn under a screen point. See <see cref="IEntityPicker"/>.</summary>
    IEntityPicker EntityPicker { get; }

    /// <summary>Pose people in the world, with or without the free camera — you live, other players as a local copy, NPCs
    /// as a stand-in model; everyone reset when the scene ends (zone change, cutscene, disconnect). See
    /// <see cref="IPosing"/>.</summary>
    IPosing Posing { get; }
    /// <summary>Photo lights — lamps in the world, how strongly characters take them, and a key light and rim per person;
    /// all ended and restored exactly when the scene ends. See <see cref="ILights"/>.</summary>
    ILights Lights { get; }
    /// <summary>Hide specific people on this screen only, or show only the people you choose; cleared when the scene ends,
    /// like posing. See <see cref="IPersonVisibility"/>. Since framework 2.37.0.</summary>
    IPersonVisibility PersonVisibility { get; }
    /// <summary>Summon a player who is not nearby: search by name or UID, then make a local model of them that posing can
    /// pose. See <see cref="ISummons"/>. Since framework 2.38.0.</summary>
    ISummons Summons { get; }
    /// <summary>The in-game player exchange/marketplace: query listings/care-list/notice items and
    /// buy through the game's own trade system. (Named <c>Market</c> because <see cref="Exchange"/>
    /// is the inter-plugin channel.)</summary>
    IExchange Market { get; }
    /// <summary>Show short transient on-screen toasts (plugin-side feedback the game does not surface itself).</summary>
    INotifications Notifications { get; }
    /// <summary>Plugin-scoped persistent configuration (JSON-backed key-value store).</summary>
    IPluginConfig Config { get; }
    /// <summary>Game lifecycle events (scene load / unload, hot-update ready).</summary>
    IGameEvents GameEvents { get; }
    /// <summary>Local player's real-time state: name, level, HP, stamina, position.</summary>
    IPlayerState PlayerState { get; }
    /// <summary>Chat message stream and send API.</summary>
    IChat Chat { get; }
    /// <summary>Snapshot of the most-recent combat state for all tracked entities.</summary>
    ICombatSnapshot CombatSnapshot { get; }
    /// <summary>Lookup service for static combat data (skill tables, buff tables).</summary>
    ICombatLookup CombatLookup { get; }
    /// <summary>Real-time combat event stream (damage, buffs, skill casts).</summary>
    ICombatEvents CombatEvents { get; }
    /// <summary>Per-entity active sub-profession (spec), resolved from observed combat casts.</summary>
    ICombatSpec CombatSpec { get; }
    /// <summary>Snapshot of the current party roster and member vitals.</summary>
    IPartySnapshot PartySnapshot { get; }
    /// <summary>Party roster — member list and group/slot information.</summary>
    IPartyRoster PartyRoster { get; }
    /// <summary>Party lifecycle events (member join/leave, leader change).</summary>
    IPartyEvents PartyEvents { get; }
    /// <summary>Party control — switch the party between 5- and 20-player via the game's own dispatcher.</summary>
    IPartyControl PartyControl { get; }
    /// <summary>Active theme palette, text helpers, and colour registry.</summary>
    ITheme Theme { get; }
    /// <summary>Bindable keyboard-action registration.</summary>
    IHotkeys Hotkeys { get; }
    /// <summary>Theme preset selector and global font scale.</summary>
    INamedTheme NamedTheme { get; }
    /// <summary>Inject declarative mod uGUI into game-UI anchors (Phase 9d).</summary>
    INativeUiHost NativeUi { get; }
    /// <summary>uGUI interactive window toolkit (SP1 window shell).</summary>
    IWindowHost Windows { get; }
    /// <summary>Register a tile in the Stellar launcher menu (Phase B).</summary>
    ILauncher Launcher { get; }
    /// <summary>Game asset loader — profession/class icons and other atlased UI sprites.</summary>
    IGameAssets GameAssets { get; }
    /// <summary>Local player's equipped Battle Imagines (Resonance Skills), in slot order.</summary>
    IResonanceState Resonance { get; }
    /// <summary>Static game-data lookups for Battle Imagines (Resonance Skills): display + cooldown/charge info, and cast-skill → resonance reverse mapping.</summary>
    IGameDataResonance ResonanceData { get; }
    /// <summary>Per-entity detail (full attribute map + equipment) for the inspector.</summary>
    IEntityDetail EntityDetail { get; }
    /// <summary>Save and switch the local player's worn cosmetic outfits (wardrobe).</summary>
    IWardrobe Wardrobe { get; }
    /// <summary>Live 3D preview of the local player wearing an arbitrary saved outfit (wardrobe preview).</summary>
    IWardrobePreview WardrobePreview { get; }
    /// <summary>Row context-menu extension point (register entity-scoped menu items).</summary>
    IEntityContextMenu EntityContextMenu { get; }
    /// <summary>Live 3D portrait of the local player (Entity Inspector). Self-only in v1.</summary>
    IEntityPortrait EntityPortrait { get; }
    /// <summary>Contribute buttons to the game's native profile card action bar (the framework injects + styles them).</summary>
    IProfileCardActions ProfileCardActions { get; }
    /// <summary>The inter-plugin communication channel — a plugin offers a contract via <c>Provide&lt;T&gt;</c> and
    /// another consumes it via <c>Consume&lt;T&gt;</c>, without referencing each other. The ONE generic extension
    /// point for plugin-to-plugin cooperation; specific contracts live in a shared contracts assembly.</summary>
    IPluginExchange Exchange { get; }
    /// <summary>Trigger the game's noticetip system (dungeon bars, win/fail banners, pop-up tips) with full control over content and audio.</summary>
    INoticeTips NoticeTips { get; }
    /// <summary>Current dungeon run: per-run unique id (<c>level_uuid</c>) and clear-time/score once the run settles.</summary>
    IDungeonState Dungeon { get; }
    /// <summary>Run-timer identity anchor (value + latch epoch) for the current dungeon run —
    /// the upgrade-proof companion of <see cref="Dungeon"/>'s
    /// <see cref="IDungeonState.RunTimerStartMs"/>. See <see cref="IRunTimer"/> for why run
    /// identity must compare the EPOCH, not the value.</summary>
    IRunTimer RunTimer { get; }
    /// <summary>Reads live world transforms (position + facing) of entities by id — for replay/position capture.</summary>
    IEntityTransforms EntityTransforms { get; }
    /// <summary>Region + version identity of the running game install (SEA / JP), detected once at boot.</summary>
    IGameEnvironment GameEnvironment { get; }
    /// <summary>Per-plugin binary file storage for data too large/opaque for <see cref="Config"/> (e.g. re-upload payloads).</summary>
    IPluginDataStore Data { get; }
    /// <summary>Bridge to the game's live tolua# Lua state (run chunks, read simple globals back). Main-thread only.</summary>
    ILua Lua { get; }
    /// <summary>Per-plugin Harmony host — create id-namespaced <see cref="HarmonyLib.Harmony"/> instances that are
    /// auto-unpatched when the plugin is disposed.</summary>
    IHarmonyHost Harmony { get; }
    /// <summary>Localizes this plugin's own UI text into the active UI language (English fallback).</summary>
    ILocalization Localization { get; }
    /// <summary>Live Deep-Slumber Psychoscope (season cultivate) state — level, lines, socketed
    /// cards, node levels. Read live per call; never sourced from a saved profile.</summary>
    IDeepSlumber DeepSlumber { get; }
    /// <summary>Native boss-HP tap — reads the same merged entity store the game's own boss bar
    /// reads, immune to the combat wire mirror's AOI-eviction (see <see cref="ICombatLookup.GetVitals"/>
    /// for the wire-derived fallback).</summary>
    IBossVitals BossVitals { get; }
    /// <summary>Downloads a plugin-requested file or zip into this plugin's own data folder. See <see cref="IPluginDownloads"/>.</summary>
    IPluginDownloads Downloads { get; }
    /// <summary>ReShade bridge — effects on/off, technique toggles and preset switching. See <see cref="IReShade"/>.</summary>
    IReShade ReShade { get; }
    /// <summary>ReShade uniform overrides — hold an effect setting at a value in every ReShade runtime (bridge 1.1.0+).
    /// See <see cref="IReShadeUniforms"/>.</summary>
    IReShadeUniforms ReShadeUniforms { get; }
    /// <summary>Play audio into the game's OUTGOING team-voice stream (mixed with the live mic) via a shared
    /// multi-source mixer; sources this plugin creates are auto-disposed on unload. See <see cref="IVoiceInjection"/>.</summary>
    IVoiceInjection Voice { get; }
    /// <summary>Resolve a player's profile avatar image URL by char/role id (via the game's <c>GetSocialData</c>
    /// RPC) — for chat / nameplate avatars. See <see cref="IPlayerProfile"/>.</summary>
    IPlayerProfile PlayerProfile { get; }
    /// <summary>Friend list + private-chat (whisper) conversations from the game's own data, and the game's private-chat
    /// actions (open history, mark read, create, close). See <see cref="IFriends"/>.</summary>
    IFriends Friends { get; }
    /// <summary>English buff/skill names, design names and descriptions shipped with the framework — names for the
    /// game's unnamed internal rows (proc buffs, sub-buffs, damage zones). Loads lazily in the background on first
    /// use. See <see cref="IGameText"/>.</summary>
    IGameText GameText { get; }
}
