using System.Text.Json;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Read.Api.Shared;

/// <summary>
/// One stored session, as a picker needs it: enough to recognise and choose, nothing more.
/// </summary>
/// <remarks>
/// The read-side counterpart of <c>docs/queries/session-overview.sql</c>, which is this shape
/// written as SQL and is where the joins below come from.
/// <para>
/// <paramref name="SessionType"/> is the <b>simulator's own raw code, untranslated</b>. Normalising
/// it belongs to the sim-aware translator (ADR 0002) and not to a read endpoint.
/// </para>
/// </remarks>
/// <param name="SessionId">The session's id, and the key for every other read.</param>
/// <param name="StartedAtUtc">When the session began.</param>
/// <param name="EndedAtUtc">When it ended, or <see langword="null"/> if it never recorded an end.</param>
/// <param name="DriverName">The driver's current display name, if the session has a driver.</param>
/// <param name="PlayerName">The name reported for this session specifically — what to show when the driver has since renamed themselves.</param>
/// <param name="TrackName">Track name, if the layout resolved.</param>
/// <param name="LayoutName">Layout name, if the layout resolved.</param>
/// <param name="CarName">Car name, if the car resolved.</param>
/// <param name="SessionType">The simulator's raw session-type code. See remarks.</param>
/// <param name="Details">What this simulator reports about a session that others may not, as the collector sent it.</param>
/// <param name="DriverMismatch">Driven with a simulator account that is known not to be the uploader's.</param>
/// <param name="LapCount">How many laps were recorded.</param>
/// <param name="SampleCount">How many telemetry samples were recorded. Zero means there is nothing to chart.</param>
public sealed record SessionSummaryResponse(
    Guid SessionId,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? EndedAtUtc,
    string? DriverName,
    string? PlayerName,
    string? TrackName,
    string? LayoutName,
    string? CarName,
    SessionType SessionType,
    JsonElement? Details,
    bool DriverMismatch,
    int LapCount,
    int SampleCount);

internal static class SessionMapping
{
    /// <summary>One session summary.</summary>
    public static SessionSummaryResponse ToResponse(this StoredSession session) => new(
        session.SessionId,
        session.StartedAtUtc,
        session.EndedAtUtc,
        session.DriverName,
        session.PlayerName,
        session.TrackName,
        session.LayoutName,
        session.CarName,
        session.SessionType,
        session.Details,
        session.DriverMismatch,
        session.LapCount,
        session.SampleCount);
}
