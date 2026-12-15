using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class ContactProfilePlannerTests
{
    [Fact]
    public void OrdinaryTouchesUseButtonFingertipsOnGlass()
    {
        var chart = SimaiParser.ParseChart("(120)C,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var pose = ContactPose(plan, Assert.Single(plan.Strokes));
        Assert.Equal(4, pose.Contacts.Count);
        Assert.All(pose.Contacts, contact =>
        {
            Assert.Equal("fingers", contact.RigidGroup);
            Assert.Equal(InputChannel.Touch, contact.Channel);
            Assert.Equal(.035, contact.Radius);
        });
    }

    [Theory]
    [InlineData("E2", "1")]
    [InlineData("E2", "1h[#0.5]")]
    public void TouchContactAvoidsEarlyHitsAndUnrelatedTouchUsesFingers(string touch, string next)
    {
        var chart = SimaiParser.ParseChart($"(120){{#0.1}}{touch},{{#1}}{next},C,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var hit = Assert.Single(plan.Results, e => e.IsFinal && e.Note.Source == next);
        Assert.Equal(AchievementGrade.Perfect, hit.Grade);
        var pose = ContactPose(plan, Assert.Single(plan.Strokes, s => chart.Notes[s.NoteId].TouchArea == "C"));
        Assert.Equal(4, pose.Contacts.Count);
        Assert.All(pose.Contacts, c => Assert.Equal("fingers", c.RigidGroup));
    }

    [Fact]
    public void AdjacentButtonChordStillUsesTwoHandsAndTheOriginalFingerWidth()
    {
        var chart = SimaiParser.ParseChart("(120)1/2,E", first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        Assert.Equal(2, plan.Strokes.Select(s => s.Hand).Distinct().Count());
        foreach (var stroke in plan.Strokes)
        {
            var pose = ContactPose(plan, stroke);
            Assert.Equal(4, pose.Contacts.Count);
            Assert.All(pose.Contacts, c =>
            {
                Assert.Equal(InputChannel.Button, c.Channel);
                Assert.Equal(.035, c.Radius);
            });
            var covered = pose.Contacts.SelectMany(c => ContactMapper.AreasAt(c.Channel,
                new(pose.Position.X + c.Offset.X, pose.Position.Y + c.Offset.Y), c.Radius)).Distinct();
            Assert.Equal(chart.Notes[stroke.NoteId].StartPosition.ToString(), Assert.Single(covered));
        }
    }

    private static HandPose ContactPose(HandPlan plan, PlannedStroke stroke) =>
        Assert.IsType<HandPose>(plan.Replay.PoseAt(stroke.Hand, stroke.Start + .005));
}
