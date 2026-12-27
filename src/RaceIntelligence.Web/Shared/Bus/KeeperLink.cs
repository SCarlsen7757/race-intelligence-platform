using System.Text.Json;
using RaceIntelligence.Live.Contracts.View;
using RaceIntelligence.Web.Shared.Rooms;

namespace RaceIntelligence.Web.Shared.Bus;

/// <summary>The keeper's way to the hubs. It numbers what the keeper sends, and is only used under the lock of the rooms.</summary>
/// <param name="bus">Where it goes.</param>
/// <param name="keeper">The number of this keeper.</param>
public sealed class KeeperLink(ILiveBus bus, long keeper)
{
    private long _number;

    /// <summary>Sends something to every hub.</summary>
    public void Send(KeeperMessage message)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new KeeperEnvelope(keeper, _number + 1, message), LiveViewJson.Default);

        // Counted when there is something to send. Otherwise every hub would look for a message that never was.
        _number++;
        bus.SendToHubs(keeper, bytes);
    }

    /// <summary>Saves the races before anything that is sent after this.</summary>
    public void Save(SavedRaces races) => bus.Save(keeper, races);
}
