using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Persistence.Core.Repositories;

namespace RaceIntelligence.Read.Api.Shared;

/// <summary>
/// One stored session, as a picker needs it: enough to recognise and choose, nothing more.
/// </summary>
/// <remarks>
/// The read-side counterpart of <c>docs/queries/session-overview.sql</c>, which is this shape
/// written as SQL and is where the joins below come from.
/// <para>
/// <paramref name="SessionType"/>, <paramref name="FuelUsageRate"/> and
/// <paramref name="TyreWearRate"/> are the <b>simulator's own raw codes, untranslated</b> — the same
/// values the collector stored, because normalising them belongs to the sim-aware translator
/// (ADR 0002) and not to a read endpoint. For RaceRoom the rates encode <c>-1</c> = not available,
/// <c>0</c> = off, <c>1</c>–<c>4</c> = 1x–4x. Note <c>-1</c> sorts below <c>0</c>: "the rate was on"
/// is <c>&gt; 0</c>, never "non-zero".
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
/// <param name="FuelUsageRate">The simulator's raw fuel-rate code. See remarks.</param>
/// <param name="TyreWearRate">The simulator's raw tyre-wear-rate code. See remarks.</param>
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
    int? FuelUsageRate,
    int? TyreWearRate,
    int LapCount,
    int SampleCount);

internal static class SessionMapping
{
    /// <summary>One session summary.</summary>
    public static SessionSummaryResponse ToResponse(this SessionListRow row) => new(
        row.Session.Id,
        row.Session.StartedAt,
        row.Session.EndedAt,
        row.DriverName,
        row.Session.PlayerName,
        row.TrackName,
        row.LayoutName,
        row.CarName,
        row.Session.SessionType,
        row.Session.FuelUsageRate,
        row.Session.TyreWearRate,
        row.LapCount,
        row.SampleCount);
}
