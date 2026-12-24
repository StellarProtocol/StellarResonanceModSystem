namespace Stellar.Abstractions.Domain;

/// <summary>A camera pose in world space. Angles follow Unity's convention, in degrees.</summary>
/// <param name="Position">World position of the camera.</param>
/// <param name="Yaw">Heading around world up; 0 looks along +Z, 90 along +X.</param>
/// <param name="Pitch">Up/down angle; positive looks down.</param>
/// <param name="Roll">Roll (Dutch angle); positive tilts clockwise as seen by the player.</param>
/// <param name="Fov">Vertical field of view.</param>
public readonly record struct CameraPose(Position3D Position, float Yaw, float Pitch, float Roll, float Fov);

/// <summary>Where a world point appears on screen (<see cref="Services.ICameraOverride.TryProjectToScreen"/>).</summary>
/// <param name="X">Screen X in pixels, origin left (the same space as <see cref="Services.IEntityPicker.TryPickEntity"/>).</param>
/// <param name="Y">Screen Y in pixels, origin top.</param>
/// <param name="InFront">True when the point is in front of the camera. When false the point is behind it and
/// <paramref name="X"/> / <paramref name="Y"/> mean nothing on screen — draw nothing for it.</param>
public readonly record struct ScreenPoint(float X, float Y, bool InFront);

/// <summary>Why a camera override ended.</summary>
public enum CameraReleaseReason
{
    /// <summary>The holder disposed its control.</summary>
    Disposed,
    /// <summary>A zone change or loading screen.</summary>
    SceneChanged,
    /// <summary>A cutscene started.</summary>
    Cutscene,
    /// <summary>The game's own camera / selfie mode opened. The free camera, the scene freeze and the input shield end; the
    /// scene stays — posed people and copies, lights, summons and per-person hides are kept (unlike the other framework
    /// reasons).</summary>
    GamePhotoMode,
    /// <summary>The player logged out or was disconnected.</summary>
    Disconnected,
    /// <summary>The holding plugin was disabled or unloaded.</summary>
    PluginUnloaded,
    /// <summary>The holder's per-frame code threw, or the scene freeze's watchdog found its pause lost (the framework tick
    /// stalled, or its paused-frame driver was destroyed); the framework released the camera.</summary>
    Error,
}

/// <summary>One emote (pose): an unlocked one as the game's emote wheel lists it (<c>IEmotes.Unlocked</c>), or any body
/// pose in the game's tables (<c>IEmotes.All</c>).</summary>
/// <param name="Id">The game's emote/action id.</param>
/// <param name="Name">Display name in the client's language.</param>
/// <param name="IconPath">Game asset path of the icon (load it with <c>IGameAssets.LoadByPath</c>).</param>
/// <param name="Looping">True for a held (looping) pose, false for a one-shot action.</param>
public sealed record EmoteInfo(int Id, string Name, string IconPath, bool Looping)
{
    /// <summary>Whose pose it is (2.36.0). Init-only, NOT a constructor parameter: a new positional parameter would change
    /// the constructor every compiled plugin calls.</summary>
    public EmoteKind Kind { get; init; } = EmoteKind.Player;
}

/// <summary>Whose pose an <see cref="EmoteInfo"/> is, or whose face an <see cref="ExpressionInfo"/> is (2.42.0).</summary>
public enum EmoteKind
{
    /// <summary>A player emote: a single-person body action or a facial expression of the emote wheel, unlocked or not.</summary>
    Player = 0,
    /// <summary>A photo-partner NPC body action or face (the game offers these only for its photo partners). Made for NPC
    /// bodies: on a player it may look wrong or not play at all.</summary>
    Npc = 1,
}

/// <summary>Outcome of asking the game to play an emote.</summary>
public enum EmoteResult
{
    /// <summary>The game accepted and played it.</summary>
    Played,
    /// <summary>The game's own checks refused it; the game shows its own message.</summary>
    Refused,
    /// <summary>The emote system is not available right now (not in the world yet).</summary>
    Unavailable,
    /// <summary>The call failed unexpectedly (logged).</summary>
    Failed,
}
