using RaceIntelligence.Web.Shared.Rooms;

namespace RaceIntelligence.Web.Shared.Bus;

/// <summary>
/// Carries messages between the hubs, which have the connections, and the keeper, which has the races.
/// </summary>
/// <remarks>
/// It only sees bytes, also when both are in one program, so that nothing works there that doesn't between two. A message
/// can get lost, but the ones that arrive are in order. Whoever sends doesn't wait, because it may be a collector's
/// receive loop.
/// </remarks>
public interface ILiveBus
{
    /// <summary>Sends something to the keeper.</summary>
    void SendToKeeper(ReadOnlyMemory<byte> message);

    /// <summary>Sends something to every hub, unless there is another keeper by now.</summary>
    /// <param name="keeper">The number of the keeper that sends it.</param>
    /// <param name="message">What it says.</param>
    /// <param name="races">
    /// The races as they are with it. They are saved first, and the message only arrives when they have been. So whatever a hub
    /// hears of, the next keeper knows too.
    /// </param>
    void SendToHubs(long keeper, ReadOnlyMemory<byte> message, SavedRaces? races = null);

    /// <summary>Saves the races for the next keeper, unless there is another one by now.</summary>
    void Save(long keeper, SavedRaces races);

    /// <summary>Says who gets what is sent to the keeper, until the answer is disposed. It gets one message at a time.</summary>
    IDisposable ListenAsKeeper(Action<ReadOnlyMemory<byte>> receive);

    /// <summary>Says who gets what the keeper sends. It gets one message at a time.</summary>
    void ListenAsHub(Action<ReadOnlyMemory<byte>> receive);
}
