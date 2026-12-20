using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
using Stellar.Infrastructure.Game.Posing;
using UnityEngine;
namespace Stellar.Infrastructure.Game.Summons;

/// <summary>Everything the summon backend is built from, in one record (keeps the constructor small).</summary>
internal sealed record SummonBackendParts(ILua Lua, IGameTypeRegistry Types, Func<IGameAssets?> Assets, GameEntityAccess Entities,
    PoseModelCalls Pose);

/// <summary>
/// Game side of <c>ISummons</c> (2.38.0): starts searches (<see cref="SummonSearchJob"/>) and builds
/// (<see cref="SummonBuild"/>), resolves a build's spot (the local player's position and facing when the caller gave
/// none), and owns the two things that outlive a single build: the DRAIN of looks still in flight when their summon was
/// released (the keyed answer is awaited up to <see cref="DrainMs"/> and its model recycled in Lua on arrival — closes the
/// late-answer leak) and the held base idles (<see cref="SummonIdleClips"/>). <see cref="Tick"/> runs on the framework tick:
/// two count reads unless something drains or loads. Main thread.
/// </summary>
internal sealed class GameSummonBackend : ISummonBackend
{
    private const long DrainMs = 45_000;

    private readonly SummonBackendParts _p;
    private readonly SummonLuaBridge _lua;
    private readonly SummonModelCalls _models;
    private readonly SummonGame _game;
    private readonly SummonPortraits _portraits;
    private readonly Func<long> _now = () => Environment.TickCount64;
    private readonly List<(long Key, long Until)> _drains = new();
    private readonly Action<string> _info;
    private long _searchSerial;

    public GameSummonBackend(SummonBackendParts parts, Action<string> info)
    {
        _p = parts;
        _info = info;
        _lua = new SummonLuaBridge(parts.Lua, parts.Types);
        _models = new SummonModelCalls(parts.Types, info);
        _portraits = new SummonPortraits(parts.Types, parts.Assets);
        Idle = new SummonIdleClips(parts.Types);
        _game = new SummonGame(_lua, _models, parts.Pose, new SummonVisibility(parts.Types), Idle, _now, info, Drain)
            { Portraits = _portraits };
    }

    internal SummonIdleClips Idle { get; }

    public bool Ready => _lua.Ready;

    public ISummonSearchJob? StartSearch(string text)
    {
        if (!_lua.Find(text)) return null;
        var serial = ++_searchSerial;
        return new SummonSearchJob(_portraits, _lua, _now, serial) { IsLatest = s => s == _searchSerial };
    }

    public ISummonBuild? StartBuild(long charId, SummonPlace place)
    {
        if (!Spot(place, out var pos, out var rot)) { _info("summon: your position isn't readable — not started"); return null; }
        TakePlayerLook();
        var build = new SummonBuild(_game, charId, pos, rot, place.ShowWeapon);
        return build.Start() ? build : null;
    }

    /// <summary>The framework tick: late looks to recycle, idle clips loading. Nothing pending = two reads.</summary>
    public void Tick()
    {
        if (_drains.Count > 0) TickDrains();
        if (Idle.Loading && Idle.Tick(_now()) is { } line) _info("summon idle: " + line);
    }

    private void Drain(long key) => _drains.Add((key, _now() + DrainMs));

    private void TickDrains()
    {
        var now = _now();
        for (var i = _drains.Count - 1; i >= 0; i--)
        {
            var (key, until) = _drains[i];
            if (_lua.Take(SummonLua.FetchResult(key)) is null && now < until) continue;
            _drains.RemoveAt(i);
            try { _lua.Drop(key); }   // recycles whatever the late answer parked (nothing when it failed)
            catch (Exception ex) { _info("summon: dropping a late look failed: " + ex.Message); }
        }
    }

    // The caller's spot, else where the local player stands / faces.
    private bool Spot(SummonPlace place, out Vector3 pos, out Quaternion rot)
    {
        rot = Quaternion.identity;
        pos = default;
        var me = _p.Entities.LiveModel(_p.Entities.LocalEntity());
        if (place.At is { } at) pos = new Vector3(at.X, at.Y, at.Z);
        else if (me is not null && _p.Entities.AttrPosition(me) is Vector3 here) pos = here;
        else return false;
        if (place.Yaw is float yaw) rot = Quaternion.Euler(0f, yaw, 0f);
        else if (me is not null && _p.Entities.AttrRotation(me) is Quaternion facing) rot = facing;
        return true;
    }

    // The visibility pass copies YOUR layer and ECS mask (read once per summon start — cold; defaults when unreadable).
    private void TakePlayerLook()
    {
        int? layer = null;
        uint? mask = null;
        try
        {
            if (_p.Entities.LiveModel(_p.Entities.LocalEntity()) is { } me)
            {
                _models.Uid(me, out var ecs);
                layer = _models.GoLayer(me);
                mask = ecs is null ? null : SummonModelCalls.EcsMask(ecs);
            }
        }
        catch { /* defaults below */ }
        _game.Visibility.TakePlayerLook(layer, mask);
    }
}
