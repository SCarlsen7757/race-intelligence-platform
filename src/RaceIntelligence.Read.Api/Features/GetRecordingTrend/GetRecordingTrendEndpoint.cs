using RaceIntelligence.Core.Storage;
using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.Api.Features.GetRecordingTrend;

internal static class GetRecordingTrendEndpoint
{
    /// <summary>More than a chart has pixels for, and few enough that the longest race is one small answer.</summary>
    private const int Steps = 2_000;

    internal static void MapGetRecordingTrend(this RouteGroupBuilder group) =>
        group.MapGet("/{id:guid}/telemetry/trend", GetRecordingTrendAsync);

    /// <param name="channels">These are read once in every step.</param>
    /// <param name="highest">For these it is the highest of the whole step, for what comes and goes quickly.</param>
    private static async Task<IResult> GetRecordingTrendAsync(
        Guid id,
        HttpContext context,
        IRecordingReader recordings,
        ITelemetryReader telemetry,
        CancellationToken ct,
        string? channels = null,
        string? highest = null)
    {
        if (!ChannelQuery.TryResolve(telemetry, channels, out var sampled, out var unknown))
        {
            return ChannelQuery.Unknown("channels", unknown);
        }

        if (!ChannelQuery.TryResolve(telemetry, highest, out var highestOf, out unknown))
        {
            return ChannelQuery.Unknown("highest", unknown);
        }

        if (highestOf.Find(name => !telemetry.IsNumber(name)) is { } unordered)
        {
            return ProblemResults.InvalidQuery("highest", $"names '{unordered}', which is not a number.");
        }

        if (highestOf.Find(sampled.Contains) is { } twice)
        {
            return ProblemResults.InvalidQuery("highest", $"names '{twice}', which is also one of the 'channels'.");
        }

        if (!await recordings.ExistsAsync(id, ct).ConfigureAwait(false))
        {
            return ProblemResults.RecordingNotFound(id);
        }

        return await StoredSamples
            .AnswerAsync(
                context,
                telemetry,
                id,
                laps: null,
                async () => Results.Ok(await telemetry.ReadTrendAsync(id, sampled, highestOf, Steps, ct).ConfigureAwait(false)),
                ct)
            .ConfigureAwait(false);
    }
}
