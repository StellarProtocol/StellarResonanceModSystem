using Stellar.Abstractions.Domain;
using Stellar.Application.Abstractions;
using Stellar.Application.Services;
using System.Collections.Generic;
using Xunit;

namespace Stellar.Application.Tests;

public class GameEnvironmentServiceTests
{
    private sealed class StubInstallInfo : IInstallInfo
    {
        public string? GameRootPath { get; set; }
        public string? ExecutableName { get; set; }
    }

    private sealed class StubSignals : IRegionSignalReader
    {
        public int? Channel;
        public int? Platform;
        public bool Lua;
        public int ChannelReads, PlatformReads;
        public int? ReadPublishChannel() { ChannelReads++; return Channel; }
        public bool LuaReady => Lua;
        public int? ReadPlatform() { PlatformReads++; return Platform; }
    }

    private const string SeaRoot = "/opt/game/BlueProtocol2/drive_c/Star/StarLauncher/game/release_2.11/game_mini";
    // Real JP install layout (owner's machine, 2026-07-11): Windows path, same StarLauncher/release_<ver>/game_mini shape.
    private const string JpRoot = @"E:\bpsr\StarLauncher\game\release_2.11\game_mini";

    private static (GameEnvironmentService Svc, StubSignals Sig, List<string> Log) Make(
        int? channel, int? platform, bool lua = true, string? exe = "BPSR.exe", string? root = SeaRoot)
    {
        var sig = new StubSignals { Channel = channel, Platform = platform, Lua = lua };
        var log = new List<string>();
        var svc = new GameEnvironmentService(new StubInstallInfo { GameRootPath = root, ExecutableName = exe }, sig, log.Add);
        return (svc, sig, log);
    }

    // Drives N one-second beats.
    private static void Beats(GameEnvironmentService svc, int n)
    {
        for (var i = 0; i < n; i++) svc.Tick(GameEnvironmentService.RetrySeconds);
    }

    // ---- pure mapping ------------------------------------------------------------------------

    [Theory]
    [InlineData(1, GameRegion.Cn)]
    [InlineData(2, GameRegion.Tw)]
    [InlineData(3, GameRegion.Jp)]
    [InlineData(4, GameRegion.Sea)]
    [InlineData(5, GameRegion.Global)]
    [InlineData(0, GameRegion.Unknown)]    // InnerTest
    [InlineData(6, GameRegion.Unknown)]
    [InlineData(-1, GameRegion.Unknown)]
    public void PublishChannel_Mapping(int channel, GameRegion expected)
        => Assert.Equal(expected, GameRegionRules.FromPublishChannel(channel));

    [Fact]
    public void PublishChannel_NotRead_IsNoSignal() => Assert.Null(GameRegionRules.FromPublishChannel(null));

    [Theory]
    [InlineData(1, GameRegion.Cn)]
    [InlineData(3, GameRegion.Tw)]
    [InlineData(4, GameRegion.Global)]
    [InlineData(5, GameRegion.Jp)]
    [InlineData(6, GameRegion.Sea)]
    public void Platform_Mapping(int platform, GameRegion expected)
        => Assert.Equal(expected, GameRegionRules.FromPlatform(platform));

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(7)]
    public void Platform_UnknownValue_IsNoSignal(int platform) => Assert.Null(GameRegionRules.FromPlatform(platform));

    [Theory]
    [InlineData(GameRegion.Sea, "sea")]
    [InlineData(GameRegion.Jp, "jp")]
    [InlineData(GameRegion.Global, "global")]
    [InlineData(GameRegion.Cn, "cn")]
    [InlineData(GameRegion.Tw, "tw")]
    [InlineData(GameRegion.Unknown, "unknown")]
    public void RegionCode_WireForms(GameRegion region, string code) => Assert.Equal(code, GameRegionRules.Code(region));

    // ---- decision ----------------------------------------------------------------------------

    // Live-confirmed pairs: SEA (StarLauncher AND Steam) 4/6, JP 3/5, Global 5/4.
    [Theory]
    [InlineData(4, 6, GameRegion.Sea)]
    [InlineData(3, 5, GameRegion.Jp)]
    [InlineData(5, 4, GameRegion.Global)]
    [InlineData(1, 1, GameRegion.Cn)]
    [InlineData(2, 3, GameRegion.Tw)]
    public void Decide_BothAgree(int channel, int platform, GameRegion expected)
        => Assert.Equal((expected, GameRegionRules.ViaPublishChannel), GameRegionRules.Decide(channel, platform));

    [Theory]
    [InlineData(4, 4)]   // SEA channel, Global platform
    [InlineData(5, 6)]   // Global channel, SEA platform
    [InlineData(3, 6)]
    [InlineData(0, 6)]   // read-but-unmapped channel vetoes a mapped platform
    public void Decide_Mismatch_IsUnknown(int channel, int platform)
        => Assert.Equal(GameRegion.Unknown, GameRegionRules.Decide(channel, platform).Region);

    [Fact]
    public void Decide_ChannelOnly() => Assert.Equal((GameRegion.Global, "publishChannel"), GameRegionRules.Decide(5, null));

    [Fact]
    public void Decide_ChannelWithUnmappedPlatform_UsesChannel()
        => Assert.Equal(GameRegion.Sea, GameRegionRules.Decide(4, 99).Region);

    [Fact]
    public void Decide_PlatformOnly() => Assert.Equal((GameRegion.Jp, "platform"), GameRegionRules.Decide(null, 5));

    [Fact]
    public void Decide_Neither_IsUnknown() => Assert.Equal((GameRegion.Unknown, "none"), GameRegionRules.Decide(null, null));

    [Fact]
    public void Decide_UnmappedChannelOnly_IsUnknown() => Assert.Equal(GameRegion.Unknown, GameRegionRules.Decide(0, null).Region);

    // ---- service lifecycle -------------------------------------------------------------------

    [Fact]
    public void BeforeFirstTick_IsUnknownAndPending()
    {
        var (svc, _, log) = Make(4, 6);
        Assert.Equal(GameRegion.Unknown, svc.Region);
        Assert.Equal("unknown", svc.RegionCode);
        Assert.False(svc.IsFinal);
        Assert.Empty(log);
    }

    [Fact]
    public void BothReadable_FinalOnFirstTick_LogsOneLine()
    {
        var (svc, _, log) = Make(5, 4);
        Assert.True(svc.Tick(0));
        Assert.Equal(GameRegion.Global, svc.Region);
        Assert.Equal("global", svc.RegionCode);
        Assert.True(svc.IsFinal);
        Assert.Equal("[Stellar] region=global via publishChannel (publishChannel=5, platform=4, process=BPSR) version=2.11", Assert.Single(log));
    }

    [Fact]
    public void Retry_IsThrottledToOncePerSecond()
    {
        var (svc, sig, _) = Make(null, null, lua: false);
        svc.Tick(0);                 // first beat attempts immediately
        svc.Tick(0.3); svc.Tick(0.3); svc.Tick(0.3);
        Assert.Equal(1, sig.ChannelReads);
        svc.Tick(0.2);               // 1.1 s accumulated → second attempt
        Assert.Equal(2, sig.ChannelReads);
    }

    [Fact]
    public void ChannelOnly_StaysUnknownUntilLuaBoundThenUsesChannel()
    {
        var (svc, _, log) = Make(4, null, lua: true);
        Beats(svc, GameEnvironmentService.MaxLuaTries - 1);
        Assert.False(svc.IsFinal);
        Assert.Equal(GameRegion.Unknown, svc.Region);   // pending → Unknown, never provisional
        Beats(svc, 1);
        Assert.True(svc.IsFinal);
        Assert.Equal(GameRegion.Sea, svc.Region);
        Assert.Contains("platform=n/a", Assert.Single(log));
    }

    [Fact]
    public void ChannelOnly_LuaNeverReady_DecidesAfterAttemptCap()
    {
        var (svc, sig, _) = Make(3, null, lua: false);
        Beats(svc, GameEnvironmentService.MaxAttemptsChannelOnly - 1);
        Assert.False(svc.IsFinal);
        Beats(svc, 1);
        Assert.Equal(GameRegion.Jp, svc.Region);
        Assert.Equal(0, sig.PlatformReads);   // never touches Lua while it isn't ready
    }

    [Fact]
    public void PlatformOnly_DecidesAfterLuaBound()
    {
        var (svc, _, log) = Make(null, 6);
        Beats(svc, GameEnvironmentService.MaxLuaTries);
        Assert.Equal(GameRegion.Sea, svc.Region);
        Assert.Contains("via platform", Assert.Single(log));
    }

    [Fact]
    public void Neither_LuaReady_FinalUnknown()
    {
        var (svc, _, log) = Make(null, null);
        Beats(svc, GameEnvironmentService.MaxLuaTries);
        Assert.True(svc.IsFinal);
        Assert.Equal(GameRegion.Unknown, svc.Region);
        Assert.Contains("region=unknown via none", Assert.Single(log));
    }

    [Fact]
    public void Neither_LuaNeverReady_KeepsWaiting()
    {
        var (svc, _, _) = Make(null, null, lua: false);
        Beats(svc, 500);
        Assert.False(svc.IsFinal);
        Assert.Equal(GameRegion.Unknown, svc.Region);
    }

    [Fact]
    public void Mismatch_FinalUnknown_Logged()
    {
        var (svc, _, log) = Make(4, 4);
        svc.Tick(0);
        Assert.True(svc.IsFinal);
        Assert.Equal(GameRegion.Unknown, svc.Region);
        Assert.Equal("unknown", svc.RegionCode);
        Assert.Contains("via mismatch", Assert.Single(log));
    }

    [Fact]
    public void LateChannel_StillUsedWhenItArrivesBeforeBound()
    {
        var (svc, sig, _) = Make(null, null, lua: false);
        Beats(svc, 5);
        sig.Channel = 5; sig.Lua = true; sig.Platform = 4;
        Beats(svc, 1);
        Assert.Equal(GameRegion.Global, svc.Region);
    }

    [Fact]
    public void Latched_NeverReReads()
    {
        var (svc, sig, log) = Make(4, 6);
        svc.Tick(0);
        sig.Channel = 5; sig.Platform = 4;
        Assert.False(svc.Tick(5));
        Beats(svc, 20);
        Assert.Equal(GameRegion.Sea, svc.Region);
        Assert.Equal(1, sig.ChannelReads);
        Assert.Single(log);
    }

    [Fact]
    public void ExecutableName_DoesNotDecideRegion()
    {
        var (svc, _, _) = Make(null, null, exe: "StarSEA.exe");
        Beats(svc, GameEnvironmentService.MaxLuaTries);
        Assert.Equal(GameRegion.Unknown, svc.Region);   // no exe heuristic, no default-to-SEA
    }

    // ---- Lua platform readback parse (Infrastructure adapter) -----------------------------------

    [Theory]
    [InlineData("6", 6)]
    [InlineData("6.0", 6)]
    [InlineData(" 4 ", 4)]
    public void LuaPlatform_ParsesIntAndFloatForms(string raw, int expected)
        => Assert.Equal(expected, Stellar.Infrastructure.Game.PandaRegionSignalReader.ParseIntOrNull(raw));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("6.5")]
    [InlineData("SoutheastAsiaPlatForm")]
    public void LuaPlatform_RejectsNonIntegers(string? raw)
        => Assert.Null(Stellar.Infrastructure.Game.PandaRegionSignalReader.ParseIntOrNull(raw));

    // ---- version (unchanged path parse) ------------------------------------------------------

    [Fact]
    public void GameVersion_ParsedFromReleaseSegment() => Assert.Equal("2.11", Make(4, 6).Svc.GameVersion);

    [Fact]
    public void JpInstallPath_ParsesGameVersion_FromWindowsPath()
        => Assert.Equal("2.11", Make(3, 5, exe: "StarASIA.exe", root: JpRoot).Svc.GameVersion);

    [Fact]
    public void NullInstallFacts_UnknownVersion_NeverThrows()
    {
        var svc = new GameEnvironmentService(new StubInstallInfo(), new StubSignals());
        Assert.Equal("unknown", svc.GameVersion);
        Assert.Equal("n/a", svc.ProcessName);
        Assert.Equal(GameRegion.Unknown, svc.Region);
    }
}
