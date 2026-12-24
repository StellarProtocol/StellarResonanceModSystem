namespace Stellar.Application.Abstractions;

/// <summary>
/// Outbound interface — reads the game's own <c>GameContext.PublishChannel</c>, the only authoritative statement of
/// which regional server a client belongs to. Main thread only.
/// </summary>
internal interface IPublishChannelSource
{
    /// <summary>The raw channel number, or null when it cannot be read (type missing, getter threw).</summary>
    int? Read();
}
