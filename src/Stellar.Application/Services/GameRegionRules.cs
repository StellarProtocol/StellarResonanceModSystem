using Stellar.Abstractions.Domain;

namespace Stellar.Application.Services;

/// <summary>
/// Pure region rules: raw signal value → region, and the two-signal decision. No game access, no state.
/// <para>Live-confirmed (AccountSwitcher logs): SEA StarLauncher AND Steam = channel 4 / platform 6, JP = 3 / 5,
/// Global = 5 / 4. CN / TW rows are inferred from the game's enum names only
/// (<c>Panda.Core.PublishChannel</c>, <c>LoginPlatFormType</c>). See KB <c>Plugin-HTTP-Region-and-VPN.md</c>.</para>
/// </summary>
internal static class GameRegionRules
{
    /// <summary>How <see cref="Decide"/> reached its answer (the boot log's <c>via …</c> word).</summary>
    internal const string ViaPublishChannel = "publishChannel";
    internal const string ViaPlatform = "platform";
    internal const string ViaMismatch = "mismatch";
    internal const string ViaNone = "none";

    /// <summary>
    /// <c>Panda.Core.PublishChannel</c>: InnerTest=0, Tencent=1, HaoPlay=2, HaoPlayNEA=3, HaoPlaySEA=4, APJ=5.
    /// Null in → null out (not read). Any other value (incl. 0 InnerTest) is a READ signal that maps to Unknown —
    /// a non-public channel must never be guessed into a public region.
    /// </summary>
    internal static GameRegion? FromPublishChannel(int? channel) => channel switch
    {
        null => null,
        1 => GameRegion.Cn,
        2 => GameRegion.Tw,
        3 => GameRegion.Jp,
        4 => GameRegion.Sea,
        5 => GameRegion.Global,
        _ => GameRegion.Unknown,
    };

    /// <summary>
    /// Lua <c>Z.SDKLogin.GetPlatform()</c> (<c>LoginPlatFormType</c>): TencentPlatForm=1, HaoPlayPlatForm=3,
    /// ApjPlatForm=4, XdPlatForm=5, SoutheastAsiaPlatForm=6. Any other value is NO signal (null) — the platform is
    /// only a cross-check.
    /// </summary>
    internal static GameRegion? FromPlatform(int? platform) => platform switch
    {
        1 => GameRegion.Cn,
        3 => GameRegion.Tw,
        4 => GameRegion.Global,
        5 => GameRegion.Jp,
        6 => GameRegion.Sea,
        _ => null,
    };

    /// <summary>
    /// Two-signal decision. Both present and different → Unknown (we cannot tell which is right, so tag nothing).
    /// Both agree → that region. Only the channel → the channel's region. Only the platform → the platform's.
    /// Neither → Unknown. A read-but-unmapped channel counts as present (maps to Unknown), so it also vetoes a
    /// mapped platform.
    /// </summary>
    internal static (GameRegion Region, string Via) Decide(int? channel, int? platform)
    {
        var byChannel = FromPublishChannel(channel);
        var byPlatform = FromPlatform(platform);
        if (byChannel is { } c && byPlatform is { } p)
            return c == p ? (c, ViaPublishChannel) : (GameRegion.Unknown, ViaMismatch);
        if (byChannel is { } c2) return (c2, ViaPublishChannel);
        if (byPlatform is { } p2) return (p2, ViaPlatform);
        return (GameRegion.Unknown, ViaNone);
    }

    /// <summary>Lowercase wire form used by <c>IGameEnvironment.RegionCode</c> (upload headers, server allowlists).</summary>
    internal static string Code(GameRegion region) => region switch
    {
        GameRegion.Sea => "sea",
        GameRegion.Jp => "jp",
        GameRegion.Global => "global",
        GameRegion.Cn => "cn",
        GameRegion.Tw => "tw",
        _ => "unknown",
    };
}
