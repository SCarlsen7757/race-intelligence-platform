using RaceIntelligence.Persistence.RaceRoom;
using RaceIntelligence.Persistence.RaceRoom.Repositories;

namespace RaceIntelligence.Ingest.RaceRoom;

/// <summary>
/// Joins the recordings of one race that are still apart, because the service stopped between storing the last lap and
/// looking for the others. It looks at the last day, once, after the service has started.
/// </summary>
internal sealed class MissedJoins(IServiceScopeFactory scopes, TimeProvider time, ILogger<MissedJoins> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await new TimingRepository(scope.ServiceProvider.GetRequiredService<RaceRoomDbContext>())
                .JoinAllAsync(since: time.GetUtcNow().AddDays(-1), stoppingToken);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Could not look for recordings of the same race. They are found again when the service starts next time.");
        }
    }
}
