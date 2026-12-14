using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HumanSweepPlanningTests
{
    [Theory]
    [InlineData("8b,7,6,4/5,3,2", "8765", "432")]
    [InlineData("8,7,6,5/4,3,2", "8765", "432")]
    [InlineData("1b,2,3,4/5,6,7", "1234", "567")]
    [InlineData("2,3,4,1/5,8,7,6,1h[#0.5]/5h[#0.5]", "2345", "18765")]
    public void SweepReachesTheChordWhileTheOtherHandStartsItsOwnRun(string keys, string first, string second)
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart($"(180){{#0.061}}{keys},E", first: 1.003));
        Verify(plan);
        Assert.Equal(2, plan.Strokes.Select(s => s.Hand).Distinct().Count());
        foreach (var lane in new[] { first, second })
        {
            var start = lane == first ? 0 : first.Length - 1;
            var run = lane.Select((c, i) => plan.Strokes.Single(s =>
                plan.Chart.Notes[s.NoteId].StartPosition == c - '0' &&
                Math.Abs(plan.Chart.Notes[s.NoteId].Time - 1.003 - (start + i) * .061) < 1e-7)).ToArray();
            var hand = Assert.Single(run.Select(s => s.Hand).Distinct());
            for (var t = run[0].Start; t <= run[^1].Start; t += PlaybackSession.LogicStep)
                Assert.NotEmpty(plan.Replay.PoseAt(hand, t)!.Contacts);
        }
    }

    [Theory]
    [InlineData("8bx,7,6,5,,,,,,8bx,7,6,5", "0.02815", 4)]
    [InlineData("1,2,3,4,1,2,3,4", "0.0652173913", 4)]
    [InlineData("7,6,5,8,7,6,1,8,7,2,1,8,3,2,1,4,3,2,5,4,3,6,5,4", "0.0625", 3)]
    [InlineData("2,3,4,1,2,3,8,1,2,7,8,1,6,7,8,5,6,7,4,5,6,3,4,5", "0.0625", 3)]
    public void ShortRunsRelayBetweenSweepsAndKeepContactWithinEachRun(string keys, string interval, int count)
    {
        var chart = SimaiParser.ParseChart($"(160){{#{interval}}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Verify(plan);
        var strokes = plan.Strokes.ToDictionary(s => s.NoteId);
        foreach (var run in chart.Notes.Chunk(count))
        {
            var sweep = run.Select(n => strokes[n.Id]).ToArray();
            var hand = Assert.Single(sweep.Select(s => s.Hand).Distinct());
            Assert.All(sweep.Zip(sweep.Skip(1)), pair =>
            {
                Assert.Equal(pair.First.NoteId, pair.Second.SweepFromNoteId);
                var t = (pair.First.Start + pair.Second.Start) / 2;
                Assert.NotEmpty(plan.Replay.PoseAt(hand, t)!.Contacts);
            });
        }
    }

    [Theory]
    [InlineData("4/6,5/7,6/8,7,8,1,{#0.02815}2/6,3/7,4/8,5/1h[#2]")]
    [InlineData("5/3,4/2,3/1,2,1,8,{#0.02815}7/3,6/2,5/1,4/8h[#2]")]
    public void PairedSweepReleasesThePreviousKeyBeforeItIsSweptAgain(string keys)
    {
        var chart = SimaiParser.ParseChart($"(160){{#0.04223}}{keys},E", first: 1.003);
        Verify(HumanPlanner.Plan(chart));
    }

    public static IEnumerable<object[]> SweepCases()
    {
        foreach (var bpm in new[] { 180, 200, 240 })
            foreach (var direction in new[] { -1, 1 })
                foreach (var start in Enumerable.Range(1, 8))
                    yield return [bpm, direction, start];
    }

    public static IEnumerable<object[]> SweepExitCases()
    {
        foreach (var bpm in new[] { 180, 205, 240 })
            foreach (var direction in new[] { -1, 1 })
                foreach (var start in Enumerable.Range(1, 8))
                    yield return [bpm, direction, start];
    }

    [Theory]
    [MemberData(nameof(SweepCases))]
    public void FullCircleKeepsContinuousContactAcrossTemposAndOrientations(int bpm, int direction, int start)
    {
        var keys = Enumerable.Range(0, 9).Select(i => Key(start, direction, i));
        var chart = SimaiParser.ParseChart($"({bpm}){{32}}{string.Join(',', keys)},E", first: 1.003);
        VerifyContinuousCircle(HumanPlanner.Plan(chart));
    }

    [Fact]
    public void EightKeysWithoutReturningToTheFirstStillSweepInOneMotion()
    {
        var chart = SimaiParser.ParseChart("(120){#0.06}4,3,2,1,8,7,6,5,E", first: 1.003);
        VerifyContinuousCircle(HumanPlanner.Plan(chart));
    }

    [Theory]
    [InlineData("0.02840909", "1,2,3,4,5,6,7")]
    [InlineData("0.125", "1,2,3,4,5,6,7,8,1")]
    public void NeitherAnUnreachableButtonArcNorASlowCircleForcesOneHand(string interval, string keys)
    {
        var chart = SimaiParser.ParseChart($"(120){{#{interval}}}{keys},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved);
        Assert.All(plan.Strokes, s => Assert.Equal(InputChannel.Button, s.Channel));
        Assert.Equal(2, plan.Strokes.Select(s => s.Hand).Distinct().Count());
        foreach (var pair in plan.Strokes.Zip(plan.Strokes.Skip(1)))
        {
            if (pair.First.Hand != pair.Second.Hand) Assert.Null(pair.Second.SweepFromNoteId);
            if (pair.Second.SweepFromNoteId is { } from && interval != "0.125") Assert.Equal(pair.First.NoteId, from);
        }
    }

    [Fact]
    public void ReversingIntoTwoFastLanesPreservesBothStarHeads()
    {
        var chart = SimaiParser.ParseChart("(176){16}3,6,1b,8,1,8,{24}2b,3,4,8b,7,6,1b,2,3,7b,6,5," +
            "{32}2b,3,4,5,6,7,8,1,2b/7x,6,5,4,3,2,1,8,{48}3b/7b,2/6,1/5," +
            "4$q8[0.340909090909##0.170454545455]/8$q4[0.340909090909##0.170454545455],E", first: 1.397727272727);
        var plan = HumanPlanner.Plan(chart);
        Verify(plan);
        var stars = plan.Strokes.Where(s => chart.Notes[s.NoteId] is { IsStar: true, Kind: NoteKind.Tap }).ToArray();
        Assert.Equal(2, stars.Length);
        Assert.Equal(2, stars.Select(s => s.Hand).Distinct().Count());
    }

    private static void VerifyContinuousCircle(HandPlan plan)
    {
        Verify(plan);
        var hand = Assert.Single(plan.Strokes.Select(s => s.Hand).Distinct());
        Assert.Equal(plan.Chart.Notes.Count, plan.Strokes.Count);
        Assert.Null(plan.Strokes[0].SweepFromNoteId);
        foreach (var (before, after) in plan.Strokes.Zip(plan.Strokes.Skip(1)))
            Assert.Equal(before.NoteId, after.SweepFromNoteId);
        var frames = plan.Replay.TrackFor(hand)!.Frames;
        foreach (var frame in frames.Where(f => f.Time >= plan.Strokes[0].Start && f.Time <= plan.Strokes[^1].Start))
            Assert.Contains(frame.Contacts, c => c.Channel == plan.Strokes[0].Channel);
    }

    [Theory]
    [MemberData(nameof(SweepCases))]
    public void SingleSweepCanContinueIntoTwoParallelSweeps(int bpm, int direction, int start)
    {
        var singles = Enumerable.Range(0, 4).Select(i => Key(start, direction, i).ToString());
        var pairs = Enumerable.Range(0, 5).Select(i => $"{Key(start, direction, i)}/{Key(start, direction, i + 4)}");
        var chart = SimaiParser.ParseChart($"({bpm}){{32}}{string.Join(',', singles.Concat(pairs))},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Verify(plan);
        foreach (var pair in plan.Strokes.GroupBy(s => chart.Notes[s.NoteId].Time).Where(g => g.Count() == 2))
            Assert.Equal(2, pair.Select(s => s.Hand).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(SweepExitCases))]
    public void TwoSweepsCanConvergeIntoASingleFinishingKey(int bpm, int direction, int start)
    {
        var pairs = Enumerable.Range(0, 3).Select(i => $"{Key(start, direction, i)}/{Key(start, direction, 6 - i)}");
        var notes = pairs.Append(Key(start, direction, 3).ToString());
        var chart = SimaiParser.ParseChart($"({bpm}){{32}}{string.Join(',', notes)},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Verify(plan);
        Assert.Equal(HandTechnique.Rotation, Assert.Single(plan.Strokes, s => s.NoteId == chart.Notes[^1].Id).Technique);
    }

    [Fact]
    public void AnIsolatedSingleKeyDoesNotStartASweep()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(120)4,E", first: 1));
        Assert.True(plan.AllCriticalPerfect);
        Assert.Equal(HandTechnique.Strike, Assert.Single(plan.Strokes).Technique);
    }

    [Theory]
    [MemberData(nameof(SweepCases))]
    public void SweepFinishesItsLastKeyAsPartOfATwoHandChord(int bpm, int direction, int start)
    {
        var sweep = Enumerable.Range(0, 8).Select(i => Key(start, direction, i).ToString());
        var tail = $"{start}b/{Key(start, direction, 4)}b";
        var chart = SimaiParser.ParseChart($"({bpm}){{32}}{string.Join(',', sweep.Append(tail))},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Verify(plan);
        var preceding = Assert.Single(plan.Strokes, s => s.NoteId == 7);
        var finishing = Assert.Single(plan.Strokes, s => s.NoteId == 8);
        var partner = Assert.Single(plan.Strokes, s => s.NoteId == 9);
        Assert.Equal(HandTechnique.Rotation, finishing.Technique);
        Assert.Equal(preceding.Hand, finishing.Hand);
        Assert.NotEqual(finishing.Hand, partner.Hand);
    }

    [Theory]
    [InlineData("1/5")]
    [InlineData("5/1")]
    [InlineData("1b/5b")]
    [InlineData("5b/1b")]
    [InlineData("1-5[4:1]/5")]
    [InlineData("5/1-5[4:1]")]
    [InlineData("1/5h[4:1]")]
    [InlineData("5h[4:1]/1")]
    [InlineData("1h[#0.2]/5")]
    [InlineData("5/1h[#0.2]")]
    public void SweepTailDoesNotDependOnChordNotationOrDemandOrder(string tail)
    {
        var chart = SimaiParser.ParseChart($"(200){{32}}4,5,6,7,8,{tail},E", first: 1.003);
        var plan = HumanPlanner.Plan(chart);
        Verify(plan);
        var last = chart.Notes.Single(n => n.Kind is NoteKind.Tap or NoteKind.Hold && n.StartPosition == 1);
        Assert.Equal(HandTechnique.Rotation, Assert.Single(plan.Strokes, s => s.NoteId == last.Id).Technique);
    }

    [Fact]
    public void SweepCanFinishAChordWhoseOtherKeyIsCoveredByAnExistingSlide()
    {
        var chart = SimaiParser.ParseChart("(200){#0.3975}1-5[0.5##1],{32}8,7,6,5/1,E", first: .49);
        var plan = HumanPlanner.Plan(chart);
        Verify(plan);
        var tail = chart.Notes.Where(n => n.Kind == NoteKind.Tap).OrderBy(n => n.Time).TakeLast(2).ToArray();
        Assert.Equal(HandTechnique.Rotation, Assert.Single(plan.Strokes, s => s.NoteId == tail[0].Id).Technique);
        Assert.DoesNotContain(plan.Strokes, s => s.NoteId == tail[1].Id);
    }

    private static int Key(int start, int direction, int offset) => (start - 1 + direction * offset + 64) % 8 + 1;

    private static void Verify(HandPlan plan)
    {
        Assert.True(plan.AllCriticalPerfect, string.Join("; ", plan.Errors.Select(e => $"{e.Note.Source}: {e.Grade} ({e.DifferenceSeconds:F4})")));
        Assert.Empty(plan.Gaps);
        Assert.Contains(plan.Strokes, s => s.Technique == HandTechnique.Rotation);
        Assert.Equal(0, new HumanMotionModel().Analyze(plan.Tracks, plan.Strokes).SpeedLimitViolations);
        var session = new PlaybackSession(plan.Chart, PlayMode.Algorithm, plan.Replay.Events);
        var results = session.Advance(session.FinishTime + .1).Where(e => e.IsFinal).ToArray();
        Assert.Equal(plan.Chart.Notes.Count, results.Length);
        Assert.All(results, e => Assert.Equal(AchievementGrade.Perfect, e.Grade));
        Assert.Equal(plan.DXScore, session.DXScore);
    }
}
