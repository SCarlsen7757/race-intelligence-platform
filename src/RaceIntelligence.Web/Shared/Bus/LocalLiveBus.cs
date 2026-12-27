using System.Collections.Concurrent;
using System.Collections.Immutable;
using RaceIntelligence.Web.Shared.Rooms;

namespace RaceIntelligence.Web.Shared.Bus;

/// <summary>The bus of a hub that is alone, and so is the keeper as well.</summary>
public sealed class LocalLiveBus : ILiveBus
{
    private readonly Line _toKeeper = new();
    private readonly Line _toHubs = new();

    /// <inheritdoc/>
    public void SendToKeeper(ReadOnlyMemory<byte> message) => _toKeeper.Send(message);

    /// <inheritdoc/>
    public void SendToHubs(long keeper, ReadOnlyMemory<byte> message, SavedRaces? races = null) => _toHubs.Send(message);

    /// <inheritdoc/>
    public void Save(long keeper, SavedRaces races)
    {
        // There is nobody who could go on after this hub.
    }

    /// <inheritdoc/>
    public IDisposable ListenAsKeeper(Action<ReadOnlyMemory<byte>> receive) => _toKeeper.Listen(receive);

    /// <inheritdoc/>
    public void ListenAsHub(Action<ReadOnlyMemory<byte>> receive) => _toHubs.Listen(receive);

    /// <summary>
    /// One direction. Whoever sends also delivers, unless somebody is delivering already. That one takes the new message
    /// along, so nobody waits and the order stays.
    /// </summary>
    private sealed class Line
    {
        private readonly ConcurrentQueue<ReadOnlyMemory<byte>> _waiting = new();
        private int _isDelivering;

        private ImmutableArray<Action<ReadOnlyMemory<byte>>> _receivers = [];

        public IDisposable Listen(Action<ReadOnlyMemory<byte>> receive)
        {
            ImmutableInterlocked.Update(ref _receivers, receivers => receivers.Add(receive));
            return new Listener(() => ImmutableInterlocked.Update(ref _receivers, receivers => receivers.Remove(receive)));
        }

        public void Send(ReadOnlyMemory<byte> message)
        {
            _waiting.Enqueue(message);
            while (!_waiting.IsEmpty && Interlocked.Exchange(ref _isDelivering, 1) == 0)
            {
                try
                {
                    while (_waiting.TryDequeue(out var next))
                    {
                        foreach (var receive in _receivers)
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

    private sealed class Listener(Action stop) : IDisposable
    {
        public void Dispose() => stop();
    }
}
