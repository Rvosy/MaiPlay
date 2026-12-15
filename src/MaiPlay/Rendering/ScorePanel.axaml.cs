using Avalonia.Controls;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

public sealed partial class ScorePanel : UserControl
{
    private readonly int[] _counts = new int[Enum.GetValues<JudgementFamily>().Length];
    private PlaybackSession? _session;
    private int _judged;

    public ScorePanel() => InitializeComponent();

    internal void Update(PlaybackSession session)
    {
        // 同一回放的输入固定。两次结算之间，跳转和逐帧播放都不改变成绩。
        var judged = session.Completed + session.Missed;
        if (session == _session && judged == _judged) return;
        _session = session;
        _judged = judged;

        var total = session.Chart.Notes.Count;
        NoteProgressText.Text = $"{judged} / {total} NOTES";
        NoteProgress.Maximum = Math.Max(1, total);
        NoteProgress.Value = judged;
        DxScoreText.Text = $"{session.DXScore} / {session.MaximumDXScore}";
        RatingText.Text = RatingCalculator.ParseConstant(session.Chart.Level) is { } constant
            ? $"{RatingCalculator.Calculate(constant, session.Achievement.Percentage)} / {RatingCalculator.Calculate(constant, 101)}"
            : null;
        RatingText.IsVisible = RatingText.Text != null;
        AchievementText.Text = session.Achievement.DisplayText;
        PlayfieldTiming.Text = $"FAST {session.FastCount} · LATE {session.LateCount}";

        Array.Clear(_counts);
        for (var i = 0; i < session.GradeCounts.Count; i++)
            _counts[(int)JudgementDisplay.Family((AchievementGrade)i)] += session.GradeCounts[i];
        CriticalPerfectText.Text = _counts[(int)JudgementFamily.CriticalPerfect].ToString();
        PerfectText.Text = _counts[(int)JudgementFamily.Perfect].ToString();
        GreatText.Text = _counts[(int)JudgementFamily.Great].ToString();
        GoodText.Text = _counts[(int)JudgementFamily.Good].ToString();
        MissText.Text = _counts[(int)JudgementFamily.Miss].ToString();
    }
}
