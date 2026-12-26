using System.Text.Json;
using Microsoft.EntityFrameworkCore;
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
public sealed class RecordingWriter(RaceRoomDbContext db) : IRecordingWriter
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

        // Everybody who can open the session can read this, so only what is known here is stored. An account id is not.
        session = session with { Details = details is null ? null : RaceRoomDetails.ToJson(details) };

        if (await FindUploaderAsync(session.RecordingId, ct).ConfigureAwait(false) is { } earlier)
        {
            return AlreadyStored(earlier, uploader);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);

        var version = await _versions.ResolveOrCreateAsync(session.GameVersion, ct).ConfigureAwait(false);

        var drivers = await _drivers.PutAsync(
            [new SeenDriver(session.SimDriverId, session.PlayerName ?? string.Empty, session.StartedAtUtc)], names: [], ct).ConfigureAwait(false);

        var layoutId = await _content.PutLayoutAsync(session, ct).ConfigureAwait(false);
        var entry = ContentRepository.WithKnownIds(RecordingMapper.ToEntry(session, drivers[session.SimDriverId]));
        await _content.PutCarsAsync([entry], ct).ConfigureAwait(false);

        var stored = RecordingMapper.ToSession(session, layoutId);
        stored.FuelUsageRate = details?.FuelUsageRate;
        stored.TyreWearRate = details?.TyreWearRate;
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
        db.Recordings.Add(RecordingMapper.ToRecording(session, stored.Id, version.Id, schemaVersion, uploader));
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
        return true;
    }
}
