using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.Api.Features.ListSessions;

/// <summary>A page of sessions, newest first, with the cursor that continues it.</summary>
/// <param name="Sessions">The page, ordered by <see cref="SessionSummaryResponse.StartedAtUtc"/> descending.</param>
/// <param name="NextBefore">Pass as before for the next page. Absent on the last page.</param>
/// <param name="NextBeforeId">Pass as beforeId alongside before to include tied timestamps.</param>
public sealed record SessionPageResponse(
    IReadOnlyList<SessionSummaryResponse> Sessions,
    DateTimeOffset? NextBefore,
    Guid? NextBeforeId);
