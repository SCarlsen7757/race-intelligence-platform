using System.ComponentModel.DataAnnotations;
using RaceIntelligence.Collector.Abstractions;

namespace RaceIntelligence.Replay.RaceRoom;

public sealed class ReplayOptions
{
    public const string SectionName = "Replay";

    /// <summary>The live hub, with a slash at the end.</summary>
    [ServiceUrl]
    public string HubUrl { get; init; } = "http://localhost:5044/";

    /// <summary>The same key as the hub has in <c>Live:ReplayKeys:raceroom</c>. Without one, replays are off.</summary>
    public string? Key { get; init; }

    /// <summary>How many can play at the same time. The dashboard has no login, so anybody can start one.</summary>
    [Range(1, 20)]
    public int MaxPlaying { get; init; } = 2;

    /// <summary>How long a replay goes on after the last page that shows it was closed.</summary>
    [Range(typeof(TimeSpan), "00:00:10", "1.00:00:00")]
    public TimeSpan StopsAfter { get; init; } = TimeSpan.FromMinutes(2);
}
