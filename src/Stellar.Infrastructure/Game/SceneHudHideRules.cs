using Stellar.Abstractions.Domain;

namespace Stellar.Infrastructure.Game;

/// <summary>The Unity-free decision of the <see cref="VisibilityLayers.StellarHud"/> scene hide (WindowRenderer.SceneHud.cs;
/// pure, unit-tested).</summary>
internal static class SceneHudHideRules
{
    /// <summary>Should this window be scene-hidden right now? Only while the layer is held, only HUD-category windows, and
    /// never an edit-managed overlay (<c>WindowSpec.EditModeDragOnly</c>) while the layout editor is open — the same
    /// force-show that already beats ShouldRender and the perf overlay's Master HUD kill, so the editor never shows an
    /// outline around an invisible window. Whether the PLUGIN shows the window is not an input: the scene hide sits on
    /// top of the window's own shown/parked state and never changes it.</summary>
    public static bool Hide(bool layerHeld, WindowCategory category, bool layoutEditing, bool editModeDragOnly)
        => layerHeld && category == WindowCategory.HUD && !(layoutEditing && editModeDragOnly);
}
