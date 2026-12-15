using System;
using Stellar.Infrastructure.Game.Summons;
using Xunit;

namespace Stellar.Application.Tests.Summons;

// The summon clone's look-at pre-create callback runs inside the game's native CloneModel: its managed guard must run
// the body with the model and keep any exception on the managed side.
public sealed class SummonModelCallsTests
{
    [Fact]
    public void Guard_runs_the_body_with_the_value()
    {
        object? seen = null;
        var action = SummonModelCalls.Guard<string>(v => seen = v, _ => throw new InvalidOperationException("no error expected"));
        action("model");
        Assert.Equal("model", seen);
    }

    [Fact]
    public void Guard_hands_a_throw_to_the_error_sink_instead_of_unwinding()
    {
        Exception? reported = null;
        var action = SummonModelCalls.Guard<string>(_ => throw new ArgumentException("boom"), ex => reported = ex);
        var thrown = Record.Exception(() => action("model"));
        Assert.Null(thrown);
        Assert.IsType<ArgumentException>(reported);
    }
}
