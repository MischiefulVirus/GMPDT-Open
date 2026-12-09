// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Drawing;
using System.Numerics;

namespace PaintClone;

/// <summary>An editor-only wireframe camera model. Distances are in unit-box space; focal length is in canvas pixels.</summary>
internal readonly record struct PerspectiveBoxGuide(PointF Center, float Yaw, float Pitch, float Roll,
    float Depth, float Distance, float Scale, float FieldOfView)
{
    internal static PerspectiveBoxGuide Default(PointF center, int width, int height) =>
        new(center, 32, -19, 0, 100, 4, Math.Max(16, Math.Min(width, height) * .34f), 48);

    internal PerspectiveBoxProjection Project()
    {
        float distance = Finite(Distance, 2.5f, 12, 4);
        float depth = Finite(Depth, 10, 200, 100) / 100f;
        float fov = Finite(FieldOfView, 20, 100, 48);
        float size = Finite(Scale, 1, 16384, 100);
        var center = new PointF(Finite(Center.X, -32768, 65536, 0), Finite(Center.Y, -32768, 65536, 0));
        float focal = size / (2 * MathF.Tan(fov * MathF.PI / 360));
        var rotation = Quaternion.CreateFromYawPitchRoll(Radians(Yaw), Radians(Pitch), Radians(Roll));
        var vertices = new PointF[8];
        for (int i = 0; i < vertices.Length; ++i)
        {
            var vertex = Vector3.Transform(new Vector3(
                (i & 1) == 0 ? -.5f : .5f,
                (i & 2) == 0 ? -.5f : .5f,
                (i & 4) == 0 ? -.5f * depth : .5f * depth), rotation);
            // Even the closest camera position is outside the circumscribed sphere at maximum depth.
            float z = distance + vertex.Z;
            vertices[i] = new PointF(center.X + focal * vertex.X / z, center.Y - focal * vertex.Y / z);
        }

        var axes = new PerspectiveBoxAxis[3];
        axes[0] = Axis(Vector3.UnitX);
        axes[1] = Axis(Vector3.UnitY);
        axes[2] = Axis(Vector3.UnitZ);
        return new PerspectiveBoxProjection(center, vertices, axes);

        PerspectiveBoxAxis Axis(Vector3 basis)
        {
            var rotated = Vector3.Transform(basis, rotation);
            return new PerspectiveBoxAxis(center, rotated.X, -rotated.Y, rotated.Z, focal);
        }
    }

    private static float Radians(float degrees) => Finite(degrees, -180, 180, 0) * MathF.PI / 180;
    private static float Finite(float value, float min, float max, float fallback) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}

/// <summary>A homogeneous vanishing direction avoids overflowing at nearly parallel views.</summary>
internal readonly record struct PerspectiveBoxAxis(PointF Center, float X, float Y, float Z, float Focal)
{
    internal Vector2 DirectionAt(PointF origin)
    {
        // Direction from the origin to the VP, up to a constant factor. When Z=0 this
        // reduces to a parallel direction; no division by a small value is required.
        var direction = new Vector2(Focal * X + (Center.X - origin.X) * Z,
            Focal * Y + (Center.Y - origin.Y) * Z);
        return direction.LengthSquared() > 1e-6f ? Vector2.Normalize(direction) : Vector2.Zero;
    }

    internal PointF? VanishingPoint => MathF.Abs(Z) < .0001f
        ? null : new PointF(Center.X + Focal * X / Z, Center.Y + Focal * Y / Z);
}

internal sealed class PerspectiveBoxProjection(PointF center, PointF[] vertices, PerspectiveBoxAxis[] axes)
{
    internal PointF Center { get; } = center;
    internal PointF[] Vertices { get; } = vertices;
    internal PerspectiveBoxAxis[] Axes { get; } = axes;

    // Bits 1, 2, 4 indicate the varying spatial dimension, respectively.
    internal static readonly (int A, int B, int Axis)[] Edges =
    [
        (0,1,0), (2,3,0), (4,5,0), (6,7,0),
        (0,2,1), (1,3,1), (4,6,1), (5,7,1),
        (0,4,2), (1,5,2), (2,6,2), (3,7,2),
    ];

    internal bool IsNear(PointF point, double maximum)
    {
        if (DistanceSquared(point, Center) <= maximum * maximum) return true;
        foreach (var edge in Edges)
        {
            var a = Vertices[edge.A];
            var b = Vertices[edge.B];
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double length = dx * dx + dy * dy;
            if (length < .01) continue;
            double progress = Math.Clamp(((point.X - a.X) * dx + (point.Y - a.Y) * dy) / length, 0, 1);
            double gapX = a.X + progress * dx - point.X, gapY = a.Y + progress * dy - point.Y;
            if (gapX * gapX + gapY * gapY <= maximum * maximum) return true;
        }
        return false;
    }

    private static double DistanceSquared(PointF a, PointF b) =>
        (a.X - b.X) * (double)(a.X - b.X) + (a.Y - b.Y) * (double)(a.Y - b.Y);
}
