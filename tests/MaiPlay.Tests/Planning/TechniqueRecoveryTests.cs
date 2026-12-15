using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class TechniqueRecoveryTests
{
    [Theory]
    [InlineData("(125){16}1b>1[2:1]/8b<8[2:1],2b>2[2:1]/7b<7[2:1],3b<3[2:1]/6b>6[2:1],4b<4[2:1]/5b>5[2:1],,,,,,,,,,,,,1-3[8:1]/8-4[8:1]")]
    [InlineData("(130){16}8b<8[2:1]/1b>1[2:1],7b<7[2:1]/2b>2[2:1],6b>6[2:1]/3b<3[2:1],5b>5[2:1]/4b<4[2:1],,,,,,,,,,,,,8-6[8:1]/1-5[8:1]")]
    public void SpreadingCirclesShareTwoHandsAndLeaveRoomForNextStars(string keys)
    {
        var plan = Solve(keys);
        var circles = plan.Strokes.Where(s => s.Method == "shared-circle").ToArray();
        Assert.Equal(2, circles.Length);
        Assert.NotEqual(circles[0].Hand, circles[1].Hand);
        Assert.Equal(6, plan.Diagnostics!.CoveredDemands.Count(c => c.ActionDemandIds.Count == 2));
    }

    [Theory]
    [InlineData("(184){16}2/6qq3[16:21],1/5,4/8,3/7,2qq7[16:17]/6,,,,,,,,,,,,,,,,,,,,,,,,4<7[8:1]/8>3[8:1]")]
    [InlineData("(184){16}7/3pp6[16:21],8/4,5/1,6/2,7pp2[16:17]/3,,,,,,,,,,,,,,,,,,,,,,,,5>2[8:1]/1<6[8:1]")]
    public void StaggeredOppositeLoopsHaveSeparateHandsAndACommonFinish(string keys)
    {
        var plan = Solve(keys);
        var loops = plan.Strokes.Where(s => s.Method == "parallel-loops").ToArray();
        Assert.Equal(2, loops.Length);
        Assert.NotEqual(loops[0].Hand, loops[1].Hand);
        Assert.Equal(loops[0].End, loops[1].End);
    }

    [Theory]
    [InlineData("(125){#0.010}4b/8b,D4/D8,{#0.002}A7,{#0.008}A3,{#0.002}D7,{#0.008}D3,{#0.002}A6,{#0.008}A2,{#0.002}D6,{#0.008}D2,{#0.002}A5,A1")]
    [InlineData("(125){#0.01}1b/5b,D2/D6,A2/A6,D3/D7,A3/A7,D4/D8,A4/A8")]
    public void OppositeTouchStreamsRunTogetherAcrossSensorBoundaries(string keys)
    {
        var plan = Solve(keys);
        var arcs = plan.Strokes.Where(s => s.Method == "paired-touch-arc").GroupBy(s => s.Hand).ToArray();
        Assert.Equal(2, arcs.Length);
        Assert.Equal(6, arcs[0].Count());
        Assert.Equal(arcs[0].Select(s => s.Start), arcs[1].Select(s => s.Start));
    }

    [Theory]
    [InlineData("(200){64}2bx/8bx,3bx/7bx,4bx/6bx,5bx$p1[4:1]*q1[4:1]")]
    [InlineData("(194){64}7bx/1bx,6bx/2bx,5bx/3bx,4bx$q8[4:1]*p8[4:1]")]
    public void ConvergingExSweepsUseOneHandForTheSharedStar(string keys)
    {
        var plan = Solve(keys);
        var sweeps = plan.Strokes.Where(s => s.Method == "converging-sweep").GroupBy(s => s.Hand);
        Assert.Equal([3, 4], sweeps.Select(g => g.Count()).Order());
        Assert.NotNull(Assert.Single(plan.Strokes, s => s.NoteId == 6).SweepFromNoteId);
    }

    [Theory]
    [InlineData("(175){#0.032}7,6,5,4,{16}2b,2,2,7,7,7")]
    [InlineData("(175){32}8h[8:1]/7,6,5,4,,,1bh[8:1]/2b,3,4,5")]
    [InlineData("(257){16}2,1,8,{32}1,2,3,4,5,6,7,8,1,2,3,4,5,6,7,8")]
    [InlineData("(230){4}1$<6b[8:1]*>4b[8:1],1b$-5b[8:1],1b,2b/8b")]
    [InlineData("(230){4}8$>3b[8:1]*<5b[8:1],8b$-4b[8:1],8b,7b/1b")]
    [InlineData("(257){8}1-3[8:1],1-7[8:1],1-4[8:1],1-6[8:1],1-5[8:7],1")]
    public void OccupiedHandsAndRepeatedHeadsRemainPlayable(string keys) => Solve(keys);

    [Theory]
    [InlineData("(230){4}1$<6b[8:1]*>4b[8:1],1b$-5b[8:1],1b", 1)]
    [InlineData("(220){4}8$>3b[8:1]*<5b[8:1],8b$-4b[8:1],8b", 1)]
    [InlineData("(257){8}1-3[8:1],1-7[8:1],1-4[8:1],1-6[8:1],1,1", 2)]
    public void SlideEntriesReplaceMissingRepeatedHeads(string keys, int initial)
    {
        var chart = SimaiParser.ParseChart($"{keys},E", first: 1.002);
        var heads = chart.Notes.Where(n => n.Kind == NoteKind.Tap).Take(initial).ToArray();
        var strokes = heads.Select(n => new PlannedStroke(n.Id, HandSide.Right, n.Time,
            n.Time + ContactTrajectoryCompiler.Pulse, InputChannel.Button)).ToArray();
        var point = SlidePath.ButtonPosition(heads[0].StartPosition, CabinetGeometry.ButtonRadius);
        var buttons = strokes.SelectMany(s => ContactTrajectoryCompiler.ContactFrames(
            [new(s.Start, point), new(s.End, point)], InputChannel.Button, 0)).ToArray();
        HandTrack[] tracks = [new(HandSide.Right, buttons)];
        var replay = new HandReplay(tracks);
        var model = new HumanMotionModel();
        var (results, achievement, dx) = PlanVerification.Replay(chart, replay, default);
        var plan = new HandPlan(chart, tracks, replay, strokes, results, achievement, dx, [])
        {
            Diagnostics = new(model.Analyze(tracks, strokes), 0, [], new Dictionary<string, int>())
        };
        Assert.False(plan.IsSolved);
        var recovered = SlideRepetition.Improve(plan, model, default);
        PlanAssert.Solved(recovered);
        Assert.Equal(chart.Notes.Count(n => n.Kind == NoteKind.Tap) - initial, recovered.Diagnostics!.CoveredDemands.Count);
    }

    private static HandPlan Solve(string keys)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"{keys},E", first: 1.003));
        PlanAssert.Solved(plan);
        return plan;
    }
}
