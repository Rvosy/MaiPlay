using System.Numerics;
using Avalonia;

namespace MaiPlay.Rendering;

public enum ViewLayout { Flat, FirstPerson, ThirdPerson, Dual }
public enum HeadFollow { Fixed, Stable, Full }

public sealed class CameraSettings
{
    internal const float DefaultEyeDistance = 2.02f;
    public float EyeDistance { get; set; } = DefaultEyeDistance;
    public CameraSettings() => Reset();
    public float Yaw { get; set; }
    public float Pitch { get; set; }
    public float Distance { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public double InsetWidth { get; set; } = .28;
    public double InsetX { get; set; }
    public double InsetY { get; set; }
    public HeadFollow Follow { get; set; } = HeadFollow.Stable;
    public bool Portrait { get; set; } = true;
    public bool HideCabinet { get; set; }

    internal double SidebarWidth { get; set; }
    internal Vector3 Target => new(X, Y, Z);
    internal Vector3 Direction => new(MathF.Sin(Yaw) * MathF.Cos(Pitch), MathF.Sin(Pitch), MathF.Cos(Yaw) * MathF.Cos(Pitch));

    internal void Pan(Avalonia.Vector delta, double viewportHeight)
    {
        var right = new Vector3(MathF.Cos(Yaw), 0, -MathF.Sin(Yaw));
        var up = Vector3.Cross(Direction, right);
        var shift = ((float)delta.Y * up - (float)delta.X * right) * (2 * Distance * MathF.Tan(OrbitFov / 2) / (float)viewportHeight);
        X += shift.X;
        Y += shift.Y;
        Z += shift.Z;
    }

    internal void Reset(float yaw = -1.06f, float pitch = .24f, float distance = 9f) =>
        (Yaw, Pitch, Distance, X, Y, Z) = (yaw, pitch, distance, 0, .27f, 1.08f);

    internal Rect Inset(Size size)
    {
        const double margin = 10;
        var width = Math.Min(Math.Clamp(InsetWidth, .2, .56) * size.Width, size.Height * .68);
        var height = width * .64;
        return new Rect(margin + Math.Clamp(InsetX, 0, 1) * (size.Width - width - 2 * margin),
            margin + Math.Clamp(InsetY, 0, 1) * (size.Height - height - 2 * margin), width, height);
    }

    internal const float OrbitFov = 18 * MathF.PI / 180;

    internal Matrix4x4 Projection(bool first, float aspect, PlayerPose pose, bool portrait, float shift)
    {
        var fov = OrbitFov;
        Vector3 eye = Target + Distance * Direction, center = Target;
        if (first)
        {
            // 以眼位为参考，稳定模式只跟随少量身体位移，视野仍对准整个按键圈。
            var follow = Follow switch { HeadFollow.Fixed => 0f, HeadFollow.Full => 1f, _ => .22f };
            var head = pose.Chest + Vector3.Transform(new Vector3(0, 102 * PlayerMotion.Unit, 0), pose.Torso)
                + Vector3.UnitZ * pose.HeadRetraction;
            eye = Vector3.Lerp(new(0, .88f, 2.5f), head, follow) * (EyeDistance / 2.5f);
            center = Vector3.Zero;
            // 竖幅以按键圈横向占满约九成为准，横幅优先保证上下按键完整。
            float span = Math.Min(1, aspect * (1 - shift) / (portrait ? .95f : 1));
            fov = 2 * MathF.Atan(MathF.Tan(40 * MathF.PI / 180) / span);
        }
        // 肩后近景以面板竖轴为取景参考，拉远后恢复世界竖直。
        float align = first ? 0 : Math.Clamp((16 - Distance) / 7, 0, 1) * .52f
            * Math.Clamp((1.3f - Pitch) / .5f, 0, 1);
        var up = Vector3.Lerp(Vector3.UnitY, Vector3.TransformNormal(Vector3.UnitY, CabinetAsset.Panel), align);
        return Matrix4x4.CreateLookAt(eye, center, up)
            * Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, .04f, 100)
            * Matrix4x4.CreateTranslation(shift, 0, 0);
    }
}
