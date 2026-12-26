namespace RaceIntelligence.Persistence.RaceRoom.Entities;

/// <summary>Which car of the session a number means that one collector gave out.</summary>
public sealed class RecordingEntry
{
    /// <summary>Part of the composite primary key.</summary>
    public Guid RecordingId { get; set; }

    /// <summary>The collector's number. Part of the composite primary key.</summary>
    public int RecordedNumber { get; set; }

    public Guid SessionId { get; set; }

    /// <summary>The car, as <see cref="RaceIntelligence.Core.Storage.SessionEntry.EntryNumber"/>.</summary>
    public int EntryNumber { get; set; }
}
