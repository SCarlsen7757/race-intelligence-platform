using Microsoft.Extensions.Options;
using RaceIntelligence.Web.Shared.Bus;

namespace RaceIntelligence.Web.Shared.Rooms;

/// <summary>
/// Makes this hub the keeper whenever no other one is. Each turn begins with the races that the last keeper saved.
/// </summary>
/// <remarks>
/// While it is the keeper it saves the races every second, and now and then sweeps out those that have ended. That is on a
/// timer and not when somebody asks, because the list has to be right for whoever has had the page open all the time.
/// </remarks>
public sealed class KeeperService(
    IKeeperClaim claim,
    ILiveBus bus,
    IOptions<LiveHubOptions> options,
    IHostApplicationLifetime lifetime,
    TimeProvider timeProvider,
    ILoggerFactory loggers) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    /// <summary>A hub that couldn't renew its claim for this long has lost it.</summary>
    internal static readonly TimeSpan ClaimLasts = TimeSpan.FromSeconds(5);

    private readonly ILogger _logger = loggers.CreateLogger<KeeperService>();

    private Turn? _turn;
    private bool _claimFails;

    /// <summary>Tries once before the hub takes its first connection, so that a hub that is alone has its keeper then.</summary>
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        _turn = await TryBeginAsync();
        await base.StartAsync(cancellationToken);
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // As soon as the hub is told to stop, so that another one goes on while this one still closes its connections.
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, lifetime.ApplicationStopping);
        while (await WaitAsync(stopping.Token))
        {
            _turn ??= await TryBeginAsync();
            if (_turn is not null && !await GoOnAsync(_turn))
            {
                _turn.Keeper.Dispose();
                _turn = null;
            }
        }

        if (_turn is { } last)
        {
            last.Keeper.Dispose();
            try
            {
                await claim.GiveUpAsync(last.Number, last.Rooms.ToSaved());
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "The races could not be handed over. Another hub goes on from what was saved up to a second ago.");
            }
        }
    }

    private async Task<bool> WaitAsync(CancellationToken stopping)
    {
        await Task.Delay(Interval, timeProvider, stopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        return !stopping.IsCancellationRequested;
    }

    private async Task<Turn?> TryBeginAsync()
    {
        var asked = timeProvider.GetTimestamp();
        KeeperTurn? taken;
        try
        {
            taken = await claim.TryTakeAsync();
            _claimFails = false;
        }
        catch (Exception ex)
        {
            if (!_claimFails)
            {
                _logger.LogError(ex, "Nobody can say which hub is the keeper of the races. The live view stands still until somebody can.");
            }

            _claimFails = true;
            return null;
        }

        if (taken is null)
        {
            return null;
        }

        var rooms = Restore(taken);
        _logger.LogInformation("This hub is now the keeper of the races, with number {Keeper}. {Rooms} were saved.", taken.Keeper, rooms.Count);
        var turn = new Turn(taken.Keeper, rooms, new LiveKeeper(rooms, bus, timeProvider, loggers.CreateLogger<LiveKeeper>()))
        {
            RenewedAt = asked,
            SweptAt = asked,
        };

        // Every hub sees that there is another keeper, says who is connected to it and asks for everything.
        turn.Keeper.Sweep();
        return turn;
    }

    private LiveRoomRegistry Restore(KeeperTurn turn)
    {
        var rooms = Create();
        if (turn.SavedRaces is null)
        {
            return rooms;
        }

        try
        {
            rooms.Restore(SavedRaces.FromBytes(turn.SavedRaces));
            return rooms;
        }
        catch (Exception ex)
        {
            // Whatever is wrong with it, it must not keep every hub from being the keeper.
            _logger.LogWarning(ex, "What the last keeper saved can not be read, probably because it was another build. The races begin again.");
            return Create();
        }

        LiveRoomRegistry Create() =>
            new(new KeeperLink(bus, turn.Keeper), options, timeProvider, loggers.CreateLogger<LiveRoomRegistry>());
    }

    /// <summary>What the keeper does every second.</summary>
    /// <returns>False when this hub is no longer the keeper.</returns>
    private async Task<bool> GoOnAsync(Turn turn)
    {
        var asked = timeProvider.GetTimestamp();
        try
        {
            if (!await claim.RenewAsync(turn.Number))
            {
                _logger.LogWarning("Another hub is the keeper of the races now, or this one was silent for too long.");
                return false;
            }

            turn.RenewedAt = asked;
        }
        catch (Exception ex) when (timeProvider.GetElapsedTime(turn.RenewedAt) < ClaimLasts)
        {
            _logger.LogDebug(ex, "The claim could not be renewed. Trying again.");
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The claim could not be renewed for {Seconds} seconds, so this hub is no longer the keeper of the races.", ClaimLasts.TotalSeconds);
            return false;
        }

        try
        {
            turn.Rooms.Save();
            if (timeProvider.GetElapsedTime(turn.SweptAt) >= options.Value.RoomSweepInterval)
            {
                turn.SweptAt = timeProvider.GetTimestamp();
                turn.Keeper.Sweep();
            }
        }
        catch (Exception ex)
        {
            // A race that lingers for a few seconds is better than a keeper that never sweeps again.
            _logger.LogError(ex, "The races could not be saved or swept. Trying again.");
        }

        return true;
    }

    private sealed record Turn(long Number, LiveRoomRegistry Rooms, LiveKeeper Keeper)
    {
        public long RenewedAt { get; set; }

        public long SweptAt { get; set; }
    }
}
