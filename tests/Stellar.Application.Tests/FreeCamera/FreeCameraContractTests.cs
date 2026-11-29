using System;
using System.Linq;
using System.Reflection;
using Stellar.Abstractions.Domain;
using Stellar.Abstractions.Services;
using Xunit;

namespace Stellar.Application.Tests.FreeCamera;

// Pins the 2.14.0 plugin surface (spec 2026-10-01-photo-studio-free-camera-design.md § 6): every contract stays within
// the 8-member interface budget and the release reasons plugins switch on keep their names.
public sealed class FreeCameraContractTests
{
    private static int Members(Type t) => ContractMembers.Count(t);

    [Theory]
    [InlineData(typeof(ICameraOverride), 5)]   // + TryProjectToScreen (2.15.0 lamp markers)
    [InlineData(typeof(ICameraControl), 5)]
    [InlineData(typeof(IInputShield), 3)]      // + IsPointerOverGameUi (2.22.0 Photo Studio game UI in the free camera)
    [InlineData(typeof(IInputShieldHandle), 8)]
    [InlineData(typeof(ISceneFreeze), 4)]
    [InlineData(typeof(IEmotes), 5)]          // + All, AllChanged (2.36.0 every pose)
    [InlineData(typeof(ICombatState), 2)]
    [InlineData(typeof(IEntityPicker), 1)]
    public void Contract_member_counts_are_pinned(Type contract, int expected)
    {
        Assert.Equal(expected, Members(contract));
        Assert.True(Members(contract) <= 8, $"{contract.Name} exceeds the 8-member budget");
    }

    [Fact]
    public void Release_reasons_are_stable() => Assert.Equal(
        new[] { "Disposed", "SceneChanged", "Cutscene", "GamePhotoMode", "Disconnected", "PluginUnloaded", "Error" },
        Enum.GetNames(typeof(CameraReleaseReason)));

    [Fact]
    public void Camera_control_and_shield_handle_are_disposable()
    {
        Assert.True(typeof(IDisposable).IsAssignableFrom(typeof(ICameraControl)));
        Assert.True(typeof(IDisposable).IsAssignableFrom(typeof(IInputShieldHandle)));
    }
}
