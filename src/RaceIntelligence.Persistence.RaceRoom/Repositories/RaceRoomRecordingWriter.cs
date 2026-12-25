using System.Text.Json;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Converters;
using RaceIntelligence.Persistence.Core.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Configurations;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Stores a recording, and copies the wear and fuel rates from its details into their own columns.</summary>
public sealed class RaceRoomRecordingWriter(RaceRoomDbContext db) : IRecordingWriter
{
    private readonly RecordingWriter _sessions = new(db);

    public async Task<CreateRecordingResult> CreateAsync(SessionInfo session, int schemaVersion, RecordingUploader uploader, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);

        RaceRoomSessionDetails? details;
        try
        {
            details = RaceRoomDetails.FromJson<RaceRoomSessionDetails>(session.Details);
        }
        catch (JsonException ex)
        {
            return new InvalidDetails(ex.Message);
        }

        var refused = CheckedSmallIntConverter.FindOutOfRange(nameof(details.FuelUsageRate), details?.FuelUsageRate)
            ?? CheckedSmallIntConverter.FindOutOfRange(nameof(details.TyreWearRate), details?.TyreWearRate);
        if (refused is not null)
        {
            return refused;
        }

        return await _sessions.CreateAsync(
            // Everybody who can open the session can read this, so only what is known here is stored. An account id is not.
            session with { Details = details is null ? null : RaceRoomDetails.ToJson(details) },
            schemaVersion,
            uploader,
            row =>
            {
                row.Property<int?>(SessionConfiguration.FuelUsageRate).CurrentValue = details?.FuelUsageRate;
                row.Property<int?>(SessionConfiguration.TyreWearRate).CurrentValue = details?.TyreWearRate;
            },
            ct).ConfigureAwait(false);
    }

    public Task<Guid?> FindUploaderAsync(Guid recordingId, CancellationToken ct) => _sessions.FindUploaderAsync(recordingId, ct);

    public Task<bool> UpdateAsync(Guid recordingId, RecordingUpdate update, CancellationToken ct) =>
        _sessions.UpdateAsync(recordingId, update, ct);
}
