using System.Text.Json;
using RaceIntelligence.Persistence.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Persistence.RaceRoom.Tests;

/// <summary>
/// For the comparer of <see cref="RaceIntelligence.Persistence.Core.Converters.JsonElementConverter"/>: a
/// <see cref="JsonElement"/> has no equality of its own.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class ValueComparerTests(PostgresFixture fixture)
{
    [Fact]
    public async Task The_same_json_again_is_not_a_change()
    {
        if (!fixture.IsAvailable)
        {
            Assert.Skip(fixture.SkipReason ?? "Postgres container unavailable.");
        }

        await using var db = fixture.CreateContext();
        var recordingId = await SampleFactory.CreateRecordingAsync(db);
        (await Ef.SingleAsync(db.Recordings, r => r.Id == recordingId)).Details = SampleFactory.NonTrivialDetails();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var recording = await Ef.SingleAsync(db.Recordings, r => r.Id == recordingId);
        recording.Details = JsonElement.Parse(recording.Details.ShouldNotBeNull().GetRawText());

        db.ChangeTracker.HasChanges().ShouldBeFalse();

        recording.Details = JsonElement.Parse("""{"other":1}""");

        db.ChangeTracker.HasChanges().ShouldBeTrue();
    }
}
