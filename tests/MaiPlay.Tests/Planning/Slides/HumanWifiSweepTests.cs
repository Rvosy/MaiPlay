using MaiPlay.Core;

namespace MaiPlay.Tests;

public sealed class HumanWifiSweepTests
{
    [Theory]
    [InlineData(110, 1, -1)]
    [InlineData(100, 5, 1)]
    [InlineData(120, 3, -1)]
    public void SweepFinishesBeforeHandsLeaveForWifi(int bpm, int start, int direction)
    {
        int Key(int offset) => (start - 1 + direction * offset + 64) % 8 + 1;
        var taps = Enumerable.Range(1, 7).Select(i => Key(i).ToString());
        var text = $"({bpm}){{32}}{start}w{Key(4)}[2:1],{string.Join(',', taps)},{start}b,E";
        var chart = SimaiParser.ParseChart(text, first: 1);
        var plan = HumanPlanner.Plan(chart);
        PlanAssert.Solved(plan);
        var tail = chart.Notes.Where(n => n.Kind == NoteKind.Tap).TakeLast(2).ToArray();
        Assert.Contains(plan.Strokes, s => s.NoteId == tail[0].Id && s.Technique == HandTechnique.Rotation);
    }
}
