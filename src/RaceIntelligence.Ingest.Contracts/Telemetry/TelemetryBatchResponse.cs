namespace RaceIntelligence.Ingest.Contracts.Telemetry;

/// <summary>
/// Response body for <c>POST /api/v1/recordings/{id}/telemetry:batch</c>. Sent as plain JSON: unlike
/// the request, this is a small, low-frequency payload (one per batch upload, not one per sample).
/// </summary>
/// <param name="Accepted">Number of samples actually inserted as new rows.</param>
/// <param name="Duplicates">Number of samples skipped because they had already been written by a previous attempt at this batch.</param>
public sealed record TelemetryBatchResponse(int Accepted, int Duplicates);
