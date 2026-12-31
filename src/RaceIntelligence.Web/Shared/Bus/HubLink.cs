using MessagePack;
using RaceIntelligence.Live.Contracts.Publish;

namespace RaceIntelligence.Web.Shared.Bus;

/// <summary>This hub's way to the keeper. It numbers what the hub sends.</summary>
public sealed class HubLink(ILiveBus bus)
{
    private readonly Lock _sending = new();
    private long _number;

    /// <summary>Which hub this is. Another one every time that it starts.</summary>
    public Guid HubId { get; } = Guid.NewGuid();

    /// <summary>Sends something to the keeper.</summary>
    /// <returns>The number of the message.</returns>
    public long Send(HubMessage message)
    {
        lock (_sending)
        {
            bus.SendToKeeper(MessagePackSerializer.Serialize(new HubEnvelope(HubId, ++_number, message), LiveMessagePackOptions.Default));
            return _number;
        }
    }
}
