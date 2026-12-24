using RaceIntelligence.Read.Api.Shared;

namespace RaceIntelligence.Read.Api.Features.ListRecordings;

/// <summary>A page of recordings, newest first, with the cursor that continues it.</summary>
/// <param name="Recordings">The page, ordered by <see cref="RecordingSummaryResponse.StartedAtUtc"/> descending.</param>
/// <param name="NextBefore">Pass as before for the next page. Absent on the last page.</param>
/// <param name="NextBeforeId">Pass as beforeId alongside before to include tied timestamps.</param>
public sealed record RecordingPageResponse(
    IReadOnlyList<RecordingSummaryResponse> Recordings,
    DateTimeOffset? NextBefore,
    Guid? NextBeforeId);
