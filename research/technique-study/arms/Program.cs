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
    private readonly JointMotion _left = new(), _right = new();
    private readonly JointMotion _leftElbow = new(), _rightElbow = new();
    private Vector3? _previousChest;
    private double _lateralTravel;
    private int _bent;
    private float _minWristDot = 1;
    private float _peakLean, _peakTurn, _peakShoulderDrift;
    private readonly JointMotion _leftShoulder = new(), _rightShoulder = new();

    public void Add(PlayerPose pose, long tick, int down, HashSet<(string Left, string Right)> pairs)
    {
        _left.Add(pose.Left.Palm);
        _right.Add(pose.Right.Palm);
        _leftElbow.Add(pose.Left.Elbow);
        _rightElbow.Add(pose.Right.Elbow);
        if (_previousChest is { } previous) _lateralTravel += Math.Abs(pose.Chest.X - previous.X);
        _previousChest = pose.Chest;
        _peakLean = Math.Max(_peakLean, Math.Abs(pose.Chest.X));
        var forward = Vector3.Transform(Vector3.UnitZ, pose.Torso);
        _peakTurn = Math.Max(_peakTurn, Math.Abs(MathF.Atan2(forward.X, forward.Z)));
        var center = pose.Chest - forward * .37f;
        var span = Vector3.Transform(Vector3.UnitX, pose.Torso) * 1.04f;
        _leftShoulder.Add(pose.Left.Shoulder);
        _rightShoulder.Add(pose.Right.Shoulder);
        _peakShoulderDrift = Math.Max(_peakShoulderDrift, Math.Max(
            Vector3.Distance(center - span, pose.Left.Shoulder), Vector3.Distance(center + span, pose.Right.Shoulder)));
        static float Flexion(ArmPose arm) => Vector3.Dot(Vector3.Normalize(arm.Palm - arm.Wrist),
            Vector3.Normalize(arm.Wrist - arm.Elbow));
        var flex = Math.Min(Flexion(pose.Left), Flexion(pose.Right));
        if (flex < .7071f) _bent++;
        _minWristDot = Math.Min(_minWristDot, flex);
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
        palmVelocityChangeRms = JointMotion.Rms(_left, _right),
        elbowVelocityChangeRms = JointMotion.Rms(_leftElbow, _rightElbow),
        peakElbowSpeed = Math.Round(Math.Max(_leftElbow.PeakSpeed, _rightElbow.PeakSpeed), 4),
        bentWristTicks = _bent, peakWristDegrees = Math.Round(Math.Acos(Math.Clamp(_minWristDot, -1, 1)) * 180 / Math.PI, 4),
        peakShoulderDrift = Math.Round(_peakShoulderDrift, 4),
        peakShoulderSpeed = Math.Round(Math.Max(_leftShoulder.PeakSpeed, _rightShoulder.PeakSpeed), 4),
        shoulderVelocityChangeRms = JointMotion.Rms(_leftShoulder, _rightShoulder),
        lateralTravel = Math.Round(_lateralTravel, 4),
        peakLateralOffset = Math.Round(_peakLean, 4),
        peakTurnDegrees = Math.Round(_peakTurn * 180 / Math.PI, 4),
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

internal sealed class JointMotion
{
    private Vector3? _position, _velocity;
    private double _squaredChanges;
    private int _samples;
    public static double Rms(JointMotion left, JointMotion right) =>
        Math.Round(Math.Sqrt((left._squaredChanges + right._squaredChanges) / Math.Max(1, left._samples + right._samples)), 6);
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
            {
                PeakVelocityChange = Math.Max(PeakVelocityChange, Vector3.Distance(before, velocity));
                _squaredChanges += Vector3.DistanceSquared(before, velocity);
                _samples++;
            }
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
