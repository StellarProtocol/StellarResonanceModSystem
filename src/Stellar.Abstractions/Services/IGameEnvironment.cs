using Stellar.Abstractions.Domain;

namespace Stellar.Abstractions.Services;

/// <summary>
/// Identity of the running game client: which regional release it is and the installed game version.
/// <para>The region comes from the running build's own identity — <c>Panda.Core.GameContext.PublishChannel</c>,
/// cross-checked against Lua <c>Z.SDKLogin.GetPlatform()</c> — never from the executable name and with no config
/// override. Those values are not readable at plugin load, so detection resolves shortly after boot (usually by the
/// title screen): until then <see cref="Region"/> is <see cref="GameRegion.Unknown"/> and <see cref="RegionCode"/> is
/// <c>"unknown"</c>. Once decided, the value is latched and never changes for the rest of the session. Read it when
/// you need it (e.g. at upload time) rather than caching it at plugin load.</para>
/// <para>Safe to read from any thread.</para>
/// </summary>
public interface IGameEnvironment
{
    /// <summary>Detected region, or <see cref="GameRegion.Unknown"/> while pending, when no signal is readable, or when the signals disagree.</summary>
    GameRegion Region { get; }

    /// <summary>Lowercase wire form of <see cref="Region"/>: <c>"sea"</c>, <c>"jp"</c>, <c>"global"</c>, <c>"cn"</c>, <c>"tw"</c> or <c>"unknown"</c>.</summary>
    string RegionCode { get; }

    /// <summary>Installed game version (e.g. <c>"2.11"</c>), or <c>"unknown"</c> when not parseable from the install.</summary>
    string GameVersion { get; }
}
