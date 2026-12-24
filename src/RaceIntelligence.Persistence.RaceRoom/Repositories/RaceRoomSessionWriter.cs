using System.Text.Json;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.Core.Converters;
using RaceIntelligence.Persistence.Core.Repositories;
using RaceIntelligence.Persistence.RaceRoom.Configurations;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Stores a session, and copies the wear and fuel rates from its details into their own columns.</summary>
public sealed class RaceRoomSessionWriter(RaceRoomDbContext db) : ISessionWriter
{
    private readonly SessionWriter _sessions = new(db);

    public async Task<CreateSessionResult> CreateAsync(SessionInfo session, int schemaVersion, SessionUploader uploader, CancellationToken ct)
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
            session,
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

    public Task<bool> UpdateAsync(Guid recordingId, SessionUpdate update, CancellationToken ct) =>
        _sessions.UpdateAsync(recordingId, update, ct);
}
