using RaceIntelligence.Replay.RaceRoom.Playback;
using RaceIntelligence.Replay.RaceRoom.Tests.Support;
using Shouldly;

namespace RaceIntelligence.Replay.RaceRoom.Tests;

public sealed class AheadReaderTests
{
    private sealed record Item(int Second);

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(100)]
    public async Task It_finds_the_items_around_a_time_whatever_the_page_size(int page)
    {
        var ct = TestContext.Current.CancellationToken;
        var items = Enumerable.Range(0, 20).Select(i => new Item(i)).ToList();
        var reader = Recorded.Read(items, item => Recorded.At(item.Second), page);

        await reader.MoveToAsync(Recorded.At(-1), ct);
        reader.Current.ShouldBeNull();
        reader.Next.ShouldBe(items[0]);

        for (var i = 0; i < 19; i++)
        {
            await reader.MoveToAsync(Recorded.At(i + 0.5), ct);
            reader.Current.ShouldBe(items[i]);
            reader.NextTime.ShouldBe(Recorded.At(i + 1));
        }

        await reader.MoveToAsync(Recorded.At(50), ct);
        reader.Current.ShouldBe(items[19]);
        reader.Next.ShouldBeNull();
    }

    [Fact]
    public async Task It_reads_the_next_page_before_it_is_needed_and_each_page_once()
    {
        var ct = TestContext.Current.CancellationToken;
        var asked = new List<int?>();
        var reader = new AheadReader<Item>(
            (after, _) =>
            {
                asked.Add(after?.Second);
                var from = after?.Second + 1 ?? 0;
                return Task.FromResult<IReadOnlyList<Item>>([.. Enumerable.Range(from, 4).Select(i => new Item(i))]);
            },
            item => Recorded.At(item.Second));

        await reader.MoveToAsync(Recorded.At(0), ct);
        asked.ShouldBe([null]);

        await reader.MoveToAsync(Recorded.At(1), ct);
        await reader.MoveToAsync(Recorded.At(3.5), ct);
        asked.ShouldBe([null, 3]);
        reader.Next.ShouldBe(new Item(4));
    }
}
