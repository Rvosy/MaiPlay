using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia.Media.Imaging;

namespace MaiPlay.Rendering;

internal readonly record struct SceneVertex(Vector3 Position, Vector3 Normal, Vector3 Color, Vector2 UV);

/// <summary>只读随包发布的 Cabinet.glb。按贴图和键轴合并静态三角形，运行时只变换活动件。</summary>
internal sealed class CabinetAsset
{
    public const int Solid = -1, Screen = -2, SubScreen = -3;
    public readonly record struct Batch(int First, int Count, int Texture, int Key);
    public readonly record struct Switch(Vector3 Origin, Vector3 Axis, float Angle)
    {
        public float Height { get; init; }

        public float FaceHeight(float press)
        {
            var center = Vector3.Cross(Normal, Axis) * (float)CabinetModel.ButtonRadius + Normal * Height;
            return Vector3.Dot(Vector3.Transform(center, At(press)), Normal);
        }

        public Matrix4x4 At(float press) => Matrix4x4.CreateTranslation(-Origin)
            * Matrix4x4.CreateFromAxisAngle(Axis, Angle * press) * Matrix4x4.CreateTranslation(Origin);
    }

    public readonly List<Batch> Batches = [];
    public readonly Switch[] Keys = new Switch[8];
    public int IdleScreen { get; private set; }
    public int IdleSubScreen { get; private set; }

    // 以左侧玻璃面为原点，保留 Core 的判定半径和机身垂直方向。
    public const float Radius = .316f / (float)CabinetModel.ButtonRadius;
    public static readonly Matrix4x4 Panel = Matrix4x4.CreateRotationX(-19 * MathF.PI / 180);
    private static readonly Vector3 Normal = Vector3.TransformNormal(Vector3.UnitZ, Panel);
    private static readonly Vector3 Glass = new Vector3(-.516f, 1.273f, .545f) + Vector3.Transform(new Vector3(0, 0, .0155f), Panel);

    // 求解器将指腹落在操作平面。只在绘制时按实际键帽补足高度，连扫跨过键间隙时平滑过渡。
    internal float FingerLift(ArmPose arm, ReadOnlySpan<float> presses)
    {
        if (arm.Button <= 0) return 0;
        var pad = PanelSpace.Local(arm.Palm + arm.FingerDirection * ArmPose.FingerLength);
        float sector = MathF.Atan2(pad.X, pad.Y) * 8 / MathF.Tau - .5f;
        int first = (int)MathF.Floor(sector);
        float blend = Math.Clamp((sector - first - .25f) * 2, 0, 1);
        int a = (first + 8) % 8, b = (a + 1) % 8;
        var onGlass = arm.Targets.Index.W * (1 - arm.Targets.Thumb.W);
        return arm.Button * (1 - onGlass) * float.Lerp(Keys[a].FaceHeight(presses[a]), Keys[b].FaceHeight(presses[b]),
            blend * blend * (3 - 2 * blend));
    }

    public CabinetAsset(Action<int, Bitmap> texture, Action<List<SceneVertex>> upload)
    {
        using var file = File.OpenRead(Path.Combine(AppSettings.AssetDirectory("Models"), "Cabinet.glb"));
        using var reader = new BinaryReader(file);
        if (reader.ReadUInt32() != 0x46546C67 || reader.ReadUInt32() != 2 || reader.ReadUInt32() != file.Length)
            throw new InvalidDataException("Cabinet.glb 文件头无效");
        using var json = JsonDocument.Parse(Chunk(0x4E4F534A));
        var binary = Chunk(0x004E4942);
        var data = json.RootElement;
        var nodes = data.GetProperty("nodes");
        var views = data.GetProperty("bufferViews");
        var accessors = data.GetProperty("accessors");
        var meshes = data.GetProperty("meshes");
        var materials = data.GetProperty("materials");
        var groups = new Dictionary<(int Texture, int Key), List<(JsonElement Primitive, Matrix4x4 Transform)>>();
        int id = 0;
        foreach (var map in data.GetProperty("textures").EnumerateArray())
        {
            var image = data.GetProperty("images")[map.GetProperty("source").GetInt32()];
            var view = views[image.GetProperty("bufferView").GetInt32()];
            using var stream = new MemoryStream(binary, view.GetProperty("byteOffset").GetInt32(), view.GetProperty("byteLength").GetInt32());
            using var bitmap = new Bitmap(stream);
            texture(id++, bitmap);
        }

        var world = Matrix4x4.CreateTranslation(-Glass) * Matrix4x4.CreateScale(1 / Radius);
        foreach (var root in data.GetProperty("scenes")[0].GetProperty("nodes").EnumerateArray())
            Visit(root.GetInt32(), world, -1);

        var vertices = new List<SceneVertex>();
        foreach (var (group, parts) in groups)
        {
            var first = vertices.Count;
            foreach (var (primitive, transform) in parts) Add(primitive, transform);
            Batches.Add(new(first, vertices.Count - first, group.Texture, group.Key));
            if (group.Key >= 0)
            {
                ref var key = ref Keys[group.Key];
                float height = key.Height;
                for (int i = first; i < vertices.Count; i++)
                    height = Math.Max(height, Vector3.Dot(vertices[i].Position, Normal));
                key = key with { Height = height };
            }
        }
        if (Keys.Any(k => k.Angle == 0) || !groups.ContainsKey((Screen, -1)) || !groups.ContainsKey((SubScreen, -1)))
            throw new InvalidDataException("Cabinet.glb 缺少左台键轴或屏幕");
        upload(vertices);

        byte[] Chunk(uint kind)
        {
            int length = reader.ReadInt32();
            if (reader.ReadUInt32() != kind) throw new InvalidDataException("Cabinet.glb 数据块类型错误");
            return reader.ReadBytes(length);
        }

        static Vector3 V(JsonElement v) => new(v[0].GetSingle(), v[1].GetSingle(), v[2].GetSingle());

        void Visit(int index, Matrix4x4 parent, int key)
        {
            var node = nodes[index];
            var name = node.TryGetProperty("name", out var label) ? label.GetString() : null;
            var transform = Matrix4x4.Identity;
            if (node.TryGetProperty("scale", out var s)) transform *= Matrix4x4.CreateScale(V(s));
            if (node.TryGetProperty("rotation", out var q)) transform *= Matrix4x4.CreateFromQuaternion(new(V(q), q[3].GetSingle()));
            if (node.TryGetProperty("translation", out var t)) transform *= Matrix4x4.CreateTranslation(V(t));
            transform *= parent;
            if (name is { Length: 5 } && name.StartsWith("P1_K", StringComparison.Ordinal))
            {
                key = name[4] - '1';
                var meta = node.GetProperty("extras");
                Keys[key] = new(transform.Translation, Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, transform)),
                    -MathF.Asin(meta.GetProperty("travelMm").GetSingle() / meta.GetProperty("armMm").GetSingle()));
            }
            if (node.TryGetProperty("mesh", out var mesh))
            {
                foreach (var primitive in meshes[mesh.GetInt32()].GetProperty("primitives").EnumerateArray())
                {
                    var pbr = materials[primitive.GetProperty("material").GetInt32()].GetProperty("pbrMetallicRoughness");
                    var map = pbr.TryGetProperty("baseColorTexture", out var tex) ? tex.GetProperty("index").GetInt32() : Solid;
                    if (name == "P1_Screen") { IdleScreen = map; map = Screen; }
                    if (name == "P1_SubScreen") { IdleSubScreen = map; map = SubScreen; }
                    if (!groups.TryGetValue((map, key), out var parts)) groups[(map, key)] = parts = [];
                    parts.Add((primitive, transform));
                }
            }
            if (node.TryGetProperty("children", out var children))
                foreach (var child in children.EnumerateArray()) Visit(child.GetInt32(), transform, key);
        }

        ReadOnlySpan<T> Read<T>(JsonElement index) where T : unmanaged
        {
            var a = accessors[index.GetInt32()];
            var view = views[a.GetProperty("bufferView").GetInt32()];
            return MemoryMarshal.Cast<byte, T>(binary.AsSpan(view.GetProperty("byteOffset").GetInt32(),
                view.GetProperty("byteLength").GetInt32()))[..a.GetProperty("count").GetInt32()];
        }

        void Add(JsonElement primitive, Matrix4x4 transform)
        {
            var attributes = primitive.GetProperty("attributes");
            var positions = Read<Vector3>(attributes.GetProperty("POSITION"));
            var normals = Read<Vector3>(attributes.GetProperty("NORMAL"));
            var uv = Read<Vector2>(attributes.GetProperty("TEXCOORD_0"));
            var indices = primitive.TryGetProperty("indices", out var idx) ? Read<ushort>(idx) : default;
            var mat = materials[primitive.GetProperty("material").GetInt32()];
            var pbr = mat.GetProperty("pbrMetallicRoughness");
            var color = pbr.TryGetProperty("baseColorFactor", out var factor) ? V(factor) : Vector3.One;
            if (mat.TryGetProperty("emissiveFactor", out var emission)) color += V(emission) * .45f;
            color = Vector3.SquareRoot(color);
            int count = indices.IsEmpty ? positions.Length : indices.Length;
            vertices.EnsureCapacity(vertices.Count + count);
            for (int i = 0; i < count; i++)
            {
                int j = indices.IsEmpty ? i : indices[i];
                vertices.Add(new(Vector3.Transform(positions[j], transform),
                    Vector3.Normalize(Vector3.TransformNormal(normals[j], transform)), color, uv[j]));
            }
        }
    }
}
