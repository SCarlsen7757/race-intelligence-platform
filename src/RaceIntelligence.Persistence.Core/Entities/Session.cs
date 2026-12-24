using RaceIntelligence.Core.Sessions;

namespace RaceIntelligence.Persistence.Core.Entities;

/// <summary>
/// One session on a game server, whoever recorded it: everything that is the same for all who drove in it.
/// </summary>
/// <remarks>What one driver's collector adds to it is a <see cref="Recording"/>. See ADR 0005.</remarks>
public sealed class Session
{
    /// <summary>Primary key. The id of the recording that it was first known from.</summary>
    public Guid Id { get; set; }

    /// <summary>The track layout used, if known.</summary>
    public Guid? TrackLayoutId { get; set; }

    public TrackLayout? TrackLayout { get; set; }

    /// <summary>
    /// The type of session. Collectors that perform no analysis (the norm) store the sim's raw
    /// session-type value here unmapped, reinterpreted through this enum's underlying type rather
    /// than translated to its named values — the correct mapping depends on which sim produced it.
    /// A later analysis pass (which does know the sim) is expected to rewrite this to the canonical
    /// numbering. Stored as <c>smallint</c>, not a native Postgres enum — see
    /// the simulator's sample entity for why.
    /// </summary>
    public SessionType SessionType { get; set; }

    /// <summary>Whether it is the first of its type on this server, the second and so on, if known.</summary>
    public int? Iteration { get; set; }

    /// <summary>When the first recording of it began.</summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>When the last recording of it ended, if any has.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    public ICollection<Recording> Recordings { get; set; } = new List<Recording>();
}
