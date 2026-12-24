using System;
using Stellar.Application.Abstractions;

namespace Stellar.Application.Services;

/// <summary>
/// Shows the mouse cursor while the layout editor is editing. Edit mode disables the game's whole Rewired keyboard
/// (<c>KeyboardInputGate</c>, so the arrow nudge never moves the character), which also kills the game's own Alt
/// "show mouse" action — so the cursor is requested through the game's show-mouse set instead, the same way the sticky
/// cursor does it (that also stops the camera following the mouse). Pure state machine (unit-tested); polled from the
/// framework tick with two bools and acts only when edit mode CHANGES. Game calls follow the sticky cursor's gate:
/// only while the world is active and Lua is ready; otherwise the change waits for the next tick that can make it.
/// </summary>
internal sealed class LayoutEditCursorService
{
    private readonly ILayoutEditCursorBackend _backend;
    private readonly Action<string>? _log;
    private bool _requested;   // our key is (or may still be) in the game's show-mouse set

    public LayoutEditCursorService(ILayoutEditCursorBackend backend, Action<string>? log = null)
    {
        _backend = backend;
        _log = log;
    }

    /// <summary>True while the framework's layout-edit key is in the game's show-mouse set.</summary>
    public bool IsRequested => _requested;

    /// <summary>Per framework tick. Steady state (edit mode matches what was requested) returns on one compare, so
    /// <see cref="ILayoutEditCursorBackend.LuaReady"/> is only read while a change is waiting.</summary>
    public void Tick(bool editing, bool worldActive)
    {
        if (editing == _requested) return;
        // Outside the world (login, char select, loading) the change waits — the same gate as the sticky cursor, so a
        // removal deferred across a logout still runs once a world is back, and an edit-enter there adds it then.
        if (!worldActive || !_backend.LuaReady) return;
        _backend.RequestGameCursor(editing);
        _requested = editing;
        _log?.Invoke(editing ? "[LayoutEditCursor] cursor shown (edit mode on)" : "[LayoutEditCursor] cursor released (edit mode off)");
    }

    /// <summary>Framework teardown: nothing will tick us again, so remove the key now if Lua can still take it (the
    /// world gate is skipped — there is no later tick to defer to; the chunk is pcall-guarded).</summary>
    public void Dispose()
    {
        if (!_requested || !_backend.LuaReady) return;
        _backend.RequestGameCursor(false);
        _requested = false;
        _log?.Invoke("[LayoutEditCursor] cursor released (framework teardown)");
    }
}
