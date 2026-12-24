using System.Text.Json;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

/// <summary>A session's details are kept whole in a <c>jsonb</c> column, including what no column holds.</summary>
[Collection(PostgresCollection.Name)]
public sealed class JsonRoundTripTests(PostgresFixture fixture)
{
    [Fact]
    public async Task Session_details_round_trip_through_jsonb()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Postgres container unavailable.");
        }

        await using var db = fixture.CreateContext();
        var recordingId = await SampleFactory.CreateRecordingAsync(db);

        var recording = await Ef.SingleAsync(db.Recordings, r => r.Id == recordingId);
        recording.Details = SampleFactory.NonTrivialDetails();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var reloaded = await Ef.SingleAsync(db.Recordings, r => r.Id == recordingId);
        var root = reloaded.Details.ShouldNotBeNull();

        // Nesting, arrays, a non-integral number and an explicit null — the shapes a naive
        // round-trip through a string loses or reorders.
        root.GetProperty("correctionFactor").GetDouble().ShouldBe(1.0625);
        root.GetProperty("tags").GetArrayLength().ShouldBe(2);
        root.GetProperty("note").ValueKind.ShouldBe(JsonValueKind.Null);
    }
}
