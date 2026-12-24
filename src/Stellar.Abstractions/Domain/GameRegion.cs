namespace Stellar.Abstractions.Domain;

/// <summary>Game-server region a running client belongs to (distinct regional releases with independent servers and ID spaces).</summary>
public enum GameRegion
{
    /// <summary>Not known yet, or a server Stellar does not support. Upload plugins should withhold uploads.</summary>
    Unknown = 0,
    /// <summary>SEA server.</summary>
    Sea = 1,
    /// <summary>Northeast Asia server (Japan and Korea).</summary>
    Jp = 2,
}
