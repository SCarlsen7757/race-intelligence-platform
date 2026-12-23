using RaceIntelligence.Identity.Client;

namespace RaceIntelligence.Web.Tests.Support;

/// <summary>The identity service's answers, which a test can change while a connection is open.</summary>
public sealed class FakeCollectorKeys : ICollectorKeys
{
    public const string Key = "a-drivers-key";

    public static readonly CollectorOwner Owner =
        new(Guid.NewGuid(), Guid.NewGuid(), "Driver", "Laptop", ["raceroom", "fake"], []);

    public KeyCheck Answer { get; set; } = new KeyAllowed(Owner);

    public int Checks { get; private set; }

    public ValueTask<KeyCheck> CheckAsync(string? key, CancellationToken ct)
    {
        Checks++;
        return new(key == Key ? Answer : new KeyRefused());
    }
}
