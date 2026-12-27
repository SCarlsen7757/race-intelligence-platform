using RaceIntelligence.Web.Shared.Rooms;

namespace RaceIntelligence.Web.Shared.Bus;

/// <summary>Decides which hub is the keeper. Only one has the claim at a time.</summary>
public interface IKeeperClaim
{
    /// <summary>Takes the claim when nobody has it.</summary>
    /// <returns>This hub's turn as the keeper, or null while another hub has the claim.</returns>
    Task<KeeperTurn?> TryTakeAsync();

    /// <summary>Keeps the claim for a while longer. It has to be done once a second.</summary>
    /// <returns>False when this hub has lost it.</returns>
    Task<bool> RenewAsync(long keeper);

    /// <summary>Gives the claim away, together with the races, so that another hub can go on at once.</summary>
    Task GiveUpAsync(long keeper, SavedRaces races);
}

/// <summary>A turn as the keeper.</summary>
/// <param name="Keeper">Its number, which is higher than those of all turns before it.</param>
/// <param name="SavedRaces">What the keeper before it saved, or null when there is nothing.</param>
public sealed record KeeperTurn(long Keeper, byte[]? SavedRaces);

/// <summary>The claim of a hub that is alone, and so is always the keeper.</summary>
public sealed class OnlyHubClaim(TimeProvider timeProvider) : IKeeperClaim
{
    /// <inheritdoc/>
    public Task<KeeperTurn?> TryTakeAsync() => Task.FromResult<KeeperTurn?>(new KeeperTurn(timeProvider.GetUtcNow().UtcTicks, null));

    /// <inheritdoc/>
    public Task<bool> RenewAsync(long keeper) => Task.FromResult(true);

    /// <inheritdoc/>
    public Task GiveUpAsync(long keeper, SavedRaces races) => Task.CompletedTask;
}
