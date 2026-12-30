using System.Security.Cryptography;
using Microsoft.Net.Http.Headers;
using RaceIntelligence.Core.Storage;

namespace RaceIntelligence.Read.Api.Shared;

/// <summary>
/// Lets a browser keep an answer that is made of nothing but the samples of a recording. It asks every time whether the
/// answer is still the same, and only gets it again when it isn't.
/// </summary>
/// <remarks>
/// Not for what can change without a new sample, such as laps, timing and names.
/// </remarks>
public static class StoredSamples
{
    // The same samples can become another answer when the code changes. All of our assemblies, because a query is in one
    // and the contract in another.
    private static readonly string Build = HashOfBuild();

    /// <param name="context">The request, and where the headers go.</param>
    /// <param name="telemetry">Where the samples are.</param>
    /// <param name="recordingId">A recording that exists.</param>
    /// <param name="laps">The laps that the answer is about, or null when it is about all of them.</param>
    /// <param name="read">Makes the answer. It is not called when the browser already has it.</param>
    /// <param name="ct">Cancellation token.</param>
    public static async Task<IResult> AnswerAsync(
        HttpContext context,
        ITelemetryReader telemetry,
        Guid recordingId,
        IReadOnlyList<int>? laps,
        Func<Task<IResult>> read,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(telemetry);
        ArgumentNullException.ThrowIfNull(read);

        // Before the answer is read. A sample that comes in between is then in an answer with the older tag, which is only
        // read once too often. The other way round it would be missing for good.
        long count = await telemetry.CountStoredSamplesAsync(recordingId, laps, ct).ConfigureAwait(false);

        // Weak, because the same answer is compressed in several ways.
        var tag = new EntityTagHeaderValue($"\"{Build}-{count}\"", isWeak: true);
        bool isKnown = context.Request.GetTypedHeaders().IfNoneMatch.Any(known => known.Compare(tag, useStrongComparison: false));

        var answer = isKnown ? Results.StatusCode(StatusCodes.Status304NotModified) : await read().ConfigureAwait(false);
        if (isKnown || answer is IStatusCodeHttpResult { StatusCode: StatusCodes.Status200OK })
        {
            var headers = context.Response.GetTypedHeaders();
            headers.ETag = tag;
            headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        }

        return answer;
    }

    private static string HashOfBuild()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "RaceIntelligence.*.dll").Order(StringComparer.Ordinal))
        {
            hash.AppendData(File.ReadAllBytes(file));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset().AsSpan(0, 8));
    }
}
