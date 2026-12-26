using Microsoft.EntityFrameworkCore;
using RaceIntelligence.Persistence.RaceRoom.Entities;

namespace RaceIntelligence.Persistence.RaceRoom.Repositories;

/// <summary>Idempotent resolve-or-create access to <c>tracks</c> and <c>track_layouts</c>. See <see cref="ResolveOrCreate"/>.</summary>
/// <param name="db">The context to resolve/create through.</param>
public sealed class TrackRepository(RaceRoomDbContext db)
{
    /// <summary>Resolves or creates a track and one of its layouts in a single call.</summary>
    public async Task<(Track Track, TrackLayout Layout)> ResolveOrCreateAsync(
        string trackName,
        string layoutName,
        CancellationToken ct = default)
    {
        var track = await ResolveOrCreateTrackAsync(trackName, ct).ConfigureAwait(false);
        var layout = await ResolveOrCreateLayoutAsync(track.Id, layoutName, ct).ConfigureAwait(false);
        return (track, layout);
    }

    /// <summary>Resolves or creates a track by (game, name).</summary>
    public Task<Track> ResolveOrCreateTrackAsync(string trackName, CancellationToken ct = default) =>
        db.RowAsync(
            token => db.Tracks.FirstOrDefaultAsync(t => t.Name == trackName, token),
            () => new Track
            {
                Id = Guid.CreateVersion7(),
                Name = trackName,
            },
            "tracks",
            ct);

    /// <summary>Resolves or creates a layout by (track, name).</summary>
    public Task<TrackLayout> ResolveOrCreateLayoutAsync(Guid trackId, string layoutName, CancellationToken ct = default) =>
        db.RowAsync(
            token => db.TrackLayouts.FirstOrDefaultAsync(l => l.TrackId == trackId && l.Name == layoutName, token),
            () => new TrackLayout
            {
                Id = Guid.CreateVersion7(),
                TrackId = trackId,
                Name = layoutName,
            },
            "track_layouts",
            ct);
}
