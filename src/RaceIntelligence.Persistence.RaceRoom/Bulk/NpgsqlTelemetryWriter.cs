using Npgsql;
using RaceIntelligence.Persistence.Core.Bulk;
using RaceIntelligence.Persistence.RaceRoom.Entities;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Persistence.RaceRoom.Bulk;

/// <summary>
/// Bulk-inserts raw telemetry via Postgres binary <c>COPY</c>, bypassing EF Core's change tracker
/// and <c>SaveChanges</c> entirely.
/// </summary>
/// <remarks>
/// <para>
/// Telemetry is the hot path: a 30-minute session can produce tens of thousands of samples, and
/// going through EF's change tracking, SQL generation, and per-row round trips for that volume
/// would be needlessly slow. Instead this writer:
/// </para>
/// <list type="number">
/// <item>Opens a plain <see cref="NpgsqlConnection"/> and starts one transaction for the whole batch.</item>
/// <item>
/// Creates a connection-scoped <c>TEMP TABLE ... (LIKE telemetry_samples INCLUDING DEFAULTS) ON
/// COMMIT DROP</c> — same columns as <c>telemetry_samples</c>, but with none of its constraints
/// (in particular, no primary key), so the binary import itself can never fail or slow down on a
/// duplicate.
/// </item>
/// <item>Streams every row into that temp table with <see cref="NpgsqlBinaryImporter"/>, the fastest write path Npgsql exposes.</item>
/// <item>
/// Folds the temp table into <c>telemetry_samples</c> with a single
/// <c>INSERT ... SELECT ... ON CONFLICT DO NOTHING</c>, which is where duplicate detection
/// actually happens, against the real primary key <c>(session_id, timestamp, sequence_number)</c>.
/// </item>
/// <item>Commits. The temp table disappears (<c>ON COMMIT DROP</c>) with the transaction.</item>
/// </list>
/// <para>
/// This makes retried upload batches safe by construction: the collector can re-send a batch after
/// a network blip without coordinating with the server about what already arrived, because
/// <c>sequence_number</c> (collector-assigned and monotonic per session) makes the primary key —
/// and therefore the conflict target — exactly reproducible across retries.
/// </para>
/// <para>
/// <b>Column type notes for the binary COPY protocol</b> (verified against Npgsql 10):
/// <c>timestamptz</c> accepts a <see cref="DateTimeOffset"/> directly (Npgsql normalizes it to the
/// stored UTC instant regardless of the offset carried); <c>real[]</c>/<c>real?[]</c> arrays are
/// written via <see cref="NpgsqlDbType.Array"/> combined with <see cref="NpgsqlDbType.Real"/>;
/// <c>jsonb</c> is written as a UTF-8 string tagged <see cref="NpgsqlDbType.Jsonb"/>, not as a
/// <c>json</c>/text-typed value, or Postgres rejects the binary payload; <c>smallint</c> columns
/// (<c>gear</c>, <c>position</c>) are written as <see cref="short"/>.
/// </para>
/// </remarks>
/// <param name="dataSource">
/// The <see cref="NpgsqlDataSource"/> to open bulk-import connections from. Kept separate from
/// <see cref="TelemetryDbContext"/> deliberately — this writer never touches the change
/// tracker, so it has no reason to share a context instance or its lifetime.
/// </param>
public sealed class NpgsqlTelemetryWriter(NpgsqlDataSource dataSource) : ITelemetryWriter
{
    private const string TempTableName = "tmp_telemetry_import";

    // The column list is the entity's, generated from the channel manifest — the same list, in the
    // same order, that generates the positional writes below it. That equality is the whole design:
    // binary COPY checks neither against the other, so a hand-kept pair fails by writing camber into
    // ride height and reporting success.
    private static readonly string ColumnList = TelemetrySample.ColumnList;

    /// <summary>
    /// Writes a batch of telemetry samples for <paramref name="sessionId"/>, idempotently.
    /// Re-submitting a batch (or a batch overlapping one already written, e.g. after a retried
    /// upload) never creates duplicate rows: samples whose primary key
    /// <c>(session_id, timestamp, sequence_number)</c> already exists are silently skipped and
    /// counted as <see cref="TelemetryWriteResult.Duplicates"/>.
    /// </summary>
    /// <param name="sessionId">
    /// The session every sample in <paramref name="samples"/> is expected to belong to. Used to
    /// validate the batch; every sample's own <c>SessionId</c> must match.
    /// </param>
    /// <param name="samples">The samples to write. May be empty.</param>
    /// <param name="windows">Temperature bands stored in the same transaction.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <inheritdoc />
    public async Task<TelemetryWriteResult> WriteAsync(
        Guid sessionId,
        IReadOnlyList<RaceRoomTelemetrySample> samples,
        IReadOnlyList<OperatingWindow> windows,
        CancellationToken ct = default)
    {
        if (samples.Count == 0 && windows.Count == 0)
        {
            return new TelemetryWriteResult(0, 0);
        }

        foreach (var sample in samples)
        {
            if (sample.SessionId != sessionId)
            {
                throw new ArgumentException(
                    $"Sample with sequence number {sample.SequenceNumber} belongs to session {sample.SessionId}, not {sessionId}.",
                    nameof(samples));
            }
        }

        await using var connection = await dataSource.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

        var inserted = samples.Count == 0
            ? 0
            : await InsertSamplesAsync(connection, transaction, samples, ct).ConfigureAwait(false);

        if (windows.Count > 0)
        {
            await InsertWindowsAsync(connection, transaction, sessionId, windows, ct).ConfigureAwait(false);
        }

        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return new TelemetryWriteResult(inserted, samples.Count - inserted);
    }

    private static async Task InsertWindowsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid sessionId,
        IReadOnlyList<OperatingWindow> windows, CancellationToken ct)
    {
        // One round trip for all corners. The unique index also matches two null compounds.
        await using var batch = new NpgsqlBatch(connection, transaction);
        foreach (var window in windows)
        {
            var command = new NpgsqlBatchCommand("""
                INSERT INTO operating_windows
                    (session_id, corner, compound, tyre_optimal_celsius, tyre_cold_celsius, tyre_hot_celsius,
                     brake_optimal_celsius, brake_cold_celsius, brake_hot_celsius)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)
                ON CONFLICT (session_id, corner, compound) DO NOTHING
                """);
            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = sessionId });
            command.Parameters.Add(new NpgsqlParameter<short> { TypedValue = (short)window.Corner });
            command.Parameters.Add(new NpgsqlParameter<int?> { TypedValue = window.Compound });
            command.Parameters.Add(new NpgsqlParameter<float?> { TypedValue = window.TyreOptimalCelsius });
            command.Parameters.Add(new NpgsqlParameter<float?> { TypedValue = window.TyreColdCelsius });
            command.Parameters.Add(new NpgsqlParameter<float?> { TypedValue = window.TyreHotCelsius });
            command.Parameters.Add(new NpgsqlParameter<float?> { TypedValue = window.BrakeOptimalCelsius });
            command.Parameters.Add(new NpgsqlParameter<float?> { TypedValue = window.BrakeColdCelsius });
            command.Parameters.Add(new NpgsqlParameter<float?> { TypedValue = window.BrakeHotCelsius });
            batch.BatchCommands.Add(command);
        }

        await batch.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<int> InsertSamplesAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction,
        IReadOnlyList<RaceRoomTelemetrySample> samples, CancellationToken ct)
    {
        await using (var createTempTable = new NpgsqlCommand(
            $"CREATE TEMP TABLE {TempTableName} (LIKE telemetry_samples INCLUDING DEFAULTS) ON COMMIT DROP",
            connection,
            transaction))
        {
            await createTempTable.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using (var importer = await connection.BeginBinaryImportAsync(
            $"COPY {TempTableName} ({ColumnList}) FROM STDIN (FORMAT BINARY)",
            ct).ConfigureAwait(false))
        {
            // No per-row scratch buffers any more. The four `real[]` columns that needed them are
            // four columns each now, so every value is written straight out of the row.
            foreach (var sample in samples)
            {
                await TelemetrySample.FromDto(sample).CopyRowAsync(importer, ct).ConfigureAwait(false);
            }

            await importer.CompleteAsync(ct).ConfigureAwait(false);
        }

        int inserted;
        await using (var insertFromTemp = new NpgsqlCommand(
            $"""
             INSERT INTO telemetry_samples ({ColumnList})
             SELECT {ColumnList} FROM {TempTableName}
             ON CONFLICT DO NOTHING
             """,
            connection,
            transaction))
        {
            inserted = await insertFromTemp.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        return inserted;
    }
}
