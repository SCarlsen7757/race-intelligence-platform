using System.ComponentModel.DataAnnotations;

namespace RaceIntelligence.Web.Shared;

/// <summary>
/// Configuration for the live hub, bound from the <c>Live</c> configuration section.
/// </summary>
public sealed class LiveHubOptions
{
    /// <summary>The configuration section these are bound from.</summary>
    public const string SectionName = "Live";

    /// <summary>
    /// How often the key of an open publishing connection is checked again. Together with how long
    /// an answer is remembered (<c>CollectorKeys.FreshFor</c>), this is how long a revoked key can
    /// go on publishing. The admin portal promises less than a minute.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:00:25")]
    public TimeSpan KeyCheckInterval { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How long a room survives with no frames from any publisher before the hub forgets it.
    /// </summary>
    /// <remarks>
    /// Long enough to cover a reconnect, so a collector whose socket drops mid-race rejoins the
    /// room it was already in — viewers watching it never notice. Short enough that a finished
    /// session leaves the dashboard on its own when a client is killed without a goodbye.
    /// </remarks>
    [Range(typeof(TimeSpan), "00:00:05", "00:10:00")]
    public TimeSpan RoomExpiry { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How often expired rooms are swept and everybody is sent the list of them. A page that hears nothing for 15 seconds goes
    /// to another hub, so it can't be much longer.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:01", "00:00:05")]
    public TimeSpan RoomSweepInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The largest message the hub will read from a publishing socket, in bytes.
    /// </summary>
    /// <remarks>
    /// Sized for the worst realistic standings frame: a full 128-car grid, every field populated,
    /// with room to spare. A publisher that exceeds this is malfunctioning or malicious, and
    /// either way the connection is closed rather than the hub buffering whatever it is sent.
    /// </remarks>
    [Range(4 * 1024, 4 * 1024 * 1024)]
    public int MaxPublisherMessageBytes { get; init; } = 512 * 1024;

    /// <summary>
    /// The key of each game's replay service, by game key. A game whose key is missing or empty has no
    /// replays, and everything else works as usual.
    /// </summary>
    public Dictionary<string, string?> ReplayKeys { get; init; } = [];
}
