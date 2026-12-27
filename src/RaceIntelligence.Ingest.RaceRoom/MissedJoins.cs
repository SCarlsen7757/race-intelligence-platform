using RaceIntelligence.Persistence.RaceRoom.Repositories;

namespace RaceIntelligence.Ingest.RaceRoom;

/// <summary>
/// Joins the recordings of one race that are still apart, because something went wrong between storing the last lap and
/// looking for the others. It looks at the last day, when the service starts and then every hour.
/// </summary>
internal sealed class MissedJoins(IServiceScopeFactory scopes, TimeProvider timeProvider, ILogger<MissedJoins> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var hourly = new PeriodicTimer(TimeSpan.FromHours(1), timeProvider);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await ActivatorUtilities.CreateInstance<TimingRepository>(scope.ServiceProvider)
                    .JoinAllAsync(since: timeProvider.GetUtcNow().AddDays(-1), stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Could not look for recordings of the same race. The next try is in an hour.");
            }
        }
        while (await hourly.WaitForNextTickAsync(stoppingToken));
    }
}
