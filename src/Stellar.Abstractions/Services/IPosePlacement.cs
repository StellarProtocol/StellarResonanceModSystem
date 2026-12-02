using Stellar.Abstractions.Domain;

namespace Stellar.Abstractions.Services;

/// <summary>
/// Pose-target additions from framework 2.38.0: move a posed person, and undo their pose while keeping their copy. Split
/// out of <see cref="IPoseTarget"/>, which is at the framework's interface-size budget; consumers reach it through the
/// target exactly as if it were declared there. A plugin that uses it needs framework ≥ 2.38.0. Main thread only; calls
/// on a <see cref="PoseTargetState.Released"/> target do nothing.
/// </summary>
public interface IPosePlacement
{
    /// <summary>Undoes this person's pose — action, expression, head and eye look, facing and placement — but keeps their
    /// copy, stand-in, summon or copy of you exactly where it is in the scene (the real person stays hidden). For the
    /// local player posed live, and for a person whose copy is not ready yet (loading, failed, limit reached), it is the
    /// same as <see cref="IPoseTarget.Reset"/>. The target stays selected.</summary>
    void ResetPose();

    /// <summary>Moves this person <paramref name="side"/> m to the right, <paramref name="forward"/> m forward and
    /// <paramref name="height"/> m up from their ANCHOR — where their copy / stand-in / summon stood when it was first
    /// moved (where it appeared) — along the facing they had when first posed (<see cref="IPoseTarget.Yaw"/> turns them,
    /// not the axes). Each value is clamped to ±30 m (a non-number reads as 0); all three 0 = back on the anchor. Makes the
    /// copy / stand-in on first use, like every control. The local player is posed live and never moved: the first
    /// non-zero placement makes a local copy of you (the game's photo copy, as for other players) that takes over your
    /// current action, expression, look and facing, and hides the real you on this screen only (your character stays where
    /// it is for everyone else). Every control on you then drives that copy, until <see cref="IPoseTarget.Reset"/> or a
    /// release removes it and shows you again. The copy of you takes a photo-member slot like another player's copy.
    /// Writes the model only when the value changed — a gizmo may call it every frame while dragging.</summary>
    /// <param name="side">Metres to the right (negative = left) of the anchor.</param>
    /// <param name="forward">Metres forward (negative = back) of the anchor.</param>
    /// <param name="height">Metres up (negative = down) from the anchor.</param>
    /// <returns><see cref="PoseResult.Applied"/>; <see cref="PoseResult.Loading"/> while an NPC stand-in loads (placed
    /// when it arrives); <see cref="PoseResult.Full"/> when the photo-member limit leaves no room for the copy (nothing
    /// moved); <see cref="PoseResult.Unavailable"/> when posing is not available or the copy could not be made.</returns>
    PoseResult SetPlacement(float side, float forward, float height);

    /// <summary>The placement last applied (clamped), <see cref="PosePlacement.None"/> when on the anchor or never moved.</summary>
    PosePlacement Placement { get; }

    /// <summary>True while a local copy stands in for this person and <see cref="IPoseTarget.Reset"/> would remove it: a
    /// player's photo copy, an NPC's stand-in or the copy of you made by <see cref="SetPlacement"/>. False for the local
    /// player posed live, a summon (posed on its own model; released through <c>ISummoned.Release</c>), and before the
    /// copy is ready. Use it to enable a "Remove copy" control.</summary>
    bool IsCopy { get; }
}
