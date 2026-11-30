using System;
namespace Stellar.Application.Services;

/// <summary>Kill switch of the frozen re-pose (a pose picked while the scene freeze is on shows at once, held): set
/// <see cref="EnvVar"/>=0 for the old behaviour (a plain play, which only shows after the unfreeze, and copies / NPC
/// models get the drawn-speed-0 freeze stage again). Read once per process.</summary>
internal static class FrozenRepose
{
    internal const string EnvVar = "STELLAR_FROZEN_REPOSE";

    internal static readonly bool Enabled = Environment.GetEnvironmentVariable(EnvVar) != "0";
}
