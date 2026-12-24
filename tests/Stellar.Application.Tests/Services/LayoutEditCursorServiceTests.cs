using System.Collections.Generic;
using Stellar.Application.Abstractions;
using Stellar.Application.Services;
using Xunit;

namespace Stellar.Application.Tests.Services;

public sealed class LayoutEditCursorServiceTests
{
    private sealed class FakeBackend : ILayoutEditCursorBackend
    {
        public bool LuaReady { get; set; } = true;
        public readonly List<string> Calls = new();
        public void RequestGameCursor(bool on) => Calls.Add(on ? "add" : "remove");
    }

    private static (LayoutEditCursorService Svc, FakeBackend Backend) New()
    {
        var b = new FakeBackend();
        return (new LayoutEditCursorService(b), b);
    }

    [Fact]
    public void Enter_adds_once_and_exit_removes_once()
    {
        var (s, b) = New();
        s.Tick(editing: false, worldActive: true);
        Assert.Empty(b.Calls);   // idle: no game call

        s.Tick(true, true);
        s.Tick(true, true);
        s.Tick(true, true);
        Assert.Equal(new[] { "add" }, b.Calls);
        Assert.True(s.IsRequested);

        s.Tick(false, true);
        s.Tick(false, true);
        Assert.Equal(new[] { "add", "remove" }, b.Calls);
        Assert.False(s.IsRequested);
    }

    [Fact]
    public void Dispose_while_editing_removes()
    {
        var (s, b) = New();
        s.Tick(true, true);
        s.Dispose();
        Assert.Equal(new[] { "add", "remove" }, b.Calls);
        Assert.False(s.IsRequested);
    }

    [Fact]
    public void Dispose_when_not_editing_makes_no_call()
    {
        var (s, b) = New();
        s.Tick(true, true);
        s.Tick(false, true);
        s.Dispose();
        Assert.Equal(new[] { "add", "remove" }, b.Calls);
    }

    [Fact]
    public void Enter_outside_the_world_waits_until_the_world_is_active()
    {
        var (s, b) = New();
        s.Tick(true, worldActive: false);
        Assert.Empty(b.Calls);
        s.Tick(true, worldActive: true);
        Assert.Equal(new[] { "add" }, b.Calls);
    }

    [Fact]
    public void Exit_outside_the_world_defers_the_removal_until_the_world_is_back()
    {
        var (s, b) = New();
        s.Tick(true, true);
        s.Tick(false, worldActive: false);   // e.g. logout while editing, edit mode ended at the title screen
        Assert.Equal(new[] { "add" }, b.Calls);
        Assert.True(s.IsRequested);
        s.Tick(false, worldActive: true);
        Assert.Equal(new[] { "add", "remove" }, b.Calls);
    }

    [Fact]
    public void Lua_not_ready_waits_and_retries_on_a_later_tick()
    {
        var (s, b) = New();
        b.LuaReady = false;
        s.Tick(true, true);
        Assert.Empty(b.Calls);
        b.LuaReady = true;
        s.Tick(true, true);
        Assert.Equal(new[] { "add" }, b.Calls);
    }

    [Fact]
    public void Enter_then_exit_before_the_world_is_ready_never_calls_the_game()
    {
        var (s, b) = New();
        s.Tick(true, false);
        s.Tick(false, false);
        s.Tick(false, true);
        Assert.Empty(b.Calls);
    }

    [Fact]
    public void Dispose_when_lua_is_gone_makes_no_call()
    {
        var (s, b) = New();
        s.Tick(true, true);
        b.LuaReady = false;
        s.Dispose();
        Assert.Equal(new[] { "add" }, b.Calls);
    }
}
