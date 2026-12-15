using MaiPlay.Core;

namespace MaiPlay.Tests;

internal static class PlanAssert
{
    public static void Solved(HandPlan plan)
    {
        Assert.True(plan.IsDxScoreMax, Explain(plan));
        Assert.Empty(plan.Gaps);
        var motion = Assert.IsType<HumanPlanDiagnostics>(plan.Diagnostics).Movement;
        Assert.True(motion.SatisfiesMotionConstraints, $"手部圆碰撞 {motion.Collisions.Count} 次，超速 {motion.SpeedLimitViolations} 段。");
        Assert.True(plan.IsSolved);
        Replays(plan);
    }

    // 只用导出的轨迹重建输入。按与求解时不同的步长推进，核对每个音符的判定、时刻与成绩。
    public static void Replays(HandPlan plan)
    {
        var replay = new HandReplay(plan.Tracks);
        Assert.Equal(plan.Replay.Events, replay.Events);
        var session = new PlaybackSession(plan.Chart, PlayMode.Algorithm, replay.Events);
        var results = new List<PlaybackEvent>();
        var start = plan.Chart.Notes.Select(n => n.Time).DefaultIfEmpty(0).Min() - 1;
        for (var time = start; time < session.FinishTime; time += 1d / 29)
            results.AddRange(session.Advance(time).Where(e => e.IsFinal));
        results.AddRange(session.Advance(session.FinishTime + .1).Where(e => e.IsFinal));
        Assert.Equal(plan.Chart.Notes.Count, results.Count);
        Assert.Equal(plan.Results, results);
        Assert.Equal(plan.Achievement, session.Achievement.Percentage);
        Assert.Equal(plan.DXScore, session.DXScore);
    }

    public static PlaybackSession CriticalPerfectReplay(Chart chart, IReadOnlyList<HandTrack> tracks)
    {
        var session = new PlaybackSession(chart, PlayMode.Algorithm, new HandReplay(tracks).Events);
        var results = session.Advance(session.FinishTime + .1).Where(e => e.IsFinal).ToArray();
        Assert.Equal(chart.Notes.Count, results.Length);
        Assert.All(results, e => Assert.Equal(AchievementGrade.Perfect, e.Grade));
        return session;
    }

    private static string Explain(HandPlan plan) => string.Join(", ", plan.Errors.Select(e =>
        $"#{e.Note.Id} {e.Note.Time:F6}s {e.Note.Source} {e.Grade} ({e.DifferenceSeconds:F4}s) {e.Reason}"));
}
