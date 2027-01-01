using System.Collections.Generic;

namespace Wtm.Core;

// One window, one generation. Every scan rebuilds membership from the live list
// and workspace. Deleted, unreadable and no-longer-enabled sources drop out.
internal sealed class LibraryScanCache
{
    internal readonly record struct Source(string Path, (long, long, long) Stamp, object Context);
    internal sealed class Entries : Dictionary<Source, object> { }
    private readonly Entries? _previous;
    internal Entries Next { get; } = new();

    internal LibraryScanCache(Entries? previous) => _previous = previous;

    internal Source? Identify(string path, object context) =>
        PathUtil.ScanStamp(path) is { } stamp ? new Source(path, stamp, context) : null;

    internal T? Previous<T>(Source? source) where T : class =>
        source is { } key && _previous != null && _previous.TryGetValue(key, out var value) ? value as T : null;

    internal void Keep(Source? source, object value)
    {
        if (source is { } key) Next[key] = value;
    }
}
