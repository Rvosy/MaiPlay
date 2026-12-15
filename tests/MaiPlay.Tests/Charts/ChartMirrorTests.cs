using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class ChartMirrorTests
{
    [Theory]
    [InlineData(ChartMirror.Vertical, 1, -1)]
    [InlineData(ChartMirror.Horizontal, -1, 1)]
    [InlineData(ChartMirror.Both, -1, -1)]
    public void EveryButtonAndTouchSensorFollowsItsPhysicalPosition(ChartMirror mode, int x, int y)
    {
        var input = string.Join(',', Enumerable.Range(1, 8).Select(i => $"{i}b/{i}hx[8:1]/A{i}/B{i}/D{i}/E{i}h[4:1]"));
        var original = SimaiParser.ParseChart($"(150){input},Cf,Ch[4:2],E");
        Assert.Same(original, original.Mirror(ChartMirror.None));
        var mirrored = original.Mirror(mode);
        Assert.Equal(original.Duration, mirrored.Duration);
        Assert.Equal(original.Notes, mirrored.Mirror(mode).Notes);
        foreach (var n in original.Notes)
        {
            var m = mirrored.Notes[n.Id];
            var p = Position(n);
            Assert.True(Position(m).DistanceTo(new ChartPoint(p.X * x, p.Y * y)) < 1e-9);
            Assert.Equal(n with { StartPosition = m.StartPosition, EndPosition = m.EndPosition, TouchArea = m.TouchArea }, m);
        }

        static ChartPoint Position(ChartNote note) => note.TouchArea == ""
            ? SlidePath.ButtonPosition(note.StartPosition) : SlidePath.TouchPosition(note.TouchArea);
    }

    // v 与直线的左右预制采样并非逐点对称。按镜像后的 Simai 比较整条路径。
    [Theory]
    [InlineData(ChartMirror.Vertical, "2v7-2")]
    [InlineData(ChartMirror.Horizontal, "6v3-6")]
    [InlineData(ChartMirror.Both, "7v2-7")]
    public void ChainedVUsesTheSameSamplesAsTheMirroredChartFile(ChartMirror mode, string expected)
    {
        var chart = SimaiParser.ParseChart("(150)3v6-3[8:3],E");
        var actual = chart.Mirror(mode).Notes[1].SlidePath!;
        var target = SimaiParser.ParseChart($"(150){expected}[8:3],E").Notes[1].SlidePath!;
        Assert.Equal(target.Segments, actual.Segments);
        Assert.Equal(target.SegmentWeights, actual.SegmentWeights);
        Assert.Equal(target.Branches[0], actual.Branches[0]);
    }

    [Theory]
    [InlineData(ChartMirror.Vertical, 1, -1)]
    [InlineData(ChartMirror.Horizontal, -1, 1)]
    [InlineData(ChartMirror.Both, -1, -1)]
    public void ArcsChainsTurnsAndWifiKeepTheirGeometryAndTiming(ChartMirror mode, int x, int y)
    {
        var chart = SimaiParser.ParseChart("(150)1>4[4:1]*<7[4:1],5>1[8:3],8<8[4:3],3^5[8:1]," +
            "1V74[4:1],1p5[4:1],4q2[4:1],1pp3[8:1],5qq1[4:1],1s5[4:1],8z4[4:1]," +
            "2w6[4:1],1?-5[8:1]>7[4:3],E");
        var mirrored = chart.Mirror(mode);
        foreach (var n in chart.Notes.Where(n => n.Kind == NoteKind.Slide))
        {
            var m = mirrored.Notes[n.Id];
            var before = n.SlidePath!;
            var after = m.SlidePath!;
            Assert.Equal(n.Time, m.Time);
            Assert.Equal(n.SlideStartTime, m.SlideStartTime);
            Assert.Equal(n.Duration, m.Duration);
            Assert.Equal(before.SegmentWeights, after.SegmentWeights);
            Assert.Equal(after.Segments[0].Start, m.StartPosition);
            Assert.Equal(after.Segments[^1].End, m.EndPosition);
            for (var branch = 0; branch < before.Branches.Count; branch++)
            for (var i = 0; i <= 32; i++)
            {
                var p = before.PointAt(i / 32d, branch);
                var other = branch != 0 && mode != ChartMirror.Both ? 3 - branch : branch;
                var q = after.PointAt(i / 32d, other);
                Assert.True(q.DistanceTo(new ChartPoint(p.X * x, p.Y * y)) < .001, $"{n.Source} {i} {p} {q}");
            }
        }
    }
}
