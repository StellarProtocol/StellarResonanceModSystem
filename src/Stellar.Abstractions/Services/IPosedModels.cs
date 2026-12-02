using Stellar.Abstractions.Domain;

namespace Stellar.Abstractions.Services;

/// <summary>
/// Posing additions from framework 2.38.0: the game model a posed person is seen as. Split out of <see cref="IPosing"/>,
/// which is at the framework's interface-size budget; consumers reach it through <c>services.Posing</c> exactly as if it
/// were declared there. A plugin that uses it needs framework ≥ 2.38.0 (one that must still load on an older framework
/// binds it by reflection behind a version check).
/// </summary>
public interface IPosedModels
{
    /// <summary>The game model <paramref name="person"/> is seen as while posed: their photo copy (another player) or
    /// generated stand-in (NPC) — the game's <c>ZModel</c>, as the interop object — for a plugin that drives that model
    /// itself (e.g. lays its own animation clip on it). For the local player: the copy of you once a placement made one
    /// (<see cref="IPosePlacement.SetPlacement"/>, 2.38.0), else null (posed live: use their own entity's model). Null for a person not selected or not posed yet, while an NPC model is still loading, once the copy is closed
    /// or released, and while posing is not available. The returned model belongs to the framework: never destroy it,
    /// and do not keep it past <see cref="IPosing.Changed"/> (a reset or release removes it). No game read and no
    /// allocation. Main thread only. The object is the game's own type and may change between game builds.</summary>
    /// <param name="person">The entity selected for posing.</param>
    object? PosedModel(EntityId person);
}
