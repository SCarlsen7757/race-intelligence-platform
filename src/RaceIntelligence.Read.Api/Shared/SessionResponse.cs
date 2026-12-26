using System.Text.Json;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Read.Api.Shared;

/// <summary>One stored session and who recorded it, as a list needs it: enough to recognise and choose.</summary>
/// <param name="SessionId">The session's id. That of any of its recordings finds it too.</param>
/// <param name="StartedAtUtc">When the first recording of it began.</param>
/// <param name="TrackName">Track name, if the layout resolved.</param>
/// <param name="LayoutName">Layout name, if the layout resolved.</param>
/// <param name="LayoutId">The simulator's own id of the layout. Sessions with the same one can be compared.</param>
/// <param name="LayoutLengthMeters">The layout's length when it was driven, if the simulator reported one.</param>
/// <param name="SessionType">
/// The <b>simulator's own raw code, untranslated</b>. Normalising it belongs to the sim-aware translator (ADR 0002)
/// and not to a read endpoint.
/// </param>
/// <param name="Recordings">In the order they began. A driver who came back has more than one.</param>
public sealed record SessionResponse(
    Guid SessionId,
    DateTimeOffset StartedAtUtc,
    string? TrackName,
    string? LayoutName,
    string? LayoutId,
    double? LayoutLengthMeters,
    SessionType SessionType,
    IReadOnlyList<RecordingResponse> Recordings);

/// <summary>What one driver recorded of a session.</summary>
/// <param name="RecordingId">The key for everything that only this driver has.</param>
/// <param name="EntryNumber">Which car in the timing of the session is the driver's.</param>
/// <param name="StartedAtUtc">When it began, by the clock of the driver's computer.</param>
/// <param name="EndedAtUtc">When it ended, or <see langword="null"/> if it never recorded an end.</param>
/// <param name="DriverId">The same in every session, whatever the driver is called. It is ours, and not that of the simulator.</param>
/// <param name="SimDriverId">The simulator's id of the driver, such as that of a RaceRoom account.</param>
/// <param name="DriverName">The driver's newest name.</param>
/// <param name="CarName">Car name, if it is known.</param>
/// <param name="Details">What this simulator reports about a session that others may not, as the collector sent it.</param>
/// <param name="DriverMismatch">Driven with a simulator account that is known not to be the uploader's.</param>
/// <param name="LapCount">How many laps were recorded.</param>
/// <param name="BestLapMs">The fastest valid lap, if any valid lap has a time.</param>
/// <param name="HasTelemetry">Whether there is anything to chart, however many laps there are.</param>
public sealed record RecordingResponse(
    Guid RecordingId,
    int EntryNumber,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? EndedAtUtc,
    Guid DriverId,
    string SimDriverId,
    string DriverName,
    string? CarName,
    JsonElement? Details,
    bool DriverMismatch,
    int LapCount,
    double? BestLapMs,
    bool HasTelemetry);

internal static class SessionMapping
{
    public static SessionResponse ToResponse(this StoredSession session) => new(
        session.SessionId,
        session.StartedAtUtc,
        session.TrackName,
        session.LayoutName,
        session.LayoutId,
        session.LayoutLengthMeters,
        session.SessionType,
        [
            .. session.Recordings.Select(recording => new RecordingResponse(
                recording.RecordingId,
                recording.EntryNumber,
                recording.StartedAtUtc,
                recording.EndedAtUtc,
                recording.DriverId,
                recording.SimDriverId,
                recording.DriverName,
                recording.CarName,
                recording.Details,
                recording.DriverMismatch,
                recording.LapCount,
                recording.BestLapTime?.TotalMilliseconds,
                recording.HasTelemetry)),
        ]);
}
