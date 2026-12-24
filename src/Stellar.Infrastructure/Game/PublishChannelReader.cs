using System;
using System.Globalization;
using System.Reflection;
using Stellar.Application.Abstractions;

namespace Stellar.Infrastructure.Game;

/// <summary><see cref="IPublishChannelSource"/> over the static enum property <c>Panda.Core.GameContext.PublishChannel</c>
/// (interop assembly <c>Panda.AOT.Context</c>). Never throws.</summary>
internal sealed class PublishChannelReader : IPublishChannelSource
{
    private const string TypeName = "Panda.Core.GameContext";
    private const string QualifiedTypeName = TypeName + ", Panda.AOT.Context";   // loads the interop assembly if nothing has yet
    private const string PropertyName = "PublishChannel";

    private readonly IGameTypeRegistry _types;

    public PublishChannelReader(IGameTypeRegistry types) => _types = types;

    public int? Read()
    {
        try
        {
            var type = _types.FindType(TypeName) ?? Type.GetType(QualifiedTypeName, throwOnError: false);
            var value = type?.GetProperty(PropertyName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                ?.GetValue(null);
            return value is null ? null : Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
