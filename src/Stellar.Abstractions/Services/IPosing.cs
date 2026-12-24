using System;
using System.Collections.Generic;
using Stellar.Abstractions.Domain;

namespace Stellar.Abstractions.Services;

/// <summary>
/// Pose people in the world, like the game's own photo panel — with or without a free camera
/// (<see cref="ICameraOverride"/>): the local player live, other players as a local photo copy (the real player hidden),
/// NPCs as a locally generated model (the real NPC hidden and never changed). Everything is local: copies and generated
/// models send nothing. The copy or model is made on the first control that changes something, never on
/// <see cref="Select"/>. Poses belong to the scene, not the camera: leaving the free camera keeps every pose. The scene
/// ends — and the framework resets every touched person (action, expression, look, facing; copies and models removed,
/// real people shown again) — on a zone change or scene leave, a cutscene, a disconnect and the framework unloading;
/// also on <see cref="ResetAll"/>. The game's own camera mode ends the scene freeze but keeps every pose and copy. A
/// person who leaves is released alone; a plugin's people are released when it unloads.
/// At most the game's own photo-member limit of copies (you plus limit − 1 players) and of NPC models exist at once;
/// beyond it a target reports <see cref="PoseTargetState.Full"/>. While the scene freeze (<see cref="ISceneFreeze"/>) is
/// on, posed copies and models freeze too. Main thread only.
/// </summary>
public interface IPosing : IPosedModels, IExpressionCatalog
{
    /// <summary>True while the player is in the world and the scene has settled (false for about 2 s after a zone change
    /// while the game rebuilds every entity) — the only time people can be posed. Independent of the free camera.</summary>
    bool IsAvailable { get; }

    /// <summary>The people within <paramref name="radius"/> m of the local player: the local player first, then players
    /// and NPCs by distance. Reads the game once per call (allocates) — call it on a user action, not every frame.
    /// Empty while <see cref="IsAvailable"/> is false.</summary>
    /// <param name="radius">Search radius in metres.</param>
    IReadOnlyList<PersonInfo> NearbyPeople(float radius);

    /// <summary>The facial expressions the player has unlocked, in the game's order (every expression, NPC faces included:
    /// <see cref="IExpressionCatalog.AllExpressions"/>). Empty until the player is in the world.</summary>
    IReadOnlyList<ExpressionInfo> Expressions { get; }

    /// <summary>The pose target for <paramref name="person"/> (the same object while it lives), or null when posing is
    /// not available, the entity is not a player or an NPC, or another plugin is posing that person.</summary>
    /// <param name="person">The entity to pose.</param>
    IPoseTarget? Select(EntityId person);

    /// <summary>Where the visible copy or stand-in of <paramref name="person"/> stands — what a camera orbiting them should
    /// centre on while the real person is hidden (and may walk away). False for the local player posed live (true once a
    /// placement made a copy of you, <see cref="IPosePlacement.SetPlacement"/>), for a
    /// person not posed yet or still loading, and once released. No allocation: safe to call every frame.</summary>
    /// <param name="person">The entity selected for posing.</param>
    /// <param name="position">The posed model's world position.</param>
    bool TryGetVisiblePosition(EntityId person, out Position3D position);

    /// <summary>The action (emote / pose) <paramref name="person"/> is doing right now, as the game reports it — the one
    /// they were already doing when selected, or the one held or played on them through <see cref="IPoseTarget"/>. Read
    /// from their posed copy or stand-in when one exists (held or not), else from the person themselves; local only
    /// (nothing is sent). False while posing is not available, when the person is idle, gone or unreadable, and for ~2 s
    /// after a scene change. Compiled reads, no reflection lookup per call: cheap enough for a panel that polls a few
    /// times a second. Reading a person who has no posed copy allocates only the game interop's two small per-call object
    /// wrappers (entity and model lookup).</summary>
    /// <param name="person">The entity to read.</param>
    /// <param name="actionId">The emote/action id (the ids of <see cref="IEmotes.All"/>); 0 when false.</param>
    /// <param name="moment">How far it has played, 0–1 (the held point while held); −1 when false.</param>
    bool TryGetCurrentAction(EntityId person, out int actionId, out float moment);

    /// <summary>Resets every person this plugin touched, now (the free camera, if any, stays on).</summary>
    void ResetAll();

    /// <summary>Raised (main thread) when a target's <see cref="IPoseTarget.State"/> changed: a model finished loading or
    /// failed, a person was reset or released.</summary>
    event Action? Changed;
}

/// <summary>One person being posed. Calls on a <see cref="PoseTargetState.Released"/> target do nothing.</summary>
public interface IPoseTarget : IPosePlacement
{
    /// <summary>Where this target stands.</summary>
    PoseTargetState State { get; }

    /// <summary>Plays an action (any emote id from <see cref="IEmotes.All"/>, unlocked or not — there is no unlock check)
    /// on this person, locally, without telling other players. The game's play-time condition (<c>CheckEmoteCondition</c>,
    /// e.g. not while swimming) still applies and shows its own tip: then <see cref="PoseResult.Refused"/>. An
    /// <see cref="EmoteKind.Npc"/> pose is made for NPC bodies and may look wrong or not move on a player. Makes the
    /// copy / model on first use.</summary>
    /// <param name="actionId">The emote/action id.</param>
    PoseResult PlayAction(int actionId);

    /// <summary>Set: 0–1 holds the current action at that point of its length; −1 lets it play. Get: the held point while
    /// held; while playing, how far it has played (reads the game — call on a user action, not every frame); −1 when
    /// nothing plays. Before <see cref="PlayAction"/>, setting 0–1 holds the action the person was already doing
    /// (<see cref="IPosing.TryGetCurrentAction"/>) at that point without restarting it; ignored when they do none.</summary>
    float Moment { get; set; }

    /// <summary>Shows an expression (an <see cref="ExpressionInfo.Id"/>; 0 clears), locally. With <paramref name="hold"/> it
    /// stays until changed; without, it fades after a few seconds as in the game. Since 2.42.0 any id from
    /// <see cref="IExpressionCatalog.AllExpressions"/> is accepted, unlocked or not; an <see cref="EmoteKind.Npc"/> face is
    /// made for an NPC's head and may look different on a player. An unknown id is ignored.</summary>
    /// <param name="expressionId">Expression id, or 0 for none.</param>
    /// <param name="hold">Keep it until changed.</param>
    void SetExpression(int expressionId, bool hold);

    /// <summary>Sets where the head or the eyes look. <paramref name="locked"/> pins a <see cref="LookMode.Lens"/> target
    /// where the camera is now (the camera can then move away). Lens follows whichever camera renders — the free camera
    /// while one is held, the game's camera otherwise.</summary>
    /// <param name="part">Head or eyes.</param>
    /// <param name="mode">Default, Lens or Free.</param>
    /// <param name="locked">Pin the Lens target.</param>
    void SetLook(LookPart part, LookMode mode, bool locked);

    /// <summary>The <see cref="LookMode.Free"/> point: <paramref name="x"/> right / <paramref name="y"/> up, each −1..1,
    /// around the head as the camera sees it. Remembered in any mode; applied in Free.</summary>
    /// <param name="part">Head or eyes.</param>
    /// <param name="x">−1 (left) … 1 (right).</param>
    /// <param name="y">−1 (down) … 1 (up).</param>
    void Aim(LookPart part, float x, float y);

    /// <summary>Degrees (−180…180) turned from the facing the person had when first posed.</summary>
    float Yaw { get; set; }

    /// <summary>Returns this person to normal now (removes their copy or model — the copy of you too — and shows the real
    /// person); the target stays selected and the next control starts fresh. To undo only the pose and keep the copy, use
    /// <see cref="IPosePlacement.ResetPose"/>.</summary>
    void Reset();
}
