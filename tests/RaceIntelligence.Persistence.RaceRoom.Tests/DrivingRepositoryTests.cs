using RaceIntelligence.Persistence.RaceRoom.Bulk;
using RaceIntelligence.Persistence.RaceRoom.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

[Collection(PostgresCollection.Name)]
public sealed class DrivingRepositoryTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Pedals_and_gears_are_counted_on_every_lap()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);
        // One sample each. In neutral the gear is 0.
        (int Lap, float? Throttle, float? Brake, short? Gear)[] driven =
        [
            (1, 0f, 0f, 0),
            (1, 1f, 0f, 2),
            (1, 0.951f, 0.051f, 0),
            (1, 0.95f, 0.05f, 3),
            (1, 0.05f, 0.05f, 3),
            (1, 0f, 1f, 0),
            // The change from the third gear ends on the next lap.
            (2, 0f, 1f, 0),
            (2, null, 1f, 1),
            (2, 1f, null, null),
        ];
        await new NpgsqlTelemetryWriter(fixture.DataSource).WriteAsync(id, [.. SampleFactory.TelemetryBatch(id, driven.Length)
            .Zip(driven, (reading, sample) => reading with
            {
                Sample = reading.Sample with
                {
                    LapNumber = sample.Lap,
                    Throttle = sample.Throttle,
                    Brake = sample.Brake,
                    Gear = sample.Gear,
                },
            })]);

        var laps = await new DrivingRepository(db).ListPedalsAndGearsAsync(id, 5, 95, TestContext.Current.CancellationToken);

        laps.Select(lap => lap with { Gears = [] }).ShouldBe([new(1, 6, 2, 2, 2, 1, []), new(2, 1, 0, 1, 0, 0, [])]);
        laps[0].Gears.ShouldBe([0, 2, 3]);
        laps[1].Gears.ShouldBe([2, 0, 1]);
    }

    [Fact]
    public async Task A_recording_without_telemetry_has_no_laps()
    {
        await using var db = fixture.CreateContext();
        var id = await SampleFactory.CreateRecordingAsync(db);

        (await new DrivingRepository(db).ListPedalsAndGearsAsync(id, 5, 95, TestContext.Current.CancellationToken)).ShouldBeEmpty();
    }
}
