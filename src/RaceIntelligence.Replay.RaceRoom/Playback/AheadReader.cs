namespace RaceIntelligence.Replay.RaceRoom.Playback;

/// <summary>
/// Goes forward through something stored in order of time. It reads a page at a time, and the next one
/// before it is needed. No database connection is held in between, since a replay can be paused for long.
/// </summary>
/// <param name="readAfter">Reads the page after an item, or the first. An empty page is the end.</param>
/// <param name="timeOf">When an item was recorded.</param>
internal sealed class AheadReader<T>(
    Func<T?, CancellationToken, Task<IReadOnlyList<T>>> readAfter,
    Func<T, DateTimeOffset> timeOf)
    where T : class
{
    private readonly Queue<T> _ahead = [];
    private Task<IReadOnlyList<T>>? _reading;
    private T? _lastRead;
    private int _pageSize;
    private bool _ended;

    /// <summary>The last item at or before the time that was moved to.</summary>
    public T? Current { get; private set; }

    /// <summary>The first item after it. Null when there are no more.</summary>
    public T? Next => _ahead.TryPeek(out var next) ? next : null;

    public DateTimeOffset? NextTime => Next is { } next ? timeOf(next) : null;

    public async ValueTask MoveToAsync(DateTimeOffset time, CancellationToken ct)
    {
        while (true)
        {
            while (_ahead.TryPeek(out var next) && timeOf(next) <= time)
            {
                Current = _ahead.Dequeue();
            }

            if (_ahead.Count > 0 || _ended)
            {
                break;
            }

            var page = await (_reading ?? readAfter(_lastRead, ct)).ConfigureAwait(false);
            _reading = null;
            _ended = page.Count == 0;
            _pageSize = page.Count;
            foreach (var item in page)
            {
                _ahead.Enqueue(item);
                _lastRead = item;
            }
        }

        if (!_ended && _reading is null && _ahead.Count <= _pageSize / 2)
        {
            _reading = ReadPageAsync(ct);
        }
    }

    private Task<IReadOnlyList<T>> ReadPageAsync(CancellationToken ct) => readAfter(_lastRead, ct);
}
