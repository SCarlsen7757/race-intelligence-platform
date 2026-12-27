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

    /// <summary>Sends something to every hub. Only the keeper does.</summary>
    void SendToHubs(ReadOnlyMemory<byte> message);

    /// <summary>Says who gets what is sent to the keeper. It gets one message at a time.</summary>
    void ListenAsKeeper(Action<ReadOnlyMemory<byte>> receive);

    /// <summary>Says who gets what the keeper sends. It gets one message at a time.</summary>
    void ListenAsHub(Action<ReadOnlyMemory<byte>> receive);
}
