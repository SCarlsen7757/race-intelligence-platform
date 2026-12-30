using System.Text.Json;
using System.Text.Json.Serialization;
using RaceIntelligence.Live.Contracts.View;

namespace RaceIntelligence.Web.Shared.Rooms;

/// <summary>
/// The live races as they are saved, for the hub that is the keeper after this one. Who is connected is not in it, because
/// the hubs say that themselves.
/// </summary>
/// <param name="Rooms">Every room.</param>
/// <param name="MovedTo">Which room others have become part of.</param>
/// <param name="NewestConnections">The newest connection of each collector, so that an older one can't come back.</param>
public sealed record SavedRaces(
    IReadOnlyList<SavedRoom> Rooms,
    IReadOnlyDictionary<string, string> MovedTo,
    IReadOnlyDictionary<Guid, long> NewestConnections)
{
    /// <summary>
    /// Strict, because there is no version number. What another build saved is refused when it doesn't fit, instead of
    /// read halfway.
    /// </summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Strict)
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    /// <exception cref="JsonException">It is not what this build saves.</exception>
    public static SavedRaces FromBytes(ReadOnlySpan<byte> bytes) =>
        JsonSerializer.Deserialize<SavedRaces>(bytes, Json) ?? throw new JsonException("Nothing is saved.");
}

/// <summary>One room, with what can't be found out again.</summary>
/// <param name="RoomId">Its address, which viewers have open.</param>
/// <param name="Key">What it is about.</param>
/// <param name="CreatedAtUtc">When it began.</param>
/// <param name="LastUpdatedAtUtc">When the hub last received something for it.</param>
/// <param name="NewestStandingsAtUtc">When the newest timing came.</param>
/// <param name="ShownAtUtc">When the timing that viewers were shown last came. An older one is not news.</param>
/// <param name="LayoutLengthMeters">The length of a lap, when somebody has said it.</param>
/// <param name="RecordingIds">The recordings of everybody who has been in it.</param>
/// <param name="Sessions">Who was in it with which session, so that they come back to it.</param>
/// <param name="SessionState">What viewers were last told of the session.</param>
/// <param name="Clock">How long the session has been going on.</param>
/// <param name="Laps">The laps by driver.</param>
/// <param name="Cars">When each car sent its last slow frame. The hubs send that again, and don't know how old it is.</param>
public sealed record SavedRoom(
    string RoomId,
    RoomKey Key,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastUpdatedAtUtc,
    DateTimeOffset NewestStandingsAtUtc,
    DateTimeOffset ShownAtUtc,
    float? LayoutLengthMeters,
    IReadOnlyList<Guid> RecordingIds,
    IReadOnlyList<SavedSession> Sessions,
    SessionStateMessage? SessionState,
    SavedClock Clock,
    IReadOnlyDictionary<string, SavedLaps> Laps,
    IReadOnlyList<SavedCar> Cars);

/// <summary>A collector and a session that it was in.</summary>
public sealed record SavedSession(Guid ClientId, Guid RecordingId);

/// <summary>When a slow frame came, on the clock of the room.</summary>
/// <param name="CapturedAtUtc">On the clock of the collector's computer. Only says which frame it is.</param>
public sealed record SavedCar(Guid ClientId, Guid RecordingId, DateTimeOffset CapturedAtUtc, double SessionSeconds);

/// <inheritdoc cref="SessionClock"/>
public sealed record SavedClock(double Seconds, ClockReading? Last, DateTimeOffset LastAtUtc, bool Stopped, double FilledIn);

/// <summary>What <see cref="SessionClock"/> goes by: the time in a game, and where its cars were.</summary>
public sealed record ClockReading(Guid RecordingId, double? SimulationTime, IReadOnlyDictionary<string, float?> Places);

/// <summary>The laps of one driver.</summary>
/// <param name="Laps">Those that are complete.</param>
/// <param name="HighestRecorded">How many laps the driver had completed at the last look, or null when that was never reported.</param>
/// <param name="Truncated">Whether older laps have been dropped.</param>
/// <param name="LapInProgressValid">Whether the lap that has begun is valid so far.</param>
/// <param name="HadLapsAtUtc">When the newest timing with completed laps came.</param>
public sealed record SavedLaps(
    IReadOnlyList<LapRecord> Laps, int? HighestRecorded, bool Truncated, bool? LapInProgressValid, DateTimeOffset HadLapsAtUtc);
