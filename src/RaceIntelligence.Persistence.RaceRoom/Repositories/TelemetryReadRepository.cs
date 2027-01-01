using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class TelemetryReadRepository(RaceRoomDbContext db) : ITelemetryReader
{
    /// <summary>
    /// So many samples that follow each other are read or left out together. At 60 a second it is long enough to work
    /// out an acceleration, and short enough that every corner is still seen on some of the laps.
    /// </summary>
    /// <remarks>
    /// Each lap begins with another run, by the square of its number. Otherwise laps that take equally long would all
    /// miss the same places. With only its number it would still happen, to laps that differ by one run.
    /// </remarks>
    public const int RunLength = 8;

    public IReadOnlyList<string>? ResolveChannelNames(string name) =>
        RaceRoomChannels.ByName.TryGetValue(name, out var channel)
            ? [channel.Name]
            : RaceRoomChannels.ByGroup.GetValueOrDefault(name);

    public bool IsNumber(string channel) =>
        RaceRoomChannels.ByName[channel].StoreType is "real" or "double precision" or "smallint" or "integer" or "bigint";

    public async Task<ReadLapsResult> ReadLapsAsync(
        Guid recordingId,
        IReadOnlyList<int> lapNumbers,
        IReadOnlyList<string> channels,
        int maxSamplesPerLap,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lapNumbers);
        ArgumentNullException.ThrowIfNull(channels);

        await using var snapshot = await BeginSnapshotAsync(ct).ConfigureAwait(false);
        var counts = await CountSamplesAsync(recordingId, lapNumbers, 1, ct).ConfigureAwait(false);
        if (NotSampled(lapNumbers, counts) is { } missing)
        {
            return missing;
        }

        foreach (int lap in lapNumbers)
        {
            if (counts[lap] > maxSamplesPerLap)
            {
                return new LapTooLarge(lap, counts[lap]);
            }
        }

        return await ReadSamplesAsync(snapshot.GetDbTransaction(), recordingId, lapNumbers, counts, channels, 1, ct).ConfigureAwait(false);
    }

    public async Task<ReadSomeOfLapsResult> ReadSomeOfLapsAsync(
        Guid recordingId,
        IReadOnlyList<int> lapNumbers,
        IReadOnlyList<string> channels,
        int every,
        int maxSamples,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(lapNumbers);
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(every);

        await using var snapshot = await BeginSnapshotAsync(ct).ConfigureAwait(false);
        var counts = await CountSamplesAsync(recordingId, lapNumbers, every, ct).ConfigureAwait(false);
        if (NotSampled(lapNumbers, counts) is { } missing)
        {
            return missing;
        }

        int all = counts.Values.Sum();
        return all > maxSamples
            ? new TooManySamples(all)
            : await ReadSamplesAsync(snapshot.GetDbTransaction(), recordingId, lapNumbers, counts, channels, every, ct).ConfigureAwait(false);
    }

    private Task<IDbContextTransaction> BeginSnapshotAsync(CancellationToken ct) =>
        db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);

    /// <summary>How many samples of each lap are read. A lap can be so short that it is none of them.</summary>
    private Task<Dictionary<int, int>> CountSamplesAsync(
        Guid recordingId,
        IReadOnlyList<int> lapNumbers,
        int every,
        CancellationToken ct) =>
        db.TelemetrySamples
            .AsNoTracking()
            .Where(t => t.RecordingId == recordingId && lapNumbers.Contains(t.LapNumber))
            .GroupBy(t => t.LapNumber)
            .Select(g => new { LapNumber = g.Key, Count = g.Count(t => (t.SequenceNumber / RunLength + t.LapNumber * t.LapNumber) % every == 0) })
            .ToDictionaryAsync(row => row.LapNumber, row => row.Count, ct);

    private static LapsNotSampled? NotSampled(IReadOnlyList<int> lapNumbers, Dictionary<int, int> counts)
    {
        int[] missing = [.. lapNumbers.Where(lap => !counts.ContainsKey(lap))];
        return missing.Length > 0 ? new LapsNotSampled(missing) : null;
    }

    /// <param name="transaction">The one that the samples were counted in, so that there are exactly as many.</param>
    /// <param name="recordingId">The recording to read.</param>
    /// <param name="lapNumbers">The laps, in the order they are wanted.</param>
    /// <param name="counts">How many samples are read of each lap.</param>
    /// <param name="channels">What to read.</param>
    /// <param name="every">As it was when they were counted.</param>
    /// <param name="ct">Cancellation token.</param>
    private static async Task<LapsRead> ReadSamplesAsync(
        DbTransaction transaction,
        Guid recordingId,
        IReadOnlyList<int> lapNumbers,
        Dictionary<int, int> counts,
        IReadOnlyList<string> channels,
        int every,
        CancellationToken ct)
    {
        await using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;

        // Column names come from the generated manifest, never from the request. Values are parameters.
        // The order is always the same, also of samples with one number. A page puts channels together that it asked for one
        // after the other.
        var columns = string.Concat(channels.Select(name => $", {RaceRoomChannels.ByName[name].Column}"));
        command.CommandText = $"""
            SELECT lap_number{columns}
            FROM telemetry_samples
            WHERE recording_id = @recording_id AND lap_number = ANY(@lap_numbers)
                AND (sequence_number / @run_length + lap_number * lap_number) % @every = 0
            ORDER BY lap_number, sequence_number, timestamp
            """;
        command.Parameters.Add(Parameter(command, "recording_id", recordingId));
        command.Parameters.Add(Parameter(command, "lap_numbers", lapNumbers.ToArray()));
        command.Parameters.Add(Parameter(command, "run_length", RunLength));
        command.Parameters.Add(Parameter(command, "every", every));

        var values = counts.ToDictionary(lap => lap.Key, _ => new object?[]?[channels.Count]);
        int at = 0;
        int? before = null;
        await using var row = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await row.ReadAsync(ct).ConfigureAwait(false))
        {
            int lap = row.GetInt32(0);
            at = lap == before ? at + 1 : 0;
            before = lap;
            for (int i = 0; i < channels.Count; i++)
            {
                if (!row.IsDBNull(i + 1))
                {
                    (values[lap][i] ??= new object?[counts[lap]])[at] = row.GetValue(i + 1);
                }
            }
        }

        return new LapsRead([.. lapNumbers.Select(lap => new LapSamples(
            lap,
            counts[lap],
            channels.Zip(values[lap])
                .Where(channel => channel.Second is not null)
                .ToDictionary(channel => channel.First, channel => (IReadOnlyList<object?>)channel.Second!, StringComparer.Ordinal)))]);
    }

    public async Task<RecordingTrend> ReadTrendAsync(
        Guid recordingId,
        IReadOnlyList<string> channels,
        IReadOnlyList<string> highest,
        int steps,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(channels);
        ArgumentNullException.ThrowIfNull(highest);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(steps);

        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var command = db.Database.GetDbConnection().CreateCommand();

        // As above, column names come from the generated manifest.
        var maxima = string.Concat(highest.Select((name, i) => $", max({RaceRoomChannels.ByName[name].Column}) AS highest_{i}"));
        var maximaOf = (string from) => string.Concat(highest.Select((_, i) => $", {from}.highest_{i}"));
        var columns = string.Concat(channels.Select(name => $", sample.{RaceRoomChannels.ByName[name].Column}"));
        // The last sample of each step is looked up by the whole primary key. With only its number, or without the limit,
        // the database reads all of the recording again to find them. The time is of that sample, and not the latest of
        // the step, because the clock of a PC can be set back. Two can be stored with the same number, and then both are read,
        // also when the other one is on another lap. Only laps that have the same numbers are looked through for that.
        command.CommandText = $"""
            WITH span AS (
                SELECT min(sequence_number) AS first, max(sequence_number) AS last
                FROM telemetry_samples
                WHERE recording_id = @recording_id
            ),
            step AS (
                SELECT lap_number, min(sequence_number) AS first, max(sequence_number) AS last,
                    (sequence_number - (SELECT first FROM span)) * @steps / (SELECT last - first + 1 FROM span) AS place,
                    (array_agg(timestamp ORDER BY sequence_number DESC, timestamp))[
                        1:cardinality(array_positions(array_agg(sequence_number), max(sequence_number)))] AS taken_at{maxima}
                FROM telemetry_samples
                WHERE recording_id = @recording_id
                GROUP BY lap_number, place
            ),
            taken AS (
                SELECT last AS number, unnest(taken_at) AS at{maximaOf("step")}
                FROM step
                UNION
                SELECT step.last, same.timestamp{maximaOf("other")}
                FROM step
                JOIN step AS other ON other.place = step.place AND other.lap_number <> step.lap_number
                    AND other.first <= step.last AND other.last > step.last
                CROSS JOIN LATERAL (
                    SELECT timestamp FROM telemetry_samples
                    WHERE recording_id = @recording_id AND sequence_number = step.last AND lap_number = other.lap_number
                    OFFSET 0
                ) AS same
            )
            SELECT sample.lap_number{columns}{maximaOf("taken")}
            FROM taken
            CROSS JOIN LATERAL (
                SELECT * FROM telemetry_samples
                WHERE recording_id = @recording_id AND timestamp = taken.at AND sequence_number = taken.number
                LIMIT 1
            ) AS sample
            ORDER BY taken.number, taken.at
            """;
        command.Parameters.Add(Parameter(command, "recording_id", recordingId));
        command.Parameters.Add(Parameter(command, "steps", steps));

        List<int> laps = [];
        string[] names = [.. channels, .. highest];
        var values = names.Select(_ => new List<object?>()).ToArray();
        await using var row = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await row.ReadAsync(ct).ConfigureAwait(false))
        {
            laps.Add(row.GetInt32(0));
            for (int i = 0; i < names.Length; i++)
            {
                values[i].Add(row.IsDBNull(i + 1) ? null : row.GetValue(i + 1));
            }
        }

        return new RecordingTrend(
            laps,
            names.Zip(values)
                .Where(channel => channel.Second.Exists(value => value is not null))
                .ToDictionary(channel => channel.First, channel => (IReadOnlyList<object?>)channel.Second, StringComparer.Ordinal));
    }

    private static DbParameter Parameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        return parameter;
    }

    public async Task<IReadOnlyList<int>> ListSampledLapNumbersAsync(Guid recordingId, CancellationToken ct = default) =>
        await db.TelemetrySamples
            .AsNoTracking()
            .Where(t => t.RecordingId == recordingId)
            .Select(t => t.LapNumber)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(ct)
            .ConfigureAwait(false);
}
