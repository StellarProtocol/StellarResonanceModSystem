using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Stellar.Application.Abstractions;

namespace Stellar.Application.Services;

/// <summary>
/// Game region + version. The version is parsed once at construction from the install path
/// (<c>release_&lt;ver&gt;</c>). The region is the running build's OWN identity — <c>PublishChannel</c> plus the Lua
/// platform, read through <see cref="IRegionSignalReader"/> — decided by <see cref="GameRegionRules.Decide"/> and
/// latched once final.
/// <para>Why not the exe name / a config override (removed 2026-12-25): a Global client (<c>BPSR.exe</c>) had its
/// combat logs land on the SEA server tagged <c>sea</c> — the exe heuristic + a hand-set <c>environment.region</c>
/// override can both lie; the game's own identity cannot. There is deliberately NO default region: anything
/// undecidable stays <see cref="GameRegion.Unknown"/> so upload plugins withhold.</para>
/// <para>Timing: neither signal is readable at plugin boot, so <see cref="Tick"/> (main thread, un-gated — the title
/// screen counts) retries at most once a second until final. Readers on other threads only ever see the volatile
/// latched fields: Unknown until final, then the decided value for the rest of the session.</para>
/// </summary>
internal sealed class GameEnvironmentService : IGameEnvironment
{
    internal const double RetrySeconds = 1.0;
    // Attempts made while Lua was ready before we stop waiting for the platform cross-check (the channel alone
    // then decides). Same bound AccountSwitcher has used since 2026-10.
    internal const int MaxLuaTries = 10;
    // Channel already read but Lua never came up: decide on the channel alone after this many attempts (~1 min) so
    // a broken Lua bridge can't hold the region at Unknown forever. With NO channel we keep waiting (1 Hz, cheap).
    internal const int MaxAttemptsChannelOnly = 60;

    private readonly IRegionSignalReader _signals;
    private readonly Action<string>? _log;
    private readonly string _process;

    private volatile GameRegion _region = GameRegion.Unknown;
    private volatile string _regionCode = "unknown";
    private volatile bool _final;

    private double _sinceLastTry = RetrySeconds;   // first Tick attempts immediately
    private int _attempts;
    private int _luaTries;
    private int? _channel;     // last raw reads (kept for the one log line)
    private int? _platform;

    public GameRegion Region => _region;
    public string RegionCode => _regionCode;
    public string GameVersion { get; }

    /// <summary>True once the region is decided (latched for the session).</summary>
    public bool IsFinal => _final;

    /// <summary>Process name, for diagnostics only (never used to decide the region).</summary>
    public string ProcessName => _process;

    public GameEnvironmentService(IInstallInfo install, IRegionSignalReader signals, Action<string>? log = null)
    {
        _signals = signals;
        _log = log;
        _process = ProcessFrom(install.ExecutableName);
        GameVersion = ParseGameVersion(install.GameRootPath) ?? "unknown";
    }

    /// <summary>
    /// Main thread, every un-gated beat. <paramref name="dtSeconds"/> = time since the previous call. No-op once
    /// final; otherwise one attempt per <see cref="RetrySeconds"/>. Returns true on the call that finalised.
    /// </summary>
    public bool Tick(double dtSeconds)
    {
        if (_final) return false;
        _sinceLastTry += dtSeconds;
        if (_sinceLastTry < RetrySeconds) return false;
        _sinceLastTry = 0;
        return Attempt();
    }

    private bool Attempt()
    {
        _attempts++;
        // Keep the newest successful read of each signal: a later failed read (null) never erases a good one.
        _channel = _signals.ReadPublishChannel() ?? _channel;
        if (_signals.LuaReady)
        {
            _luaTries++;
            _platform = _signals.ReadPlatform() ?? _platform;
        }
        if (!ShouldFinalise()) return false;

        var (region, via) = GameRegionRules.Decide(_channel, _platform);
        _regionCode = GameRegionRules.Code(region);
        _region = region;
        _final = true;   // last write: a reader seeing _final also sees the region
        _log?.Invoke(
            $"[Stellar] region={_regionCode} via {via} (publishChannel={Raw(_channel)}, platform={Raw(_platform)}, " +
            $"process={_process}) version={GameVersion}");
        return true;
    }

    // Final when both signals are read; or Lua has been ready for MaxLuaTries attempts (the platform is not coming —
    // decide on whatever we have); or the channel is read but Lua never came up within MaxAttemptsChannelOnly.
    private bool ShouldFinalise()
    {
        if (_channel.HasValue && _platform.HasValue) return true;
        if (_luaTries >= MaxLuaTries) return true;
        return _channel.HasValue && _attempts >= MaxAttemptsChannelOnly;
    }

    private static string Raw(int? v) => v.HasValue ? v.Value.ToString(CultureInfo.InvariantCulture) : "n/a";

    private static string ProcessFrom(string? exe)
    {
        if (string.IsNullOrEmpty(exe)) return "n/a";
        try { return Path.GetFileNameWithoutExtension(exe); }
        catch { return exe!; }
    }

    /// <summary>Parses the <c>release_&lt;ver&gt;</c> segment of the install path. Null when absent (e.g. the Steam build's flat dir).</summary>
    private static string? ParseGameVersion(string? gameRootPath)
    {
        if (string.IsNullOrEmpty(gameRootPath)) return null;
        var m = Regex.Match(gameRootPath, @"release_(\d+(?:\.\d+)*)");
        return m.Success ? m.Groups[1].Value : null;
    }
}
