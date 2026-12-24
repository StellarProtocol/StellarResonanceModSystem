using Stellar.Application.Services;
using Stellar.Infrastructure.BepInExAdapters;
using Stellar.Infrastructure.Game;

namespace Stellar.Host;

public sealed partial class BootstrapPlugin
{
    private GameEnvironmentService? _gameEnvironment;

    // Region + game-version identity of the running client. The version parses from the install path now; the
    // region comes from the game's own runtime identity (PublishChannel + Lua platform), which isn't readable yet at
    // boot — TickGameEnvironment resolves it on the un-gated beat and logs ONE line when final. No exe-name guess, no
    // config override (both removed 2026-12-25: a Global client was tagged sea). Needs _luaService (BuildCoreServices).
    private void BuildGameEnvironment(BepInExPluginLog log)
    {
        _gameEnvironment = new GameEnvironmentService(
            new BepInExInstallInfo(), new PandaRegionSignalReader(_luaService!), log.Info);
        log.Info($"[Stellar] region detection pending (process={_gameEnvironment.ProcessName}) version={_gameEnvironment.GameVersion}");
    }

    // Un-gated (title screen included): the region must be known before the player is in-world, and the reads are
    // pure static/Lua getters that are safe in every phase. Self-throttled to 1 Hz; a no-op once final.
    private void TickGameEnvironment(float dt) => _gameEnvironment?.Tick(dt);
}
