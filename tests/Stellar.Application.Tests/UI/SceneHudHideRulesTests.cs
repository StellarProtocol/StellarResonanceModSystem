using Stellar.Abstractions.Domain;
using Stellar.Infrastructure.Game;
using Xunit;

namespace Stellar.Application.Tests.Ui;

/// <summary>VisibilityLayers.StellarHud (2.38.0): which windows the scene hide takes — HUD-category windows only, while the
/// layer is held, except an edit-managed overlay while the layout editor is open (its force-show wins).</summary>
public sealed class SceneHudHideRulesTests
{
    [Fact]
    public void Hides_only_HUD_category_windows_while_the_layer_is_held()
    {
        Assert.True(SceneHudHideRules.Hide(layerHeld: true, WindowCategory.HUD, layoutEditing: false, editModeDragOnly: false));
        Assert.False(SceneHudHideRules.Hide(layerHeld: true, WindowCategory.Tools, layoutEditing: false, editModeDragOnly: false));
        Assert.False(SceneHudHideRules.Hide(layerHeld: true, WindowCategory.Debug, layoutEditing: false, editModeDragOnly: false));
        Assert.False(SceneHudHideRules.Hide(layerHeld: false, WindowCategory.HUD, layoutEditing: false, editModeDragOnly: false));
    }

    [Fact]
    public void Layout_editor_force_shows_edit_managed_HUD_overlays_only()
    {
        Assert.False(SceneHudHideRules.Hide(layerHeld: true, WindowCategory.HUD, layoutEditing: true, editModeDragOnly: true));
        Assert.True(SceneHudHideRules.Hide(layerHeld: true, WindowCategory.HUD, layoutEditing: true, editModeDragOnly: false));
        Assert.True(SceneHudHideRules.Hide(layerHeld: true, WindowCategory.HUD, layoutEditing: false, editModeDragOnly: true));
    }
}
