using Stellar.Abstractions.Domain;
using Stellar.Application.Hosting;
using Xunit;

namespace Stellar.Application.Tests.Posing;

// IPosing.PosedModel (2.38.0): the posed copy / stand-in's game model, for plugins that drive it themselves (Photo Studio
// lays MMD pose clips on a copy). Answers only for a selected person while posing is available.
public sealed class PosingPosedModelTests
{
    [Fact]
    public void A_selected_person_with_a_copy_returns_the_backend_model()
    {
        var r = new PosingRig();
        var copy = new object();
        r.Backend.Posed[2] = copy;
        r.Target(2);
        Assert.Same(copy, r.Svc.PosedModel(new EntityId(2)));
    }

    [Fact]
    public void A_person_nobody_selected_returns_null()
    {
        var r = new PosingRig();
        r.Backend.Posed[2] = new object();
        Assert.Null(r.Svc.PosedModel(new EntityId(2)));
    }

    [Fact]
    public void Nothing_is_returned_while_posing_is_unavailable()
    {
        var r = new PosingRig();
        r.Backend.Posed[2] = new object();
        r.Target(2);
        r.InWorld = false;
        Assert.Null(r.Svc.PosedModel(new EntityId(2)));
    }

    [Fact]
    public void The_plugin_facade_forwards_to_the_service()
    {
        var r = new PosingRig();
        var copy = new object();
        r.Backend.Posed[4] = copy;
        var plugin = new PluginPosing(r.Svc, new object());
        plugin.Select(new EntityId(4));
        Assert.Same(copy, plugin.PosedModel(new EntityId(4)));
    }
}
