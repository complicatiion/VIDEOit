using VIDEOit.Core.Editing;
using Xunit;

namespace VIDEOit.Core.Tests;

public class TrimTests
{
    [Fact]
    public void ScissorsSplitAndSegmentsCanBeRemoved()
    {
        var d = new TrimDocument(10);
        Assert.True(d.IsUnchanged);
        Assert.True(d.SplitAt(4));
        Assert.True(d.SplitAt(2));
        Assert.Equal([2.0, 4.0], d.Cuts);
        Assert.Equal(3, d.Segments.Count);

        d.SetKeep(1, false); // remove 2–4
        Assert.Equal([(0.0, 2.0), (4.0, 10.0)], d.KeptRanges);
        Assert.Equal(8, d.KeptDuration, 6);
        Assert.False(d.IsUnchanged);

        // Splitting inside a removed segment keeps both halves removed; other indices shift.
        Assert.True(d.SplitAt(3));
        Assert.Equal("[0.000–2.000] x[2.000–3.000] x[3.000–4.000] [4.000–10.000]", d.ToString());
        Assert.True(d.SplitAt(8));
        Assert.Equal("[0.000–2.000] x[2.000–3.000] x[3.000–4.000] [4.000–8.000] [8.000–10.000]", d.ToString());
        Assert.Equal([(0.0, 2.0), (4.0, 10.0)], d.KeptRanges); // neighbouring kept segments merge
    }

    [Theory]
    [InlineData(0.01)]
    [InlineData(9.99)]
    [InlineData(-1)]
    [InlineData(11)]
    [InlineData(double.NaN)]
    public void RejectsCutsAtTheEdges(double t) => Assert.False(new TrimDocument(10).SplitAt(t));

    [Fact]
    public void RejectsCutsTooCloseToEachOther()
    {
        var d = new TrimDocument(10);
        Assert.True(d.SplitAt(5));
        Assert.False(d.SplitAt(5.01));
        Assert.True(d.SplitAt(5.05));
    }

    [Fact]
    public void InAndOutRemoveTheEnds()
    {
        var d = new TrimDocument(60);
        d.SetIn(5);
        d.SetOut(50);
        Assert.Equal([(5.0, 50.0)], d.KeptRanges);
        // Moving the in point later removes more; an existing cut is reused.
        d.SetIn(10);
        Assert.Equal([(10.0, 50.0)], d.KeptRanges);
        // In at the very start keeps everything up to the out point.
        d.SetIn(0);
        Assert.Equal([(0.0, 50.0)], d.KeptRanges);
    }

    [Fact]
    public void InAfterRemovedMiddleKeepsTheMiddleRemoved()
    {
        var d = new TrimDocument(30);
        d.SplitAt(10);
        d.SplitAt(20);
        d.SetKeep(1, false);
        d.SetOut(25);
        Assert.Equal([(0.0, 10.0), (20.0, 25.0)], d.KeptRanges);
    }

    [Fact]
    public void RemovingACutMergesSegments()
    {
        var d = new TrimDocument(10);
        d.SplitAt(3);
        d.SplitAt(6);
        d.SetKeep(1, false);
        d.RemoveCut(0); // 0–3 kept + 3–6 removed → one kept segment 0–6
        Assert.Equal("[0.000–6.000] [6.000–10.000]", d.ToString());

        d.SetKeep(0, false);
        d.SetKeep(1, false);
        d.RemoveCut(0); // both removed → stays removed
        Assert.Equal("x[0.000–10.000]", d.ToString());
        Assert.False(d.HasKeptPart);
    }

    [Fact]
    public void MovingACutStaysBetweenItsNeighbours()
    {
        var d = new TrimDocument(10);
        d.SplitAt(3);
        d.SplitAt(6);
        d.MoveCut(0, 8);
        Assert.Equal(6 - TrimDocument.MinGap, d.Cuts[0], 6);
        d.MoveCut(1, -5);
        Assert.Equal(d.Cuts[0] + TrimDocument.MinGap, d.Cuts[1], 6);
    }

    [Fact]
    public void UndoRedo()
    {
        var d = new TrimDocument(10);
        var changes = 0;
        d.Changed += () => changes++;
        d.SplitAt(5);
        d.SetKeep(1, false);
        Assert.Equal([(0.0, 5.0)], d.KeptRanges);
        d.Undo();
        Assert.Equal([(0.0, 10.0)], d.KeptRanges);
        d.Undo();
        Assert.Empty(d.Cuts);
        Assert.False(d.CanUndo);
        d.Redo();
        d.Redo();
        Assert.Equal([(0.0, 5.0)], d.KeptRanges);
        Assert.False(d.CanRedo);
        d.Reset();
        Assert.True(d.IsUnchanged);
        Assert.Empty(d.Cuts);
        d.Undo();
        Assert.Equal([(0.0, 5.0)], d.KeptRanges);
        Assert.Equal(8, changes);

        // One drag = one undo step.
        d.BeginChange();
        d.MoveCut(0, 4, record: false);
        d.MoveCut(0, 3, record: false);
        d.Undo();
        Assert.Equal(5, d.Cuts[0], 6);
    }

    [Fact]
    public void PreviewSkipsRemovedParts()
    {
        var d = new TrimDocument(10);
        d.SetIn(2);
        d.SplitAt(5);
        d.SplitAt(7);
        d.SetKeep(d.SegmentAt(6).Index, false);
        Assert.Equal(2, d.NextKeptTime(0));
        Assert.Equal(3, d.NextKeptTime(3));
        Assert.Equal(7, d.NextKeptTime(5.5));
        d.SetOut(9);
        Assert.Null(d.NextKeptTime(9.5));
    }

    [Theory]
    [InlineData("a.mp4", ExportMode.Fast, ".mp4")]
    [InlineData("a.AVI", ExportMode.Fast, ".avi")]
    [InlineData("a.avi", ExportMode.Exact, ".mp4")]
    [InlineData("a.webm", ExportMode.Exact, ".mp4")]
    [InlineData("a.mkv", ExportMode.Exact, ".mkv")]
    [InlineData("a.MOV", ExportMode.Exact, ".mov")]
    public void OutputExtension(string source, ExportMode mode, string expected) => Assert.Equal(expected, ExportPlanner.OutputExtension(source, mode));

    [Fact]
    public void FastPlanOneRangeIsOneCopyCall()
    {
        var src = new ExportSource("/v/in.mp4", 60);
        var plan = ExportPlanner.Build(src, [(5, 20)], ExportMode.Fast, "/v/out.mp4", "/tmp");
        var job = Assert.Single(plan.Jobs);
        var a = string.Join(' ', job.Arguments);
        Assert.Contains("-ss 5.01 -to 20 -i /v/in.mp4", a);
        Assert.Contains("-c copy", a);
        Assert.Contains("-movflags +faststart", a);
        Assert.EndsWith("/v/out.mp4", a);
        Assert.Equal(15, plan.TotalDuration, 6);
        Assert.Empty(plan.TempFiles);

        // Range from the start to the end: no -ss / -to.
        var whole = string.Join(' ', ExportPlanner.Build(src, [(0, 60)], ExportMode.Fast, "/v/out.mp4", "/tmp").Jobs[0].Arguments);
        Assert.DoesNotContain("-ss", whole);
        Assert.DoesNotContain("-to", whole);
    }

    [Fact]
    public void FastPlanSeveralRangesConcatsParts()
    {
        var src = new ExportSource("/v/in.mkv", 60) { HasSubtitles = true };
        var plan = ExportPlanner.Build(src, [(0, 10), (20, 30), (40, 60)], ExportMode.Fast, "/v/out.mkv", "/tmp");
        Assert.Equal(4, plan.Jobs.Count);
        Assert.Equal(4, plan.TempFiles.Count);
        var list = Assert.Single(plan.Files);
        Assert.Equal(3, list.Value.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.DoesNotContain("0:s", string.Join(' ', plan.Jobs[0].Arguments)); // embedded subtitles would stretch the duration
        Assert.Contains("-f concat -safe 0", string.Join(' ', plan.Jobs[^1].Arguments));
        Assert.DoesNotContain("faststart", string.Join(' ', plan.Jobs[^1].Arguments));
    }

    [Fact]
    public void EncoderOrderPrefersGpuThenX264()
    {
        var names = VideoEncoder.Candidates.Select(e => e.Name).ToList();
        Assert.Equal(["h264_nvenc", "h264_amf", "h264_qsv", "libx264", "h264_mf", "mpeg4"], names);
        var x264 = string.Join(' ', VideoEncoder.Candidates.Single(e => e.Name == "libx264").Arguments(4_000_000));
        Assert.Contains("-crf 19", x264);
        Assert.DoesNotContain("-b:v", x264);
    }

    [Fact]
    public void ExactPlanUsesTrimAndConcatFilters()
    {
        var src = new ExportSource("in.avi", 30) { VideoBitrate = 4_000_000 };
        var enc = VideoEncoder.Candidates.Single(e => e.Name == "h264_nvenc");
        var plan = ExportPlanner.Build(src, [(1, 2.5), (10, 12)], ExportMode.Exact, "out.mp4", "/tmp", enc);
        var a = Assert.Single(plan.Jobs).Arguments;
        var graph = a[a.ToList().IndexOf("-filter_complex") + 1];
        Assert.Equal("[0:v:0]trim=start=1:end=2.5,setpts=PTS-STARTPTS[v0];[0:a:0]atrim=start=1:end=2.5,asetpts=PTS-STARTPTS[a0];" +
                     "[0:v:0]trim=start=10:end=12,setpts=PTS-STARTPTS[v1];[0:a:0]atrim=start=10:end=12,asetpts=PTS-STARTPTS[a1];" +
                     "[v0][a0][v1][a1]concat=n=2:v=1:a=1[v][a]", graph);
        var text = string.Join(' ', a);
        Assert.Contains("-c:v h264_nvenc", text);
        Assert.Contains("-b:v 4000000", text);
        Assert.Contains("-c:a aac", text);
        Assert.Equal(3.5, plan.TotalDuration, 6);

        // Without audio: video only.
        var silent = ExportPlanner.Build(src with { HasAudio = false }, [(0, 5)], ExportMode.Exact, "o.mp4", "/tmp").Jobs[0].Arguments;
        Assert.Contains("[0:v:0]trim=start=0:end=5,setpts=PTS-STARTPTS[v0];[v0]concat=n=1:v=1:a=0[v]", silent);
        Assert.DoesNotContain("-c:a", silent);
    }

    [Fact]
    public void BitrateIsEstimatedAndClamped()
    {
        Assert.Equal(6_000_000, ExportPlanner.TargetBitrate(new ExportSource("a", 10) { VideoBitrate = 6_000_000 }));
        Assert.Equal(1_500_000, ExportPlanner.TargetBitrate(new ExportSource("a", 10) { VideoBitrate = 100_000 }));
        Assert.Equal(60_000_000, ExportPlanner.TargetBitrate(new ExportSource("a", 10) { VideoBitrate = 400_000_000 }));
        Assert.Equal(10_000_000 * 8 / 10.0 * 0.9, ExportPlanner.TargetBitrate(new ExportSource("a", 10) { FileSize = 10_000_000 }), 3);
        Assert.Equal(1920 * 1080 * 25 * 0.1, ExportPlanner.TargetBitrate(new ExportSource("a", 10) { Width = 1920, Height = 1080 }), 3);
        Assert.Equal(8_000_000, ExportPlanner.TargetBitrate(new ExportSource("a", 10)));
    }

    [Theory]
    [InlineData("out_time_us=1500000", 1.5)]
    [InlineData("out_time_ms=2000000", 2.0)]
    [InlineData("out_time=00:00:01.5", null)]
    [InlineData("progress=end", null)]
    [InlineData("out_time_us=N/A", null)]
    [InlineData(null, null)]
    public void ParsesProgress(string? line, double? expected) => Assert.Equal(expected, ExportPlanner.ParseProgress(line));
}
