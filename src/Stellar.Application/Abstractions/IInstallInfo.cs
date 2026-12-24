namespace Stellar.Application.Abstractions;

/// <summary>
/// Outbound interface — supplies the running game's install directory. Implemented in
/// Infrastructure (BepInEx <c>Paths</c>); kept behind this port so the version parsing in
/// Application stays unit-testable.
/// </summary>
internal interface IInstallInfo
{
    /// <summary>Absolute game root directory (BepInEx <c>Paths.GameRootPath</c>), or null when unavailable.</summary>
    string? GameRootPath { get; }
}
