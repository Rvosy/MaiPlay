using MaiPlay.Core;

namespace MaiPlay.Rendering;

// 与求解和判定分离。按输入的时间戳重建键程，跳转、倒拖或跳帧不依赖上一帧。
internal sealed class ButtonMotion
{
    private readonly record struct Edge(double Time, bool Down, double Position, double Velocity, bool Sweep)
    {
        public (double Position, double Velocity) At(double time)
        {
            double dt = time - Time, damping = Down ? 94 : 51, frequency = Down ? 58 : 46;
            var target = Down ? 1 : 0;
            var offset = Position - target;
            var decay = Math.Exp(-damping * dt);
            var (sin, cos) = Math.SinCos(frequency * dt);
            var s = sin / frequency;
            var position = target + decay * (offset * cos + (Velocity + damping * offset) * s);
            var velocity = decay * (Velocity * cos - (damping * Velocity + (frequency * frequency + damping * damping) * offset) * s);
            return Down && position >= 1 ? (1, 0) : (position, velocity);
        }
    }

    private readonly List<Edge>[] _edges = Enumerable.Range(0, 8).Select(_ => new List<Edge>()).ToArray();

    public IEnumerable<(double Time, int Button, bool Sweep)> Presses =>
        _edges.SelectMany((track, index) => track.Where(edge => edge.Down).Select(edge => (edge.Time, index + 1, edge.Sweep)));

    public ButtonMotion(IEnumerable<InputEvent> events, HandReplay? replay = null, OpeningPractice? practice = null)
    {
        if (practice != null && replay != null)
            Append(replay.Events.Where(e => e.Time >= practice.From && e.Time <= practice.Until), replay, practice.Offset);
        Append(events, replay, 0);
    }

    private void Append(IEnumerable<InputEvent> events, HandReplay? replay, double offset)
    {
        var sources = Enumerable.Range(0, 8).Select(_ => new HashSet<string>()).ToArray();
        foreach (var change in events)
        {
            if (change.Channel != InputChannel.Button) continue;
            int i = int.Parse(change.Area) - 1;
            var active = sources[i];
            bool wasDown = active.Count > 0;
            if (change.IsDown) active.Add(change.Source);
            else active.Remove(change.Source);
            if (wasDown == (active.Count > 0)) continue;
            var track = _edges[i];
            var time = change.Time + offset;
            // 极短点按也有一次向下的冲量。同刻释放再按下时保持连续。
            var (position, velocity) = track.Count == 0 ? (0d, 0d) : track[^1].At(time);
            if (wasDown && time - track[^1].Time < PlaybackSession.LogicStep)
                velocity = Math.Max(velocity, (1 - position) * 80);
            // 同手贴着键缝滑入才是扫键续击。仅凭相邻按键的时间无法区分双手交互。
            bool sweep = false;
            if (change.IsDown && replay?.HandForSource(change.Source) is { } hand)
            {
                var frames = replay.TrackFor(hand)!.Frames;
                int frame = HandReplay.FrameIndexAt(frames, change.Time);
                sweep = frame > 0 && frames[frame].Time == change.Time && frames[frame - 1].ButtonGlide;
            }
            track.Add(new(time, !wasDown, position, velocity, sweep));
        }
    }

    public float At(int index, double time)
    {
        var track = _edges[index];
        int lo = 0, hi = track.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (track[mid].Time <= time) lo = mid + 1;
            else hi = mid;
        }
        return lo == 0 ? 0 : (float)Math.Clamp(track[lo - 1].At(time).Position, -.06, 1);
    }
}
