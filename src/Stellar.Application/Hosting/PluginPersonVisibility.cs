using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Services;
namespace Stellar.Application.Hosting;

/// <summary>
/// Per-plugin view of <see cref="PersonVisibilityService"/> (one shared hidden list framework-wide). On plugin unload
/// <see cref="ReleaseAll"/> unsubscribes every <see cref="Changed"/> handler added through this façade and, if this plugin
/// ever changed who is hidden, shows everyone again, so an unloaded plugin leaves nobody hidden and is never called back.
/// </summary>
internal sealed class PluginPersonVisibility : IPersonVisibility
{
    private readonly PersonVisibilityService _inner;
    private readonly List<Action> _handlers = new();
    private bool _touched;

    public PluginPersonVisibility(PersonVisibilityService inner) => _inner = inner;

    public IReadOnlyCollection<EntityId> Hidden => _inner.Hidden;
    public IReadOnlyCollection<EntityId>? ShowOnly => _inner.ShowOnly;
    public int HiddenNow => _inner.HiddenNow;

    public bool SetHidden(EntityId person, bool hidden)
    {
        _touched = true;
        return _inner.SetHidden(person, hidden);
    }

    public void SetShowOnly(IReadOnlyCollection<EntityId>? keep)
    {
        _touched = true;
        _inner.SetShowOnly(keep);
    }

    public void ShowAll() => _inner.ShowAll();

    public event Action? Changed
    {
        add
        {
            if (value is null) return;
            _handlers.Add(value);
            _inner.Changed += value;
        }
        remove
        {
            if (value is null || !_handlers.Remove(value)) return;
            _inner.Changed -= value;
        }
    }

    public void ReleaseAll()
    {
        foreach (var h in _handlers) _inner.Changed -= h;
        _handlers.Clear();
        if (!_touched) return;
        _touched = false;
        _inner.ResetAll();
    }
}
