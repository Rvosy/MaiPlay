using System.Numerics;
using Avalonia;
using MaiPlay.Core;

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
    public bool InsetPortrait { get; set; }
    public double PortraitInsetHeight { get; set; } = .6;
    public double InsetX { get; set; }
    public double InsetY { get; set; }
    public HeadFollow Follow { get; set; } = HeadFollow.Stable;
    public bool Gloves { get; set; } = true;
    public bool AdjustGloves { get; set; } = true;
    public bool Portrait { get; set; } = true;
    public bool HideCabinet { get; set; }

    internal double SidebarWidth { get; set; }
    internal Vector3 Target => new(X, Y, Z);
    internal Vector3 Direction => new(MathF.Sin(Yaw) * MathF.Cos(Pitch), MathF.Sin(Pitch), MathF.Cos(Yaw) * MathF.Cos(Pitch));

    internal void Pan(Avalonia.Vector delta, Size viewport, bool portrait)
    {
        var right = new Vector3(MathF.Cos(Yaw), 0, -MathF.Sin(Yaw));
        var up = Vector3.Cross(Direction, right);
        var fov = OrbitVerticalFov((float)(viewport.Width / viewport.Height), portrait);
        var shift = ((float)delta.Y * up - (float)delta.X * right) * (2 * Distance * MathF.Tan(fov / 2) / (float)viewport.Height);
        X += shift.X;
        Y += shift.Y;
        Z += shift.Z;
    }

    internal void Reset(float yaw = -1.06f, float pitch = .24f, float distance = 9f) =>
        (Yaw, Pitch, Distance, X, Y, Z) = (yaw, pitch, distance, 0, .27f, 1.08f);

    private const double InsetMargin = 10;
    private const double PortraitAspect = 9d / 16;
    private const double LandscapeHeightRatio = .64;

    internal Rect Inset(Size size)
    {
        double width, height;
        if (InsetPortrait)
        {
            var available = Math.Min(size.Height - 2 * InsetMargin, (size.Width - 2 * InsetMargin) / PortraitAspect);
            height = Math.Min(Math.Clamp(PortraitInsetHeight, .3, 1) * size.Height, Math.Max(0, available));
            width = height * PortraitAspect;
        }
        else
        {
            width = Math.Min(Math.Clamp(InsetWidth, .2, .56) * size.Width, size.Height * .68);
            height = width * LandscapeHeightRatio;
        }
        return new Rect(InsetMargin + Math.Clamp(InsetX, 0, 1) * (size.Width - width - 2 * InsetMargin),
            InsetMargin + Math.Clamp(InsetY, 0, 1) * (size.Height - height - 2 * InsetMargin), width, height);
    }

    internal void ResizeInset(Size size, Rect rect, Avalonia.Vector delta)
    {
        if (InsetPortrait)
        {
            // 沿右下角的对角线缩放，横向和纵向拖动都生效。
            var change = (delta.X * PortraitAspect + delta.Y) / (1 + PortraitAspect * PortraitAspect);
            PortraitInsetHeight = Math.Clamp((rect.Height + change) / size.Height, .3, 1);
        }
        else InsetWidth = Math.Clamp((rect.Width + delta.X) / size.Width, .2, .56);

        // 保持左上角不动，碰到画面边缘时才移动小窗。
        var resized = Inset(size);
        MoveInset(size, resized, rect.TopLeft - resized.TopLeft);
    }

    internal void MoveInset(Size size, Rect rect, Avalonia.Vector delta)
    {
        InsetX = Math.Clamp(InsetX + delta.X / Math.Max(1, size.Width - rect.Width - 2 * InsetMargin), 0, 1);
        InsetY = Math.Clamp(InsetY + delta.Y / Math.Max(1, size.Height - rect.Height - 2 * InsetMargin), 0, 1);
    }

    internal const float OrbitFov = 18 * MathF.PI / 180;

    // 小窗横竖切换时保留横向视野，竖屏向上下扩展。平移和渲染共用同一视角。
    private static float OrbitVerticalFov(float aspect, bool portrait) => portrait
        ? 2 * MathF.Atan(MathF.Tan(OrbitFov / 2) / ((float)LandscapeHeightRatio * aspect))
        : OrbitFov;

    internal Matrix4x4 Projection(bool first, float aspect, PlayerPose pose, bool portrait, float shift)
    {
        float fov;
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
        else fov = OrbitVerticalFov(aspect, portrait);
        // 肩后近景以面板竖轴为取景参考，拉远后恢复世界竖直。
        float align = first ? 0 : Math.Clamp((16 - Distance) / 7, 0, 1) * .52f
            * Math.Clamp((1.3f - Pitch) / .5f, 0, 1);
        var up = Vector3.Lerp(Vector3.UnitY, Vector3.TransformNormal(Vector3.UnitY, CabinetAsset.Panel), align);
        return Matrix4x4.CreateLookAt(eye, center, up)
            * Matrix4x4.CreatePerspectiveFieldOfView(fov, aspect, .04f, 100)
            * Matrix4x4.CreateTranslation(shift, 0, 0);
    }
}
