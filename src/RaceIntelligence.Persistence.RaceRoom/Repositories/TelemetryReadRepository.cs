using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Reads stored telemetry for named laps and discovers laps with samples.</summary>
public sealed class TelemetryReadRepository(RaceRoomDbContext db)
{
    /// <summary>Keeps the count and projection consistent while the collector appends samples.</summary>
    public Task<IDbContextTransaction> BeginReadAsync(CancellationToken ct = default) =>
        db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);

    /// <summary>Returns counts for laps with samples. Missing laps have no entry.</summary>
    public async Task<IReadOnlyDictionary<int, int>> CountForLapsAsync(
        Guid sessionId,
        IReadOnlyList<int> lapNumbers,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lapNumbers);

        if (lapNumbers.Count == 0)
        {
            return new Dictionary<int, int>();
        }

        var laps = lapNumbers.ToArray();

        return await db.TelemetrySamples
            .AsNoTracking()
            .Where(t => t.SessionId == sessionId && laps.Contains(t.LapNumber))
            .GroupBy(t => t.LapNumber)
            .Select(g => new { LapNumber = g.Key, Count = g.Count() })
            .ToDictionaryAsync(row => row.LapNumber, row => row.Count, ct)
            .ConfigureAwait(false);
    }

    /// <summary>Reads canonical fields and requested channels from each row in capture order.</summary>
    public async Task<IReadOnlyList<ProjectedSample>> ListForLapsAsync(
        Guid sessionId,
        IReadOnlyList<int> lapNumbers,
        IReadOnlyList<RaceRoomChannels.Channel> channels,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(lapNumbers);
        ArgumentNullException.ThrowIfNull(channels);
        if (lapNumbers.Count == 0)
        {
            return [];
        }

        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();

        // Only generated manifest columns enter the projection. All request values are parameters.
        var extras = string.Concat(channels.Select(channel => $", {channel.Column}"));
        command.CommandText = $"""
            SELECT sequence_number, timestamp, simulation_time, lap_number, sector, speed,
                   throttle, brake, clutch, steering, gear, engine_rpm, fuel_left, position,
                   track_position_fraction{extras}
            FROM telemetry_samples
            WHERE session_id = @session_id AND lap_number = ANY(@lap_numbers)
            ORDER BY lap_number, sequence_number
            """;
        command.Parameters.Add(Parameter(command, "session_id", sessionId));
        command.Parameters.Add(Parameter(command, "lap_numbers", lapNumbers.ToArray()));

        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        try
        {
            var rows = new List<ProjectedSample>();
            await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add(new ProjectedSample(ReadSample(reader), ReadChannels(reader, channels)));
            }

            return rows;
        }
        finally
        {
            await db.Database.CloseConnectionAsync().ConfigureAwait(false);
        }
    }

    private static LapSample ReadSample(DbDataReader row) => new(
        SequenceNumber: row.GetInt64(0),
        Timestamp: row.GetFieldValue<DateTimeOffset>(1),
        SimulationTime: row.GetDouble(2),
        LapNumber: row.GetInt32(3),
        Sector: row.GetInt32(4),
        Speed: row.GetFloat(5),
        Throttle: row.IsDBNull(6) ? null : row.GetFloat(6),
        Brake: row.IsDBNull(7) ? null : row.GetFloat(7),
        Clutch: row.IsDBNull(8) ? null : row.GetFloat(8),
        Steering: row.GetFloat(9),
        Gear: row.IsDBNull(10) ? null : row.GetInt16(10),
        EngineRpm: row.GetFloat(11),
        FuelLeft: row.GetFloat(12),
        Position: row.IsDBNull(13) ? null : row.GetInt16(13),
        TrackPositionFraction: row.IsDBNull(14) ? null : row.GetFloat(14));

    private static Dictionary<string, object?>? ReadChannels(
        DbDataReader row, IReadOnlyList<RaceRoomChannels.Channel> channels)
    {
        if (channels.Count == 0)
        {
            return null;
        }

        var values = new Dictionary<string, object?>(channels.Count, StringComparer.Ordinal);
        int start = row.FieldCount - channels.Count;
        for (int i = 0; i < channels.Count; i++)
        {
            if (!row.IsDBNull(start + i))
            {
                values.Add(channels[i].Name, row.GetValue(start + i));
            }
        }

        return values;
    }

    private static DbParameter Parameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        return parameter;
    }

    /// <summary>Which lap numbers a session actually has samples for, ascending.</summary>
    /// <remarks>
    /// Not the same question as "which laps does this session have", which
    /// <see cref="SessionReadRepository.ListLapsAsync"/> answers from the <c>laps</c> table. A lap
    /// row is written when a lap completes; samples arrive throughout. So an in-progress lap has
    /// samples and no lap row, and a lap recorded before telemetry upload caught up has the
    /// reverse. A picker offering laps to chart wants this one.
    /// </remarks>
    public async Task<IReadOnlyList<int>> ListSampledLapNumbersAsync(Guid sessionId, CancellationToken ct = default) =>
        await db.TelemetrySamples
            .AsNoTracking()
            .Where(t => t.SessionId == sessionId)
            .Select(t => t.LapNumber)
            .Distinct()
            .OrderBy(n => n)
            .ToListAsync(ct)
            .ConfigureAwait(false);
}

/// <summary>
/// The canonical scalar channels of one telemetry sample.
/// </summary>
public sealed record LapSample(
    long SequenceNumber,
    DateTimeOffset Timestamp,
    double SimulationTime,
    int LapNumber,
    int Sector,
    float Speed,
    float? Throttle,
    float? Brake,
    float? Clutch,
    float Steering,
    short? Gear,
    float EngineRpm,
    float FuelLeft,
    short? Position,
    float? TrackPositionFraction);

/// <summary>A sample and its optional channel values from the same database row.</summary>
public sealed record ProjectedSample(LapSample Sample, IReadOnlyDictionary<string, object?>? Channels);
