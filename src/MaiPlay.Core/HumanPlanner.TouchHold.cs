using static MaiPlay.Core.ContactTrajectoryCompiler;

namespace MaiPlay.Core;

public static partial class HumanPlanner
{
    // 一掌同时压住相邻长按，另一手可继续走外面的 Touch。接触面沿用横掌，
    // 朝向取自区域中心连线。每个支点都要在整个按压时段内保持有效。
    private static void AddHoldClusters(Chart chart, HumanMotionModel model, Dictionary<int, Motion[]> alternatives)
    {
        foreach (var group in chart.Notes.Where(n => n.Kind == NoteKind.TouchHold).GroupBy(n => n.Time))
        {
            var holds = group.ToArray();
            if (holds.Length < 2) continue;
            var centres = holds.Select(n => TouchCentre(n.TouchArea)).ToArray();
            var choices = new Dictionary<int, List<Motion>>();
            for (var i = 0; i < holds.Length; i++)
            for (var j = i + 1; j < holds.Length; j++)
            {
                var a = centres[i];
                var b = centres[j];
                var distance = a.DistanceTo(b);
                if (distance < Epsilon || distance > 2 * PalmHalfLength) continue;
                var mid = ChartPoint.Lerp(a, b, .5);
                var axis = new ChartPoint((b.X - a.X) / distance, (b.Y - a.Y) / distance);
                var palm = Contacts(mid, InputChannel.Touch, ContactProfile.Palm, axis);
                var areas = palm.SelectMany(c => ContactMapper.AreasAt(c.Channel,
                    new(mid.X + c.Offset.X, mid.Y + c.Offset.Y), c.Radius)).ToHashSet();
                var covered = holds.Where(n => areas.Contains(n.TouchArea)).ToArray();
                if (covered.Length < 2) continue;
                var end = Math.Max(group.Key + Pulse, covered.Max(n => n.EndTime));
                var motion = Prepare([new(group.Key, mid, palm), new(end, mid, [])], model)
                    with { Profile = ContactProfile.Palm, Technique = "cluster-hold" };
                foreach (var n in covered)
                {
                    if (!choices.TryGetValue(n.Id, out var list)) choices[n.Id] = list = [];
                    list.Add(motion);
                }
            }
            foreach (var (id, motions) in choices) alternatives[id] = motions.ToArray();
        }
    }

    private static bool HoldingTogether(Action? action, ChartNote note) =>
        action is { Technique: "cluster-hold" } && action.Note.Time == note.Time &&
        action.End >= note.EndTime - Epsilon && action.Contact[0].Contacts.Any(c =>
            ContactMapper.AreasAt(c.Channel, new(action.Last.X + c.Offset.X, action.Last.Y + c.Offset.Y), c.Radius)
                .Contains(note.TouchArea));
}
