using Microsoft.EntityFrameworkCore;
using RaceIntelligence.RaceRoom.Telemetry;
using RaceIntelligence.Persistence.RaceRoom.Bulk;
using RaceIntelligence.Persistence.RaceRoom.Entities;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

/// <summary>Verifies <see cref="NpgsqlTelemetryWriter"/>'s binary-COPY write path and its idempotency guarantee.</summary>
[Collection(PostgresCollection.Name)]
public sealed class BulkTelemetryWriterTests(PostgresFixture fixture)
{
    /// <summary>The collector sends windows again and again. The first for each corner and compound is kept.</summary>
    [Fact]
    public async Task Each_operating_window_is_stored_once_within_a_batch_and_across_batches()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres unavailable.");
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        var writer = new NpgsqlTelemetryWriter(fixture.DataSource);
        var first = new OperatingWindow(Corner.RearLeft, null, 90f, null, null, null, null, null);
        var later = first with { TyreOptimalCelsius = 95f };
        var otherCompound = first with { Compound = 2 };
        var samples = SampleFactory.TelemetryBatch(id, count: 3);

        await writer.WriteAsync(id,
        [
            samples[0] with { OperatingWindows = [first, later] },
            samples[1] with { OperatingWindows = [later, otherCompound] },
        ]);
        await writer.WriteAsync(id, [samples[2] with { OperatingWindows = [later] }]);

        var stored = await db.OperatingWindows.Where(w => w.RecordingId == id).ToListAsync();
        stored.Select(w => (w.Compound, w.TyreOptimalCelsius)).ShouldBe([(null, 90f), (2, 90f)], ignoreOrder: true);
        stored.ShouldAllBe(w => w.BrakeOptimalCelsius == null);
    }

    [Fact]
    public async Task A_batch_with_a_bad_window_or_another_sessions_sample_is_refused_whole()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres unavailable.");
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        var other = await SampleFactory.CreateRecordingAsync(db);
        var writer = new NpgsqlTelemetryWriter(fixture.DataSource);
        var good = SampleFactory.TelemetryBatch(id, count: 1)[0];
        RaceRoomReading[] bad =
        [
            good with { OperatingWindows = [null!] },
            good with { OperatingWindows = [new((Corner)9, null, null, null, null, null, null, null)] },
            SampleFactory.TelemetryBatch(other, count: 1)[0],
        ];

        foreach (var reading in bad)
        {
            await Should.ThrowAsync<ArgumentException>(() => writer.WriteAsync(id, [good, reading]));
        }

        (await db.TelemetrySamples.AnyAsync(t => t.RecordingId == id || t.RecordingId == other)).ShouldBeFalse();
    }

    [Fact]
    public async Task First_write_inserts_every_sample_with_no_duplicates()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Postgres container unavailable.");
        }

        await using var db = fixture.CreateContext();
        var recordingId = await SampleFactory.CreateRecordingAsync(db);
        var samples = SampleFactory.TelemetryBatch(recordingId, count: 50);

        var writer = new NpgsqlTelemetryWriter(fixture.DataSource);
        var result = await writer.WriteAsync(recordingId, samples);

        result.Inserted.ShouldBe(50);
        result.Duplicates.ShouldBe(0);

        var rowCount = await db.TelemetrySamples.CountAsync(t => t.RecordingId == recordingId);
        rowCount.ShouldBe(50);
    }

    [Fact]
    public async Task Re_writing_the_same_batch_is_idempotent()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Postgres container unavailable.");
        }

        await using var db = fixture.CreateContext();
        var recordingId = await SampleFactory.CreateRecordingAsync(db);
        var samples = SampleFactory.TelemetryBatch(recordingId, count: 30);
        var writer = new NpgsqlTelemetryWriter(fixture.DataSource);

        var first = await writer.WriteAsync(recordingId, samples);
        first.Inserted.ShouldBe(30);
        first.Duplicates.ShouldBe(0);

        // Simulate a retried upload: the exact same batch, byte for byte, submitted again.
        var second = await writer.WriteAsync(recordingId, samples);
        second.Inserted.ShouldBe(0);
        second.Duplicates.ShouldBe(30);

        var rowCount = await db.TelemetrySamples.CountAsync(t => t.RecordingId == recordingId);
        rowCount.ShouldBe(30, "the retried batch must not have created duplicate rows");
    }

    [Fact]
    public async Task Overlapping_batch_only_inserts_the_new_rows()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Postgres container unavailable.");
        }

        await using var db = fixture.CreateContext();
        var recordingId = await SampleFactory.CreateRecordingAsync(db);
        var writer = new NpgsqlTelemetryWriter(fixture.DataSource);

        var anchor = DateTimeOffset.UtcNow;
        var firstBatch = SampleFactory.TelemetryBatch(recordingId, count: 20, startSequence: 0, anchor: anchor);
        await writer.WriteAsync(recordingId, firstBatch);

        // Shares the same anchor, so sequence numbers 10..19 land on identical (recording_id,
        // timestamp, sequence_number) keys as the first batch and must be detected as duplicates;
        // 20..29 are genuinely new.
        var secondBatch = SampleFactory.TelemetryBatch(recordingId, count: 20, startSequence: 10, anchor: anchor);
        var result = await writer.WriteAsync(recordingId, secondBatch);

        result.Inserted.ShouldBe(10);
        result.Duplicates.ShouldBe(10);

        var rowCount = await db.TelemetrySamples.CountAsync(t => t.RecordingId == recordingId);
        rowCount.ShouldBe(30);
    }

    /// <summary>
    /// Compares every column written by the binary <c>COPY</c> path against the same sample written
    /// through EF Core.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This is the test the whole design exists for.</b> A binary <c>COPY</c> takes a column list
    /// and a stream of positional values and checks neither against the other: if the two disagree,
    /// Postgres writes camber into ride height and reports success. Both are generated from one loop
    /// over one manifest, so the mismatch is not expressible — and this compares all hundred
    /// and seventy-five columns against an independent writer to prove it.
    /// </para>
    /// <para>
    /// Reflective on purpose. A hand-written assertion per column would be the thing it is checking:
    /// a second list, kept by hand, that can silently disagree with the first.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task Copy_path_writes_every_column_where_the_ef_path_writes_it()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Postgres container unavailable.");
        }

        await using var db = fixture.CreateContext();
        var copyRecordingId = await SampleFactory.CreateRecordingAsync(db);
        var efRecordingId = await SampleFactory.CreateRecordingAsync(db);

        var timestamp = DateTimeOffset.UtcNow;
        var sample = SampleFactory.TelemetrySample(copyRecordingId, sequenceNumber: 7, timestamp: timestamp) with
        {
            // A scatter of unreported channels, so "null column" is compared as carefully as a value
            // is. These are the ones a wrong-position write would most plausibly fill.
            Position = null,
            Throttle = null,
            TrackPositionFraction = null,
            Gear = null,
            TyrePressureFr = null,
            TyreTempFlInner = null,
            CamberRr = null,
            DownforceNewtons = null,
        };

        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(copyRecordingId, [new(sample)]);

        db.TelemetrySamples.Add(TelemetrySample.FromDto(sample with { RecordingId = efRecordingId }));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var viaCopy = await Ef.SingleAsync(db.TelemetrySamples, t => t.RecordingId == copyRecordingId);
        var viaEf = await Ef.SingleAsync(db.TelemetrySamples, t => t.RecordingId == efRecordingId);

        // RecordingId is the one column that legitimately differs: it is what tells the two rows apart.
        var channels = typeof(TelemetrySample)
            .GetProperties()
            .Where(property => property.Name != nameof(TelemetrySample.RecordingId))
            .ToList();

        channels.Count.ShouldBeGreaterThan(150, "the manifest should have generated a property per channel");

        foreach (var channel in channels)
        {
            channel.GetValue(viaCopy).ShouldBe(
                channel.GetValue(viaEf),
                $"{channel.Name} differs between the COPY path and the EF path");
        }

        viaCopy.Gear.ShouldBeNull("an unreported gear is a null column, never the -2 sentinel or 0");
        viaCopy.TyreWearRr.ShouldBeNull("an unreported corner is a null column, not a brand-new tyre");
    }

    /// <summary>Each channel has a value of its own here, so that one in the place of another shows.</summary>
    [Fact]
    public async Task Every_channel_is_read_back_as_it_was_sent()
    {
        Assert.SkipUnless(fixture.IsAvailable, fixture.SkipReason ?? "Postgres container unavailable.");
        await using var db = fixture.CreateContext();
        var recordingId = await SampleFactory.CreateRecordingAsync(db);
        var sample = SampleFactory.TelemetrySample(recordingId, sequenceNumber: 7, timestamp: DateTimeOffset.UnixEpoch.AddDays(20_000));
        var channels = sample.GetType().GetProperties()
            .Where(property => property.CanWrite && property.Name is not (nameof(sample.RecordingId) or nameof(sample.Timestamp)))
            .ToList();
        int flags = 0;
        foreach (var (at, channel) in channels.Index())
        {
            channel.SetValue(sample, Type.GetTypeCode(Nullable.GetUnderlyingType(channel.PropertyType) ?? channel.PropertyType) switch
            {
                TypeCode.Single => at + 0.5f,
                TypeCode.Double => at + 0.25,
                TypeCode.Int16 => (short)at,
                TypeCode.Int32 => at,
                TypeCode.Int64 => (long)at,
                TypeCode.Boolean => flags++ switch { 0 => true, 1 => false, 2 => null, _ => throw new NotSupportedException("A fourth flag would be the same as another one.") },
                _ => throw new NotSupportedException($"{channel.Name} has a new type, {channel.PropertyType}."),
            });
        }

        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(recordingId, [new(sample)]);

        var stored = await Ef.SingleAsync(db.TelemetrySamples, row => row.RecordingId == recordingId);
        channels.Count.ShouldBeGreaterThan(150);
        foreach (var channel in channels)
        {
            typeof(TelemetrySample).GetProperty(channel.Name).ShouldNotBeNull().GetValue(stored)
                .ShouldBe(channel.GetValue(sample), channel.Name);
        }
    }

    /// <summary>
    /// The column list the writer names and the order the table actually has, compared against each
    /// other in the database.
    /// </summary>
    /// <remarks>
    /// The <c>COPY</c> names its columns explicitly, so a table whose ordinals differ is not by
    /// itself a bug — but the temp table is created <c>LIKE telemetry_samples</c> and the fold-in is
    /// <c>INSERT ... SELECT {list}</c>, so the two staying in step is what keeps that pair readable.
    /// It also catches a manifest column the migration never grew.
    /// </remarks>
    [Fact]
    public async Task The_generated_column_list_matches_the_table()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Postgres container unavailable.");
        }

        await using var connection = await fixture.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT column_name
            FROM information_schema.columns
            WHERE table_name = 'telemetry_samples'
            ORDER BY ordinal_position
            """;

        var columns = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            columns.Add(reader.GetString(0));
        }

        columns.ShouldBe(TelemetrySample.Columns);
    }

    /// <summary>
    /// One row must not carry another's values. A batch is one <c>COPY</c> stream, and a row
    /// boundary written in the wrong place would shift every value after it.
    /// </summary>
    [Fact]
    public async Task Rows_in_one_batch_keep_their_own_per_wheel_values()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Postgres container unavailable.");
        }

        await using var db = fixture.CreateContext();
        var recordingId = await SampleFactory.CreateRecordingAsync(db);
        var anchor = DateTimeOffset.UtcNow;

        var samples = Enumerable.Range(0, 5)
            .Select(i => new RaceRoomReading(SampleFactory.TelemetrySample(recordingId, i, anchor.AddMilliseconds(i * 20)) with
            {
                WheelSpeedFl = i,
                WheelSpeedFr = i + 0.1f,
                WheelSpeedRl = i + 0.2f,
                WheelSpeedRr = i + 0.3f,
                TyrePressureFl = i % 2 == 0 ? i : null,
                TyrePressureFr = null,
                TyrePressureRl = i % 2 == 0 ? i + 2 : null,
                TyrePressureRr = i % 2 == 0 ? i + 3 : null,
            }))
            .ToList();

        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(recordingId, samples);

        var stored = await db.TelemetrySamples
            .Where(t => t.RecordingId == recordingId)
            .OrderBy(t => t.SequenceNumber)
            .ToListAsync();

        stored.Count.ShouldBe(5);
        for (var i = 0; i < 5; i++)
        {
            new float?[] { stored[i].WheelSpeedFl, stored[i].WheelSpeedFr, stored[i].WheelSpeedRl, stored[i].WheelSpeedRr }
                .ShouldBe([i, i + 0.1f, i + 0.2f, i + 0.3f]);

            if (i % 2 == 0)
            {
                stored[i].TyrePressureFl.ShouldBe(i);
                stored[i].TyrePressureRl.ShouldBe(i + 2);
            }
            else
            {
                stored[i].TyrePressureFl.ShouldBeNull();
                stored[i].TyrePressureRl.ShouldBeNull();
            }

            stored[i].TyrePressureFr.ShouldBeNull();
        }
    }

    [Fact]
    public async Task Empty_batch_is_a_no_op()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Postgres container unavailable.");
        }

        var recordingId = Guid.CreateVersion7();
        var writer = new NpgsqlTelemetryWriter(fixture.DataSource);

        var result = await writer.WriteAsync(recordingId, []);

        result.Inserted.ShouldBe(0);
        result.Duplicates.ShouldBe(0);
    }
}
