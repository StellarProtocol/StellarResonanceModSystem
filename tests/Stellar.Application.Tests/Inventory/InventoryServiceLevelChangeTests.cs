using System.Collections.Generic;
using Stellar.Abstractions.Domain.Inventory;
using Stellar.Application.Services;
using Xunit;

namespace Stellar.Application.Tests.Inventory;

/// <summary>A module level-up keeps uuid + configId and changes only part values. The change hash must
/// see it, or a live level change never reaches plugins as <c>InventoryChanged</c>.</summary>
public sealed class InventoryServiceLevelChangeTests
{
    private static ModuleSnapshot One(int value) => new(new List<ModuleInfo>
    {
        new(1, 100, string.Empty, 4, ModuleCategory.Attack, new List<ModulePart> { new(1110, string.Empty, value) }),
    }, 0);

    [Fact]
    public void Refresh_FiresEvent_OnAPartValueChange()
    {
        var probe = new StubInventoryProbe
        {
            NextModules = One(3),
            NextEquipped = StubInventoryProbe.EquippedOf((1, 1)),
        };
        var svc = new InventoryService(probe, new SelfGearCache(), new StubLog(), new StubClientState());
        var fires = 0;
        svc.InventoryChanged += () => fires++;

        svc.Refresh();
        probe.NextModules = One(4);
        svc.Refresh();

        Assert.Equal(2, fires);
        Assert.Equal(4, svc.GetModules()!.Modules[0].Parts[0].Value);
    }

    [Fact]
    public void Refresh_EqualContentInANewSnapshot_DoesNotFire()
    {
        var probe = new StubInventoryProbe
        {
            NextModules = One(3),
            NextEquipped = StubInventoryProbe.EquippedOf((1, 1)),
        };
        var svc = new InventoryService(probe, new SelfGearCache(), new StubLog(), new StubClientState());
        var fires = 0;
        svc.InventoryChanged += () => fires++;

        svc.Refresh();
        probe.NextModules = One(3);   // a rebuilt snapshot after an unrelated generation bump
        svc.Refresh();

        Assert.Equal(1, fires);
    }
}
