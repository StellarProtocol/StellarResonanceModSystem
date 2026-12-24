using System;
using Stellar.Abstractions.Domain;
using Stellar.Application.Abstractions;
using Stellar.Application.Services;
using Stellar.Infrastructure.Game;
using Xunit;

namespace Stellar.Application.Tests.Game;

/// <summary>
/// Off-game safety contract + pure-logic tests for <see cref="EntityVitalsService"/>
/// (2026-08-26 raid-bosshp-capture-design § decision 2). The real service requires a live IL2CPP game
/// process (reflects <c>Panda.ZGame.ZEntityMgr</c> / <c>Panda.ZGame.ZEntity.GetAttr&lt;long&gt;</c>) — mirrors
/// <c>EntityTransformsServiceContractTests</c>/<c>EntityTransformsFallbackTests</c>: an off-game
/// <see cref="IGameTypeRegistry"/> stub (returns null for every type) pins the defensive contract,
/// and the pure pieces (<see cref="EntityVitalsService.TryComputePercent"/>, the GetAttr&lt;long&gt;
/// resolve + bind over plain C# doubles) get direct coverage.
/// </summary>
public sealed class EntityVitalsServiceTests
{
    private sealed class StubTypeRegistry : IGameTypeRegistry
    {
        public Type? FindType(string fullName) => null;
    }

    private static EntityVitalsService NewService() => new(
        new StubTypeRegistry(),
        new CombatService(new StubLog(), new CombatEntityTracker(), new SocialDataCache(), new StubSocialRefreshRequester()),
        new StubLog());

    // ── Off-game contract ─────────────────────────────────────────────────────

    [Fact]
    public void TryGetBlood_OffGame_ReturnsFalseAndDefaults()
    {
        var svc = NewService();
        var ok = svc.TryGetBlood(new EntityId(123), out var pct, out var stage);
        Assert.False(ok);
        Assert.Equal(0, pct);
        Assert.Equal(0, stage);
    }

    [Fact]
    public void TryGetBlood_NoneEntityId_ReturnsFalse()
    {
        var svc = NewService();
        Assert.False(svc.TryGetBlood(EntityId.None, out _, out _));
    }

    [Fact]
    public void IsBoss_OffGame_ReturnsFalse()
    {
        var svc = NewService();
        Assert.False(svc.IsBoss(new EntityId(123)));
    }

    [Fact]
    public void Tick_OffGame_NoTrackedIds_DoesNotThrow()
    {
        var svc = NewService();
        svc.Tick();
    }

    [Fact]
    public void Reset_OffGame_DoesNotThrow()
    {
        // I1 review fix's Reset() — wired at scene-change (OnEnterScene, network thread) and logout —
        // must be safe to call even when nothing was ever tracked (off-game, or a scene change before
        // any TryGetBlood call).
        var svc = NewService();
        svc.Reset();
    }

    [Fact]
    public void Reset_OffGame_AfterFailedTryGetBlood_DoesNotThrow()
    {
        var svc = NewService();
        svc.TryGetBlood(new EntityId(123), out _, out _);
        svc.Reset();
        Assert.False(svc.TryGetBlood(new EntityId(123), out var pct, out var stage));
        Assert.Equal(0, pct);
        Assert.Equal(0, stage);
    }

    [Fact]
    public void Tick_OffGame_AfterFailedTryGetBlood_StillDoesNotThrow()
    {
        // TryGetBlood off-game returns false before ever reaching TrackForWatcher (core handles never
        // resolve) — Tick() must still be a safe no-op afterwards.
        var svc = NewService();
        svc.TryGetBlood(new EntityId(123), out _, out _);
        svc.Tick();
    }

    // ── TryComputePercent (pure) — HP attrs → whole percent ───────────────────
    // Game patch v1.0.46838.0: boss HP comes from ZEntity.GetAttr<long>(AttrHp/AttrMaxHp) now, not the
    // BossBloodLogicData struct. 0 is reserved for death / non-observation.

    [Theory]
    [InlineData(500L, 1000L, 50)]
    [InlineData(1000L, 1000L, 100)]
    [InlineData(995L, 1000L, 100)]   // 99.5 rounds away from zero
    [InlineData(1234L, 10000L, 12)]
    [InlineData(1500L, 1000L, 100)]  // hp above max (attrs out of sync) clamps
    public void TryComputePercent_RoundsAndClamps(long hp, long maxHp, int expected)
    {
        Assert.True(EntityVitalsService.TryComputePercent(hp, maxHp, out var pct));
        Assert.Equal(expected, pct);
    }

    [Theory]
    [InlineData(1L, 1000L)]          // 0.1% must not read as a kill
    [InlineData(4L, 1000L)]          // 0.4% rounds to 0 → floor 1
    [InlineData(1L, long.MaxValue)]
    public void TryComputePercent_LivingBossNeverReportsZero(long hp, long maxHp)
    {
        Assert.True(EntityVitalsService.TryComputePercent(hp, maxHp, out var pct));
        Assert.Equal(1, pct);
    }

    [Theory]
    [InlineData(0L, 1000L)]
    [InlineData(-5L, 1000L)]
    public void TryComputePercent_ZeroOrNegativeHp_IsZeroObservation(long hp, long maxHp)
    {
        Assert.True(EntityVitalsService.TryComputePercent(hp, maxHp, out var pct));
        Assert.Equal(0, pct);
    }

    [Theory]
    [InlineData(500L, 0L)]
    [InlineData(500L, -1L)]
    [InlineData(0L, 0L)]
    public void TryComputePercent_NoMaxHp_IsNoObservation(long hp, long maxHp)
    {
        Assert.False(EntityVitalsService.TryComputePercent(hp, maxHp, out var pct));
        Assert.Equal(0, pct);
    }

    // ── FindGetAttrLongMethod / BindGetAttrLong — the typed GetAttr<long> seam ──
    // Plain C# doubles shaped like ZEntity's overload set (dump: GetAttr<T>(EAttrType, bool) plus
    // uint / other-enum overloads that must NOT be picked).

    public enum FakeAttrType { AttrHp = 11310, AttrMaxHp = 11320 }
    public enum FakeAttrLocalType { Other = 1 }

    public sealed class FakeEntity
    {
        public long Hp = 777;
        public long MaxHp = 1000;
        public bool LastCheckInherit;

        public T GetAttr<T>(uint attrIndex) => default!;
        public T GetAttr<T>(FakeAttrLocalType attrType) => default!;
        public T GetAttr<T>(FakeAttrType attrType, bool checkInherit = true)
        {
            LastCheckInherit = checkInherit;
            object v = attrType == FakeAttrType.AttrHp ? Hp : attrType == FakeAttrType.AttrMaxHp ? MaxHp : 0L;
            return (T)v;
        }
    }

    [Fact]
    public void FindGetAttrLongMethod_PicksEnumBoolOverload_ClosedOverLong()
    {
        var m = EntityVitalsService.FindGetAttrLongMethod(typeof(FakeEntity), typeof(FakeAttrType));
        Assert.NotNull(m);
        Assert.Equal(typeof(long), m!.ReturnType);
        var ps = m.GetParameters();
        Assert.Equal(2, ps.Length);
        Assert.Equal(typeof(FakeAttrType), ps[0].ParameterType);
        Assert.Equal(typeof(bool), ps[1].ParameterType);
    }

    [Fact]
    public void FindGetAttrLongMethod_NoMatchingOverload_ReturnsNull()
        => Assert.Null(EntityVitalsService.FindGetAttrLongMethod(typeof(FakeEntity), typeof(DayOfWeek)));

    [Fact]
    public void BindGetAttrLong_ReadsTheBoundAttrWithCheckInherit()
    {
        var m = EntityVitalsService.FindGetAttrLongMethod(typeof(FakeEntity), typeof(FakeAttrType));
        var readHp = EntityVitalsService.BindGetAttrLong(m, FakeAttrType.AttrHp);
        var readMax = EntityVitalsService.BindGetAttrLong(m, FakeAttrType.AttrMaxHp);
        Assert.NotNull(readHp);
        Assert.NotNull(readMax);

        var ent = new FakeEntity { Hp = 42, MaxHp = 84 };
        Assert.Equal(42L, readHp!(ent));
        Assert.Equal(84L, readMax!(ent));
        Assert.True(ent.LastCheckInherit);
    }

    [Fact]
    public void BindGetAttrLong_NullMethod_ReturnsNull()
        => Assert.Null(EntityVitalsService.BindGetAttrLong(null, FakeAttrType.AttrHp));
}
