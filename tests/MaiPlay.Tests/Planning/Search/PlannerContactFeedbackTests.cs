using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class PlannerContactFeedbackTests
{
    [Theory]
    [InlineData("(100){8}1-4[0.6##0.15],8-5[0.6##0.15],1-5[0.6##0.15],8-4[0.6##0.15],1-6[0.6##0.15],E")]
    [InlineData("(220){#1.636363636364}4>5[0.272727272727##2.727272727273]<4[#2.727272727273],E1/D1,E")]
    public void RepairsTheContactThatTriggeredOrMaskedAnotherNote(string source) =>
        PlanAssert.Solved(HumanPlanner.Plan(SimaiParser.ParseChart(source, first: 1)));

    [Fact]
    public void SlidePalmDoesNotMaskTheHeadsOfLaterTouchHolds()
    {
        var chart = SimaiParser.ParseChart(
            "(100){#0.6}1p8[0.6##7.8]/8,{#2.4}Ch[#0.6],Ch[#0.6],Ch[#0.6],Ch[#0.6],E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var slide = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Slide);
        Assert.Equal(["index", "middle"], plan.Replay.PoseAt(slide.Hand, slide.Start + .01)!.Contacts.Select(c => c.Id));
        foreach (var hold in plan.Strokes.Where(s => chart.Notes[s.NoteId].Kind == NoteKind.TouchHold))
            Assert.Equal("palm", Assert.Single(plan.Replay.PoseAt(hold.Hand, hold.Start + .01)!.Contacts).Id);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 1d / 480, true)]
    [InlineData(4, 0, true)]
    [InlineData(4, 1d / 480, false)]
    [InlineData(3, 0, false)]
    [InlineData(6, 0, true)]
    [InlineData(7, 1d / 480, true)]
    public void SlideAfterChordClearsItsTailBeforeTheFollowingHeadWindow(int rotation, double phase, bool hold)
    {
        int Position(int button) => (button + rotation - 1) % 8 + 1;
        var following = hold ? $"{Position(4)}h[#0.15]" : Position(4).ToString();
        var chart = SimaiParser.ParseChart(
            $"(200){{#0.3}}{Position(8)}$-{Position(4)}[0.3##0.15],{Position(1)}/{Position(8)}," +
            $"{{#0.075}}{Position(6)},{following},{Position(6)},{Position(3)},{Position(6)},{Position(2)},{Position(6)},E",
            first: 1.2 + phase);

        var plan = HumanPlanner.Plan(chart);

        PlanAssert.Solved(plan);
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 1d / 480, true)]
    [InlineData(0, .00548780479547, false)]
    [InlineData(4, 0, true)]
    [InlineData(4, 1d / 480, false)]
    [InlineData(4, .00548780479547, true)]
    [InlineData(1, .00548780479547, true)]
    [InlineData(7, 1d / 480, false)]
    public void TouchKeepsItsClickBeforeAFollowingExHeadEntersTheEarlyWindow(int rotation, double phase, bool hold)
    {
        int Position(int button) => (button + rotation - 1) % 8 + 1;
        var following = hold ? $"{Position(7)}hx[#0.15]" : $"{Position(7)}x";
        var chart = SimaiParser.ParseChart(
            $"(120){{#0.05}}{Position(3)}/{Position(4)},{{#0.259146341463}}A{Position(7)},{following},E",
            first: .95 + phase);

        var plan = HumanPlanner.Plan(chart);

        PlanAssert.Solved(plan);
        var touch = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Touch);
        var pose = Assert.IsType<HandPose>(plan.Replay.PoseAt(touch.Hand, touch.Start + .005));
        Assert.Contains(pose.Contacts, c => c.RigidGroup == "fingers");
    }

    [Fact]
    public void CoincidentButtonClickDoesNotAttributeAMissedTouchToTheExHead()
    {
        var chart = SimaiParser.ParseChart("(120){#0.01}A7,{#0.259146341463}A7,7x,E", first: .99);
        var touch = chart.Notes[1];
        var start = touch.Time + .125;
        var end = start + .025;
        var touchPosition = ContactTrajectoryCompiler.TouchCentre("A7");
        var buttonPosition = SlidePath.ButtonPosition(7, 1.12);
        var tracks = new HandTrack[]
        {
            new(HandSide.Left, ContactTrajectoryCompiler.ContactFrames(
                [new(start, touchPosition), new(end, touchPosition)], InputChannel.Touch, 0)),
            new(HandSide.Right, ContactTrajectoryCompiler.ContactFrames(
                [new(start, buttonPosition), new(end, buttonPosition)], InputChannel.Button, 0))
        };
        var replay = new HandReplay(tracks);
        var session = new PlaybackSession(chart, PlayMode.Algorithm, replay.Events);
        var results = session.Advance(session.FinishTime + .1).Where(e => e.IsFinal).ToArray();
        Assert.Equal(AchievementGrade.Perfect, Assert.Single(results, e => e.Note.Id == 0).Grade);
        Assert.Equal(AchievementGrade.Miss, Assert.Single(results, e => e.Note.Id == touch.Id).Grade);
        Assert.Equal(AchievementGrade.Perfect, Assert.Single(results, e => e.Note.Id == 2).Grade);
        var plan = new HandPlan(chart, tracks, replay,
            [new(touch.Id, HandSide.Left, start, end, InputChannel.Touch),
                new(2, HandSide.Right, start, end, InputChannel.Button)],
            results, session.Achievement.Percentage, session.DXScore, []);

        Assert.DoesNotContain(touch.Id, PlannerTimingFeedback.EarlierContacts(plan).Keys);
    }

    [Theory]
    [InlineData(1, 1.829166666667)]
    [InlineData(3, 1.85)]
    [InlineData(4, 1.829166666667)]
    [InlineData(5, 1.85)]
    [InlineData(7, 1.829166666667)]
    [InlineData(8, 1.85)]
    public void WifiPrefersPalmTimingWhenItCanAvoidEarlyTailContact(int start, double time)
    {
        var end = (start + 3) % 8 + 1;
        var button = (start + 2) % 8 + 1;
        var basis = SimaiParser.ParseChart($"(120){{#2}}{start}w{end}[0.5##0.3],C,E", first: 1);
        var original = HumanPlanner.Plan(basis);
        Assert.True(original.IsDxScoreMax);
        var wifi = basis.Notes.Single(n => n.Kind == NoteKind.Slide);
        var defaultPair = original.Strokes.Where(s => s.NoteId == wifi.Id).ToArray();
        Assert.Equal(2, defaultPair.Length);
        Assert.All(defaultPair, s => Assert.Contains(ContactPose(original, s).Contacts, c => c.Id == "palm"));

        var next = SimaiParser.ParseChart($"(120){button},E", first: time).Notes[0] with { Id = basis.Notes.Count };
        var chart = basis with { Notes = basis.Notes.Append(next).ToArray() };
        // 直接重放初始横掌，避免把已经延伸到三处 A 区的成品轨迹当作未调整的输入。
        var initial = ContactTrajectoryCompiler.CreateMotions(basis, default)
            .Where(m => m.Note.Id == wifi.Id)
            .Select((m, i) => new HandTrack(defaultPair[i].Hand,
                ContactTrajectoryCompiler.ContactFrames(m.Points, m.Channel, 0))).ToArray();
        var unadjustedInputs = new HandReplay(initial).Events.Concat(new[]
        {
            new InputEvent(next.Time, InputChannel.Button, button.ToString(), true, "next-tap"),
            new InputEvent(next.Time + .025, InputChannel.Button, button.ToString(), false, "next-tap")
        }).OrderBy(e => e.Time).ToArray();
        var unadjusted = new PlaybackSession(chart, PlayMode.Algorithm, unadjustedInputs);
        var early = unadjusted.Advance(unadjusted.FinishTime + .1).Single(e => e.IsFinal && e.Note.Id == next.Id);
        Assert.NotEqual(AchievementGrade.Perfect, early.Grade);
        Assert.True(early.DifferenceSeconds < 0);

        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var pair = plan.Strokes.Where(s => s.NoteId == wifi.Id).ToArray();
        Assert.Equal(2, pair.Length);
        Assert.All(pair, s => Assert.Contains(ContactPose(plan, s).Contacts, c => c.Id == "palm"));
        var unrelated = Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].Kind == NoteKind.Touch);
        Assert.Contains(ContactPose(plan, unrelated).Contacts, c => c.RigidGroup == "fingers");
    }

    private static HandPose ContactPose(HandPlan plan, PlannedStroke stroke) =>
        Assert.IsType<HandPose>(plan.Replay.PoseAt(stroke.Hand, stroke.Start + .005));

    [Theory]
    [InlineData(1.21)]
    [InlineData(1.2125)]
    public void KeepsTheCompleteRouteThatRecoversChordsAfterBranchingSlides(double first)
    {
        var chart = SimaiParser.ParseChart(
            "(190){4}4$-1[8:1]*-2[8:1]/8,4$-6[8:1]*-7[8:1],4$-8[8:1]*w8[8:1],," +
            "2b/6b$-1[8:1],3$-8[8:1]/6,3/7$-4[8:1],1$-4[8:1]/7,1/5$-7[8:1]*-8[8:1]," +
            "5$-2[8:1]*-3[8:1],5$-1[8:1]*w1[8:1],,3b$-6[8:1]/7b,3/7$-2[8:1],3$-6[8:1]/7," +
            "1$-6[8:1]/3,1/5$>2[8:1],{8}6,{4}7$-3[8:1],{8}2,{4}1$-5[8:1],1,E", first: first);

        var plan = HumanPlanner.Plan(chart);

        PlanAssert.Solved(plan);
    }
}
