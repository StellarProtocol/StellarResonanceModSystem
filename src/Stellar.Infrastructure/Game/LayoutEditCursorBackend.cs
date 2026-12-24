using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;

namespace Stellar.Infrastructure.Game;

/// <summary>
/// Game side of the layout-edit cursor: the same show-mouse request as <see cref="StickyCursorBackend"/> (a key in the
/// game's <c>showMouseView_</c> set, which the game keeps through other panels opening and closing), under its own key
/// <c>stellar_layout_edit</c> so it never releases — or is released by — the sticky cursor. Lua only: no input gates,
/// the layout editor's keyboard block is <c>KeyboardInputGate</c>'s job.
/// </summary>
internal sealed class LayoutEditCursorBackend : ILayoutEditCursorBackend
{
    // Constant chunks, like StickyCursorBackend. pcall: a Lua error must never propagate back through the interop
    // trampoline (ILua contract); Z.UIMgr is checked so the call is skipped silently if the UI manager isn't up.
    private const string AddChunk =
        "pcall(function() if Z and Z.UIMgr then Z.UIMgr:AddShowMouseView(\"stellar_layout_edit\") end end)";
    private const string RemoveChunk =
        "pcall(function() if Z and Z.UIMgr then Z.UIMgr:RemoveShowMouseView(\"stellar_layout_edit\") end end)";

    private readonly ILua _lua;

    public LayoutEditCursorBackend(ILua lua) => _lua = lua;

    public bool LuaReady => _lua.Ready;

    // ILua.DoString already catches and logs, so nothing throws into the framework tick.
    public void RequestGameCursor(bool on) => _lua.DoString(on ? AddChunk : RemoveChunk);
}
