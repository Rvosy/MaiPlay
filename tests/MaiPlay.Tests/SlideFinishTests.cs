using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class SlideFinishTests
{
    [Theory]
    [InlineData("7/3<6[8:1],7/3h[4:1],,,7/4", HandSide.Left)]
    [InlineData("2/6>3[8:1],2/6h[4:1],,,2/5", HandSide.Right)]
    public void AFreeHandCanPickUpTheSlideInsideTheHeldButton(string notes, HandSide moving)
    {
        var chart = SimaiParser.ParseChart($"(145){{8}}{notes},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var note = chart.Notes.Single(n => n.Kind == NoteKind.Slide);
        var hold = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Hold);
        var path = Assert.Single(plan.Strokes, s => s.NoteId == note.Id);
        Assert.Equal(moving, path.Hand);
        Assert.NotEqual(hold.Hand, path.Hand);
        Assert.Equal(note.SlideStartTime, path.Start, 6);
        Assert.Equal(chart.Notes[hold.NoteId].EndTime, hold.End, 6);
        var point = plan.Replay.PoseAt(path.Hand, path.Start)!.Position;
        Assert.True(point.DistanceTo(default) < 1);
        Assert.Equal(0, plan.Replay.PoseAt(path.Hand, path.End)!.Position.DistanceTo(note.SlidePath!.PointAt(1)), 6);
    }

    [Theory]
    [InlineData("1-5[4:1]")]
    [InlineData("7>2[4:2]")]
    [InlineData("4p8[4:2]")]
    [InlineData("8-4[4:2]")]
    public void CleanSlideContinuesAlongPathAfterFirstPerfect(string source)
    {
        var chart = SimaiParser.ParseChart($"(150){{1}}{source},E", first: 1);
        var slide = chart.Notes.Single(n => n.Kind == NoteKind.Slide);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.AllCriticalPerfect);
        Assert.True(plan.IsExecutable);
        var stroke = plan.Strokes.Single(s => s.NoteId == slide.Id);
        var frames = plan.Tracks.Single(t => t.Hand == stroke.Hand).Frames;
        var release = frames.Single(f => f.Time == stroke.End);
        var judged = plan.Results.Single(r => r.Note.Id == slide.Id);
        Assert.True(release.Time > judged.Time);
        Assert.Empty(release.Contacts);
        Assert.InRange(release.Position.DistanceTo(slide.SlidePath!.PointAt(1)), 0, 1e-7);
        var last = frames.Last(f => f.Time < release.Time);
        Assert.NotEmpty(last.Contacts);
        Assert.InRange(last.Position.DistanceTo(slide.SlidePath.PointAt(
            (last.Time - stroke.Start) / (stroke.End - stroke.Start))), 0, 1e-7);
    }

    [Theory]
    [InlineData("3>7[4:2]*>5[4:3]*>3[4:4]/7<3[4:2]*<1[4:3]*<7[4:4]")]
    [InlineData("1>5[4:2]*>7[4:3]*>1[4:4]")]
    public void SharedPrefixFollowsTheLongestArc(string source)
    {
        var chart = SimaiParser.ParseChart($"(60){{1}}{source},E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        var arcs = plan.Strokes.Where(s => s.Technique == HandTechnique.Slide).ToArray();
        var paths = source.Contains('/') ? 2 : 1;
        Assert.Equal(paths, arcs.Select(s => s.Hand).Distinct().Count());
        Assert.Equal(paths, arcs.Select(s => s.NoteId).Distinct().Count());
        Assert.All(arcs, s => Assert.Equal("shared-path", s.Method));
        Assert.Equal(2 * paths, plan.Diagnostics!.CoveredDemands.Count);
        if (paths == 2)
        {
            Assert.Equal(4, arcs.Length);
            Assert.All(arcs.GroupBy(s => s.NoteId), g => Assert.NotEqual(g.First().Hand, g.Last().Hand));
        }
    }

    [Theory]
    [InlineData("1h[#0.5]/8,,,,2,3,4,5,6")]
    [InlineData("8h[#0.5]/1,,,,7,6,5,4,3")]
    public void SweepCanEnterBesideAHeldButton(string source)
    {
        var chart = SimaiParser.ParseChart($"(180){{32}}{source},E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsExecutable);
        Assert.True(plan.AllCriticalPerfect);
        var hold = chart.Notes.Single(n => n.Kind == NoteKind.Hold);
        var anchor = plan.Strokes.Single(s => s.NoteId == hold.Id);
        var arc = plan.Strokes.Where(s => s.Start > hold.Time + .025).ToArray();
        Assert.Equal(5, arc.Length);
        Assert.All(arc, s => Assert.NotEqual(anchor.Hand, s.Hand));
        Assert.All(arc.Skip(1), s => Assert.NotNull(s.SweepFromNoteId));
    }
}
