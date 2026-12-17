using System;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
namespace Stellar.Application.Services;

/// <summary>The framework's forced-release path (free-camera spec § 7, scene-stays spec § 2): camera first, then the
/// lights (lights spec § 4: every lit person written back while their copy still lives, every lamp removed, the
/// character-lamp gate restored), then every posed person, then the freeze, then the input shield — each step isolated so a throw in one (e.g. a plugin's
/// <c>Released</c> or <c>Changed</c> handler) never skips the next, and each warned once. Its reasons (zone change / leave
/// scene, cutscene, disconnect, framework unload) END THE SCENE: posing ends on exactly the reasons the freeze ends on
/// because this one call releases both. The game's camera mode (<see cref="CameraReleaseReason.GamePhotoMode"/>) is the
/// one exception (user decision 2026-12-17, <see cref="EndsScene"/>): it closes the free camera, the freeze and the
/// shield but KEEPS the scene — lights and poses here, summons and per-person hides in the host funnel. The game's camera
/// mode on close only recycles the member models it made itself (<c>CameraMemberData.ClearMemberModel</c> →
/// <c>ZAnimActionPlayMgr.RecyclePhotoModel</c> per entry of its own <c>MemberListData</c> / <c>PartnerMemberListData</c>,
/// lua <c>ui/model/camerasys_member_data.lua</c>), never ours, so our copies and summons should survive it (not yet
/// validated in game). A plain free-camera release (the plugin's own exit, an error, the
/// leash) never comes through here and leaves the freeze and the poses alone. A zone change keeps the shield handles
/// (plugins release them on <c>Released</c>) and only re-asserts the mask; every other reason releases them. Idempotent:
/// with nothing held every step is a no-op (no backend call, no <c>Released</c>/<c>Changed</c> event), so the
/// scene-leave prefix and the <c>SceneChanged</c> backstop can both call it. Main thread.</summary>
internal sealed class FreeCameraReleaser
{
    private readonly CameraOverrideService _camera;
    private readonly IPosing _posing;
    private readonly LightsService? _lights;
    private readonly SceneFreezeService _freeze;
    private readonly InputShieldService _shield;
    private readonly Action<string> _warn;
    private bool _warnedCamera, _warnedLights, _warnedPosing, _warnedFreeze, _warnedShield;

    public FreeCameraReleaser(CameraOverrideService camera, IPosing posing, SceneFreezeService freeze, InputShieldService shield,
        Action<string> warn, LightsService? lights = null)
    {
        _camera = camera;
        _lights = lights;
        _posing = posing;
        _freeze = freeze;
        _shield = shield;
        _warn = warn;
    }

    /// <summary>True when a forced release for <paramref name="reason"/> ends the scene (lights, poses, summons, per-person
    /// hides). The single source of truth for every scene-end step: false only for the game's camera mode, which keeps
    /// the scene (user decision 2026-12-17 — see the class summary). The freeze and the free camera end either way.</summary>
    internal static bool EndsScene(CameraReleaseReason reason) => reason != CameraReleaseReason.GamePhotoMode;

    public void Release(CameraReleaseReason reason)
    {
        try { _camera.ReleaseAll(reason); }
        catch (Exception ex) { WarnOnce(ref _warnedCamera, "camera release threw: " + ex.Message); }
        if (EndsScene(reason))
        {
            try { _lights?.ReleaseAll(); }
            catch (Exception ex) { WarnOnce(ref _warnedLights, "lights release threw: " + ex.Message); }
            try { _posing.ResetAll(); }
            catch (Exception ex) { WarnOnce(ref _warnedPosing, "posing reset threw: " + ex.Message); }
        }
        try { _freeze.ReleaseAll(); }
        catch (Exception ex) { WarnOnce(ref _warnedFreeze, "freeze release threw: " + ex.Message); }
        try
        {
            if (reason == CameraReleaseReason.SceneChanged) _shield.Reassert();
            else _shield.ReleaseAll();
        }
        catch (Exception ex) { WarnOnce(ref _warnedShield, "input shield release threw: " + ex.Message); }
    }

    private void WarnOnce(ref bool warned, string message)
    {
        if (warned) return;
        warned = true;
        _warn(message);
    }
}
