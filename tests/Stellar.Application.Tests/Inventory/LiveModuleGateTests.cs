using Stellar.Infrastructure.Game;
using Xunit;

namespace Stellar.Application.Tests.Inventory;

/// <summary>The live module read's two gates: revision CHECK only inside a signal's tail, full WALK
/// only when the watcher revision moved since the last successful walk.</summary>
public sealed class LiveModuleGateTests
{
    [Fact]
    public void NoSignal_NeverChecks()
    {
        var gate = new LiveModuleGate();
        for (var i = 0; i < 10; i++) Assert.False(gate.ShouldCheckRev(signalled: false));
    }

    [Fact]
    public void Signal_OpensATailOfChecks_ThenCloses()
    {
        var gate = new LiveModuleGate();
        Assert.True(gate.ShouldCheckRev(signalled: true));
        for (var i = 1; i < LiveModuleGate.TailChecks; i++) Assert.True(gate.ShouldCheckRev(false));
        Assert.False(gate.ShouldCheckRev(false));
    }

    [Fact]
    public void NewSignal_RestartsTheTail()
    {
        var gate = new LiveModuleGate();
        gate.ShouldCheckRev(true);
        gate.ShouldCheckRev(false);
        Assert.True(gate.ShouldCheckRev(true));
        for (var i = 1; i < LiveModuleGate.TailChecks; i++) Assert.True(gate.ShouldCheckRev(false));
        Assert.False(gate.ShouldCheckRev(false));
    }

    [Fact]
    public void Walk_OnlyWhenRevisionMoved()
    {
        var gate = new LiveModuleGate();
        Assert.True(gate.ShouldWalk(0));      // never walked → any valid revision walks
        gate.OnWalked(4);
        Assert.False(gate.ShouldWalk(4));     // unchanged → general item churn stops here
        Assert.True(gate.ShouldWalk(5));
    }

    [Theory]
    [InlineData(-1)]   // mirror unreadable
    [InlineData(-2)]   // no module package yet
    public void Walk_NeverOnAnInvalidRevision(double rev)
    {
        Assert.False(new LiveModuleGate().ShouldWalk(rev));
    }

    [Fact]
    public void FailedWalk_IsRetried_BecauseTheRevisionWasNotRecorded()
    {
        var gate = new LiveModuleGate();
        gate.OnWalked(3);
        Assert.True(gate.ShouldWalk(4));
        // (walk failed → OnWalked not called)
        Assert.True(gate.ShouldWalk(4));
    }

    [Fact]
    public void Invalidate_ForcesAWalkEvenOnTheSameRevision()
    {
        var gate = new LiveModuleGate();
        gate.OnWalked(7);
        gate.Invalidate();
        Assert.True(gate.NeedsWalk);
        Assert.True(gate.ShouldWalk(7));
    }
}
