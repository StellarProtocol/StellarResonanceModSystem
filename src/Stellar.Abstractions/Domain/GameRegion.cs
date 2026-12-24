namespace Stellar.Abstractions.Domain;

/// <summary>
/// Game-server region a running client belongs to (distinct regional releases with independent servers and ID
/// spaces). Detected from the running build's own identity (<c>Panda.Core.GameContext.PublishChannel</c>,
/// cross-checked against Lua <c>Z.SDKLogin.GetPlatform()</c>). Values are append-only: never renumber.
/// </summary>
public enum GameRegion
{
    /// <summary>Not detected yet, no signal readable, the two signals disagree, or a non-public channel. Upload plugins should withhold uploads.</summary>
    Unknown = 0,
    /// <summary>SEA release (HaoPlaySEA: publish channel 4 / platform 6; StarLauncher and Steam builds alike).</summary>
    Sea = 1,
    /// <summary>Japan release (HaoPlayNEA / XD: publish channel 3 / platform 5).</summary>
    Jp = 2,
    /// <summary>Global release (APJ: publish channel 5 / platform 4).</summary>
    Global = 3,
    /// <summary>China release (Tencent: publish channel 1 / platform 1). Values inferred from the game's enum names, not seen live.</summary>
    Cn = 4,
    /// <summary>Taiwan release (HaoPlay: publish channel 2 / platform 3). Values inferred from the game's enum names, not seen live.</summary>
    Tw = 5,
}
