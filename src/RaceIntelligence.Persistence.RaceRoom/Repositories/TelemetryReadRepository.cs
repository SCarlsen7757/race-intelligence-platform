using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

public sealed class TelemetryReadRepository(RaceRoomDbContext db) : ITelemetryReader
{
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

        await using var snapshot = await db.Database
            .BeginTransactionAsync(IsolationLevel.RepeatableRead, ct)
            .ConfigureAwait(false);

        var laps = lapNumbers.ToArray();
        var counts = await db.TelemetrySamples
            .AsNoTracking()
            .Where(t => t.RecordingId == recordingId && laps.Contains(t.LapNumber))
            .GroupBy(t => t.LapNumber)
            .Select(g => new { LapNumber = g.Key, Count = g.Count() })
            .ToDictionaryAsync(row => row.LapNumber, row => row.Count, ct)
            .ConfigureAwait(false);

        int[] missing = [.. laps.Where(lap => !counts.ContainsKey(lap))];
        if (missing.Length > 0)
        {
            return new LapsNotSampled(missing);
        }

        foreach (int lap in laps)
        {
            if (counts[lap] > maxSamplesPerLap)
            {
                return new LapTooLarge(lap, counts[lap]);
            }
        }

        var samples = await ReadSamplesAsync(snapshot.GetDbTransaction(), recordingId, counts, channels, ct).ConfigureAwait(false);
        await snapshot.CommitAsync(ct).ConfigureAwait(false);

        return new LapsRead([.. laps.Select(lap => samples[lap])]);
    }

    /// <param name="transaction">The one that the samples were counted in, so that there are exactly as many.</param>
    /// <param name="recordingId">The recording to read.</param>
    /// <param name="counts">How many samples each lap has.</param>
    /// <param name="channels">What to read.</param>
    /// <param name="ct">Cancellation token.</param>
    private static async Task<Dictionary<int, LapSamples>> ReadSamplesAsync(
        DbTransaction transaction,
        Guid recordingId,
        Dictionary<int, int> counts,
        IReadOnlyList<string> channels,
        CancellationToken ct)
    {
        await using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;

        // Column names come from the generated manifest, never from the request. Values are parameters.
        var columns = string.Concat(channels.Select(name => $", {RaceRoomChannels.ByName[name].Column}"));
        command.CommandText = $"""
            SELECT lap_number{columns}
            FROM telemetry_samples
            WHERE recording_id = @recording_id AND lap_number = ANY(@lap_numbers)
            ORDER BY lap_number, sequence_number
            """;
        command.Parameters.Add(Parameter(command, "recording_id", recordingId));
        command.Parameters.Add(Parameter(command, "lap_numbers", counts.Keys.ToArray()));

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

        return counts.ToDictionary(lap => lap.Key, lap => new LapSamples(
            lap.Key,
            lap.Value,
            channels.Zip(values[lap.Key])
                .Where(channel => channel.Second is not null)
                .ToDictionary(channel => channel.First, channel => (IReadOnlyList<object?>)channel.Second!, StringComparer.Ordinal)));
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
        var columns = string.Concat(
            channels.Select(name => $", sample.{RaceRoomChannels.ByName[name].Column}")
                .Concat(highest.Select((_, i) => $", step.highest_{i}")));
        command.CommandText = $"""
            WITH span AS (
                SELECT min(sequence_number) AS first, max(sequence_number) AS last
                FROM telemetry_samples
                WHERE recording_id = @recording_id
            ),
            step AS (
                SELECT max(sequence_number) AS last{maxima}
                FROM telemetry_samples CROSS JOIN span
                WHERE recording_id = @recording_id
                GROUP BY lap_number, (sequence_number - span.first) * @steps / (span.last - span.first + 1)
            )
            SELECT sample.lap_number{columns}
            FROM step
            JOIN telemetry_samples AS sample ON sample.recording_id = @recording_id AND sample.sequence_number = step.last
            ORDER BY step.last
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
