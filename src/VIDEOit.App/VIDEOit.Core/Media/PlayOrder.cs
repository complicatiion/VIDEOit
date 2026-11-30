namespace VIDEOit.Core.Media;

/// <summary>What plays after a file ends (unless "repeat" loops the file itself).</summary>
public static class PlayOrders
{
    /// <summary>Nothing – the end action of the settings applies (stop, next, close).</summary>
    public const string Off = "Off";

    /// <summary>The next file of the folder; after the last one the first again (endless).</summary>
    public const string Linear = "Linear";

    /// <summary>A random file; every file plays once before any repeats.</summary>
    public const string Shuffle = "Shuffle";

    public static string Normalize(string? value) => value switch
    {
        Linear => Linear,
        Shuffle => Shuffle,
        _ => Off
    };
}

/// <summary>Random order without repeats: a shuffled round of all files, then a new round (never the same file twice in a row).</summary>
public sealed class ShuffleQueue
{
    private readonly Random _random;
    private readonly List<int> _round = [];
    private readonly List<int> _history = [];
    private int _count = -1;

    public ShuffleQueue(Random? random = null) => _random = random ?? Random.Shared;

    /// <summary>Index of the next file for a playlist of <paramref name="count"/> files, or -1 when there is nothing else to play.</summary>
    public int Next(int count, int current)
    {
        if (count != _count)
        {
            Reset(count);
        }

        if (count <= 1)
        {
            return -1;
        }

        if (current >= 0)
        {
            _round.Remove(current);
            _history.Add(current);
        }

        if (_round.Count == 0)
        {
            _round.AddRange(Enumerable.Range(0, count).Where(i => i != current));
        }

        var pick = _round[_random.Next(_round.Count)];
        _round.Remove(pick);
        return pick;
    }

    /// <summary>The file played before the current one in shuffle order, or -1.</summary>
    public int Previous(int current)
    {
        while (_history.Count > 0)
        {
            var last = _history[^1];
            _history.RemoveAt(_history.Count - 1);
            if (last != current && last < _count)
            {
                return last;
            }
        }

        return -1;
    }

    public void Reset(int count)
    {
        _count = count;
        _round.Clear();
        _history.Clear();
    }

    /// <summary>Next index in linear order with wrap-around, or -1 for an empty playlist.</summary>
    public static int NextLinear(int count, int current) => count <= 0 ? -1 : (current + 1 + count) % count;
}
