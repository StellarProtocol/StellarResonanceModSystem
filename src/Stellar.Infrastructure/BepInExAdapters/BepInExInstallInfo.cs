using System;
using Stellar.Application.Abstractions;

namespace Stellar.Infrastructure.BepInExAdapters;

/// <summary>
/// <see cref="IInstallInfo"/> over BepInEx's <c>Paths</c>. Read once at construction; a failure
/// yields null (game version "unknown") instead of throwing during boot.
/// </summary>
internal sealed class BepInExInstallInfo : IInstallInfo
{
    public string? GameRootPath { get; }

    public BepInExInstallInfo()
    {
        GameRootPath = TryGet(static () => BepInEx.Paths.GameRootPath);
    }

    private static string? TryGet(Func<string?> read)
    {
        try { return read(); }
        catch { return null; }
    }
}
