using RaceIntelligence.Web.Shared.Bus;

namespace RaceIntelligence.Web.Tests.Support;

/// <summary>
/// A bus between a keeper and several hubs that delivers when it is told to, and on which messages can be lost, or come a
/// second time when newer ones have arrived already.
/// </summary>
public sealed class TestLiveBus : ILiveBus
{
    private readonly Line _toKeeper = new();
    private readonly List<Line> _toHubs = [];

    /// <summary>What happens to each message on its way. Everything arrives when it is null.</summary>
    public Func<Fate>? Fates { get; set; }

    /// <summary>Called after each message to a hub, for what somebody does between two of them.</summary>
    public Action? Between { get; set; }

    /// <summary>How many messages the keeper has sent.</summary>
    public int SentToHubs { get; private set; }

    public void SendToKeeper(ReadOnlyMemory<byte> message) => _toKeeper.Send(message, Fates);

    public void SendToHubs(ReadOnlyMemory<byte> message)
    {
        SentToHubs++;
        foreach (var hub in _toHubs)
        {
            hub.Send(message, Fates);
        }
    }

    public void ListenAsKeeper(Action<ReadOnlyMemory<byte>> receive) => _toKeeper.Receive = receive;

    public void ListenAsHub(Action<ReadOnlyMemory<byte>> receive) => _toHubs.Add(new Line
    {
        Receive = message =>
        {
            receive(message);
            Between?.Invoke();
        },
    });

    /// <summary>Delivers until nothing is on its way.</summary>
    public void Deliver()
    {
        while (_toKeeper.Deliver() | _toHubs.Count(hub => hub.Deliver()) > 0)
        {
        }
    }

    /// <summary>Delivers what is on its way to the keeper. What it answers stays on its way.</summary>
    public void DeliverToKeeper() => _toKeeper.Deliver();

    /// <summary>What arrived twice comes again, after everything newer.</summary>
    public void DeliverLate()
    {
        foreach (var line in (Line[])[_toKeeper, .. _toHubs])
        {
            line.DeliverLate();
        }

        Deliver();
    }

    public enum Fate
    {
        Arrives,
        GetsLost,
        ComesTwice,
        ComesAgainLate,
    }

    private sealed class Line
    {
        private readonly Queue<ReadOnlyMemory<byte>> _waiting = new();
        private readonly List<ReadOnlyMemory<byte>> _late = [];

        public Action<ReadOnlyMemory<byte>> Receive { get; set; } = _ => { };

        public void Send(ReadOnlyMemory<byte> message, Func<Fate>? fates)
        {
            var fate = fates?.Invoke() ?? Fate.Arrives;
            if (fate is Fate.GetsLost)
            {
                return;
            }

            _waiting.Enqueue(message);
            if (fate is Fate.ComesTwice)
            {
                _waiting.Enqueue(message);
            }
            else if (fate is Fate.ComesAgainLate)
            {
                _late.Add(message);
            }
        }

        public bool Deliver()
        {
            var any = false;
            while (_waiting.TryDequeue(out var message))
            {
                any = true;
                Receive(message);
            }

            return any;
        }

        public void DeliverLate()
        {
            foreach (var message in _late.ToArray())
            {
                Receive(message);
            }

            _late.Clear();
        }
    }
}
