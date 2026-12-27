using RaceIntelligence.Web.Shared.Rooms;
using StackExchange.Redis;

namespace RaceIntelligence.Web.Shared.Bus;

/// <summary>The claim of several hubs: a key in Redis that ends when it is not renewed.</summary>
public sealed class RedisKeeperClaim(IConnectionMultiplexer redis) : IKeeperClaim
{
    /// <summary>
    /// The number goes by the clock of Redis, and up from the last one. So it is higher also when Redis has lost what it knew.
    /// </summary>
    private const string Take = """
        if redis.call('EXISTS', KEYS[1]) == 1 then return false end
        local time = redis.call('TIME')
        local last = tonumber(redis.call('GET', KEYS[2]) or '0')
        local keeper = string.format('%.0f', math.max(time[1] * 1000000 + time[2], last + 1))
        redis.call('SET', KEYS[2], keeper)
        redis.call('SET', KEYS[1], keeper, 'PX', ARGV[1])
        return { keeper, redis.call('GET', KEYS[3]) }
        """;

    private const string Renew = """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 0 end
        redis.call('PEXPIRE', KEYS[1], ARGV[2])
        redis.call('EXPIRE', KEYS[2], ARGV[3])
        return 1
        """;

    private const string GiveUp = """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 0 end
        redis.call('SET', KEYS[2], ARGV[2], 'EX', ARGV[3])
        redis.call('DEL', KEYS[1])
        return 1
        """;

    /// <inheritdoc/>
    public async Task<KeeperTurn?> TryTakeAsync()
    {
        var answer = await RunAsync(
            Take,
            [LiveRedis.KeeperKey, LiveRedis.LastKeeperKey, LiveRedis.RacesKey],
            [(long)KeeperService.ClaimLasts.TotalMilliseconds]);
        return answer.IsNull ? null : new KeeperTurn((long)answer[0], (byte[]?)answer[1]);
    }

    /// <inheritdoc/>
    public async Task<bool> RenewAsync(long keeper) => (bool)await RunAsync(
        Renew,
        [LiveRedis.KeeperKey, LiveRedis.RacesKey],
        [keeper, (long)KeeperService.ClaimLasts.TotalMilliseconds, (long)LiveRedis.RacesLast.TotalSeconds]);

    /// <inheritdoc/>
    public Task GiveUpAsync(long keeper, SavedRaces races) => RunAsync(
        GiveUp,
        [LiveRedis.KeeperKey, LiveRedis.RacesKey],
        [keeper, races.ToBytes(), (long)LiveRedis.RacesLast.TotalSeconds]);

    private Task<RedisResult> RunAsync(string script, RedisKey[] keys, RedisValue[] values) =>
        redis.GetDatabase().ScriptEvaluateAsync(script, keys, values);
}
