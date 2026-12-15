using Microsoft.AspNetCore.Mvc;
using RaceIntelligence.Persistence.RaceRoom.Repositories;

namespace RaceIntelligence.Read.Api.Endpoints;

/// <summary>Reads stored telemetry for up to eight named laps.</summary>
public static class TelemetryReadEndpoints
{
    /// <summary>
    /// The most samples this endpoint will return for one lap.
    /// </summary>
    /// <remarks>
    /// A generous lap at the collector's fastest rate: roughly ten minutes at 60 Hz. Long enough
    /// that no real lap trips it, small enough that tripping it means something is wrong and should
    /// be said rather than served.
    /// </remarks>
    public const int MaxSamplesPerLap = 36_000;

    /// <summary>
    /// The most laps this endpoint will read in one request.
    /// </summary>
    /// <remarks>
    /// An overlay is two to four laps; this is deliberately roomier than that and still nowhere
    /// near a stint. It exists so "read the session by naming every lap" cannot creep in one lap at
    /// a time.
    /// </remarks>
    public const int MaxLapsPerRequest = 8;

    /// <summary>Maps the telemetry read endpoints. Returns the builder so a host can chain.</summary>
    public static IEndpointRouteBuilder MapTelemetryReadEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/v1/sessions/{id:guid}/telemetry", GetLapTelemetryAsync);
        app.MapGet("/api/v1/sessions/{id:guid}/telemetry/laps", GetSampledLapsAsync);

        return app;
    }

    private static async Task<IResult> GetLapTelemetryAsync(
        Guid id,
        SessionReadRepository sessions,
        TelemetryReadRepository telemetry,
        CancellationToken ct,
        [FromQuery(Name = "lap")] string[]? lap = null,
        string? channels = null)
    {
        // Bind all occurrences so repeated keys cannot silently become one CSV value.
        if (!TelemetryQueryParser.TryResolveLaps(lap, out var laps, out var error))
        {
            return ProblemResults.InvalidQuery("lap", error);
        }

        if (laps.Length > MaxLapsPerRequest)
        {
            return ProblemResults.TooManyLaps(laps.Length, MaxLapsPerRequest);
        }

        // Refused by name, before any query runs. A misspelling that silently returned fewer
        // channels would draw a chart with a line missing and say nothing about why.
        if (!TelemetryQueryParser.TryResolveChannels(channels, out var requested, out var unknown))
        {
            return ProblemResults.InvalidQuery(
                "channels",
                $"names '{unknown}', which is neither a channel nor a channel group.");
        }

        if (!await sessions.ExistsAsync(id, ct).ConfigureAwait(false))
        {
            return ProblemResults.SessionNotFound(id);
        }

        var result = await new TelemetryReadService(telemetry).ReadAsync(id, laps, requested, ct).ConfigureAwait(false);
        return result switch
        {
            TelemetryReadResult.Missing missing => ProblemResults.LapsNotFound(id, missing.Laps),
            TelemetryReadResult.Oversized large => ProblemResults.LapTooLarge(large.Lap, large.Count, MaxSamplesPerLap),
            TelemetryReadResult.Success success => Results.Ok(success.Response),
            _ => throw new InvalidOperationException("Unknown telemetry read result."),
        };
    }

    private static async Task<IResult> GetSampledLapsAsync(
        Guid id,
        SessionReadRepository sessions,
        TelemetryReadRepository telemetry,
        CancellationToken ct)
    {
        if (!await sessions.ExistsAsync(id, ct).ConfigureAwait(false))
        {
            return ProblemResults.SessionNotFound(id);
        }

        // Which laps can actually be charted, which is not the same list as the session's laps —
        // see TelemetryReadRepository.ListSampledLapNumbersAsync for why they diverge.
        var laps = await telemetry.ListSampledLapNumbersAsync(id, ct).ConfigureAwait(false);
        return Results.Ok(laps);
    }
}
