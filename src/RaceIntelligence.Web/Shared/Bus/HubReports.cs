using RaceIntelligence.Web.Shared.Publishers;
using RaceIntelligence.Web.Shared.Viewers;

namespace RaceIntelligence.Web.Shared.Bus;

/// <summary>
/// Tells the keeper every two seconds which collectors are connected here, and asks it for what is missing in this hub's
/// copy of the races. So whatever gets lost between the two is repaired soon.
/// </summary>
public sealed class HubReports(LiveCollectors collectors, LiveRoomCopies copies, HubLink keeper, TimeProvider timeProvider) : BackgroundService
{
    /// <summary>How often. A hub that has been silent for three times as long is gone.</summary>
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    /// <summary>Reports once before the hub takes its first connection. A hub that is alone has its copy after this.</summary>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        Report();
        return base.StartAsync(cancellationToken);
    }

    /// <summary>Tells the keeper what this hub has, and asks for what it needs.</summary>
    internal void Report()
    {
        collectors.SendList();
        if (copies.Needs is { } question)
        {
            keeper.Send(question);
        }
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            // Asked from here and not where it is found out, because that may be in the middle of something the keeper does.
            // What has just been asked is not asked again at once.
            var next = Task.Delay(Interval, timeProvider, stoppingToken);
            await (copies.Needs is null ? Task.WhenAny(copies.NeedsSomething, next) : next);
            stoppingToken.ThrowIfCancellationRequested();
            Report();
        }
    }
}
