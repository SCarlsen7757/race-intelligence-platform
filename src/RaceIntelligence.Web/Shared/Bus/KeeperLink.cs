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

    /// <summary>Sends something to every hub, after saving the races when they are given.</summary>
    public void Send(KeeperMessage message, SavedRaces? races = null)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new KeeperEnvelope(keeper, _number + 1, message), LiveViewJson.Default);

        // Counted when there is something to send. Otherwise every hub would look for a message that never was.
        _number++;
        bus.SendToHubs(keeper, bytes, races);
    }

    /// <summary>Saves the races.</summary>
    public void Save(SavedRaces races) => bus.Save(keeper, races);
}
