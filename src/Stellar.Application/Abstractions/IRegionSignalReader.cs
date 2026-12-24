namespace Stellar.Application.Abstractions;

/// <summary>
/// Outbound interface — the two raw runtime identity reads region detection decides from. Implemented in
/// Infrastructure (reflection on <c>Panda.Core.GameContext</c> + the shared Lua bridge); kept behind this port so
/// the pure decision logic in <see cref="Services.GameEnvironmentService"/> stays unit-testable.
/// <para>Main-thread only (IL2CPP static read + the Lua stack). Every member is non-throwing.</para>
/// </summary>
internal interface IRegionSignalReader
{
    /// <summary>Raw <c>Panda.Core.GameContext.PublishChannel</c> enum value, or null when the type/getter is not available yet.</summary>
    int? ReadPublishChannel();

    /// <summary>True when the game's Lua state is up (the platform read can only succeed then).</summary>
    bool LuaReady { get; }

    /// <summary>Raw Lua <c>Z.SDKLogin.GetPlatform()</c> value, or null when unavailable. Call only when <see cref="LuaReady"/>.</summary>
    int? ReadPlatform();
}
