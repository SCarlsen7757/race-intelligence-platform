using RaceIntelligence.Core.Storage;
using RaceIntelligence.Ingest.Api.Shared;
using RaceIntelligence.Ingest.Contracts;
using RaceIntelligence.Ingest.Contracts.Telemetry;

namespace RaceIntelligence.Ingest.Api.Features.UploadTimingBatch;

internal static class UploadTimingBatchEndpoint
{
    internal static void MapUploadTimingBatch(this RouteGroupBuilder group) =>
        group.MapPost("/timing:batch", HandleBatchAsync);

    private static async Task<IResult> HandleBatchAsync(
        Guid id, HttpContext context, ITimingWriter writer, CancellationToken ct)
    {
        var (batch, problem) = await BatchBody.ReadAsync<TimingBatchRequest>(context, ct).ConfigureAwait(false);
        if (batch is null)
        {
            return problem!;
        }

        if (!SchemaVersion.IsSupported(batch.SchemaVersion))
        {
            return ProblemResults.SchemaVersionUnsupported(batch.SchemaVersion);
        }

        if (batch.RecordingId != id)
        {
            return BatchBody.RecordingIdMismatch(id, batch.RecordingId);
        }

        if (FindMissing(batch) is { } missing)
        {
            return BatchBody.Missing(missing);
        }

        var timing = new TimingBatch(batch.Entries, batch.Snapshots, batch.Laps, batch.PitVisits);
        var stored = await writer.WriteAsync(id, timing, ct).ConfigureAwait(false);
        return Results.Ok(new { stored });
    }

    // MessagePack refuses null where a member may not be null, but not inside a list.
    private static string? FindMissing(TimingBatchRequest batch)
    {
        if (batch.Entries.Contains(null!) || batch.Snapshots.Contains(null!))
        {
            return "an entry or a snapshot";
        }

        if (batch.Entries.FirstOrDefault(entry => string.IsNullOrWhiteSpace(entry.SimDriverId)) is { } nobody)
        {
            return $"the driver of entry {nobody.EntryNumber}";
        }

        var known = batch.Entries.Select(entry => (int?)entry.EntryNumber).ToHashSet();
        if (known.Count < batch.Entries.Count)
        {
            return "a number of its own for every entry";
        }

        var named = batch.Snapshots.SelectMany(snapshot => snapshot.Cars).Select(car => car?.EntryNumber)
            .Concat(batch.Laps.Select(lap => lap?.EntryNumber))
            .Concat(batch.PitVisits.Select(visit => visit?.EntryNumber));
        foreach (var number in named)
        {
            if (!known.Contains(number))
            {
                return $"entry {number}";
            }
        }

        return null;
    }
}
