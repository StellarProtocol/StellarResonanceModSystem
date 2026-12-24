using Stellar.Abstractions.Domain;
using Stellar.Application.Abstractions;
using Stellar.Application.Services;
using Stellar.Infrastructure.Game;
using System;
using Xunit;

namespace Stellar.Application.Tests;

/// <summary>
/// The region comes from the game's own publish channel ONLY (owner, 2026-12-25). Another server's client was once
/// uploaded as "sea" because the executable name and a config override decided it; neither may do so again.
/// </summary>
public class GameEnvironmentServiceTests
{
    private sealed class StubInstall : IInstallInfo
    {
        public string? GameRootPath { get; init; }
    }

    private sealed class StubChannel : IPublishChannelSource
    {
        public int? Value;
        public int Reads;
        public int? Read() { Reads++; return Value; }
    }

    private static GameEnvironmentService Make(StubChannel channel, string? root = null)
        => new(new StubInstall { GameRootPath = root }, channel);

    [Theory]
    [InlineData(4, GameRegion.Sea, "sea")]
    [InlineData(3, GameRegion.Jp, "jp")]
    [InlineData(1, GameRegion.Unknown, "unknown")]   // Tencent (China)
    [InlineData(2, GameRegion.Unknown, "unknown")]   // HaoPlay
    [InlineData(5, GameRegion.Unknown, "unknown")]   // APJ
    [InlineData(6, GameRegion.Unknown, "unknown")]   // a channel added by a later patch
    public void Channel_decides_the_region(int channel, GameRegion region, string code)
    {
        var svc = Make(new StubChannel { Value = channel });
        Assert.True(svc.TryResolve());
        Assert.Equal(region, svc.Region);
        Assert.Equal(code, svc.RegionCode);
        Assert.Equal(channel, svc.PublishChannel);
    }

    [Fact]
    public void Before_the_game_is_read_nothing_is_guessed()
    {
        var channel = new StubChannel { Value = 4 };
        var svc = Make(channel);
        Assert.Equal(GameRegion.Unknown, svc.Region);
        Assert.Null(svc.PublishChannel);
        Assert.Equal(0, channel.Reads);   // getters never touch the game (they run on upload threads)
    }

    [Theory]
    [InlineData(null)]   // unreadable
    [InlineData(0)]      // the game has not set it yet
    public void Not_ready_stays_unknown_and_is_retried(int? early)
    {
        var channel = new StubChannel { Value = early };
        var svc = Make(channel);
        Assert.False(svc.TryResolve());
        Assert.Null(svc.PublishChannel);
        channel.Value = 4;
        Assert.True(svc.TryResolve());
        Assert.Equal(GameRegion.Sea, svc.Region);
    }

    [Fact]
    public void Once_known_it_never_changes_in_a_session()
    {
        var channel = new StubChannel { Value = 4 };
        var svc = Make(channel);
        svc.TryResolve();
        channel.Value = 3;
        Assert.False(svc.TryResolve());
        Assert.Equal(GameRegion.Sea, svc.Region);
        Assert.Equal(1, channel.Reads);
    }

    [Theory]
    [InlineData("/opt/game/BlueProtocol2/drive_c/Star/StarLauncher/game/release_2.11/game_mini", "2.11")]
    [InlineData(@"E:\bpsr\StarLauncher\game\release_2.11\game_mini", "2.11")]
    [InlineData("/steam/no-release-dir", "unknown")]
    [InlineData(null, "unknown")]
    public void Game_version_is_parsed_from_the_install_path(string? root, string version)
        => Assert.Equal(version, Make(new StubChannel(), root).GameVersion);

    private sealed class Types : IGameTypeRegistry
    {
        private readonly Type? _type;
        public Types(Type? type) => _type = type;
        public Type? FindType(string fullName) => fullName == "Panda.Core.GameContext" ? _type : null;
    }

    private enum Channel { InnerTest, Tencent, HaoPlay, HaoPlayNEA, HaoPlaySEA }
    private static class GameContext { public static Channel PublishChannel => Channel.HaoPlaySEA; }
    private static class Broken { public static Channel PublishChannel => throw new InvalidOperationException(); }

    [Fact]
    public void Reader_reads_the_game_enum_and_never_throws()
    {
        Assert.Equal(4, new PublishChannelReader(new Types(typeof(GameContext))).Read());
        Assert.Null(new PublishChannelReader(new Types(typeof(Broken))).Read());
        Assert.Null(new PublishChannelReader(new Types(typeof(string))).Read());
        Assert.Null(new PublishChannelReader(new Types(null)).Read());
    }
}
