using System;
using Stellar.Abstractions.Domain;
using Stellar.Application.Services;
using Stellar.Infrastructure.BepInExAdapters;
using Stellar.Infrastructure.Game;
using Stellar.Infrastructure.Game.Posing;
using Stellar.Infrastructure.Game.Summons;

namespace Stellar.Host;

public sealed partial class BootstrapPlugin
{
    // ── Summons (Wiring.Summons.cs) — ISummons, framework 2.38.0 (docs/design/framework-2.38-summons.md). Built right
    //    after posing and the per-person hides: posing poses a ready summon on its own model (GamePosingBackend.Summons),
    //    a released summon's posing target is released first (Releasing → PosingService.ReleasePerson), and HideReal
    //    summons push their real players into the per-person hide backend (PersonVisibilityService.SetSummonHidden).
    private SummonService? _summons;
    private GameSummonBackend? _summonBackend;
    private Action<float>? _summonTick;
    private bool _warnedSummonEnd;

    /// <summary>Called from <see cref="WireFreeCamera"/> after <see cref="WirePeople"/>. The tick rides the world-gated
    /// framework tick: two count reads per tick with nothing summoned, searching or loading.</summary>
    private void WireSummons(BepInExPluginLog log, GameEntityAccess entities)
    {
        if (_posing is not { } posing || _posingBackend is not { } poseBackend) return;
        var parts = new SummonBackendParts(_luaService!, _gameTypeRegistry!, () => _capturedServices?.GameAssets, entities,
            new PoseModelCalls(_gameTypeRegistry!));
        var backend = _summonBackend = new GameSummonBackend(parts, m => log.Info("[Summons] " + m));
        var summons = _summons = new SummonService(backend, () => posing.IsAvailable, m => log.Warning("[Summons] " + m));
        poseBackend.Summons = summons;
        summons.Releasing += posing.ReleasePerson;
        summons.HiddenChanged += () => _personVisibility?.SetSummonHidden(summons.HiddenUuids);
        _summonTick = _ => { summons.Tick(); backend.Tick(); };
        _framework!.Update += _summonTick;
    }

    /// <summary>The scene ended (the free-camera release funnel, after posing reset its people): scene-bound summons end;
    /// a zone change, disconnect and unload end them all. Never called for the game's camera mode (it keeps the scene).</summary>
    private void EndSummons(CameraReleaseReason reason)
    {
        try { _summons?.SceneEnded(reason); }
        catch (Exception ex)
        {
            if (_warnedSummonEnd) return;
            _warnedSummonEnd = true;
            Log.LogWarning("[Summons] the scene-end release threw: " + ex.Message);
        }
    }

    private void DisposeSummons()
    {
        if (_framework is { } fw && _summonTick is { } tick) fw.Update -= tick;
        _summonTick = null;
    }
}
