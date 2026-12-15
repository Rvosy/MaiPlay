using System.Numerics;

namespace MaiPlay.Rendering;

// 关节角用弧度，长度用场景单位。指根可侧摆，后两节沿同一平面联动。
// 角度和各节比例用于手模，非人体测量值。
internal readonly record struct FingerChain(Vector3 Base, Vector3 First, Vector3 Second, Vector3 Tip)
{
    // 逐节混合方向，避免从收拢过渡到对掌时指骨缩短。
    internal FingerChain Blend(FingerChain target, float weight)
    {
        if (weight >= 1) return target;
        Vector3 Bone(Vector3 from, Vector3 to) =>
            from.Length() * Vector3.Normalize(Vector3.Lerp(from, to, weight));
        var root = Vector3.Lerp(Base, target.Base, weight);
        var first = root + Bone(First - Base, target.First - target.Base);
        var second = first + Bone(Second - First, target.Second - target.First);
        return new(root, first, second, second + Bone(Tip - Second, target.Tip - target.Second));
    }

    public static FingerChain Solve(Vector3 root, Vector3 forward, Vector3 lateral, Vector3 normal,
        Vector3 target, float length, float minYaw, float maxYaw, bool thumb = false)
    {
        var aim = target - root;
        var yaw = Math.Clamp(MathF.Atan2(Vector3.Dot(aim, lateral), Vector3.Dot(aim, forward)), minYaw, maxYaw);
        var along = MathF.Cos(yaw) * forward + MathF.Sin(yaw) * lateral;
        var horizontal = Vector3.Dot(aim, along);
        var vertical = -Vector3.Dot(aim, normal);
        var distance2 = (horizontal * horizontal + vertical * vertical) / (length * length);

        // 固定三节长度，以末节与中节的屈曲比例将反解降为一维。够不到时停在伸展极限。
        var a = thumb ? .43f : .48f;
        var b = thumb ? .32f : .30f;
        var c = 1 - a - b;
        var coupling = thumb ? .82f : 2f / 3;
        var low = 0f;
        var high = thumb ? 1.35f : 1.70f;
        for (var i = 0; i < 11; i++)
        {
            var angle = .5f * (low + high);
            var reach2 = a*a + b*b + c*c + 2 * (a*b * MathF.Cos(angle) +
                b*c * MathF.Cos(coupling * angle) + a*c * MathF.Cos((1 + coupling) * angle));
            if (reach2 > distance2) low = angle;
            else high = angle;
        }
        var bend = low;
        var distal = bend * (1 + coupling);
        var offset = MathF.Atan2(b * MathF.Sin(bend) + c * MathF.Sin(distal),
            a + b * MathF.Cos(bend) + c * MathF.Cos(distal));
        var pitch = Math.Clamp(MathF.Atan2(vertical, horizontal) - offset, thumb ? -.85f : -.49f, 1.38f);
        Vector3 Bone(float angle) => length * (MathF.Cos(angle) * along - MathF.Sin(angle) * normal);
        var first = root + a * Bone(pitch);
        var second = first + b * Bone(pitch + bend);
        return new(root, first, second, second + c * Bone(pitch + distal));
    }
}
