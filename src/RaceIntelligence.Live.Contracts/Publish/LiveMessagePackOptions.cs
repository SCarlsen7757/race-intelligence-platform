using MessagePack;

namespace RaceIntelligence.Live.Contracts.Publish;

/// <summary>
/// The single <see cref="MessagePackSerializerOptions"/> instance every producer and consumer of
/// the live publishing wire format must use.
/// </summary>
/// <remarks>MessagePack 4 applies nesting and buffering limits by default.</remarks>
public static class LiveMessagePackOptions
{
    /// <summary>The shared serializer options for <see cref="LivePublisherMessage"/> and its members.</summary>
    public static readonly MessagePackSerializerOptions Default =
        MessagePackSerializerOptions.Default;
}
