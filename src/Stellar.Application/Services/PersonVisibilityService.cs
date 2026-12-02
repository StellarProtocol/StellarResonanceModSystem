using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;
namespace Stellar.Application.Services;

/// <summary>
/// <see cref="IPersonVisibility"/> (framework 2.37.0): the hidden list and the show-only keep set, pushed to the game side
/// (<see cref="IPersonHideBackend"/>) as one snapshot per change — never per tick. Show-only also sets the scene's people
/// layers aside (<see cref="SceneVisibilityService.SetShowOnly"/>), so a kept person shows even while their group is hidden.
/// The people request goes to the backend BEFORE the layer switch either way, so the only game writes in between are the
/// final ones. Cleared on the scene's end through the same funnel as posing (<see cref="ResetAll"/>, from the host's
/// free-camera release) and when a plugin that changed it unloads (<c>PluginPersonVisibility</c>). Posing a person shows
/// them (<see cref="OnPosing"/>). Main thread.
/// </summary>
internal sealed class PersonVisibilityService : IPersonVisibility
{
    private readonly IPersonHideBackend _backend;
    private readonly SceneVisibilityService? _scene;
    private readonly Action<string> _warn;
    private readonly HashSet<long> _hidden = new();
    private HashSet<long>? _keep;
    // 2.38.0: the real players hidden for HideReal summons (SummonService.HiddenUuids). Not part of Hidden / ShowOnly,
    // not cleared by ResetAll (the summon service owns their lifetime) — only merged into the backend request.
    private IReadOnlyCollection<long> _forced = Array.Empty<long>();
    // The read views: rebuilt on a change only, so a panel polling them allocates nothing.
    private EntityId[] _hiddenView = Array.Empty<EntityId>();
    private EntityId[]? _keepView;
    private bool _warnedApply, _warnedHandler;

    public PersonVisibilityService(IPersonHideBackend backend, SceneVisibilityService? scene, Action<string> warn)
    {
        _backend = backend;
        _scene = scene;
        _warn = warn;
        backend.HiddenNowChanged += RaiseChanged;
    }

    public IReadOnlyCollection<EntityId> Hidden => _hiddenView;
    public IReadOnlyCollection<EntityId>? ShowOnly => _keepView;
    public int HiddenNow => _backend.HiddenNow;
    public event Action? Changed;

    /// <summary>True while anything is listed or show-only is on.</summary>
    internal bool HoldsAny => _hidden.Count > 0 || _keep is not null;

    public bool SetHidden(EntityId person, bool hidden)
    {
        if (person.IsNone) return false;
        if (!(hidden ? _hidden.Add(person.Value) : _hidden.Remove(person.Value))) return false;
        _hiddenView = View(_hidden);
        Push();
        return true;
    }

    public void SetShowOnly(IReadOnlyCollection<EntityId>? keep)
    {
        if (keep is null)
        {
            if (_keep is null) return;
            _keep = null;
            _keepView = null;
        }
        else
        {
            var next = new HashSet<long>();
            foreach (var id in keep)
                if (!id.IsNone) next.Add(id.Value);
            if (_keep is not null && _keep.SetEquals(next)) return;
            _keep = next;
            _keepView = View(next);
        }
        Push();
    }

    public void ShowAll() => ResetAll();

    /// <summary>Everyone shows again and show-only ends. The scene's end and plugin unload call it; a no-op (no backend
    /// call, no event) with nothing held, so every release reason can call it.</summary>
    internal void ResetAll()
    {
        if (!HoldsAny) return;
        _hidden.Clear();
        _hiddenView = Array.Empty<EntityId>();
        _keep = null;
        _keepView = null;
        Push();
    }

    /// <summary>A person is about to be posed (<c>PosingService.Opening</c>, before the copy / stand-in is made): they
    /// become visible — off the hidden list, or onto the keep set in show-only mode — since the player picked them.</summary>
    internal void OnPosing(long uuid)
    {
        if (SummonIds.IsSummon(new EntityId(uuid))) return;   // a summon is no entity: never listed, nothing to show
        if (_keep is not null)
        {
            if (!_keep.Add(uuid)) return;
            _keepView = View(_keep);
        }
        else
        {
            if (!_hidden.Remove(uuid)) return;
            _hiddenView = View(_hidden);
        }
        Push();
    }

    /// <summary>The real players summons hide (<c>SummonOptions.HideReal</c>, 2.38.0): hidden in either mode, re-hidden
    /// when they walk in later (the backend's own newcomer handling). One backend request per change.</summary>
    internal void SetSummonHidden(IReadOnlyCollection<long> uuids)
    {
        if (uuids.Count == 0 && _forced.Count == 0) return;
        _forced = uuids;
        Push();
    }

    private void Push()
    {
        try { _backend.Apply(new PersonHideRequest(_hidden, _keep, _forced)); }
        catch (Exception ex) { WarnOnce(ref _warnedApply, "applying the person hides threw: " + ex.Message); }
        try { _scene?.SetShowOnly(_keep is not null); }
        catch (Exception ex) { WarnOnce(ref _warnedApply, "switching the people layers threw: " + ex.Message); }
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        try { Changed?.Invoke(); }
        catch (Exception ex) { WarnOnce(ref _warnedHandler, "a Changed handler threw: " + ex.Message); }
    }

    private static EntityId[] View(HashSet<long> ids)
    {
        if (ids.Count == 0) return Array.Empty<EntityId>();
        var view = new EntityId[ids.Count];
        var i = 0;
        foreach (var id in ids) view[i++] = new EntityId(id);
        return view;
    }

    private void WarnOnce(ref bool warned, string message)
    {
        if (warned) return;
        warned = true;
        _warn(message);
    }
}
