using System.Collections.Generic;
using Stellar.Abstractions.Domain;

namespace Stellar.Abstractions.Services;

/// <summary>
/// Posing additions from framework 2.42.0: every facial expression in the game's tables. Split out of <see cref="IPosing"/>,
/// which is at the framework's interface-size budget; consumers reach it through <c>services.Posing</c> exactly as if it
/// were declared there. A plugin that uses it needs framework ≥ 2.42.0.
/// </summary>
public interface IExpressionCatalog
{
    /// <summary>Every facial expression in the game's emote table, unlocked or not (2.42.0), in id order: the player
    /// expressions (<see cref="EmoteKind.Player"/>), then the faces the game made for its photo-partner NPCs
    /// (<see cref="EmoteKind.Npc"/>, <see cref="ExpressionInfo.Kind"/>). Rows the game hides everywhere are left out. Any of
    /// them works with <see cref="IPoseTarget.SetExpression"/>: there is no unlock check. <see cref="IPosing.Expressions"/>
    /// stays the unlocked list in the game's own order. Empty until the player is in the world; read once, on the first use
    /// that finds it.</summary>
    IReadOnlyList<ExpressionInfo> AllExpressions { get; }
}
