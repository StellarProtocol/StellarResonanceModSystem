namespace Stellar.Application.Abstractions;

/// <summary>Game side of the layout-edit cursor (<see cref="Services.LayoutEditCursorService"/>), implemented in
/// Infrastructure. Main-thread only; called on an edit-mode CHANGE, never per tick.</summary>
internal interface ILayoutEditCursorBackend
{
    /// <summary>True once the game's Lua state can take <see cref="RequestGameCursor"/>.</summary>
    bool LuaReady { get; }

    /// <summary>Adds (on) / removes (off) the layout editor's own key in the game's show-mouse set
    /// (<c>Z.UIMgr:AddShowMouseView</c> / <c>RemoveShowMouseView</c>) — a different key from the sticky cursor's, so
    /// neither can release the other. Removing an absent key is a no-op in the game.</summary>
    void RequestGameCursor(bool on);
}
