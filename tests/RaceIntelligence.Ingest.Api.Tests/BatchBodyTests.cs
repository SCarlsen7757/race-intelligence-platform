using System.IO.Compression;
using MessagePack;
using Microsoft.AspNetCore.Http;
using RaceIntelligence.Ingest.Api.Shared;
using RaceIntelligence.Ingest.Contracts.Telemetry;
using Shouldly;

namespace RaceIntelligence.Ingest.Api.Tests;

public sealed class BatchBodyTests
{
    private static readonly byte[] Body = Pack(new string('a', 5_000));

    [Theory]
    [InlineData(null)]
    [InlineData("br")]
    public async Task A_batch_is_read_compressed_or_not(string? encoding)
    {
        var (text, problem) = await ReadAsync(encoding is null ? Body : Compress(Body), encoding);

        problem.ShouldBeNull();
        text.ShouldBe(new string('a', 5_000));
    }

    /// <summary>The largest string that is accepted has a header of five bytes before it.</summary>
    [Theory]
    [InlineData(0, null)]
    [InlineData(1, StatusCodes.Status413PayloadTooLarge)]
    public async Task What_it_unpacks_to_has_a_limit_too(int over, int? status)
    {
        byte[] packed = Compress(Pack(new string('a', (int)BatchBody.MaxBytes - 5 + over)));
        packed.Length.ShouldBeLessThan(10_000);

        var (text, problem) = await ReadAsync(packed, "br");

        problem.ShouldBe(status);
        (text is null).ShouldBe(status is not null);
    }

    [Theory]
    [InlineData("gzip")]
    [InlineData("br, br")]
    public async Task Another_encoding_is_refused_by_name(string encoding) =>
        (await ReadAsync(Body, encoding)).Problem.ShouldBe(StatusCodes.Status415UnsupportedMediaType);

    /// <summary>Not a 500, which the collector would send again for ever.</summary>
    [Fact]
    public async Task What_is_not_compressed_as_it_says_is_a_bad_request()
    {
        byte[] whole = Compress(Body);

        foreach (byte[] damaged in new byte[][] { [0xFF, 0xFF, 0xFF, 0xFF], [], whole[..^1], [.. whole, 0] })
        {
            (await ReadAsync(damaged, "br")).Problem.ShouldBe(StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>A second batch would be lost, while the collector is told that all is well.</summary>
    [Fact]
    public async Task Nothing_may_follow_the_batch()
    {
        byte[] two = [.. Body, .. Body];

        (await ReadAsync(two, null)).Problem.ShouldBe(StatusCodes.Status400BadRequest);
        (await ReadAsync(Compress(two), "br")).Problem.ShouldBe(StatusCodes.Status400BadRequest);
    }

    /// <summary>The collector sends a batch again after a 408, but gives up one that is too large.</summary>
    [Theory]
    [InlineData(StatusCodes.Status408RequestTimeout)]
    [InlineData(StatusCodes.Status413PayloadTooLarge)]
    public async Task A_batch_that_did_not_arrive_is_refused_for_the_right_reason(int status) =>
        (await ReadAsync(new Interrupted(status), null)).Problem.ShouldBe(status);

    /// <summary>A body that the server stopped reading.</summary>
    private sealed class Interrupted(int status) : MemoryStream
    {
        public override Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken) =>
            throw new BadHttpRequestException("Reading stopped.", status);
    }

    private static Task<(string? Text, int? Problem)> ReadAsync(byte[] body, string? encoding) =>
        ReadAsync(new MemoryStream(body), encoding);

    private static async Task<(string? Text, int? Problem)> ReadAsync(Stream body, string? encoding)
    {
        var context = new DefaultHttpContext();
        context.Request.Body = body;
        context.Request.Headers.ContentEncoding = encoding;

        var (text, problem) = await BatchBody.ReadAsync<string>(context, TestContext.Current.CancellationToken);
        return (text, problem is null ? null : problem.ShouldBeAssignableTo<IStatusCodeHttpResult>()!.StatusCode);
    }

    private static byte[] Pack(string text) =>
        MessagePackSerializer.Serialize(text, TelemetryMessagePackOptions.Default);

    private static byte[] Compress(byte[] body)
    {
        using var compressed = new MemoryStream();
        using (var brotli = new BrotliStream(compressed, CompressionLevel.Fastest))
        {
            brotli.Write(body);
        }

        return compressed.ToArray();
    }
}
