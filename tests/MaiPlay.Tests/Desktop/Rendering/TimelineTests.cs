using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using MaiPlay.Core;
using MaiPlay.Rendering;

namespace MaiPlay.Tests;

[Collection(nameof(DesktopApplication))]
[Trait("Category", "Desktop")]
public sealed class TimelineTests
{
    [AvaloniaFact]
    public void ReplayTimelineSeparatesLiftedStrikesAndMergesContinuousSweeps()
    {
        HandContact[] contact = [new("finger", InputChannel.Button, default, .04)];
        var replay = new HandReplay([new(HandSide.Right, [
            new(0, default, []), new(1, new(0, 1), contact), new(1.1, new(1, 0), contact),
            new(1.2, new(1, 0), []), new(2, new(0, 1), contact), new(2.1, new(0, 1), [])])]);
        Assert.Equal([(HandSide.Right, 1d, 1.2), (HandSide.Right, 2d, 2.1)], SeekTimeline.ContactSpans(replay));
    }

    [AvaloniaFact]
    public void TimelineDragSeeksOnReleaseAndZoomKeepsTargetVisible()
    {
        var timeline = new SeekTimeline { Height = 46 };
        var window = new Window { Content = timeline, Width = 600, Height = 46 };
        var targets = new List<double>();
        var started = 0;
        timeline.ScrubStarted += () => started++;
        timeline.SeekRequested += targets.Add;
        window.Show();
        try
        {
            timeline.SetRange(-2, 120);
            timeline.SetTime(60);
            window.MouseDown(new Point(150, 18), MouseButton.Left);
            window.MouseMove(new Point(300, 18));
            Assert.Equal(1, started);
            Assert.Empty(targets);
            window.MouseUp(new Point(300, 18), MouseButton.Left);
            Assert.InRange(Assert.Single(targets), 58, 62);
            timeline.Zoom(.5);
            Assert.InRange(60, timeline.ViewStart, timeline.ViewEnd);
            Assert.Equal(61, timeline.ViewEnd - timeline.ViewStart, 5);
            window.MouseDown(new Point(300, 18), MouseButton.Right);
            window.MouseMove(new Point(400, 18));
            window.MouseUp(new Point(400, 18), MouseButton.Right);
            Assert.Single(targets);
            Assert.True(timeline.ViewStart < 20);
            timeline.Fit();
            Assert.Equal(-2, timeline.ViewStart);
            Assert.Equal(120, timeline.ViewEnd);
        }
        finally { window.Close(); }
    }
}
