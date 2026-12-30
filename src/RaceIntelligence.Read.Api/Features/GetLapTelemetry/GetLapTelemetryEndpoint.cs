using RaceIntelligence.Core.Storage;
using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.Api.Features.GetLapTelemetry;

internal static class GetLapTelemetryEndpoint
{
    internal static void MapGetLapTelemetry(this RouteGroupBuilder group) =>
        group.MapGet("/{id:guid}/telemetry", GetLapTelemetryAsync);

    /// <param name="every">
    /// One part in so many of the samples, for charts about many laps at once. Without it each lap is read as it was
    /// recorded, and then there can only be a few.
    /// </param>
    private static async Task<IResult> GetLapTelemetryAsync(
        Guid id,
        HttpContext context,
        IRecordingReader recordings,
        ITelemetryReader telemetry,
        CancellationToken ct,
        [FromQuery(Name = "lap")] string[]? lap = null,
        string? channels = null,
        int? every = null)
    {
        // Bind all occurrences so repeated keys cannot silently become one CSV value.
        if (!TelemetryQueryParser.TryResolveLaps(lap, out var laps, out var error))
        {
            return ProblemResults.InvalidQuery("lap", error);
        }

        if (every < 1)
        {
            return ProblemResults.InvalidQuery("every", "must be at least 1.");
        }

        if (every is null && laps.Length > TelemetryLimits.MaxLapsPerRequest)
        {
            return TooManyLaps(laps.Length, TelemetryLimits.MaxLapsPerRequest);
        }

        if (!ChannelQuery.TryResolve(telemetry, channels, out var requested, out var unknown))
        {
            return ChannelQuery.Unknown("channels", unknown);
        }

        if (!await recordings.ExistsAsync(id, ct).ConfigureAwait(false))
        {
            return ProblemResults.RecordingNotFound(id);
        }

        return await StoredSamples
            .AnswerAsync(context, telemetry, id, laps, () => ReadAsync(id, telemetry, laps, requested, every, ct), ct)
            .ConfigureAwait(false);
    }

    private static async Task<IResult> ReadAsync(
        Guid id, ITelemetryReader telemetry, int[] laps, List<string> requested, int? every, CancellationToken ct)
    {
        if (every is { } part)
        {
            var some = await telemetry
                .ReadSomeOfLapsAsync(id, laps, requested, part, TelemetryLimits.MaxSamplesOfManyLaps, ct)
                .ConfigureAwait(false);
            return some switch
            {
                LapsNotSampled missing => LapsNotFound(id, missing.LapNumbers),
                TooManySamples many => TooManySamplesToRead(many.SampleCount, TelemetryLimits.MaxSamplesOfManyLaps),
                LapsRead read => Results.Ok(new TelemetryResponse(id, read.Laps)),
            };
        }

        var result = await telemetry
            .ReadLapsAsync(id, laps, requested, TelemetryLimits.MaxSamplesPerLap, ct)
            .ConfigureAwait(false);
        return result switch
        {
            LapsNotSampled missing => LapsNotFound(id, missing.LapNumbers),
            LapTooLarge large => LapTooLargeToRead(large.LapNumber, large.SampleCount, TelemetryLimits.MaxSamplesPerLap),
            LapsRead read => Results.Ok(new TelemetryResponse(id, read.Laps)),
        };
    }

    /// <summary>404: the recording exists but recorded no telemetry for some requested lap.</summary>
    private static IResult LapsNotFound(Guid recordingId, IReadOnlyList<int> lapNumbers) => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Lap not found",
        detail: lapNumbers.Count == 1
            ? $"Recording '{recordingId}' has no telemetry for lap {lapNumbers[0]}."
            : $"Recording '{recordingId}' has no telemetry for laps {string.Join(", ", lapNumbers)}.");

    /// <summary>
    /// 400: the requested lap holds more samples than this endpoint will serve at once.
    /// </summary>
    /// <remarks>
    /// A refusal with the numbers in it, rather than a truncated body that looks like a complete
    /// one. A lap this large means either a very long lap or a sample rate nobody expected, and
    /// silently returning the first N would put a chart on screen that is missing its end with
    /// nothing to say so.
    /// </remarks>
    private static IResult LapTooLargeToRead(int lapNumber, int count, int maximum) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Lap too large to read",
        detail: $"Lap {lapNumber} holds {count} samples; this endpoint serves at most {maximum} for one lap.");

    /// <summary>400: too few of the samples were left out.</summary>
    private static IResult TooManySamplesToRead(int count, int maximum) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Too many samples requested",
        detail: $"That is {count} samples; this endpoint serves at most {maximum} with 'every'. A larger one reads fewer.");

    /// <summary>400: more laps were named than this endpoint will read at once.</summary>
    private static IResult TooManyLaps(int count, int maximum) => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Too many laps requested",
        detail: $"That request names {count} laps; this endpoint reads at most {maximum} at a time.");
}
