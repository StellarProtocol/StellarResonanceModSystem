namespace Stellar.Abstractions.Domain;

/// <summary>Where a summoned player stands (<c>ISummoned.State</c>, framework 2.38.0).</summary>
public enum SummonState
{
    /// <summary>Their look is being fetched and their model built (about half a second to a second).</summary>
    Loading,
    /// <summary>Visible and posable; <c>ISummoned.Model</c> is set.</summary>
    Ready,
    /// <summary>The model could not be made (see <c>ISummoned.FailReason</c>); nothing is left behind. Summon again to retry.</summary>
    Failed,
    /// <summary>Removed — by <c>Release</c>, the plugin, the scene ending, or the plugin unloading.</summary>
    Released,
}

/// <summary>Where a player search stands (<c>ISummonSearch.State</c>).</summary>
public enum SummonSearchState
{
    /// <summary>Waiting for the game server's answer.</summary>
    Searching,
    /// <summary>One or more players matched (<c>ISummonSearch.Matches</c>).</summary>
    Found,
    /// <summary>The server answered with no match.</summary>
    NoneFound,
    /// <summary>The game's search cooldown is running; nothing was sent. <c>ISummonSearch.CooldownSeconds</c> says how long.</summary>
    Cooldown,
    /// <summary>The search could not be sent or the server returned an error.</summary>
    Failed,
}

/// <summary>How <c>ISummons.Summon</c> makes a player. Every option defaults to off / "where you stand".</summary>
public sealed record SummonOptions
{
    /// <summary>The most summons that exist at once (every plugin together).</summary>
    public const int MaxSummons = 20;

    /// <summary>At most one summon of this player for the calling plugin: when this plugin already has a live (loading or
    /// ready) summon of the same player, that handle is returned instead of a new one. Other plugins' summons are never
    /// reused.</summary>
    public bool Unique { get; init; }

    /// <summary>While this summon lives (once ready), the REAL player with the same character id is hidden on your screen —
    /// now if they are nearby, and whenever they walk in later. They show again when the last summon of them that asked for
    /// it ends. Local only; nothing is sent.</summary>
    public bool HideReal { get; init; }

    /// <summary>Ends with the scene, like posing: a cutscene also releases it. Without it a summon survives that and lives
    /// until the plugin releases it. The game's own camera mode keeps the scene and releases no summon. A zone change,
    /// leaving the area, logout or disconnect, and the plugin unloading release every summon either way (the game
    /// rebuilds every model there).</summary>
    public bool SceneBound { get; init; }

    /// <summary>Draw the summon's weapon (2.40.0). Off (the default): the weapon is hidden, as it has been since 2.38.0 — a
    /// posed or dancing copy reads better without it. On: the weapon the player has equipped draws like the rest of the
    /// model, kept that way for the summon's whole life. Fixed at the call. A plugin that must still load on 2.39 must not
    /// set it there (the property doesn't exist on older frameworks).</summary>
    public bool ShowWeapon { get; init; }

    /// <summary>Where the summon stands; null = where the local player stands at the call.</summary>
    public Position3D? At { get; init; }

    /// <summary>Which way the summon faces, degrees (0 = +Z, 90 = +X); null = the local player's facing at the call.</summary>
    public float? Yaw { get; init; }
}

/// <summary>One player a search found (<c>ISummonSearch.Matches</c>). Names are not unique: several players may share one —
/// tell them apart by <see cref="ShowId"/>, class and level.</summary>
/// <param name="CharId">The character id to pass to <c>ISummons.Summon</c>.</param>
/// <param name="ShowId">The UID shown on the player's name card.</param>
/// <param name="Name">Display name.</param>
/// <param name="ProfessionId">The class's profession id (0 = unknown).</param>
/// <param name="ClassName">The class's name in the client's language ("Class &lt;id&gt;" when the game has none).</param>
/// <param name="Level">Character level (0 = unknown).</param>
public sealed record SummonMatch(long CharId, long ShowId, string Name, int ProfessionId, string ClassName, int Level);

/// <summary>The id range of summoned players. A summoned player's <c>ISummoned.Id</c> is a synthetic <see cref="EntityId"/>
/// that no game entity ever has: the low 16 bits are <see cref="TypeMarker"/> (not a game entity type) and bit 62 is set
/// (far above any real character uuid). It works wherever posing takes a person (<c>IPosing.Select</c> and friends); other
/// entity services do not know it.</summary>
public static class SummonIds
{
    /// <summary>The low-16-bit type marker of a summon id.</summary>
    public const int TypeMarker = 0x5EED;

    private const long RangeBit = 1L << 62;
    private const long MaxSerial = (1L << 45) - 1;   // (serial ≤ 2^45) << 16 stays below the range bit

    /// <summary>True when <paramref name="id"/> is a summon id (never a game entity).</summary>
    public static bool IsSummon(EntityId id) => (id.Value & 0xFFFF) == TypeMarker && (id.Value & RangeBit) != 0;

    /// <summary>The summon id for <paramref name="serial"/> (1 and up; wraps past 2^45).</summary>
    public static EntityId FromSerial(long serial) => new(RangeBit | ((((serial - 1) & MaxSerial) + 1) << 16) | TypeMarker);
}
