using RaceIntelligence.Core.Sessions;
using RaceIntelligence.Live.Contracts.Publish;

namespace RaceIntelligence.Web.Shared.Rooms;

/// <summary>What a room is about: which game, which track and what kind of session.</summary>
/// <remarks>
/// Two sessions on different servers can have the same one. <see cref="SessionMatcher"/> tells them apart.
/// </remarks>
/// <param name="GameKey">Which simulator.</param>
/// <param name="TrackName">Track name as the simulator reports it.</param>
/// <param name="LayoutName">Layout name as the simulator reports it.</param>
/// <param name="SessionType">The simulator's own raw session type value, uninterpreted.</param>
/// <param name="ReplayId">
/// Which replay it is, or null for a session being driven now. A replay never shares a room with
/// anything else, not even with another replay of the same session. Everybody in it is in the same session.
/// </param>
public readonly record struct RoomKey(
    string GameKey,
    string TrackName,
    string LayoutName,
    int SessionType,
    Guid? ReplayId = null)
{
    /// <summary>What a session announcement is about.</summary>
    /// <remarks>
    /// Names are trimmed and compared case-insensitively. They come from the same simulator build
    /// on both machines so they ought to match byte for byte, and this costs nothing — but a room
    /// that silently forked into two because one client reported a trailing space would present as
    /// "the merge does not work", which is a bad thing to have to debug from a race report.
    /// </remarks>
    public static RoomKey From(LiveSessionFrame frame, Guid? replayId = null)
    {
        ArgumentNullException.ThrowIfNull(frame);

        return new RoomKey(
            frame.GameKey.Trim(),
            frame.TrackName.Trim(),
            frame.LayoutName.Trim(),
            frame.SessionType,
            replayId);
    }

    /// <inheritdoc />
    public bool Equals(RoomKey other) =>
        ReplayId is not null || other.ReplayId is not null
            ? ReplayId == other.ReplayId
            : IsSameKind(other);

    private bool IsSameKind(RoomKey other) =>
        SessionType == other.SessionType
        && string.Equals(GameKey, other.GameKey, StringComparison.OrdinalIgnoreCase)
        && string.Equals(TrackName, other.TrackName, StringComparison.OrdinalIgnoreCase)
        && string.Equals(LayoutName, other.LayoutName, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc />
    public override int GetHashCode() => ReplayId?.GetHashCode() ?? HashCode.Combine(
        SessionType,
        StringComparer.OrdinalIgnoreCase.GetHashCode(GameKey),
        StringComparer.OrdinalIgnoreCase.GetHashCode(TrackName),
        StringComparer.OrdinalIgnoreCase.GetHashCode(LayoutName));
}
