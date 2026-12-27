using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using RaceIntelligence.Web.Shared.Viewers;

namespace RaceIntelligence.Web.Shared;

/// <summary>
/// Whether this hub can show viewers what happens. The keeper sends the list of sessions every few seconds, also when there
/// are none. When it doesn't come, there is no keeper or no Redis.
/// </summary>
public sealed class LiveHubHealth(LiveRoomCopies copies, IOptions<LiveHubOptions> options) : IHealthCheck
{
    /// <inheritdoc/>
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(copies.List is not null && copies.SilentFor < options.Value.RoomSweepInterval * 3
            ? HealthCheckResult.Healthy()
            : new HealthCheckResult(context.Registration.FailureStatus, "Nothing is heard from the keeper of the races."));
}
