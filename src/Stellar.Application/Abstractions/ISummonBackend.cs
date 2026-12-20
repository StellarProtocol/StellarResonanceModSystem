using System.Collections.Generic;
using Stellar.Abstractions.Domain;
namespace Stellar.Application.Abstractions;

/// <summary>Where a summon is built: a world position and facing, or null for "where the local player stands / faces";
/// <paramref name="ShowWeapon"/> keeps its weapon drawn (2.40.0 <c>SummonOptions.ShowWeapon</c>).</summary>
internal readonly record struct SummonPlace(Position3D? At, float? Yaw, bool ShowWeapon = false);

/// <summary>How far a summon build got (<see cref="ISummonBuild.Poll"/>).</summary>
internal enum SummonBuildStatus
{
    /// <summary>Still fetching the look or loading the model.</summary>
    Pending,
    /// <summary>The model is visible and posable.</summary>
    Ready,
    /// <summary>Gave up (<see cref="ISummonBuild.FailReason"/>); everything it made is already recycled.</summary>
    Failed,
}

/// <summary>A built summon's model: what posing, the visibility re-assert and the plugin's calls use. Split from
/// <see cref="ISummonBuild"/> (the interface-size budget, STELLAR0005). Every call is a no-op before ready / once recycled.</summary>
internal interface ISummonModel
{
    /// <summary>The game's <c>ZModel</c> while ready; null otherwise.</summary>
    object? Model { get; }

    /// <summary>1 = male, 2 = female (the face ids posing picks); 1 until the look arrived.</summary>
    int Gender { get; }

    /// <summary>The visibility pass (layer + render masks, weapon hidden): the game puts render state back on streaming and
    /// attr refreshes, so it is re-asserted on a slow timer while the summon lives. Bound delegates, no allocation.</summary>
    void Reassert();

    /// <summary>Plays the body type's game base idle on the body layer; false when not ready or the clip is not loaded.</summary>
    bool PlayIdle();

    /// <summary>Places the model.</summary>
    void MoveTo(Position3D at, float yaw);

    /// <summary>The player's portrait texture once their look arrived (throttled resolution; null while loading / none).</summary>
    object? Portrait(out UvRect uv);
}

/// <summary>One summon being built and then kept: fetch the look → helper model → ECS clone → ready. Main thread.</summary>
internal interface ISummonBuild : ISummonModel
{
    /// <summary>Advances the chain (each wait has its own timeout); called on the framework tick only while
    /// <see cref="SummonBuildStatus.Pending"/>. Never throws.</summary>
    SummonBuildStatus Poll();

    /// <summary>The player's name from their look; empty until it arrived.</summary>
    string Name { get; }

    /// <summary>Why it failed; null otherwise.</summary>
    string? FailReason { get; }

    /// <summary>Removes everything made (also a look still in flight: its model is recycled when it arrives). Idempotent;
    /// never throws.</summary>
    void Recycle();
}

/// <summary>One player search on the game side. Main thread.</summary>
internal interface ISummonSearchJob
{
    /// <summary>Reads the parked answer (≤ the framework tick, only while searching); Searching until it is there.</summary>
    SummonSearchState Poll();

    /// <summary>The matches once found.</summary>
    IReadOnlyList<SummonMatch> Matches { get; }

    /// <summary>The game's search cooldown in seconds: its length on an answer, the time left on a cooldown refusal.</summary>
    float Cooldown { get; }

    /// <summary>A match's portrait texture (throttled resolution; null while loading).</summary>
    object? Portrait(int index, out UvRect uv);
}

/// <summary>Game side of <c>ISummons</c>. Main thread.</summary>
internal interface ISummonBackend
{
    /// <summary>The game's Lua VM can take requests.</summary>
    bool Ready { get; }

    /// <summary>Starts a search; null when it could not be sent.</summary>
    ISummonSearchJob? StartSearch(string text);

    /// <summary>Starts building a summon of <paramref name="charId"/>; null when it could not start.</summary>
    ISummonBuild? StartBuild(long charId, SummonPlace place);
}

/// <summary>What posing needs to pose a summon directly on its model (<c>GamePosingBackend</c>).</summary>
internal sealed record SummonPoseInfo(object Model, int Gender);

/// <summary>The summons as posing targets: a ready summon's model by its synthetic id. Implemented by the summon service.</summary>
internal interface ISummonPoseSource
{
    /// <summary>The ready summon <paramref name="id"/>'s model and gender; null when it is not a ready summon.</summary>
    SummonPoseInfo? PoseInfo(long id);
}
