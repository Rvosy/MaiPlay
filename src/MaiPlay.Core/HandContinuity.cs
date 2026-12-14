namespace MaiPlay.Core;

/// <summary>先按名义拍点建立跨段关系。选择哪只手、是否接受引导仍由实际占用和移动决定。</summary>
internal readonly record struct HandContinuity(bool TwoHandChord, double? PreviousPairedTime, ChartNote? Lead,
    int? ReturnFrom = null)
{
    public static Dictionary<int, HandContinuity> Compile(IReadOnlyList<GameplayDemand> demands)
    {
        var links = new Dictionary<int, HandContinuity>();
        var buttons = new Dictionary<(double Time, int Position), (ChartNote? Note, int Beat)>();
        var index = 0;
        double? lastPair = null;
        ChartNote? first = null, middle = null;
        foreach (var beat in demands.Where(d => d.Note.Kind != NoteKind.Slide).GroupBy(d => d.Start))
        {
            index++;
            var notes = beat.Select(d => d.Note).ToArray();
            var pair = notes.Length == 2 && notes.All(n => n.Kind == NoteKind.Tap) &&
                notes[0].StartPosition != notes[1].StartPosition;
            // 配置边界可能切开 A-B-A。只连接两次实际换键，双押、星头和长按都会中断。
            var single = notes is [{ Kind: NoteKind.Tap, IsStar: false } tap] ? tap : null;
            if (first != null && middle != null && single != null &&
                first.StartPosition == single.StartPosition && first.StartPosition != middle.StartPosition)
            {
                links[middle.Id] = links.GetValueOrDefault(middle.Id) with { ReturnFrom = first.Id };
                links[single.Id] = links.GetValueOrDefault(single.Id) with { ReturnFrom = middle.Id };
            }
            (first, middle) = (middle, single);
            foreach (var n in notes)
            {
                if (notes.Length == 2) links[n.Id] = new(true, pair ? lastPair : null, null);
                if (n.Kind != NoteKind.Tap) continue;
                var key = (Math.Round(n.Time, 7), n.StartPosition);
                if (!buttons.TryAdd(key, (n, index))) buttons[key] = default;
            }
            lastPair = pair ? beat.Key : null;
        }

        // 引导连接连续两拍的星头和原位复打，再从复打接入滑轨。
        // 中间插入别的拍点时，同键有可能已经属于另一条动作线，不能仅凭键号续接。
        foreach (var d in demands)
        {
            var n = d.Note;
            if (n.Kind != NoteKind.Slide || n.IsHeadless || n.SlidePath is not { IsWifi: false }) continue;
            var star = buttons.GetValueOrDefault((Math.Round(n.Time, 7), n.StartPosition));
            var launch = buttons.GetValueOrDefault((Math.Round(n.SlideStartTime, 7), n.StartPosition));
            if (star.Note is not { IsStar: true, IsDoubleStar: false } || launch.Note is null ||
                launch.Beat != star.Beat + 1) continue;
            links[launch.Note.Id] = links.GetValueOrDefault(launch.Note.Id) with { Lead = star.Note };
            links[n.Id] = new(false, null, launch.Note);
        }
        return links;
    }
}
