using System.Collections.Concurrent;

namespace RaceIntelligence.Web.Shared.Bus;

/// <summary>The bus of a hub that is alone, and so is the keeper as well.</summary>
public sealed class LocalLiveBus : ILiveBus
{
    private readonly Line _toKeeper = new();
    private readonly Line _toHubs = new();

    /// <inheritdoc/>
    public void SendToKeeper(ReadOnlyMemory<byte> message) => _toKeeper.Send(message);

    /// <inheritdoc/>
    public void SendToHubs(ReadOnlyMemory<byte> message) => _toHubs.Send(message);

    /// <inheritdoc/>
    public void ListenAsKeeper(Action<ReadOnlyMemory<byte>> receive) => _toKeeper.Receivers.Add(receive);

    /// <inheritdoc/>
    public void ListenAsHub(Action<ReadOnlyMemory<byte>> receive) => _toHubs.Receivers.Add(receive);

    /// <summary>
    /// One direction. Whoever sends also delivers, unless somebody is delivering already. That one takes the new message
    /// along, so nobody waits and the order stays.
    /// </summary>
    private sealed class Line
    {
        private readonly ConcurrentQueue<ReadOnlyMemory<byte>> _waiting = new();
        private int _isDelivering;

        public List<Action<ReadOnlyMemory<byte>>> Receivers { get; } = [];

        public void Send(ReadOnlyMemory<byte> message)
        {
            _waiting.Enqueue(message);
            while (!_waiting.IsEmpty && Interlocked.Exchange(ref _isDelivering, 1) == 0)
            {
                try
                {
                    while (_waiting.TryDequeue(out var next))
                    {
                        foreach (var receive in Receivers)
                        {
                            receive(next);
                        }
                    }
                }
                finally
                {
                    Volatile.Write(ref _isDelivering, 0);
                }
            }
        }
    }
}
