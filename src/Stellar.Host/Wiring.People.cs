using System;
using Stellar.Application.Services;
using Stellar.Infrastructure.BepInExAdapters;

namespace Stellar.Host;

public sealed partial class BootstrapPlugin
{
    // ── Per-person hides (Wiring.People.cs) — IPersonVisibility, framework 2.37.0. The game side is the per-character
    //    hides (GameCharacterHides, same private visibility source); the layers side is the scene visibility arbiter.
    private PersonVisibilityService? _personVisibility;
    private bool _warnedPeopleReset;

    /// <summary>Called from <see cref="WireFreeCamera"/> right after posing: posing a hidden person shows them
    /// (<c>PosingService.Opening</c>, raised before their copy is made). The scene's end resets everyone through
    /// <see cref="ReleaseFreeCamera"/> — the same funnel and reasons as posing.</summary>
    private void WirePeople(BepInExPluginLog log)
    {
        if (_characterHides is null) return;
        _personVisibility = new PersonVisibilityService(_characterHides, _sceneVisibility, m => log.Warning("[PhotoStudio] people: " + m));
        _posing!.Opening += _personVisibility.OnPosing;
    }

    /// <summary>Everyone the per-person hides hold shows again (a no-op with nothing held). Runs after the free-camera
    /// release on every scene-end reason (zone change / scene leave — from the leave PREFIX, so the entities are still
    /// alive —, cutscene, disconnect, framework unload). Not on the game's camera mode: it keeps the scene
    /// (<see cref="FreeCameraReleaser.EndsScene"/>, user decision 2026-12-17).</summary>
    private void ResetPeople()
    {
        try { _personVisibility?.ResetAll(); }
        catch (Exception ex)
        {
            if (_warnedPeopleReset) return;
            _warnedPeopleReset = true;
            Log.LogWarning("[PhotoStudio] people: the scene-end reset threw: " + ex.Message);
        }
    }

    /// <summary>The 1 Hz newcomer check (two counts; a pass only when one moved) — one field read with nobody hidden.
    /// Called from <see cref="DrainPhotoReassert"/> on the world-gated framework tick.</summary>
    private void TickPeople() => _characterHides?.TickPeople(Environment.TickCount64);
}
