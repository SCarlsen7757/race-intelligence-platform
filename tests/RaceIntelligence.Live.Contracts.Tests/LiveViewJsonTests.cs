using System.Text.Json;
using RaceIntelligence.Live.Contracts.View;
using Shouldly;

namespace RaceIntelligence.Live.Contracts.Tests;

/// <summary>What is special in the JSON for the browser. The names are compared with the web pages' types in the tests of the hub.</summary>
public sealed class LiveViewJsonTests
{
    private static string Serialize(LiveViewMessage message) =>
        JsonSerializer.Serialize(message, LiveViewJson.Default);

    [Fact]
    public void A_sector_that_is_not_known_to_be_clear_does_not_say_so()
    {
        string json = Serialize(new TowerSnapshotMessage(
            "room", DateTimeOffset.UnixEpoch, 0, 0, [], [new(0, true), new(0.5f, false), new(null, null)]));

        json.ShouldContain("""sectors":[{"start":0,"yellow":true},{"start":0.5,"yellow":false},{}]""");
    }

    [Fact]
    public void Leaving_a_room_is_watching_none() =>
        JsonSerializer.Deserialize<LiveViewCommand>("""{"type":"watchRoom"}""", LiveViewJson.Default)
            .ShouldBeOfType<WatchRoomCommand>().RoomId.ShouldBeNull();

    /// <summary>
    /// The viewing endpoint is open, so a command arrives from an unauthenticated source. An
    /// unknown discriminator must fail loudly at the parse rather than being silently ignored or
    /// landing on some default command.
    /// </summary>
    [Fact]
    public void An_unknown_command_type_is_rejected()
    {
        Should.Throw<JsonException>(() =>
            JsonSerializer.Deserialize<LiveViewCommand>("""{"type":"shutdownEverything"}""", LiveViewJson.Default));
    }
}
