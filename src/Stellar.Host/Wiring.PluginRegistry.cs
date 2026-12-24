using Stellar.Abstractions.Services;
using Stellar.Application.Hosting;
using Stellar.Application.Services;
using Stellar.Infrastructure.Game;

namespace Stellar.Host;

public sealed partial class BootstrapPlugin
{
    private PluginRegistry? _pluginRegistry;
    private Stellar.Abstractions.Services.IPluginServices? _capturedServices;

    private void DisposePhase9()
    {
        // Mod-isolation: unwrap every customized game HUD element (the game hierarchy is
        // left exactly as we found it) on host shutdown.
        _nativeUi?.OnFrameworkDispose();
        // Remove the Stellar rail button explicitly, then the bulk uGUI teardown.
        _railButtonHandle?.Remove();
        _uguiInjection?.OnFrameworkDispose();
        // The uGUI launcher tears down with the window canvas (WindowService.DisposeAll below); its icon
        // textures are reclaimed by WindowToken.DisposeNativeTextures on destroy.
        // uGUI interactive window toolkit (SP1): destroy mounted windows, unhook theme rebake, drop canvas.
        // Never leave the game cursor forced on: drop the layout-edit show-mouse key if edit mode was on at teardown.
        _layoutEditCursor?.Dispose();
        _windowService?.DisposeAll();
        if (_windowRenderer != null && _namedTheme != null) _namedTheme.ActiveChanged -= _windowRenderer.InvalidateTheme;
        _windowRenderer?.Shutdown();
        // Animated toast renderer: unhook the theme-switch rebake, then destroy its canvas + assets.
        if (_toastRenderer != null && _namedTheme != null) _namedTheme.ActiveChanged -= _toastRenderer.InvalidateTheme;
        _toastRenderer?.Shutdown();
        if (_keyboardGate != null) { _keyboardGate.Dispose(); _keyboardGate = null; }
    }
}
