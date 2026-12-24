using System;
using System.Text.RegularExpressions;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;

namespace Stellar.Application.Services;

/// <summary>
/// The region comes from the game's own publish channel (<see cref="IPublishChannelSource"/>), never from the
/// executable's name or a setting: a client of another region was once uploaded as "sea" on the strength of those.
/// <see cref="GameRegion.Unknown"/> until <see cref="TryResolve"/> has read it, and for good on a server that is not
/// supported yet; upload plugins withhold in both cases. Latched once read. Never throws.
/// </summary>
internal sealed class GameEnvironmentService : IGameEnvironment
{
    // Panda.Core.EPublishChannel: InnerTest 0, Tencent 1, HaoPlay 2, HaoPlayNEA 3, HaoPlaySEA 4, APJ 5.
    // 0 is also what the game reports before it has loaded its context, so it counts as "not known yet".
    private const int ChannelUnset = 0;
    private const int ChannelNorthEastAsia = 3;
    private const int ChannelSouthEastAsia = 4;

    private readonly IPublishChannelSource _source;

    // Written once on the main thread, read from upload threads. 0 = not read yet (int, so reads are atomic).
    private volatile int _channel = ChannelUnset;

    public GameEnvironmentService(IInstallInfo install, IPublishChannelSource source)
    {
        _source = source;
        GameVersion = ParseGameVersion(install.GameRootPath) ?? "unknown";
    }

    public GameRegion Region => _channel switch
    {
        ChannelSouthEastAsia => GameRegion.Sea,
        ChannelNorthEastAsia => GameRegion.Jp,
        _                    => GameRegion.Unknown,
    };

    public string RegionCode => Region switch
    {
        GameRegion.Sea => "sea",
        GameRegion.Jp  => "jp",
        _              => "unknown",
    };

    public int? PublishChannel => _channel == ChannelUnset ? null : _channel;

    public string GameVersion { get; }

    /// <summary>Reads the channel unless it is already latched. Main thread. True only on the call that latched it.</summary>
    public bool TryResolve()
    {
        if (_channel != ChannelUnset) return false;
        _channel = _source.Read() ?? ChannelUnset;
        return _channel != ChannelUnset;
    }

    /// <summary>Parses the <c>release_&lt;ver&gt;</c> segment of the install path. Null when absent (Steam installs have none).</summary>
    private static string? ParseGameVersion(string? gameRootPath)
    {
        if (string.IsNullOrEmpty(gameRootPath)) return null;
        var m = Regex.Match(gameRootPath, @"release_(\d+(?:\.\d+)*)");
        return m.Success ? m.Groups[1].Value : null;
    }
}
