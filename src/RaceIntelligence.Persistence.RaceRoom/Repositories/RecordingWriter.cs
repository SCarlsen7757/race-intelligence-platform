using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Core.Storage;
using RaceIntelligence.Persistence.RaceRoom.Converters;
using RaceIntelligence.Persistence.RaceRoom.Entities;
using RaceIntelligence.Persistence.RaceRoom.Mapping;
using RaceIntelligence.RaceRoom.Telemetry;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>
/// Stores a recording and its session, and adds what they point at and is not there yet.
/// </summary>
/// <param name="db">The store to write to. The repositories below share it, and so its transaction.</param>
/// <param name="logger">For the search for others in the same race.</param>
public sealed class RecordingWriter(RaceRoomDbContext db, ILogger<TimingRepository>? logger = null) : IRecordingWriter
{
    private readonly GameVersionRepository _versions = new(db);
    private readonly DriverRepository _drivers = new(db);
    private readonly ContentRepository _content = new(db);

    /// <inheritdoc/>
    /// <remarks>
    /// The repositories below write at once, so without the transaction a failure would leave rows behind, such as a driver
    /// who was in no session.
    /// </remarks>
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
            ?? CheckedSmallIntConverter.FindOutOfRange(nameof(details.TyreWearRate), details?.TyreWearRate)
            ?? CheckedSmallIntConverter.FindOutOfRange(nameof(session.SessionType), (int)session.SessionType);
        if (refused is not null)
        {
            return refused;
        }

        if (await FindUploaderAsync(session.RecordingId, ct).ConfigureAwait(false) is { } earlier)
        {
            return AlreadyStored(earlier, uploader);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);

        var version = await _versions.ResolveOrCreateAsync(session.GameVersion, ct).ConfigureAwait(false);

        var drivers = await _drivers.PutAsync(
            [new SeenDriver(session.SimDriverId, session.PlayerName ?? string.Empty, session.StartedAtUtc)], names: [], ct).ConfigureAwait(false);

        var layoutId = await _content.PutLayoutAsync(session, ct).ConfigureAwait(false);
        var entry = ContentRepository.WithKnownIds(RecordingMapper.ToEntry(session, details, drivers[session.SimDriverId]));
        await _content.PutCarsAsync([entry], ct).ConfigureAwait(false);

        var stored = RecordingMapper.ToSession(session, details, layoutId);
        db.Sessions.Add(stored);
        db.Entry(entry).Property(TimingRepository.SessionId).CurrentValue = stored.Id;
        db.SessionEntries.Add(entry);
        db.RecordingEntries.Add(new RecordingEntry
        {
            RecordingId = session.RecordingId,
            RecordedNumber = SessionEntry.Own,
            SessionId = stored.Id,
            EntryNumber = entry.EntryNumber,
        });
        db.Recordings.Add(RecordingMapper.ToRecording(session, details, stored.Id, version.Id, schemaVersion, uploader));
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return new RecordingCreated();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation())
        {
            // Another create for the same recording id was first. Usually it is the same one, sent
            // twice, but the id could also be somebody else's.
            await transaction.RollbackAsync(ct).ConfigureAwait(false);
            if (await FindUploaderAsync(session.RecordingId, ct).ConfigureAwait(false) is { } winner)
            {
                return AlreadyStored(winner, uploader);
            }

            throw;
        }
    }

    /// <inheritdoc/>
    public Task<Guid?> FindUploaderAsync(Guid recordingId, CancellationToken ct) =>
        db.Recordings.AsNoTracking()
            .Where(r => r.Id == recordingId)
            .Select(r => (Guid?)r.UploaderId)
            .FirstOrDefaultAsync(ct);

    private static CreateRecordingResult AlreadyStored(Guid storedBy, RecordingUploader uploader) =>
        storedBy == uploader.PersonId ? new RecordingAlreadyExists() : new RecordingOfAnotherUploader();

    /// <inheritdoc/>
    public async Task<bool> UpdateAsync(Guid recordingId, RecordingUpdate update, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(update);

        var recording = await db.Recordings.FirstOrDefaultAsync(r => r.Id == recordingId, ct).ConfigureAwait(false);
        if (recording is null)
        {
            return false;
        }

        recording.EndedAt = update.EndedAtUtc ?? recording.EndedAt;
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        if (update.EndedAtUtc is not null)
        {
            // Usually done with the last lap. This is for when that failed.
            await new TimingRepository(db, logger).TryJoinOthersAsync(recordingId, ct).ConfigureAwait(false);
        }

        return true;
    }
}
