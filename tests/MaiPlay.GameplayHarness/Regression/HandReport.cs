using System.Globalization;
using System.Text;
using MaiPlay.Core;

internal sealed record HandReport(HandRun Run, string? BaselineCoreSha256, string? BaselineDirectory, ChartChange[] Charts)
{
    public int Regressions => Charts.Count(c => c.Failures.Length > 0);
    public int Solved => Charts.Count(c => c.After.IsSolved);
    public int NewlySolved => Charts.Count(c => c.Before?.IsSolved == false && c.After.IsSolved);
    public int LostSolutions => Charts.Count(c => c.Before?.IsSolved == true && !c.After.IsSolved);
    public int ChangedCharts => Charts.Count(c => c.ChangedSections > 0);
    public int ChangedSections => Charts.Sum(c => c.ChangedSections);
    public int ChangedNotes => Charts.Sum(c => c.Notes.Count(n => n.TechniqueChanged));
    public int RegressedNotes => Charts.Sum(c => c.Notes.Count(n => n.Regressed));
    public int NonCriticalPerfectCount => Charts.Sum(c => c.Issues.Length);
    public int OverlapCharts => Charts.Count(c => c.After.OverlapSamples > 0);
    public string Summary => $"完成 {Charts.Length}/{Run.Cases.Length} 张，已解 {Solved} 张，检查失败 {Regressions} 张，异常 {Run.Errors.Length} 张。" +
        (BaselineDirectory == null ? "" : $"新增已解 {NewlySolved} 张，退为未解 {LostSolutions} 张。打法变化 {ChangedCharts} 张 {ChangedSections} 处 {ChangedNotes} 音，判定下降或新增缺口 {RegressedNotes} 音。");

    internal string Markdown(string output)
    {
        var text = new StringBuilder();
        text.AppendLine(BaselineDirectory == null ? "# 手顺基线" : "# 手顺回归").AppendLine().AppendLine(Summary).AppendLine();
        text.AppendLine($"判定规则 `{Run.RuleVersion}`，Core `{Run.CoreSha256[..12]}`。");
        if (BaselineCoreSha256 != null)
        {
            text.AppendLine($"基线 Core `{BaselineCoreSha256[..12]}`。相邻编号的打法变化合为一处。单独的时机变化、判定变化另列。");
            var tags = Charts.SelectMany(c => c.Notes).SelectMany(n => n.Changes).GroupBy(s => s).ToArray();
            if (tags.Length > 0)
                text.AppendLine().AppendLine(string.Join("，", tags.Select(g => $"{g.Key}变化 {g.Count()} 音")));
        }
        text.AppendLine().AppendLine($"当前有 {NonCriticalPerfectCount} 音未拿到 Critical Perfect，{Charts.Sum(c => c.After.Gaps)} 处动作缺口。{OverlapCharts} 张检测到三维姿势重叠。");
        text.AppendLine().AppendLine("已解表示 DX 分达到理论值且通过当前运动约束。三维重叠按 240 Hz 估算手臂和手部姿势，真人能否照打需结合回放复核。");
        foreach (var error in Run.Errors) text.AppendLine().AppendLine($"- {Cell(error)}");

        var ordered = Charts.OrderByDescending(c => c.Failures.Length > 0).ThenByDescending(c => c.Notes.Length)
            .ThenByDescending(c => c.MotionChanged).ThenByDescending(c => c.Issues.Length).ToArray();
        text.AppendLine().AppendLine("## 逐谱结果").AppendLine();
        text.AppendLine("| 曲名 | 谱号与难度 | 状态 | 已解 | Critical Perfect | 缺口 | 碰撞 / 超速 | 三维重叠采样 @ 首次秒数 | 打法变化 |");
        text.AppendLine("|---|---|---|---|---:|---:|---:|---:|---:|");
        foreach (var c in ordered)
        {
            var status = c.Failures.Length > 0 ? string.Join("、", c.Failures) : c.Status;
            string Delta(Func<HandSummary, string> value) => c.Before != null && value(c.Before) != value(c.After)
                ? value(c.Before) + " → " + value(c.After) : value(c.After);
            text.Append($"| {Cell(c.Title)} | [{Cell(c.Key)}]({Uri.EscapeDataString(c.Key)}/snapshot.json) | {status} | ");
            text.Append($"{Delta(s => s.IsSolved ? "是" : "否")} | {Delta(s => s.CriticalPerfectCount.ToString())} | ");
            text.Append($"{Delta(s => s.Gaps.ToString())} | {Delta(s => $"{s.Movement.Collisions.Count} / {s.Movement.SpeedLimitViolations}")} | ");
            text.AppendLine($"{Delta(s => s.FirstOverlapSample is int first ? $"{s.OverlapSamples} @ {first * PlaybackSession.LogicStep:F3}" : "0")} | {c.ChangedSections} 处 |");
        }

        foreach (var c in ordered.Where(c => c.Notes.Length > 0 || c.MotionChanged || c.Issues.Length > 0 || c.Failures.Length > 0))
        {
            text.AppendLine().AppendLine($"## {Cell(c.Title)} · {c.Key}").AppendLine();
            foreach (var failure in c.Failures) text.AppendLine($"- {failure}");
            if (c.Notes.Length > 0)
            {
                text.AppendLine().AppendLine("| 音符 | 秒 | 谱面 | 变化 | 原手顺 | 当前手顺 |");
                text.AppendLine("|---:|---:|---|---|---|---|");
                foreach (var n in c.Notes)
                    text.AppendLine($"| #{n.Id} | {n.Time:F3} | {Cell(n.Source)} | {(n.Regressed ? "**回退** " : "")}{string.Join("、", n.Changes)} | {Cell(n.Before)} | {Cell(n.After)} |");
            }
            if (c.Issues.Length > 0)
            {
                text.AppendLine().AppendLine("当前失分与缺口").AppendLine();
                foreach (var n in c.Issues)
                    text.AppendLine($"- #{n.Id} · {n.Time:F3} 秒 · {Cell(n.Source)} · {Cell(n.Result)}");
            }
            AppendMovement(text, c);
            AppendPreview(text, c, output);
        }
        return text.ToString();
    }

    private static void AppendMovement(StringBuilder text, ChartChange chart)
    {
        text.AppendLine().AppendLine("| 版本 | DX 分 | 达成率 | 路程 m | 峰速 m/s | 左 / 右每秒动作峰值 | 反转 | 交叉秒 | 三维重叠采样 | 求解秒 |");
        text.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        void Row(string label, HandSummary s)
        {
            var m = s.Movement;
            text.Append($"| {label} | {s.DXScore} | {s.Achievement:F4}% | {m.TotalDistanceMillimeters / 1000:F2} | {m.PeakSpeedMillimetersPerSecond / 1000:F2} | ");
            text.AppendLine($"{m.PeakLeftActionsPerSecond} / {m.PeakRightActionsPerSecond} | {m.DirectionReversalCount} | {m.ProjectedCrossingSeconds:F3} | {s.OverlapSamples} | {s.Seconds:F2} |");
        }
        if (chart.Before != null) Row("基线", chart.Before);
        Row("当前", chart.After);
    }

    private void AppendPreview(StringBuilder text, ChartChange c, string output)
    {
        var at = c.Notes.FirstOrDefault(n => n.Regressed)?.Time ?? c.Notes.FirstOrDefault()?.Time ??
            c.Issues.FirstOrDefault()?.Time ?? c.After.Movement.Collisions.Intervals.FirstOrDefault()?.StartTime ??
            c.After.FirstOverlapSample * PlaybackSession.LogicStep ?? 0;
        var difficulty = Run.Cases.Single(x => x.Key == c.Key).Difficulty;
        var windows = OperatingSystem.IsWindows();
        string Quote(string path) => "'" + path.Replace("'", windows ? "''" : "'\\''") + "'";
        void Command(string directory, string version)
        {
            var chart = Quote(Path.Combine(Run.Root, c.Path));
            var log = Quote(Path.Combine(directory, c.Key, "hands.json"));
            text.AppendLine($"dotnet run --project src/MaiPlay -c Release -- {chart} --difficulty {difficulty} --input {log} --preview-at $at --preview-name {version}");
        }
        text.AppendLine().AppendLine("在仓库根目录分别打开回放，可更改 `at` 定位到其他时段。").AppendLine();
        text.AppendLine(windows ? "```powershell" : "```sh");
        text.AppendLine((windows ? "$at = " : "at=") + at.ToString("F3", CultureInfo.InvariantCulture));
        if (BaselineDirectory != null) Command(BaselineDirectory, "基线");
        Command(output, "当前");
        text.AppendLine("```");
    }

    private static string Cell(string value) => value.Replace("|", "\\|").ReplaceLineEndings(" ");
}
