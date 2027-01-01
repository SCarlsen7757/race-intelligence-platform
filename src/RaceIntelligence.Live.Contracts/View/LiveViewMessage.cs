using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RaceIntelligence.Live.Contracts.Publish;

namespace RaceIntelligence.Live.Contracts.View;

/// <summary>Base type for every message the hub sends to a browser. Times are in milliseconds or seconds, as the name says.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(RoomListMessage), "roomList")]
[JsonDerivedType(typeof(SessionStateMessage), "sessionState")]
[JsonDerivedType(typeof(TowerSnapshotMessage), "towerSnapshot")]
[JsonDerivedType(typeof(CarFrameMessage), "carFrame")]
[JsonDerivedType(typeof(LapHistoryMessage), "lapHistory")]
[JsonDerivedType(typeof(RoomMovedMessage), "roomMoved")]
[JsonDerivedType(typeof(LiveErrorMessage), "error")]
public abstract record LiveViewMessage;

/// <summary>Who reported a row, and so how much is known about the car.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LiveDataTier>))]
public enum LiveDataTier
{
    /// <summary>Another driver's collector: timing only.</summary>
    Observed = 0,

    /// <summary>The driver's own collector, which also sends telemetry.</summary>
    Self = 1,
}

/// <summary>Every live session, the most recently updated first.</summary>
public sealed record RoomListMessage(IReadOnlyList<LiveRoomSummary> Rooms) : LiveViewMessage;

/// <summary>One live session in the room list.</summary>
/// <param name="RoomId">Opaque, and stable for the room's lifetime.</param>
/// <param name="GameKey">Which simulator.</param>
/// <param name="TrackName">Track name as the simulator reports it.</param>
/// <param name="LayoutName">Layout name as the simulator reports it.</param>
/// <param name="SimLayoutId">The simulator's own id of the layout, if known.</param>
/// <param name="SessionType">
/// The simulator's own number, and <b>not</b> <see cref="RaceIntelligence.Core.Sessions.SessionType"/>: RaceRoom's 0 is practice.
/// </param>
/// <param name="DriverCount">Cars in the session.</param>
/// <param name="Publishers">The collectors feeding this room.</param>
/// <param name="LastUpdatedAtUtc">When the hub last received anything for this room.</param>
/// <param name="RecordingIds">
/// The collectors' recordings of it, also of those that have left, in no particular order. Each finds the stored session, if it
/// was stored. Empty for a replay.
/// </param>
/// <param name="IsReplay">A stored session that is played again. Its room id is the id of the replay.</param>
public sealed record LiveRoomSummary(
    string RoomId,
    string GameKey,
    string TrackName,
    string LayoutName,
    string? SimLayoutId,
    int SessionType,
    int DriverCount,
    IReadOnlyList<LivePublisherSummary> Publishers,
    DateTimeOffset LastUpdatedAtUtc,
    IReadOnlyList<Guid> RecordingIds,
    bool IsReplay = false);

/// <summary>One collector feeding a room.</summary>
/// <param name="ClientId">Stable per installation.</param>
/// <param name="ClientName">The name on the dashboard.</param>
/// <param name="DriverName">The driver this client is collecting for, when known.</param>
/// <param name="SimDriverId">That driver's id in the simulator.</param>
/// <param name="ConnectedAtUtc">When the publishing connection was established.</param>
public sealed record LivePublisherSummary(
    Guid ClientId,
    string ClientName,
    string? DriverName,
    string? SimDriverId,
    DateTimeOffset ConnectedAtUtc);

/// <summary>What is true of the session and not of a car. Sent when it changes, and once on subscribing.</summary>
/// <param name="RoomId">The room this describes.</param>
/// <param name="LayoutLengthMeters">One lap of this layout, or <see langword="null"/> when nobody reported it.</param>
/// <param name="PitWindow">The mandatory pit window, or <see langword="null"/> when nobody reports one.</param>
/// <param name="RaceLength">How long the race is, or <see langword="null"/> when nobody reports it.</param>
public sealed record SessionStateMessage(
    string RoomId,
    float? LayoutLengthMeters,
    PitWindowState? PitWindow,
    RaceLengthState? RaceLength = null) : LiveViewMessage;

/// <summary>How long the race is. Both lengths can be there, and only <see cref="Unit"/> says which one ends it.</summary>
/// <param name="Laps">Total laps, or null when the race is not run to a lap count.</param>
/// <param name="DurationSeconds">Total length, or null when not run to a clock.</param>
/// <param name="Unit">Which of the two ends the race.</param>
public sealed record RaceLengthState(
    int? Laps,
    double? DurationSeconds,
    RaceLengthUnitView Unit);

/// <summary>What a race's length is measured in. Mirrors <see cref="RaceIntelligence.Core.Sessions.RaceLengthUnit"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RaceLengthUnitView>))]
public enum RaceLengthUnitView
{
    /// <summary>The simulator did not say, so neither length can be used.</summary>
    Unknown,

    Laps,

    Time,
}

/// <summary>The session's mandatory pit window.</summary>
/// <param name="Status">Whether the window is accepting stops.</param>
/// <param name="Start">Where the window opens, in <paramref name="Unit"/>, or <see langword="null"/> when not reported.</param>
/// <param name="End">Where the window closes, in <paramref name="Unit"/>, or <see langword="null"/> when not reported.</param>
/// <param name="Unit">What the two bounds are counted in.</param>
public sealed record PitWindowState(
    PitWindowStatusView Status,
    int? Start,
    int? End,
    PitWindowUnitView Unit);

/// <summary>
/// Whether the pit window is accepting stops. Whether a car has made its stop is in <see cref="TowerRow.PitStopStatus"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<PitWindowStatusView>))]
public enum PitWindowStatusView
{
    /// <summary>There is a window, but every collector's car has made its stop, and then the simulator no longer says.</summary>
    Unknown,

    /// <summary>Not open yet, or no longer.</summary>
    Closed,

    Open,
}

/// <summary>What a pit window's bounds are measured in. Mirrors <see cref="RaceIntelligence.Core.Sessions.PitWindowUnit"/>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PitWindowUnitView>))]
public enum PitWindowUnitView
{
    /// <summary>The simulator did not say.</summary>
    Unknown,

    /// <summary>Lap numbers.</summary>
    Laps,

    /// <summary>Minutes of session time elapsed.</summary>
    Minutes,
}

/// <summary>The timing of every car in one room, always complete.</summary>
/// <param name="RoomId">The room this describes.</param>
/// <param name="CapturedAtUtc">When the hub assembled it.</param>
/// <param name="SessionSeconds">
/// Seconds since the hub first saw the session, in the time of the game: it stands still while the game does, and runs fast in a
/// fast replay.
/// </param>
/// <param name="AgeSeconds">How old the timing was when this was sent. An age, because the viewer's clock is another one.</param>
/// <param name="Drivers">Every known car, sorted by position.</param>
/// <param name="Sectors">The sectors of the track, in order from the start line.</param>
public sealed record TowerSnapshotMessage(
    string RoomId,
    DateTimeOffset CapturedAtUtc,
    double SessionSeconds,
    double AgeSeconds,
    [property: JsonConverter(typeof(TowerRowsConverter))] IReadOnlyList<TowerRow> Drivers,
    IReadOnlyList<TrackSectorState>? Sectors = null) : LiveViewMessage;

/// <summary>One sector of the track.</summary>
/// <param name="Start">Where it begins, as a share of the lap's length.</param>
/// <param name="Yellow">Whether it is under yellow. Null is not known, which is not a clear track.</param>
public sealed record TrackSectorState(float? Start, bool? Yellow);

/// <summary>One car in the timing.</summary>
/// <param name="DriverKey">The hub's id of this car within the room, the same for every collector.</param>
/// <param name="DisplayName">The driver's name.</param>
/// <param name="CarNumber">Car number, when reported.</param>
/// <param name="SimCarClassId">The simulator's id of the car class.</param>
/// <param name="SimLiveryId">The simulator's id of how the car is painted.</param>
/// <param name="Position">Overall position, 1-based.</param>
/// <param name="PositionInClass">Position within class, 1-based.</param>
/// <param name="CompletedLaps">Laps fully completed, or null when unreported.</param>
/// <param name="TrackPositionFraction">Progress around the current lap, 0..1.</param>
/// <param name="PreviousLapMs">Most recently completed lap.</param>
/// <param name="BestLapMs">Best lap this session.</param>
/// <param name="PreviousLapValid">
/// Whether the lap of <paramref name="PreviousLapMs"/> counted. <see langword="null"/> until the hub has seen this driver finish a
/// lap, which does not mean that it didn't count.
/// </param>
/// <param name="CurrentSectorMs">Cumulative splits for the lap in progress; null entries are sectors not yet reached.</param>
/// <param name="PreviousSectorMs">Cumulative splits for the most recently completed lap.</param>
/// <param name="BestSectorMs">Cumulative splits for the best lap.</param>
/// <param name="GapToCarAheadMs">Gap to the car ahead on track.</param>
/// <param name="InPitLane">Whether the car is in the pit lane.</param>
/// <param name="PitStopStatus">Pit stop progress, as <see cref="RaceIntelligence.Core.Sessions.PitStopStatus"/>.</param>
/// <param name="PitStopCount">Pit stops completed.</param>
/// <param name="FinishStatus">How the car's session ended, as <see cref="RaceIntelligence.Core.Sessions.DriverFinishStatus"/>.</param>
/// <param name="PenaltyCount">Penalties outstanding.</param>
/// <param name="Tier">Whether the car's telemetry can be followed, or only its timing.</param>
public sealed record TowerRow(
    string DriverKey,
    string DisplayName,
    bool IsComputer,
    int? CarNumber,
    string? SimCarClassId,
    string? SimLiveryId,
    int? Position,
    int? PositionInClass,
    int? CompletedLaps,
    float? TrackPositionFraction,
    double? PreviousLapMs,
    double? BestLapMs,
    bool? PreviousLapValid,
    IReadOnlyList<double?> CurrentSectorMs,
    IReadOnlyList<double?> PreviousSectorMs,
    IReadOnlyList<double?> BestSectorMs,
    double? GapToCarAheadMs,
    bool? InPitLane,
    int PitStopStatus,
    int? PitStopCount,
    int FinishStatus,
    int? PenaltyCount,
    LiveDataTier Tier);

/// <summary>One followed driver's telemetry, exactly as their collector wrote it.</summary>
/// <param name="RoomId">The room the driver is in.</param>
/// <param name="DriverKey">Matches a <see cref="TowerRow.DriverKey"/>.</param>
/// <param name="CapturedAtUtc">When the simulator was read, on the collector's clock.</param>
/// <param name="SessionSeconds">
/// When it came, on the same clock as <see cref="TowerSnapshotMessage.SessionSeconds"/>. The last slow frame is sent again to
/// whoever starts to follow the driver, and can be old.
/// </param>
/// <param name="Rate">Which of the car's two streams this is.</param>
/// <param name="Payload">The simulator's own JSON object. Written without a check, so it must have been checked before.</param>
public sealed record CarFrameMessage(
    string RoomId,
    string DriverKey,
    DateTimeOffset CapturedAtUtc,
    double SessionSeconds,
    LiveRate Rate,
    [property: JsonConverter(typeof(RawJsonConverter))] ReadOnlyMemory<byte> Payload) : LiveViewMessage;

/// <summary>Writes bytes that already are JSON.</summary>
internal sealed class RawJsonConverter : JsonConverter<ReadOnlyMemory<byte>>
{
    /// <inheritdoc />
    public override ReadOnlyMemory<byte> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return Encoding.UTF8.GetBytes(document.RootElement.GetRawText());
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, ReadOnlyMemory<byte> value, JsonSerializerOptions options) =>
        writer.WriteRawValue(value.Span, skipInputValidation: true);
}

/// <summary>Every completed lap of one driver that the hub has seen. Always the whole list, for any driver.</summary>
/// <param name="RoomId">The room this belongs to.</param>
/// <param name="DriverKey">Which driver, matching <see cref="TowerRow.DriverKey"/>.</param>
/// <param name="Laps">In ascending order. Empty until the driver finishes one.</param>
/// <param name="Truncated">The oldest laps have been left out, as there is a limit for each driver.</param>
public sealed record LapHistoryMessage(
    string RoomId,
    string DriverKey,
    IReadOnlyList<LapRecord> Laps,
    bool Truncated) : LiveViewMessage;

/// <summary>One completed lap.</summary>
/// <param name="LapNumber">1-based, and contiguous within a history.</param>
/// <param name="LapTimeMs"><see langword="null"/> when the lap was driven while no collector was watching.</param>
/// <param name="SectorMs">
/// Cumulative splits. <see langword="null"/> for a sector that wasn't reported, and empty when the whole lap wasn't.
/// </param>
/// <param name="Valid">Whether the lap counted, or <see langword="null"/> when unknown.</param>
public sealed record LapRecord(
    int LapNumber,
    double? LapTimeMs,
    IReadOnlyList<double?> SectorMs,
    bool? Valid);

/// <summary>A room turned out to be the same session as another one, and is now part of it. The drivers keep their keys.</summary>
/// <param name="RoomId">The room that is gone.</param>
/// <param name="MovedTo">The room to watch instead.</param>
public sealed record RoomMovedMessage(string RoomId, string MovedTo) : LiveViewMessage;

/// <summary>A problem with what a viewer asked for.</summary>
/// <param name="Code">A short stable code, such as <c>roomClosed</c>.</param>
/// <param name="Message">A text for people.</param>
/// <param name="DriverKey">Whose telemetry is missing. The error is over when some of it comes.</param>
/// <param name="RoomId">Which room is gone. The viewer may have asked for another one since.</param>
public sealed record LiveErrorMessage(string Code, string Message, string? DriverKey = null, string? RoomId = null)
    : LiveViewMessage;
