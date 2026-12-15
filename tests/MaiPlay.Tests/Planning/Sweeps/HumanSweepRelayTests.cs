using System.Globalization;
using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HumanSweepRelayTests
{
    [Theory]
    [InlineData(1, 1, 145, 2)]
    [InlineData(8, -1, 145, 2)]
    [InlineData(4, 1, 162, 4)]
    [InlineData(2, -1, 180, 3)]
    [InlineData(7, 1, 200, 6)]
    public void HandsRelayFourAdjacentButtonsAtEverySharedBeat(int start, int direction, int bpm, int sweeps)
    {
        int Key(int offset) => (start - 1 + direction * offset + 16) % 8 + 1;
        var beats = new List<string>();
        for (var i = 0; i <= sweeps; i++)
        {
            // 双押的书写顺序与接力的先后无关。
            beats.Add(i % 2 == 0 ? $"{Key(i + 2)}b/{Key(i)}b" : $"{Key(i)}/{Key(i + 2)}");
            if (i == sweeps) break;
            beats.Add($"{Key(i + 1)}");
            beats.Add($"{Key(i + 2)}");
        }
        var chart = SimaiParser.ParseChart($"({bpm}){{16}}{string.Join(',', beats)},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions { BeamWidth = 12, VerificationCandidates = 1 });
        PlanAssert.Solved(plan);
        Assert.True(plan.Diagnostics!.Movement.SatisfiesMotionConstraints);
        var groups = chart.Notes.GroupBy(n => n.Time).ToArray();
        var strokes = plan.Strokes.ToDictionary(s => s.NoteId);
        var hand = start <= 4 ? HandSide.Right : HandSide.Left;
        for (var i = 0; i < sweeps; i++)
        {
            PlannedStroke? previous = null;
            for (var j = 0; j < 4; j++)
            {
                var note = Assert.Single(groups[3 * i + j], n => n.StartPosition == Key(i + j));
                var stroke = strokes[note.Id];
                Assert.Equal(hand, stroke.Hand);
                Assert.Equal(previous?.NoteId, stroke.SweepFromNoteId);
                if (previous is not null)
                {
                    var pose = plan.Replay.PoseAt(hand, (previous.Start + stroke.Start) / 2)!;
                    Assert.Contains(pose.Contacts, c => c.Channel == InputChannel.Button);
                }
                previous = stroke;
            }
            hand = hand == HandSide.Left ? HandSide.Right : HandSide.Left;
        }
    }

    [Theory]
    [InlineData("1/3,2,3,2/4,3,4,5h[#0.25]/7")]
    [InlineData("8/1,7,6,5/7,6,5,1/4h[#0.25]")]
    public void LastSweepCanLandOnAHoldWithAnUnrelatedPartner(string keys)
    {
        var chart = SimaiParser.ParseChart($"(160){{16}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var hold = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Hold);
        Assert.Equal(chart.Notes[^3].Id, hold.SweepFromNoteId);
        Assert.Equal(6, plan.Strokes.Count(s => s.SweepFromNoteId.HasValue));
    }

    [Theory]
    [InlineData("1/3,2,3,2/4,3,,4,3/5")]
    [InlineData("1/3,2,3,2/4,3h[#0.2],4,3/5")]
    [InlineData("1/3,2,3,1/4,2,3,1/4")]
    [InlineData("1/3,2,3,2/4,3,2,3/5")]
    public void PausesLocksAndDifferentTurnsBreakTheRelay(string keys)
    {
        var chart = SimaiParser.ParseChart($"(145){{16}}{keys},E", first: 1);
        var segments = PatternAnalyzer.Analyze(GameplayDemandCompiler.Compile(chart));
        Assert.DoesNotContain(segments, s => s.Kind == PatternKind.SweepRelay);
    }

    [Theory]
    [InlineData(1, -1, 9, 1d / 40.8)]
    [InlineData(8, 1, 9, 1d / 40.8)]
    [InlineData(3, 1, 10, 1d / 40.8)]
    [InlineData(6, -1, 10, 1d / 40.8)]
    [InlineData(4, -1, 17, .04)]
    [InlineData(5, 1, 17, .04)]
    public void RotationCanKeepItsTailWithTheHandThatFinishesTheSweep(int start, int direction, int count, double interval)
    {
        var buttons = Enumerable.Range(0, count).Select(i =>
            ((start - 1 + direction * i % 8 + 8) % 8 + 1).ToString(CultureInfo.InvariantCulture) + (i == count - 1 ? "b" : ""));
        var chart = SimaiParser.ParseChart("(102){#" + interval.ToString("R", CultureInfo.InvariantCulture) + "}" +
            string.Join(',', buttons) + ",E", first: 23.921568627461006);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        Assert.Equal(count, plan.Results.Count);
    }

    [Fact]
    public void FastTailStillRespectsAConfiguredMovementLimit()
    {
        var chart = SimaiParser.ParseChart("(102){96}1,2,3,4,5,6,7,8,1b,E", first: 23.921568627461006);
        var model = new HumanMotionModel(maxSpeedMillimetersPerSecond: 1500, preferredSpeedMillimetersPerSecond: 1000);
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions { MotionModel = model });
        Assert.False(plan.IsDxScoreMax);
        Assert.NotEmpty(plan.Gaps);
        Assert.Equal(0, model.Analyze(plan.Tracks, plan.Strokes).SpeedLimitViolations);
    }

    [Theory]
    [InlineData("7/5,6,5,6/4,5,4,3/5,4,3,2/6,5,4,3/7")]
    [InlineData("2/4,3,4,3/5,4,5,6/4,5,6,7/3,4,5,6/2")]
    [InlineData("1/8,2,3,2/4,3,4,3/5,4,5,4/6,5,6,2/7")]
    [InlineData("8/1,7,6,7/5,6,5,6/4,5,4,5/3,4,3,7/2")]
    public void CrossingWithoutALockKeepsEachFourButtonSweepIntact(string keys)
    {
        var chart = SimaiParser.ParseChart($"(162){{16}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var relay = Assert.Single(PatternAnalyzer.Analyze(GameplayDemandCompiler.Compile(chart)),
            s => s.Kind == PatternKind.SweepRelay);
        var strokes = plan.Strokes.ToDictionary(s => s.NoteId);
        HandSide? previous = null;
        foreach (var group in relay.Demands.Skip(1).SkipLast(1).Chunk(4))
        {
            var sweep = group.Select(d => strokes[d.Id]).ToArray();
            var hand = Assert.Single(sweep.Select(s => s.Hand).Distinct());
            Assert.NotEqual(previous, hand);
            Assert.All(sweep.Zip(sweep.Skip(1)), pair => Assert.Equal(pair.First.NoteId, pair.Second.SweepFromNoteId));
            previous = hand;
        }
    }

    [Theory]
    [InlineData("3/8,2,1,2/8,1,8,7h[#1]/1", HandSide.Left)]
    [InlineData("6/1,7,8,7/1,8,1,2h[#1]/8", HandSide.Right)]
    [InlineData("4/2,3,4,3/5,4,5,4/6,5,6,5/7,6,7,6/8,7,8,7/1,8,1,2h[#0.25]/6,,,8h[#0.25]", HandSide.Right)]
    [InlineData("5/7,6,5,6/4,5,4,5/3,4,3,4/2,3,2,3/1,2,1,2/8,1,8,7h[#0.25]/3,,,1h[#0.25]", HandSide.Left)]
    public void EndsOnAHoldWithoutSplittingTheLastFourKeys(string keys, HandSide finish)
    {
        var chart = SimaiParser.ParseChart($"(162){{16}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var relay = Assert.Single(PatternAnalyzer.Analyze(GameplayDemandCompiler.Compile(chart)),
            s => s.Kind == PatternKind.SweepRelay);
        var strokes = plan.Strokes.ToDictionary(s => s.NoteId);
        var steps = relay.Demands.Select(d => strokes[d.Id]).ToArray();
        var groups = (steps.Length - 2) / 4;
        Assert.Equal(3 * groups, steps.Count(s => s.SweepFromNoteId.HasValue));
        Assert.All(steps[^5..^1], s => Assert.Equal(steps[^2].Hand, s.Hand));
        Assert.NotEqual(steps[^2].Hand, steps[^1].Hand);
        Assert.All(plan.Strokes.Where(s => chart.Notes[s.NoteId].Time > relay.Demands[^1].Start &&
            chart.Notes[s.NoteId].Kind == NoteKind.Hold), s => Assert.NotEqual(steps[^2].Hand, s.Hand));
        Assert.Contains(TechniqueCandidates.For(relay, refineSweepTiming: true),
            c => c.Hands[^2] == finish && c.Hands[^3] != c.Hands[^4]);
    }
}
