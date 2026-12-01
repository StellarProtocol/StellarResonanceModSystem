using Stellar.Abstractions.Domain;
using Stellar.Infrastructure.Unity;
using UnityEngine;
using WindowToken = Stellar.Infrastructure.Game.WindowBuilder.WindowToken;

namespace Stellar.Infrastructure.Game;

// SCENE HUD HIDE (VisibilityLayers.StellarHud, 2.38.0): a photo / video "clean screen" that hides only the HUD-category
// windows. StellarOverlay can switch whole canvases off (GameVisibilityBackend.SetOverlayHidden), but every window —
// HUD, Tools and Debug — shares ONE window canvas, so this layer hides per window ROOT instead:
//   • a CanvasGroup on the root (added on the first hide, kept): alpha 0 draws nothing, blocksRaycasts/interactable off
//     stop the EventSystem (Buttons, ScrollRect, InputField) — it also covers a window's own nested canvas
//     (IsolateCanvas / OverrideSortingOrder) and KeepAlive tab canvases, which sit under the root;
//   • the root moved BackgroundOffset units to the right, exactly like a background warm / soft park: the interaction
//     ticker hit-tests RECTS and ignores alpha and canvas state, so an invisible window left in place would still take
//     hovers, right-clicks and drags and would block windows behind it in FrontWindowBlocks. Off-screen, every ticker
//     hit-test misses it; BackgroundRoots keeps the Esc-overlay path from treating it as shown.
// NOT SetActive(false): the root stays active, so nothing re-mounts, no OnDisable/OnEnable cascade (Button.OnEnable's
// white snap, KeepAlive re-warms, a forced re-layout on show), and the window keeps applying at its normal rate — its
// values are current the frame the layer is released.
//
// Composition: the window's own shown/parked state is never touched. A window the plugin hides while the layer is held is
// parked as usual (root inactive or soft-parked) and keeps its scene-hide marks; when the layer is released the marks
// come off and it stays hidden because the PLUGIN hid it. A window shown or registered meanwhile is scene-hidden on its
// mount / next apply, and appears on release. Composes with a background warm (both shifts add up; ShiftX reports the
// sum) and with StellarOverlay (whole canvases; independent switch).
// There is no separate HUD canvas to switch: IHudHost/HudSpec/HudRenderer were removed in 2.0.0, and PlayerHUD,
// RaidManager's countdown etc. are HUD-category windows (SurfaceStyle.HudOverlay) on this canvas, so this covers them.
// The toast canvas is never touched.
//
// Cost: nothing per frame. The toggle walks the live windows once; ApplyValues pays two bool reads per apply while the
// layer is not held (the re-check exists for layout-edit mode toggles and windows shown while it is held). No allocation
// after a window's first hide (its CanvasGroup).
internal sealed partial class WindowRenderer
{
    private bool _sceneHudHidden;   // VisibilityLayers.StellarHud held (set by the photo visibility backend)

    /// <summary>VisibilityLayers.StellarHud on/off: hide or restore every HUD-category window now; windows mounted later
    /// follow it. Main thread. Returns true: the state is in force for every window, present and future.</summary>
    internal bool SetSceneHudHidden(bool hidden)
    {
        _sceneHudHidden = hidden;
        var changed = 0;
        for (var i = 0; i < _tokens.Count; i++) if (SyncSceneHud(_tokens[i])) changed++;
        if (changed > 0) _log.Info($"[Window] Stellar HUD windows {(hidden ? "hidden" : "shown")} for the scene: {changed} window(s)");
        return true;
    }

    // Brings one window in line with the layer. true = it changed. Cheap when nothing changes (a rule eval + compare).
    private bool SyncSceneHud(WindowToken t)
    {
        if (t.Root == null || t.Rect == null) return false;
        var want = SceneHudHideRules.Hide(_sceneHudHidden, t.ZCat, LayoutEditGate.IsEditing, t.EditModeDragOnly);
        if (want == t.SceneHudHidden) return false;
        if (want) SceneHide(t); else SceneShow(t);
        _ticker?.MarkUiGeometryDirty();   // it left / came back under the pointer: hover rescan
        return true;
    }

    private void SceneHide(WindowToken t)
    {
        // Like a soft park: a focused field or a selected control under an invisible window must not keep taking keys.
        t.DefocusFieldsUnder(t.Root.transform);
        ReleaseSelectionUnder(t.Root.transform);
        // Its open dropdown / combo list lives on its own root canvas (WindowBuilder.Dropdown), which the root's group
        // can't reach: close it, the same close an outside click does. Another window's open list is left alone.
        if (_builder != null && _builder.OpenDropdownOwner == t) _builder.CloseDropdown();
        var g = t.SceneHudGroup;
        if (g == null)
        {
            g = t.Root.GetComponent<CanvasGroup>();
            if (g == null) g = t.Root.AddComponent<CanvasGroup>();
            t.SceneHudGroup = g;
        }
        g.alpha = 0f; g.blocksRaycasts = false; g.interactable = false;
        t.SceneHudHome = t.Rect.anchoredPosition;
        t.Rect.anchoredPosition = t.SceneHudHome + new Vector2(BackgroundOffset, 0f);
        t.SceneHudShiftedPos = t.Rect.anchoredPosition;
        t.SceneHudHidden = true;
        if (!t.BgShifted) _ticker?.BackgroundRoots.Add(t.Rect);   // a warm already listed it (one entry per root)
    }

    private void SceneShow(WindowToken t)
    {
        t.SceneHudHidden = false;
        var g = t.SceneHudGroup;
        if (g != null) { g.alpha = 1f; g.blocksRaycasts = true; g.interactable = true; }   // a neutral group
        // Unmoved since the hide (no SetRect, warm shift or layout restore in between): back to the exact home, so
        // repeated toggles never drift it by float rounding at +100000. Moved: take off just our shift.
        var p = t.Rect.anchoredPosition;
        t.Rect.anchoredPosition = p == t.SceneHudShiftedPos ? t.SceneHudHome : p - new Vector2(BackgroundOffset, 0f);
        if (!t.BgShifted) _ticker?.BackgroundRoots.Remove(t.Rect);
    }
}

internal sealed partial class WindowBuilder
{
    public sealed partial class WindowToken   // the renderer's scene-HUD-hide bookkeeping (WindowRenderer.SceneHud.cs)
    {
        internal bool EditModeDragOnly;            // WindowSpec.EditModeDragOnly: the layout editor force-shows it
        internal bool SceneHudHidden;              // hidden by VisibilityLayers.StellarHud (alpha 0, shifted off-screen)
        internal CanvasGroup? SceneHudGroup;       // the root's group, added on the first scene hide
        internal Vector2 SceneHudHome, SceneHudShiftedPos;   // position before / right after the hide's shift
    }
}
