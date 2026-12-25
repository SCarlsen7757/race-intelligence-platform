namespace RaceIntelligence.Persistence.Core.Entities;

/// <summary>Somebody who was in a session, whether they recorded it or not.</summary>
/// <remarks>
/// Known by the simulator's own id, because a name can change and two people can have the same one. A computer driver is
/// one too, with an id that the connector makes. A car that was stored without an id has no driver, only a name
/// (<see cref="RaceIntelligence.Core.Storage.SessionEntry"/>).
/// <para>
/// Each simulator has a database of its own, so the same person in another one is another row there. Who they are
/// across simulators is said by a person, in the identity registry (ADR 0002).
/// </para>
/// </remarks>
public sealed class Driver
{
    /// <summary>Our own id, which is the one that leaves the database.</summary>
    public Guid Id { get; set; }

    /// <summary>The simulator's id, such as that of a RaceRoom account. See <see cref="RaceIntelligence.Core.Sessions.DriverStanding.SimDriverId"/>.</summary>
    public required string SimDriverId { get; set; }

    /// <summary>Whether it is a computer driver, and not a player.</summary>
    public bool IsComputer { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A name that a driver has had. The one that was seen last is the one to show.</summary>
public sealed class DriverName
{
    public Guid DriverId { get; set; }

    public required string Name { get; set; }

    /// <summary>
    /// When the driver came into the first session with this name. Sessions can be uploaded much later and in another order.
    /// </summary>
    public DateTimeOffset FirstSeenAt { get; set; }

    /// <summary>The same for the last session.</summary>
    public DateTimeOffset LastSeenAt { get; set; }
}
