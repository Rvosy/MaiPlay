using System.Numerics;
using System.Text.Json;
using MaiPlay.Core;
using MaiPlay.Rendering;

if (args.Length == 0)
{
    Console.Error.WriteLine("ArmProbe [--mirror] [--rest] [hands.json 或包含 hands.json 的目录 ...]");
    return 1;
}

var left = new CharacterMesh();
var right = new CharacterMesh();
var pairs = new HashSet<(string Left, string Right)>();
var compare = args.Contains("--rest");
var errors = 0;
foreach (var arg in args)
{
    if (arg == "--rest") continue;
    if (arg == "--mirror")
    {
        for (var i = 1; i <= 4; i++)
        {
            Mirror(i, 9 - i);
            Mirror(9 - i, i);
        }
        Mirror(1, 5);
        Mirror(2, 6);
        continue;
    }

    IEnumerable<string> paths = Directory.Exists(arg) ?
        Directory.EnumerateFiles(arg, "hands.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal) : [arg];
    foreach (var path in paths)
    {
        try
        {
            var input = InputLog.Load(path);
            if (input.HandReplay is null) throw new InvalidDataException("日志不含手部轨迹。");
            Measure(path, input.HandReplay, input.Hands);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"{path}: {e}");
            errors++;
        }
    }
}
return errors == 0 ? 0 : 1;

void Mirror(int leftButton, int rightButton)
{
    HandTrack Hold(HandSide side, int button)
    {
        var position = SlidePath.ButtonPosition(button, 1.12);
        return new(side, [new(0, position, [new("palm", InputChannel.Button, default, .1)]), new(1, position, [])]);
    }
    HandTrack[] tracks = [Hold(HandSide.Left, leftButton), Hold(HandSide.Right, rightButton)];
    var pose = new PlayerMotion(new HandReplay(tracks)).At(.5);
    CharacterMesh.Intersections(pose, left, right, pairs);
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        leftButton, rightButton,
        planarCollisions = new HumanMotionModel().AnalyzeCollisions(tracks).Count,
        projectedCrossing = pose.Left.Palm.X > pose.Right.Palm.X,
        intersections = pairs.Select(p => $"{p.Left}/{p.Right}").Order(StringComparer.Ordinal)
    }));
}

void Measure(string path, HandReplay replay, IReadOnlyList<HandTrack> tracks)
{
    const int hz = PlaybackSession.LogicHz;
    var original = new PlayerMotion(replay);
    var trial = compare ? new PlayerMotion(RestTrial.ForDisplay(tracks)) : null;
    var first = (long)Math.Ceiling(tracks.Min(t => t.Frames[0].Time) * hz);
    var last = (long)Math.Ceiling(tracks.Max(t => t.Frames[^1].Time) * hz);
    var cursors = new int[tracks.Count];
    Array.Fill(cursors, -1);
    var current = new Observation();
    var rest = new Observation();
    var removed = 0;
    var added = 0;
    var checkedPalms = 0;

    for (var tick = first; tick < last; tick++)
    {
        var time = tick / (double)hz;
        var pose = original.At(time);
        var candidate = trial?.At(time);
        var down = 0;
        for (var i = 0; i < tracks.Count; i++)
        {
            var frames = tracks[i].Frames;
            ref var index = ref cursors[i];
            while (index + 1 < frames.Count && frames[index + 1].Time <= time) index++;
            if (index < 0 || frames[index].Contacts.Count == 0) continue;
            down++;
            if (candidate is not { } test) continue;
            checkedPalms++;
            var same = tracks[i].Hand == HandSide.Left ?
                test.Left.Palm == pose.Left.Palm : test.Right.Palm == pose.Right.Palm;
            if (!same) throw new InvalidDataException($"{time} {tracks[i].Hand} 接触手位改变。");
        }
        CharacterMesh.Intersections(pose, left, right, pairs);
        current.Add(pose, tick, down, pairs);
        if (candidate is not { } trialPose) continue;
        var wasHit = pairs.Count != 0;
        CharacterMesh.Intersections(trialPose, left, right, pairs);
        rest.Add(trialPose, tick, down, pairs);
        if (wasHit && pairs.Count == 0) removed++;
        if (!wasHit && pairs.Count != 0) added++;
    }
    var data = new
    {
        path = path.Replace('\\', '/'), hz, sampleTicks = last - first,
        current = current.Report(),
        rest = trial is null ? null : rest.Report(),
        difference = trial is null ? null : new { removed, added, checkedPalms }
    };
    Console.WriteLine(JsonSerializer.Serialize(data));
}

internal sealed class Observation
{
    private readonly int[] _touching = [0, 0, 0];
    private readonly SortedDictionary<string, int> _parts = new(StringComparer.Ordinal);
    private readonly List<Window> _windows = [];
    private int _limbTicks;
    private readonly PalmMotion _left = new(), _right = new();

    public void Add(PlayerPose pose, long tick, int down, HashSet<(string Left, string Right)> pairs)
    {
        _left.Add(pose.Left.Palm);
        _right.Add(pose.Right.Palm);
        if (pairs.Count == 0) return;
        _touching[down]++;
        if (_windows.Count == 0 || _windows[^1].End != tick) _windows.Add(new(tick));
        var window = _windows[^1];
        window.End = tick + 1;
        window.Touching[down]++;
        var limb = false;
        foreach (var (a, b) in pairs)
        {
            var name = $"{a}/{b}";
            _parts[name] = _parts.GetValueOrDefault(name) + 1;
            window.Parts.Add(name);
            if (a is "upperArm" or "elbow" or "forearm" || b is "upperArm" or "elbow" or "forearm") limb = true;
        }
        if (limb) _limbTicks++;
    }

    public object Report() => new
    {
        intersectionTicks = _touching.Sum(), limbTicks = _limbTicks,
        bothTouchingTicks = _touching[2], oneTouchingTicks = _touching[1], airborneTicks = _touching[0],
        palmDistance = Math.Round(_left.Distance + _right.Distance, 4),
        peakPalmSpeed = Math.Round(Math.Max(_left.PeakSpeed, _right.PeakSpeed), 4),
        peakVelocityChange = Math.Round(Math.Max(_left.PeakVelocityChange, _right.PeakVelocityChange), 4),
        partPairTicks = _parts, windows = _windows.Count,
        intervals = _windows.Select(w => new[] { w.Start, w.End }),
        longest = _windows.OrderByDescending(w => w.End - w.Start).Take(3).Select(w => new
        {
            start = Math.Round(w.Start / (double)PlaybackSession.LogicHz, 6),
            endExclusive = Math.Round(w.End / (double)PlaybackSession.LogicHz, 6),
            ticks = w.End - w.Start, both = w.Touching[2], one = w.Touching[1], airborne = w.Touching[0],
            pairs = w.Parts
        })
    };
}

internal sealed class PalmMotion
{
    private Vector3? _position, _velocity;
    public double Distance { get; private set; }
    public float PeakSpeed { get; private set; }
    public float PeakVelocityChange { get; private set; }

    public void Add(Vector3 point)
    {
        if (_position is { } previous)
        {
            Distance += Vector3.Distance(previous, point);
            var velocity = (point - previous) * PlaybackSession.LogicHz;
            PeakSpeed = Math.Max(PeakSpeed, velocity.Length());
            if (_velocity is { } before)
                PeakVelocityChange = Math.Max(PeakVelocityChange, Vector3.Distance(before, velocity));
            _velocity = velocity;
        }
        _position = point;
    }
}

internal sealed class Window(long start)
{
    public long Start { get; } = start;
    public long End { get; set; }
    public int[] Touching { get; } = [0, 0, 0];
    public SortedSet<string> Parts { get; } = new(StringComparer.Ordinal);
}
