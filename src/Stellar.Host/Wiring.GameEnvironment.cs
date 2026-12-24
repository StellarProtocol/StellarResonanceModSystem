using Stellar.Abstractions.Domain;
using Stellar.Application.Abstractions;
using Stellar.Application.Services;
using Stellar.Infrastructure.BepInExAdapters;
using Stellar.Infrastructure.Game;

namespace Stellar.Host;

public sealed partial class BootstrapPlugin
{
    private GameEnvironmentService? _gameEnvironment;

    // Region (from the game's own publish channel) + installed game version. The game sets its channel while
    // starting up, so it is read on scene entry after login (Wiring.GameLoop.cs), retried on each entry until known.
    private void BuildGameEnvironment(BepInExPluginLog log, IGameTypeRegistry types)
    {
        _gameEnvironment = new GameEnvironmentService(new BepInExInstallInfo(), new PublishChannelReader(types));
        log.Info($"[Stellar] game version={_gameEnvironment.GameVersion}; region is read from the game after login");
    }

    // Main thread. A no-op once latched.
    private void ResolveGameRegion()
    {
        if (_gameEnvironment is not { PublishChannel: null } env || !env.TryResolve()) return;
        Log.LogInfo($"[Stellar] region={env.RegionCode} publishChannel={env.PublishChannel}");
        if (env.Region == GameRegion.Unknown)
            Log.LogWarning("[Stellar] this game server is not supported yet; run uploads stay off");
    }
}
