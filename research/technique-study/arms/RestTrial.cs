using MaiPlay.Core;

internal static class RestTrial
{
    // 此副本只供 PlayerMotion 读取。保留 HandPath 的离屏高度，XY 回向它的待机位置。
    public static HandReplay ForDisplay(IReadOnlyList<HandTrack> tracks)
    {
        var model = new HumanMotionModel();
        var preferredSpeed = model.PreferredSpeedMillimetersPerSecond / model.Geometry.JudgementRadiusMillimeters;
        var finish = tracks.Max(t => t.Frames[^1].Time);
        return new HandReplay(tracks.Select(Transform).ToArray());

        HandTrack Transform(HandTrack track)
        {
            var frames = track.Frames;
            var result = new List<HandFrame>();
            var rest = new ChartPoint(track.Hand == HandSide.Left ? -.77 : .77, .64);
            for (var i = 0; i < frames.Count; i++)
            {
                var frame = frames[i];
                // 包括释放帧在内的整段接触照抄，保持原有插值端点。
                result.Add(frame);
                if (i == 0 || frame.Contacts.Count > 0 || frames[i - 1].Contacts.Count == 0) continue;

                var next = i + 1;
                var times = new SortedSet<double>();
                var distance = frame.Position.DistanceTo(rest);
                while (next < frames.Count && frames[next].Contacts.Count == 0)
                {
                    distance = Math.Max(distance, frames[next].Position.DistanceTo(rest));
                    times.Add(frames[next++].Time);
                }
                var landing = next < frames.Count;
                var end = landing ? frames[next].Time : finish;
                if (landing) distance = Math.Max(distance, frames[next].Position.DistanceTo(rest));

                // smoothstep 峰值导数为 1.5。短间隙两端权重相乘，避免中点突然改向。
                var duration = 1.5 * distance / preferredSpeed;
                var until = landing ? end : Math.Min(end, frame.Time + duration);
                for (var k = (long)Math.Floor(frame.Time * PlaybackSession.LogicHz) + 1;
                    k / (double)PlaybackSession.LogicHz < until; k++)
                {
                    // 时间戳乘回采样率可能比整数小一位浮点误差，避免再次插入释放点。
                    var sample = k / (double)PlaybackSession.LogicHz;
                    if (sample > frame.Time) times.Add(sample);
                }
                if (!landing && until > frame.Time) times.Add(until);
                foreach (var time in times)
                {
                    var amount = duration == 0 ? 1 : Smooth((time - frame.Time) / duration) *
                        (landing ? Smooth((end - time) / duration) : 1);
                    var original = HumanMotionModel.PositionAt(frames, time);
                    result.Add(new(time, ChartPoint.Lerp(original, rest, amount), []));
                }
                i = next - 1;
            }
            return new(track.Hand, result);
        }
    }

    private static double Smooth(double x)
    {
        x = Math.Clamp(x, 0, 1);
        return x * x * (3 - 2 * x);
    }
}
