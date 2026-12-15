using System.Globalization;
using Avalonia;
using Avalonia.Media;
using MaiPlay.Core;

namespace MaiPlay.Rendering;

internal static class AllPerfect
{
    private const double Interval = .125, Press = .03;
    internal const double TitleDuration = .78, TurnDuration = .8, Recovery = .32;
    internal const double TapEnd = 2 * Interval + Press;
    internal static double TurnStart(bool taps) => taps ? TapEnd : TitleDuration;
    internal static double LaughStart(bool taps) => TurnStart(taps) + TurnDuration + 1;

    // 结算按实际经过时间播放，尾奏结束或调过倍速都不影响三次双押。
    internal static class Taps
    {
        private static readonly HandReplay Replay = new([Track(HandSide.Left, 6), Track(HandSide.Right, 3)]);
        internal static readonly PlayerMotion Motion = PlayerMotion.ForReplay(Replay);
        internal static readonly ButtonMotion Buttons = new(Replay.Events, Replay);

        private static HandTrack Track(HandSide hand, int button)
        {
            var key = SlidePath.ButtonPosition(button, CabinetGeometry.ButtonRadius);
            var fingers = ContactTrajectoryCompiler.Fingers(key, InputChannel.Button);
            var frames = new List<HandFrame>();
            for (var i = 0; i < 3; i++)
            {
                var time = i * Interval;
                frames.Add(new(time, key, fingers));
                frames.Add(new(time + Press, key, []));
            }
            return new(hand, frames);
        }

        internal static PlayerPose Pose(PlayerPose live, double elapsed, bool turn)
        {
            if (elapsed <= -PlayerMotion.ApproachTime) return live;
            var pose = Motion.At(elapsed);
            // 利用最后一音结束到出字之间的空档接近外键，出字当帧落手。
            if (elapsed < 0)
                return PlayerModel.Reach(pose, live, (float)(-elapsed / PlayerMotion.ApproachTime));
            if (elapsed <= TapEnd) return pose;
            var rest = turn ? PlayerModel.Rest(pose, 1) : live;
            return PlayerModel.Reach(rest, pose, (float)(1 - (elapsed - TapEnd) / Recovery));
        }
    }

    internal static double? Schedule(PlaybackSession session, IReadOnlyList<PlaybackEvent> events)
    {
        if (session.Completed != session.Chart.Notes.Count || !events.Any(e => e.IsFinal) || !Achieved(session))
            return null;
        // 早判的星滑也要等轨道走完。歌曲尾奏和谱面结束标记不参与计时。
        return Math.Max(session.LastEvent!.Time, session.Chart.Notes.Max(n => n.EndTime)) + .3;
    }

    internal static bool Achieved(PlaybackSession session) =>
        session.Completed > 0 && session.Completed == session.Chart.Notes.Count &&
        Enum.GetValues<AchievementGrade>().All(grade =>
            session.GradeCounts[(int)grade] == 0 || PlaybackEvent.KindFor(grade) == PlaybackEventKind.Perfect);

    internal static void Draw(DrawingContext dc, double time)
    {
        var scale = .0138 * (.8 + .2 * Math.Min(time / .2, 1));
        using var opacity = dc.PushOpacity(Math.Min(1, (TitleDuration - time) * 6));
        using var transform = dc.PushTransform(Matrix.CreateScale(scale, scale));
        Word(dc, "ALL", -57);
        Word(dc, "PERFECT", 57);
    }

    private static void Word(DrawingContext dc, string text, double y)
    {
        var label = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Arial Black, Segoe UI", FontStyle.Normal, FontWeight.Black), 100, Brushes.White);
        var outline = label.BuildGeometry(default);
        if (outline == null) return;
        var center = outline.Bounds.Center;
        using var transform = dc.PushTransform(Matrix.CreateTranslation(-center.X, y - center.Y));
        dc.DrawGeometry(null, new Pen(Brush.Parse("#492040"), 15, lineJoin: PenLineJoin.Round), outline);
        dc.DrawGeometry(null, new Pen(Brushes.Ivory, 9, lineJoin: PenLineJoin.Round), outline);
        dc.DrawGeometry(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(.5, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(.5, 1, RelativeUnit.Relative),
            GradientStops = new() { new(Colors.Ivory, 0), new(Colors.Gold, .48), new(Colors.DarkOrange, .5), new(Colors.LightYellow, 1) }
        }, new Pen(Brushes.DarkOrange, 3, lineJoin: PenLineJoin.Round), outline);
    }
}
