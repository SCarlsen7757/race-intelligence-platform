using System.Threading.Channels;
using RaceIntelligence.Web.Shared.Rooms;
using StackExchange.Redis;

namespace RaceIntelligence.Web.Shared.Bus;

/// <summary>The bus between several hubs, over Redis.</summary>
/// <remarks>
/// <para>
/// All that the keeper sends goes through one channel, so every hub gets it in its order. What it saves goes the same way,
/// and so is there before the hubs hear of it. A script takes both only while the keeper has the claim, so one that was
/// frozen and wakes up changes nothing.
/// </para>
/// <para>
/// Nobody waits for Redis. While it is away, everything is thrown away. The hubs and the keeper see that something is
/// missing when it is back, and send all they have again.
/// </para>
/// </remarks>
public sealed class RedisLiveBus : ILiveBus, IAsyncDisposable
{
    /// <summary>What may wait to be sent. It is only much when Redis has stopped answering, and then it is thrown away.</summary>
    private const int MostWaiting = 5000;

    /// <summary>What is sent at once at most, so that Redis has time for others in between.</summary>
    private const int MostAtOnce = 200;

    private const string SendAsKeeper = """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 0 end
        for i = 4, #ARGV, 2 do
            if ARGV[i] == 'save' then
                redis.call('SET', KEYS[2], ARGV[i + 1], 'EX', ARGV[3])
            else
                redis.call('PUBLISH', ARGV[2], ARGV[i + 1])
            end
        end
        return 1
        """;

    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisLiveBus> _logger;

    private readonly Channel<ReadOnlyMemory<byte>> _toKeeper = CreateWaiting<ReadOnlyMemory<byte>>();
    private readonly Channel<FromKeeper> _toHubs = CreateWaiting<FromKeeper>();
    private readonly Task _sending;

    /// <summary>What was saved last, and by whom. The same is not saved again.</summary>
    private (long Keeper, byte[] Races)? _saved;
    private int _fails;

    /// <summary>Begins to send.</summary>
    public RedisLiveBus(IConnectionMultiplexer redis, ILogger<RedisLiveBus> logger)
    {
        _redis = redis;
        _logger = logger;
        _sending = Task.WhenAll(SendAllAsync(_toKeeper.Reader, SendToKeeperAsync), SendAllAsync(_toHubs.Reader, SendToHubsAsync));
    }

    /// <inheritdoc/>
    public void SendToKeeper(ReadOnlyMemory<byte> message) => _toKeeper.Writer.TryWrite(message);

    /// <inheritdoc/>
    public void SendToHubs(long keeper, ReadOnlyMemory<byte> message) => _toHubs.Writer.TryWrite(new FromKeeper(keeper, message, null));

    /// <inheritdoc/>
    public void Save(long keeper, SavedRaces races) => _toHubs.Writer.TryWrite(new FromKeeper(keeper, default, races));

    /// <inheritdoc/>
    public IDisposable ListenAsKeeper(Action<ReadOnlyMemory<byte>> receive) => Listen(LiveRedis.ToKeeper, receive);

    /// <inheritdoc/>
    public void ListenAsHub(Action<ReadOnlyMemory<byte>> receive) => Listen(LiveRedis.ToHubs, receive);

    /// <summary>Stops sending. What still waits is not sent.</summary>
    public async ValueTask DisposeAsync()
    {
        _toKeeper.Writer.TryComplete();
        _toHubs.Writer.TryComplete();
        await _sending;
    }

    private Listener Listen(RedisChannel channel, Action<ReadOnlyMemory<byte>> receive)
    {
        // Doesn't wait for Redis, and goes on listening by itself when that comes or comes back.
        var messages = _redis.GetSubscriber().Subscribe(channel, CommandFlags.FireAndForget);
        messages.OnMessage(message => receive(message.Message));
        return new Listener(messages);
    }

    private async Task SendAllAsync<T>(ChannelReader<T> waiting, Func<IReadOnlyList<T>, Task> sendAsync)
    {
        var batch = new List<T>();
        while (await waiting.WaitToReadAsync().ConfigureAwait(false))
        {
            batch.Clear();
            while (batch.Count < MostAtOnce && waiting.TryRead(out var next))
            {
                batch.Add(next);
            }

            try
            {
                await sendAsync(batch).ConfigureAwait(false);
                if (Interlocked.Exchange(ref _fails, 0) == 1)
                {
                    _logger.LogInformation("Redis is back, and the live view goes on.");
                }
            }
            catch (Exception ex)
            {
                if (Interlocked.Exchange(ref _fails, 1) == 0)
                {
                    _logger.LogError(ex, "Redis doesn't answer. The live view stands still until it does.");
                }

                // Too old by now.
                while (waiting.TryRead(out _))
                {
                }
            }
        }
    }

    private Task SendToKeeperAsync(IReadOnlyList<ReadOnlyMemory<byte>> messages)
    {
        var redis = _redis.GetDatabase();
        return Task.WhenAll(messages.Select(message => redis.PublishAsync(LiveRedis.ToKeeper, message)));
    }

    private async Task SendToHubsAsync(IReadOnlyList<FromKeeper> all)
    {
        // Rarely more than one, when this hub has just become the keeper again.
        foreach (var ofOne in all.GroupBy(item => item.Keeper))
        {
            await SendToHubsAsync(ofOne.Key, ofOne).ConfigureAwait(false);
        }
    }

    private async Task SendToHubsAsync(long keeper, IEnumerable<FromKeeper> items)
    {
        List<RedisValue> values = [keeper, (string)LiveRedis.ToHubs!, (long)LiveRedis.RacesLast.TotalSeconds];
        var saved = _saved;
        foreach (var (_, message, races) in items)
        {
            if (races is null)
            {
                values.AddRange(["send", message]);
                continue;
            }

            var bytes = races.ToBytes();
            if (saved?.Keeper != keeper || !bytes.AsSpan().SequenceEqual(saved.Value.Races))
            {
                values.AddRange(["save", bytes]);
                saved = (keeper, bytes);
            }
        }

        // Nothing else than what is saved already.
        if (values.Count == 3)
        {
            return;
        }

        var isKeeper = (bool)await _redis.GetDatabase()
            .ScriptEvaluateAsync(SendAsKeeper, [LiveRedis.KeeperKey, LiveRedis.RacesKey], [.. values])
            .ConfigureAwait(false);
        if (isKeeper)
        {
            _saved = saved;
        }
    }

    private static Channel<T> CreateWaiting<T>() => Channel.CreateBounded<T>(new BoundedChannelOptions(MostWaiting) { SingleReader = true });

    /// <summary>A message for the hubs, or races to save.</summary>
    private readonly record struct FromKeeper(long Keeper, ReadOnlyMemory<byte> Message, SavedRaces? Races);

    private sealed class Listener(ChannelMessageQueue messages) : IDisposable
    {
        public void Dispose() => messages.Unsubscribe(CommandFlags.FireAndForget);
    }
}
