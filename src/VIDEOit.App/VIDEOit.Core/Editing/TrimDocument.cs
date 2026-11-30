using System.Globalization;

namespace VIDEOit.Core.Editing;

/// <summary>A part of the video between two cuts; removed parts are left out of the export.</summary>
public readonly record struct TrimSegment(int Index, double Start, double End, bool Keep)
{
    public double Length => End - Start;

    public bool Contains(double time) => time >= Start && time < End;
}

/// <summary>
/// The cut list of one video: cut points split the timeline into segments, each segment is kept or removed. The scissors add a
/// cut, In/Out remove everything before/after a time, a segment can be removed and restored. Every change can be undone.
/// The document knows nothing about frames or keyframes – the export decides how exactly the times are hit.
/// </summary>
public sealed class TrimDocument
{
    /// <summary>Cuts closer than this to each other or to the start/end are ignored (one frame at 60 fps ≈ 16 ms).</summary>
    public const double MinGap = 0.04;

    private const int MaxUndo = 200;

    private readonly List<double> _cuts = [];
    private readonly HashSet<int> _removed = [];
    private readonly Stack<Snapshot> _undo = new();
    private readonly Stack<Snapshot> _redo = new();

    private sealed record Snapshot(double[] Cuts, int[] Removed);

    public TrimDocument(double duration)
    {
        if (!double.IsFinite(duration) || duration <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(duration));
        }

        Duration = duration;
    }

    public double Duration { get; }

    public event Action? Changed;

    public IReadOnlyList<double> Cuts => _cuts;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>Nothing removed and no cut: exporting would copy the file.</summary>
    public bool IsUnchanged => _removed.Count == 0;

    public IReadOnlyList<TrimSegment> Segments
    {
        get
        {
            var list = new List<TrimSegment>(_cuts.Count + 1);
            var start = 0.0;
            for (var i = 0; i <= _cuts.Count; i++)
            {
                var end = i < _cuts.Count ? _cuts[i] : Duration;
                list.Add(new TrimSegment(i, start, end, !_removed.Contains(i)));
                start = end;
            }

            return list;
        }
    }

    /// <summary>Kept ranges in order, neighbouring kept segments merged (what the export writes).</summary>
    public IReadOnlyList<(double Start, double End)> KeptRanges
    {
        get
        {
            var result = new List<(double Start, double End)>();
            foreach (var s in Segments)
            {
                if (!s.Keep)
                {
                    continue;
                }

                if (result.Count > 0 && Math.Abs(result[^1].End - s.Start) < 1e-9)
                {
                    result[^1] = (result[^1].Start, s.End);
                }
                else
                {
                    result.Add((s.Start, s.End));
                }
            }

            return result;
        }
    }

    public double KeptDuration => KeptRanges.Sum(r => r.End - r.Start);

    public bool HasKeptPart => KeptRanges.Count > 0;

    public TrimSegment SegmentAt(double time)
    {
        var segments = Segments;
        foreach (var s in segments)
        {
            if (s.Contains(time))
            {
                return s;
            }
        }

        return segments[^1];
    }

    /// <summary>Scissors: cut at <paramref name="time"/>. False when too close to the start, the end or another cut.</summary>
    public bool SplitAt(double time)
    {
        if (!CanSplitAt(time))
        {
            return false;
        }

        Remember();
        InsertCutRaw(time);
        Changed?.Invoke();
        return true;
    }

    public bool CanSplitAt(double time) =>
        double.IsFinite(time) && time >= MinGap && time <= Duration - MinGap && _cuts.All(c => Math.Abs(c - time) >= MinGap);

    /// <summary>Removes the cut at index <paramref name="cutIndex"/>; the merged segment is kept if either side was kept.</summary>
    public void RemoveCut(int cutIndex)
    {
        if (cutIndex < 0 || cutIndex >= _cuts.Count)
        {
            return;
        }

        Remember();
        var leftKept = !_removed.Contains(cutIndex);
        var rightKept = !_removed.Contains(cutIndex + 1);
        var shifted = _removed.Where(r => r != cutIndex && r != cutIndex + 1).Select(r => r > cutIndex + 1 ? r - 1 : r).ToList();
        if (!leftKept && !rightKept)
        {
            shifted.Add(cutIndex);
        }

        _removed.Clear();
        _removed.UnionWith(shifted);
        _cuts.RemoveAt(cutIndex);
        Changed?.Invoke();
    }

    /// <summary>Moves a cut (dragging the marker); stays between its neighbours.</summary>
    public void MoveCut(int cutIndex, double time, bool record = true)
    {
        if (cutIndex < 0 || cutIndex >= _cuts.Count || !double.IsFinite(time))
        {
            return;
        }

        var min = (cutIndex > 0 ? _cuts[cutIndex - 1] : 0) + MinGap;
        var max = (cutIndex < _cuts.Count - 1 ? _cuts[cutIndex + 1] : Duration) - MinGap;
        time = Math.Clamp(time, min, max);
        if (Math.Abs(_cuts[cutIndex] - time) < 1e-9)
        {
            return;
        }

        if (record)
        {
            Remember();
        }

        _cuts[cutIndex] = time;
        Changed?.Invoke();
    }

    /// <summary>Records the state before a drag of several <see cref="MoveCut"/> steps (one undo step for the whole drag).</summary>
    public void BeginChange() => Remember();

    public void SetKeep(int segmentIndex, bool keep)
    {
        if (segmentIndex < 0 || segmentIndex > _cuts.Count || keep == !_removed.Contains(segmentIndex))
        {
            return;
        }

        Remember();
        if (keep)
        {
            _removed.Remove(segmentIndex);
        }
        else
        {
            _removed.Add(segmentIndex);
        }

        Changed?.Invoke();
    }

    public void ToggleSegment(int segmentIndex) => SetKeep(segmentIndex, _removed.Contains(segmentIndex));

    /// <summary>Start point (I): everything before <paramref name="time"/> is removed.</summary>
    public void SetIn(double time)
    {
        if (!double.IsFinite(time) || time >= Duration - MinGap)
        {
            return;
        }

        Remember();
        RestoreRun(fromStart: true);
        if (time >= MinGap)
        {
            InsertCutRaw(time);
        }

        var at = SegmentIndexAtRaw(Math.Max(time, 0) + 1e-9);
        for (var i = 0; i < at; i++)
        {
            _removed.Add(i);
        }

        _removed.Remove(at);
        Changed?.Invoke();
    }

    /// <summary>End point (O): everything after <paramref name="time"/> is removed.</summary>
    public void SetOut(double time)
    {
        if (!double.IsFinite(time) || time <= MinGap)
        {
            return;
        }

        Remember();
        RestoreRun(fromStart: false);
        if (time <= Duration - MinGap)
        {
            InsertCutRaw(time);
        }

        var at = SegmentIndexAtRaw(Math.Min(time, Duration) - 1e-9);
        for (var i = at + 1; i <= _cuts.Count; i++)
        {
            _removed.Add(i);
        }

        _removed.Remove(at);
        Changed?.Invoke();
    }

    /// <summary>Back to the untouched video.</summary>
    public void Reset()
    {
        if (_cuts.Count == 0 && _removed.Count == 0)
        {
            return;
        }

        Remember();
        _cuts.Clear();
        _removed.Clear();
        Changed?.Invoke();
    }

    public void Undo() => Step(_undo, _redo);

    public void Redo() => Step(_redo, _undo);

    /// <summary>Preview: the next kept time at or after <paramref name="time"/> (null = nothing kept after it).</summary>
    public double? NextKeptTime(double time)
    {
        foreach (var r in KeptRanges)
        {
            if (time < r.End - 1e-6)
            {
                return Math.Max(time, r.Start);
            }
        }

        return null;
    }

    /// <summary>Text for logs and tests: "[0.000–1.500] x[1.500–2.000] [2.000–4.000]".</summary>
    public override string ToString() => string.Join(" ", Segments.Select(s =>
        (s.Keep ? "" : "x") + string.Create(CultureInfo.InvariantCulture, $"[{s.Start:0.000}–{s.End:0.000}]")));

    private void InsertCutRaw(double time)
    {
        if (_cuts.Any(c => Math.Abs(c - time) < MinGap) || time < MinGap || time > Duration - MinGap)
        {
            return;
        }

        var index = _cuts.BinarySearch(time);
        index = index < 0 ? ~index : index;
        var shifted = _removed.Select(r => r > index ? r + 1 : r).ToList();
        if (_removed.Contains(index))
        {
            shifted.Add(index + 1);
        }

        _removed.Clear();
        _removed.UnionWith(shifted);
        _cuts.Insert(index, time);
    }

    /// <summary>
    /// The removed run at the start (or the end) came from an earlier In (Out) point: a new In/Out replaces it instead of adding to it
    /// (unless everything is removed – then nothing is restored).
    /// </summary>
    private void RestoreRun(bool fromStart)
    {
        var count = _cuts.Count + 1;
        if (_removed.Count >= count)
        {
            return;
        }

        if (fromStart)
        {
            for (var i = 0; i < count && _removed.Remove(i); i++)
            {
            }
        }
        else
        {
            for (var i = count - 1; i >= 0 && _removed.Remove(i); i--)
            {
            }
        }
    }

    private int SegmentIndexAtRaw(double time)
    {
        var i = 0;
        while (i < _cuts.Count && time >= _cuts[i])
        {
            i++;
        }

        return i;
    }

    private void Remember()
    {
        _undo.Push(new Snapshot([.. _cuts], [.. _removed]));
        _redo.Clear();
        if (_undo.Count > MaxUndo)
        {
            var keep = _undo.Take(MaxUndo).Reverse().ToList();
            _undo.Clear();
            foreach (var s in keep)
            {
                _undo.Push(s);
            }
        }
    }

    private void Step(Stack<Snapshot> from, Stack<Snapshot> to)
    {
        if (from.Count == 0)
        {
            return;
        }

        to.Push(new Snapshot([.. _cuts], [.. _removed]));
        var s = from.Pop();
        _cuts.Clear();
        _cuts.AddRange(s.Cuts);
        _removed.Clear();
        _removed.UnionWith(s.Removed);
        Changed?.Invoke();
    }
}
