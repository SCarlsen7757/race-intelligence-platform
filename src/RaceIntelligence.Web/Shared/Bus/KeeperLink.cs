using System.Text.Json;
using RaceIntelligence.Live.Contracts.View;

namespace RaceIntelligence.Web.Shared.Bus;

/// <summary>The keeper's way to the hubs. It numbers what the keeper sends, and is only used under the lock of the rooms.</summary>
/// <param name="bus">Where it goes.</param>
/// <param name="keeper">The number of this keeper.</param>
public sealed class KeeperLink(ILiveBus bus, long keeper)
{
    private long _number;

    /// <summary>Sends something to every hub.</summary>
    public void Send(KeeperMessage message) =>
        bus.SendToHubs(JsonSerializer.SerializeToUtf8Bytes(new KeeperEnvelope(keeper, ++_number, message), LiveViewJson.Default));
}
