using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace RaceIntelligence.Identity.Client;

/// <summary>Asks the identity service about collector keys, and remembers the ones that are allowed.</summary>
/// <remarks>
/// A remembered key is asked about again after <see cref="FreshFor"/>, which is how a revoked one
/// stops working. If the identity service is down, remembered keys keep working, so a race that is
/// being uploaded is not lost.
/// </remarks>
public sealed class CollectorKeys(HttpClient identity, TimeProvider clock, ILogger<CollectorKeys> logger) : ICollectorKeys, IDisposable
{
    public static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(30);

    /// <summary>How long to leave an identity service alone that did not answer.</summary>
    public static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(15);

    // Only allowed keys are remembered, so made-up ones cannot fill the memory.
    private readonly ConcurrentDictionary<string, Known> _known = new();
    private readonly ConcurrentDictionary<string, Lazy<Task<KeyCheck>>> _asking = new();

    // Made-up keys wait for each other. Known ones never wait here, so a flood of made-up keys
    // cannot delay the check that notices a revoked one.
    private readonly SemaphoreSlim _unknownKeys = new(8);

    public async ValueTask<KeyCheck> CheckAsync(string? key, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(key))
        {
            return new KeyRefused();
        }

        var digest = CollectorKeyFormat.Digest(key);
        var id = Convert.ToHexString(digest);
        if (_known.TryGetValue(id, out var known) && clock.GetElapsedTime(known.CheckedAt) < known.GoodFor)
        {
            return new KeyAllowed(known.Owner);
        }

        // One question at a time per key, whoever asks. It outlives a caller that gives up,
        // because the others are still waiting for it.
        var asking = _asking.GetOrAdd(id, _ => new(() => AskAsync(id, digest)));
        return await asking.Value.WaitAsync(ct).ConfigureAwait(false);
    }

    private async Task<KeyCheck> AskAsync(string id, byte[] digest)
    {
        var isUnknown = !_known.ContainsKey(id);
        if (isUnknown)
        {
            await _unknownKeys.WaitAsync().ConfigureAwait(false);
        }

        try
        {
            var answer = await RequestAsync(digest).ConfigureAwait(false);
            switch (answer)
            {
                case KeyAllowed allowed:
                    _known[id] = new(allowed.Owner, clock.GetTimestamp(), FreshFor);
                    return answer;

                case KeyCheckUnavailable when _known.TryGetValue(id, out var known):
                    _known[id] = known with { CheckedAt = clock.GetTimestamp(), GoodFor = RetryAfter };
                    return new KeyAllowed(known.Owner);

                case KeyRefused:
                    _known.TryRemove(id, out _);
                    return answer;

                default:
                    return answer;
            }
        }
        finally
        {
            if (isUnknown)
            {
                _unknownKeys.Release();
            }

            _asking.TryRemove(id, out _);
        }
    }

    private async Task<KeyCheck> RequestAsync(byte[] digest)
    {
        try
        {
            using var response = await identity
                .PostAsJsonAsync("service/v1/keys/resolve", new ResolveKeyRequest(digest)).ConfigureAwait(false);

            // An unknown key is answered with 200 too. Any other status is about this service or
            // the way there, for example a wrong service key, and says nothing about the collector.
            if (response.StatusCode != HttpStatusCode.OK)
            {
                logger.LogError(
                    "The identity service answered {StatusCode} instead of checking a key. If it is 401, 'Identity:ServiceKey' differs between the two.",
                    (int)response.StatusCode);
                return new KeyCheckUnavailable();
            }

            var answer = await response.Content.ReadFromJsonAsync<ResolveKeyResponse>().ConfigureAwait(false);
            return answer switch
            {
                { Accepted: true, Owner: { } owner } => new KeyAllowed(owner),
                { Accepted: false } => new KeyRefused(),
                _ => new KeyCheckUnavailable(),
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            logger.LogWarning("The identity service could not be asked about a key. {Reason}", ex.Message);
            return new KeyCheckUnavailable();
        }
    }

    public void Dispose()
    {
        identity.Dispose();
        _unknownKeys.Dispose();
    }

    private sealed record Known(CollectorOwner Owner, long CheckedAt, TimeSpan GoodFor);
}
