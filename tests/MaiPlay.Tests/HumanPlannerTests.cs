using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HumanPlannerTests
{
    [Fact]
    public void ApPlusRequiresCriticalPerfectOnBreaksAndSolvedRequiresMaxDxScore()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(120){4}1b,2,E", first: 1));
        Assert.True(plan.IsSolved);
        Assert.True(plan.IsDxScoreMax);
        Assert.True(plan.IsApPlus);
        Assert.Equal(2, plan.CriticalPerfectCount);

        HandPlan ChangeGrade(bool onBreak, AchievementGrade grade) => plan with
        {
            Results = plan.Results.Select(e => e.Note.IsBreak == onBreak
                ? e with { Grade = grade, Kind = PlaybackEvent.KindFor(grade) } : e).ToArray()
        };

        var normal = ChangeGrade(false, AchievementGrade.LatePerfect2nd);
        Assert.True(normal.IsApPlus);
        Assert.Equal(1, normal.CriticalPerfectCount);
        Assert.Equal(1, normal.PerfectCount);
        Assert.False(normal.IsDxScoreMax);
        Assert.False(normal.IsSolved);

        var onBreak = ChangeGrade(true, AchievementGrade.FastPerfect3rd);
        Assert.True(onBreak.IsAp);
        Assert.False(onBreak.IsApPlus);
        Assert.False(ChangeGrade(false, AchievementGrade.LateGreat).IsAp);
        Assert.False(ChangeGrade(true, AchievementGrade.Miss).IsAp);
        Assert.False((plan with { Results = [plan.Results[0]] }).IsAp);
    }

    [Fact]
    public void HoldTailLeadsIntoTwoUncrossedButtonSweeps()
    {
        var chart = SimaiParser.ParseChart("(180){4}4b$-8b[8:1]/8b,4b/7bh[4:1]," +
            "{32}1b,2/6,3/5,4,,,,,3b/8b,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved, Explain(plan));
        var hold = chart.Notes.Single(n => n.Kind == NoteKind.Hold);
        var guard = plan.Strokes.Single(s => s.NoteId == hold.Id);
        Assert.Equal(HandSide.Left, guard.Hand);
        Assert.True(guard.End >= hold.EndTime - 1e-7);
        foreach (var n in chart.Notes.Where(n => n.Time >= hold.EndTime - 1e-7 && n.Time < hold.EndTime + .2))
        {
            var stroke = plan.Strokes.Single(s => s.NoteId == n.Id);
            Assert.Equal(n.StartPosition > 4 ? HandSide.Left : HandSide.Right, stroke.Hand);
            Assert.Equal(HandTechnique.Rotation, stroke.Technique);
        }
        VerifyReplay(plan);
    }

    [Fact]
    public void RepeatedHoldKeepsOneHandWhileTheOtherCoversTouchGroupsOnBeat()
    {
        var chart = SimaiParser.ParseChart("(180){#0.25}2bh[8:1]/B7/B8/E8,2bh[8:1]/A3h[8:1]/A4h[8:1]/D4h[8:1]," +
            "2bh[8:1]/A7/A8/D8,2bh[8:1]/B3h[8:1]/B4h[8:1]/E4h[8:1],1b/Cf,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsSolved, Explain(plan));
        foreach (var n in chart.Notes.Where(n => n.Kind == NoteKind.Hold))
            Assert.Equal(HandSide.Right, plan.Strokes.Single(s => s.NoteId == n.Id).Hand);
        foreach (var n in chart.Notes.Where(n => n.Kind == NoteKind.TouchHold))
        {
            var events = plan.Replay.Events.Where(e => e.Area == n.TouchArea &&
                plan.Replay.HandForSource(e.Source) == HandSide.Left).ToArray();
            Assert.Contains(events, e => e.IsDown && Math.Abs(e.Time - n.Time) <= PlaybackSession.LogicStep);
            Assert.Contains(events, e => !e.IsDown && e.Time >= n.EndTime - 1e-7);
        }
        VerifyReplay(plan);
    }

    [Theory]
    [InlineData(1.003)]
    [InlineData(200.003)]
    public void ExistingWifiContactsCanCoverASimultaneousTapAndTouch(double first)
    {
        var chart = SimaiParser.ParseChart("(186){4}1b$w5[0.322580645161##0.161290322581],1b/Cf,E", first: first);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsDxScoreMax, Explain(plan));
        Assert.Empty(plan.Gaps);
        Assert.Equal(0, new HumanMotionModel().Analyze(plan.Tracks, plan.Strokes).SpeedLimitViolations);
        VerifyReplay(plan);
    }

    [Fact]
    public void MixedWindowsKeepTheirOwnTechniqueAndReplayAsOneChart()
    {
        var chart = SimaiParser.ParseChart("(120){#0.075}1,2,3,4,,,,,5/8,,,,,A2,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsDxScoreMax, Explain(plan));
        Assert.Contains(plan.Strokes, s => s.Technique == HandTechnique.Rotation);
        Assert.Contains(plan.Strokes, s => s.Technique == HandTechnique.Strike);
        var chordIds = chart.Notes.Where(n => n.Source is "5" or "8").Select(n => n.Id).ToHashSet();
        Assert.Equal(2, plan.Strokes.Where(s => chordIds.Contains(s.NoteId)).Select(s => s.Hand).Distinct().Count());
        VerifyReplay(plan);
    }

    [Fact]
    public void InfeasibleChordLeavesAGapAndStillPlansTheRemainingMusic()
    {
        var chart = SimaiParser.ParseChart("(120){4}1/2/3,8,7,6,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        var gap = Assert.Single(plan.Gaps);
        Assert.Contains(chart.Notes.Where(n => n.Time == 1), n => n.Id == gap.NoteId);
        Assert.Equal(5, plan.Results.Count(e => e.Grade == AchievementGrade.Perfect));
        Assert.Single(plan.Errors);
        Assert.All(plan.Results.Where(e => e.Note.Time > 1), e => Assert.Equal(AchievementGrade.Perfect, e.Grade));
        VerifyReplay(plan);
    }

    [Fact]
    public void SustainedContactOccupiesItsHandAcrossPatternWindows()
    {
        var chart = SimaiParser.ParseChart("(120){#0.075}Ch[#1]/1,2,3,4,5,6,7,8,1,2,3,4,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsDxScoreMax, Explain(plan));
        var hold = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.TouchHold);
        Assert.All(plan.Strokes.Where(s => chart.Notes[s.NoteId].Kind == NoteKind.Tap), s => Assert.NotEqual(hold.Hand, s.Hand));
        VerifyReplay(plan);
    }

    [Fact]
    public void SlideCanUseTheOtherHandAfterItsStarHead()
    {
        var chart = SimaiParser.ParseChart("(120){#1}8-4[1##1]/2h[#0.8],8h[#1],E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsDxScoreMax, Explain(plan));
        var head = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].IsStar);
        var slide = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Slide);
        Assert.NotEqual(head.Hand, slide.Hand);
        Assert.Equal(HandTechnique.Slide, slide.Technique);
        VerifyReplay(plan);
    }

    [Theory]
    [InlineData("A1/A3/A5")]
    [InlineData("A1/A3/A5/A7")]
    public void MoreThanTwoSimultaneousTouchesCanUseTheirTimingWindow(string touches)
    {
        var chart = SimaiParser.ParseChart($"(120){touches},E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsDxScoreMax, Explain(plan));
        Assert.Empty(plan.Gaps);
        VerifyReplay(plan);
    }

    [Theory]
    [InlineData("1/8,2/7,3/6,4/5")]
    [InlineData("1/5,2/6,3/7,4/8,5/1,6/2,7/3,8/4")]
    public void PairedSweepsCompleteBothLanesThroughActualContact(string notes)
    {
        var chart = SimaiParser.ParseChart("(120){#0.075}" + notes + ",E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsDxScoreMax, Explain(plan));
        Assert.Empty(plan.Gaps);
        Assert.All(plan.Strokes, s => Assert.Equal(HandTechnique.Rotation, s.Technique));
        foreach (var pair in plan.Strokes.GroupBy(s => chart.Notes[s.NoteId].Time))
            Assert.Equal(2, pair.Select(s => s.Hand).Distinct().Count());
        VerifyReplay(plan);
    }

    [Fact]
    public void AdjacentChordUsesTwoSeparateButtonContacts()
    {
        var plan = HumanPlanner.Plan(SimaiParser.ParseChart("(120){4}12,78,E", first: 1));
        Assert.True(plan.IsDxScoreMax, Explain(plan));
        foreach (var chord in plan.Strokes.GroupBy(s => plan.Chart.Notes[s.NoteId].Time))
            Assert.Equal(2, chord.Select(s => s.Hand).Distinct().Count());
        foreach (var frame in plan.Tracks.SelectMany(t => t.Frames).Where(f => f.Contacts.Count > 0))
            Assert.Single(frame.Contacts.SelectMany(c => ContactMapper.AreasAt(c.Channel,
                new(frame.Position.X + c.Offset.X, frame.Position.Y + c.Offset.Y), c.Radius)).Distinct());
    }

    [Theory]
    [InlineData("1", HandSide.Right)]
    [InlineData("8", HandSide.Left)]
    public void EquallyAccurateSingleStrikesPreferTheNearbyHand(string note, HandSide nearbyHand)
    {
        var chart = SimaiParser.ParseChart($"(120){note},E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsDxScoreMax, Explain(plan));
        Assert.Equal(nearbyHand, Assert.Single(plan.Strokes).Hand);
        Assert.NotNull(plan.Diagnostics);
        Assert.True(double.IsFinite(plan.Diagnostics.MovementCost));
        Assert.Equal(0, plan.Diagnostics.Movement.ProjectedCrossingCount);
    }

    [Fact]
    public void PlanningIsCancellableAndDeterministic()
    {
        var chart = SimaiParser.ParseChart("(120){#0.075}1,2,3,4,,,,,78,E", first: 1);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => HumanPlanner.Plan(chart, cancellation.Token));
        var first = HumanPlanner.Plan(chart);
        var second = HumanPlanner.Plan(chart);
        Assert.Equal(first.Strokes, second.Strokes);
        Assert.Equal(first.Replay.Events, second.Replay.Events);
    }

    [Fact]
    public void SlideThatExceedsTheMotionLimitRemainsAGap()
    {
        var chart = SimaiParser.ParseChart("(120)1s5[0.5##0.02],E", first: 1);
        var model = new HumanMotionModel(maxSpeedMillimetersPerSecond: 1000, preferredSpeedMillimetersPerSecond: 800);
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions { MotionModel = model });
        var slide = Assert.Single(chart.Notes, n => n.Kind == NoteKind.Slide);
        Assert.Contains(plan.Gaps, g => g.NoteId == slide.Id);
        Assert.Contains(plan.Errors, e => e.Note.Id == slide.Id);
        Assert.Equal(0, model.Analyze(plan.Tracks, plan.Strokes).SpeedLimitViolations);
        VerifyReplay(plan);
    }

    [Fact]
    public void SweepSpeedLimitUsesTheTravelledArcRatherThanItsChord()
    {
        const double interval = .075;
        var chart = SimaiParser.ParseChart("(120){#0.075}Ch[#1]/1,2,3,4,5,6,7,8,1,2,3,4,E", first: 1);
        Assert.True(HumanPlanner.Plan(chart).IsDxScoreMax);
        // 外键的弧速超限后还可走 A 圈。将上限设在内屏弦速和弧速之间，两个通道都不能穿弦。
        var radius = Enumerable.Range(1, 8).Average(i => ContactTrajectoryCompiler.TouchCentre($"A{i}").DistanceTo(default))
            * CabinetGeometry.Approximate43Inch.JudgementRadiusMillimeters;
        var chordSpeed = 2 * radius * Math.Sin(Math.PI / 8) / interval;
        var arcSpeed = radius * Math.PI / 4 / interval;
        var limit = (chordSpeed + arcSpeed) / 2;
        var model = new HumanMotionModel(maxSpeedMillimetersPerSecond: limit);
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions { MotionModel = model });
        Assert.False(plan.IsDxScoreMax);
        Assert.NotEmpty(plan.Gaps);
        Assert.Equal(0, model.Analyze(plan.Tracks, plan.Strokes).SpeedLimitViolations);
        VerifyReplay(plan);
    }

    [Fact]
    public void SlowMotionLimitKeepsLaterReachableNotesAfterEarlierGaps()
    {
        var chart = SimaiParser.ParseChart("(120){#0.05}1,2,3,4,E", first: 1);
        var final = chart.Notes[^1] with { Id = 4, Time = 4, StartPosition = 5, EndPosition = 5, Source = "5" };
        chart = chart with { Notes = chart.Notes.Append(final).ToArray(), Duration = 5 };
        var model = new HumanMotionModel(maxSpeedMillimetersPerSecond: 500, preferredSpeedMillimetersPerSecond: 400);
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions { MotionModel = model });
        Assert.NotEmpty(plan.Gaps);
        Assert.Equal(AchievementGrade.Perfect, Assert.Single(plan.Results, e => e.Note.Id == final.Id).Grade);
        Assert.Equal(chart.Notes.Count, plan.Results.Count);
        Assert.Equal(0, model.Analyze(plan.Tracks, plan.Strokes).SpeedLimitViolations);
        VerifyReplay(plan);
    }

    [Fact]
    public void SlideTailAvoidsJudgingAnUpcomingTapEarly()
    {
        var chart = SimaiParser.ParseChart("(135){4}1/8<5[4:1],,4>1[4:1]/5,,8h[2:1],E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsDxScoreMax, Explain(plan));
        Assert.Empty(plan.Gaps);
        Assert.Equal(0, new HumanMotionModel().Analyze(plan.Tracks, plan.Strokes).SpeedLimitViolations);
        VerifyReplay(plan);
    }

    [Fact]
    public void HoldHeadInterferenceIsRepairedAtTheHeadTimeRatherThanAtRelease()
    {
        var chart = SimaiParser.ParseChart("(135){4}1/8<5[4:1],,4>1[4:1]/5h[#0.3],,8h[2:1],E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsDxScoreMax, Explain(plan));
        Assert.Empty(plan.Gaps);
        var hold = Assert.Single(chart.Notes, n => n.Kind == NoteKind.Hold && n.StartPosition == 5);
        var judgement = Assert.Single(plan.Results, e => e.Note.Id == hold.Id);
        Assert.Equal(AchievementGrade.Perfect, judgement.Grade);
        Assert.Equal(0, new HumanMotionModel().Analyze(plan.Tracks, plan.Strokes).SpeedLimitViolations);
        VerifyReplay(plan);
    }

    [Fact]
    public void TimingFeedbackKeepsTheSlidesWhoseDelayedContactsCompleteTheUpcomingTaps()
    {
        var chart = SimaiParser.ParseChart("(159){#0.471698113208}2-6[0.377358490566##1.509433962264]/3-7[0.377358490566##1.509433962264],23,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        Assert.True(plan.IsDxScoreMax, Explain(plan));
        Assert.Equal(6, plan.Results.Count);
        Assert.Empty(plan.Gaps);
        Assert.Equal(2, plan.Strokes.Count(s => s.Technique == HandTechnique.Slide));
        Assert.Equal(0, new HumanMotionModel().Analyze(plan.Tracks, plan.Strokes).SpeedLimitViolations);
        VerifyReplay(plan);
    }

    [Fact]
    public void ShortParallelSlidesCanSlowDownWithinTheirActualJudgementWindows()
    {
        var chart = SimaiParser.ParseChart("(135)1>4[0.5##0.111111]/8<5[0.5##0.111111],E", first: 1);
        var model = new HumanMotionModel(maxSpeedMillimetersPerSecond: 4500);
        var plan = HumanPlanner.Plan(chart, new HumanPlannerOptions { MotionModel = model });
        Assert.True(plan.IsDxScoreMax, Explain(plan));
        Assert.Empty(plan.Gaps);
        var movement = model.Analyze(plan.Tracks, plan.Strokes);
        Assert.Equal(0, movement.SpeedLimitViolations);
        Assert.True(movement.PeakSpeedMillimetersPerSecond <= model.MaxSpeedMillimetersPerSecond);
        VerifyReplay(plan);
    }

    private static string Explain(HandPlan plan) => string.Join("; ", plan.Errors.Select(e => $"{e.Note.Time:F4} {e.Note.Source}: {e.Grade}"));

    private static void VerifyReplay(HandPlan plan)
    {
        var session = new PlaybackSession(plan.Chart, PlayMode.Algorithm, plan.Replay.Events);
        var results = new List<PlaybackEvent>();
        for (var time = -1d; time < session.FinishTime; time += 1d / 29)
            results.AddRange(session.Advance(time).Where(e => e.IsFinal));
        results.AddRange(session.Advance(session.FinishTime + .1).Where(e => e.IsFinal));
        Assert.Equal(plan.Results.OrderBy(e => e.Note.Id), results.OrderBy(e => e.Note.Id));
        Assert.Equal(plan.Achievement, session.Achievement.Percentage);
        Assert.Equal(plan.DXScore, session.DXScore);
    }
}
