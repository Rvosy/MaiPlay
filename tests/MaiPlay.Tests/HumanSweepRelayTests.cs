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
        HumanHoldSweepTests.Verify(plan);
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
        HumanHoldSweepTests.Verify(plan);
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
}
