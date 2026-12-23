using Microsoft.AspNetCore.Mvc;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Repositories;
using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.Api.Features.GetLapTelemetry;

internal static class GetLapTelemetryEndpoint
{
    internal static void MapGetLapTelemetry(this RouteGroupBuilder group) =>
        group.MapGet("/{id:guid}/telemetry", GetLapTelemetryAsync);

    private static async Task<IResult> GetLapTelemetryAsync(
        Guid id,
        ISessionReader sessions,
        ITelemetryReader telemetry,
        CancellationToken ct,
        [FromQuery(Name = "lap")] string[]? lap = null,
        string? channels = null)
    {
        // Bind all occurrences so repeated keys cannot silently become one CSV value.
        if (!TelemetryQueryParser.TryResolveLaps(lap, out var laps, out var error))
        {
            return ProblemResults.InvalidQuery("lap", error);
        }

        if (laps.Length > TelemetryLimits.MaxLapsPerRequest)
        {
            return TooManyLaps(laps.Length, TelemetryLimits.MaxLapsPerRequest);
        }

        // Refused by name, before any query runs. A misspelling that silently returned fewer
        // channels would draw a chart with a line missing and say nothing about why.
        if (!TelemetryQueryParser.TryResolveChannels(telemetry, channels, out var requested, out var unknown))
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
            TelemetryReadResult.Missing missing => LapsNotFound(id, missing.Laps),
            TelemetryReadResult.Oversized large => LapTooLarge(large.Lap, large.Count, TelemetryLimits.MaxSamplesPerLap),
            TelemetryReadResult.Success success => Results.Ok(success.Response),
        };
    }

    /// <summary>404: the session exists but recorded no telemetry for some requested lap.</summary>
    private static IResult LapsNotFound(Guid sessionId, IReadOnlyList<int> lapNumbers) => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Lap not found",
        detail: lapNumbers.Count == 1
            ? $"Session '{sessionId}' has no telemetry for lap {lapNumbers[0]}."
            : $"Session '{sessionId}' has no telemetry for laps {string.Join(", ", lapNumbers)}.");

    /// <summary>
    /// 400: the requested lap holds more samples than this endpoint will serve at once.
    /// </summary>
    /// <remarks>
    /// A refusal with the numbers in it, rather than a truncated body that looks like a complete
    /// one. A lap this large means either a very long lap or a sample rate nobody expected, and
    /// silently returning the first N would put a chart on screen that is missing its end with
    /// nothing to say so.
    /// </remarks>
    private static IResult LapTooLarge(int lapNumber, int count, int maximum) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Lap too large to read",
        detail: $"Lap {lapNumber} holds {count} samples; this endpoint serves at most {maximum} for one lap.");

    /// <summary>400: more laps were named than this endpoint will read at once.</summary>
    private static IResult TooManyLaps(int count, int maximum) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Too many laps requested",
        detail: $"That request names {count} laps; this endpoint reads at most {maximum} at a time.");
}
