namespace OtpBridge.Ingress;

internal sealed class FixedWindowRateLimiter
{
    private readonly int _limit;
    private readonly TimeSpan _window;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<string, WindowState> _windows = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public FixedWindowRateLimiter(int limit, TimeSpan window, TimeProvider timeProvider)
    {
        if (limit <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        _limit = limit;
        _window = window;
        _timeProvider = timeProvider;
    }

    public bool TryAcquire(string key)
    {
        var now = _timeProvider.GetUtcNow();
        lock (_gate)
        {
            if (_windows.Count > 1024)
            {
                Prune(now);
            }

            if (!_windows.TryGetValue(key, out var state) || now - state.WindowStart >= _window)
            {
                _windows[key] = new WindowState(now, 1);
                return true;
            }

            if (state.Count >= _limit)
            {
                return false;
            }

            state.Count++;
            _windows[key] = state;
            return true;
        }
    }

    private void Prune(DateTimeOffset now)
    {
        List<string>? expired = null;
        foreach (var pair in _windows)
        {
            if (now - pair.Value.WindowStart >= _window)
            {
                expired ??= [];
                expired.Add(pair.Key);
            }
        }

        if (expired is null)
        {
            return;
        }

        foreach (var key in expired)
        {
            _windows.Remove(key);
        }
    }

    private struct WindowState(DateTimeOffset windowStart, int count)
    {
        public DateTimeOffset WindowStart { get; } = windowStart;

        public int Count { get; set; } = count;
    }
}
