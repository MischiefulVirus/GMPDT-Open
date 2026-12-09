// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Numerics;

namespace PaintClone;

internal enum PerspectiveScenePrimitive { Box, Plane }

internal sealed record PerspectiveSceneCamera(float Yaw = 25, float Pitch = -20, float Roll = 0,
    float Distance = 4.5f, float FieldOfView = 52, float FrameX = .5f, float FrameY = .5f)
{
    internal bool IsValid => SceneLimits.Angles(Yaw, Pitch, Roll)
        && SceneLimits.In(Distance, 1, 28) && SceneLimits.In(FieldOfView, 20, 100)
        && SceneLimits.In(FrameX, -2, 3) && SceneLimits.In(FrameY, -2, 3);
}

internal sealed record PerspectiveSceneObject(PerspectiveScenePrimitive Kind, float X = 0, float Y = 0, float Z = 0,
    float Width = 1, float Height = 1, float Depth = 1, float Yaw = 0, float Pitch = 0, float Roll = 0)
{
    internal bool IsValid => Enum.IsDefined(Kind) && SceneLimits.Angles(Yaw, Pitch, Roll)
        && SceneLimits.In(X, -12, 12) && SceneLimits.In(Y, -12, 12) && SceneLimits.In(Z, -12, 12)
        && SceneLimits.In(Width, .1f, 8) && SceneLimits.In(Height, .1f, 8) && SceneLimits.In(Depth, .1f, 8);
}

internal sealed record PerspectiveScene(PerspectiveSceneCamera Camera, PerspectiveSceneObject[] Objects)
{
    internal const int MaximumObjects = 16;
    private const float NearPlane = .25f;
    internal static PerspectiveScene Default() => new(new(), new[] { new PerspectiveSceneObject(PerspectiveScenePrimitive.Box) });

    internal bool IsValid()
    {
        if (Camera?.IsValid != true || Objects is not { Length: >= 1 and <= MaximumObjects }) return false;
        foreach (var item in Objects)
            if (item?.IsValid != true) return false;
        return true;
    }

    internal ProjectedSceneObject[] Project(int width, int height)
    {
        if (width <= 0 || height <= 0 || !IsValid()) return Array.Empty<ProjectedSceneObject>();
        float focal = Math.Min(width, height) / (2 * MathF.Tan(SceneLimits.Radians(Camera.FieldOfView) / 2));
        var frame = new PointF(width * Camera.FrameX, height * Camera.FrameY);
        var viewRotation = SceneLimits.Rotation(Camera.Yaw, Camera.Pitch, Camera.Roll);
        var projected = new ProjectedSceneObject[Objects.Length];
        for (int index = 0; index < Objects.Length; index++)
        {
            var item = Objects[index];
            bool plane = item.Kind == PerspectiveScenePrimitive.Plane;
            var rotation = SceneLimits.Rotation(item.Yaw, item.Pitch, item.Roll);
            var worldOffset = new Vector3(item.X, item.Y, item.Z);
            var center = ViewPoint(worldOffset);
            var vertices = new Vector3[plane ? 4 : 8];
            for (int i = 0; i < vertices.Length; i++)
            {
                var local = new Vector3((i & 1) == 0 ? -item.Width / 2 : item.Width / 2,
                    (i & 2) == 0 ? -item.Height / 2 : item.Height / 2,
                    plane ? 0 : (i & 4) == 0 ? -item.Depth / 2 : item.Depth / 2);
                vertices[i] = ViewPoint(Vector3.Transform(local, rotation) + worldOffset);
            }

            var edges = new List<ProjectedSceneEdge>(plane ? 4 : 12);
            var definitions = plane ? PlaneEdges : PerspectiveBoxProjection.Edges;
            foreach (var edge in definitions)
            {
                var a = vertices[edge.A];
                var b = vertices[edge.B];
                if (a.Z < NearPlane && b.Z < NearPlane) continue;
                if (a.Z < NearPlane) a = Clip(a, b);
                if (b.Z < NearPlane) b = Clip(b, a);
                edges.Add(new ProjectedSceneEdge(Flatten(a), Flatten(b), edge.Axis));
            }

            var axes = plane ? new[] { Axis(Vector3.UnitX), Axis(Vector3.UnitY) }
                : new[] { Axis(Vector3.UnitX), Axis(Vector3.UnitY), Axis(Vector3.UnitZ) };
            projected[index] = new ProjectedSceneObject(center.Z >= NearPlane ? Flatten(center) : null, edges.ToArray(), axes);

            PerspectiveBoxAxis Axis(Vector3 basis)
            {
                var direction = Vector3.Transform(Vector3.Transform(basis, rotation), viewRotation);
                // Every parallel direction in the scene converges on the same shared camera frame.
                return new PerspectiveBoxAxis(frame, direction.X, -direction.Y, direction.Z, focal);
            }
        }
        return projected;

        Vector3 ViewPoint(Vector3 world)
        {
            var result = Vector3.Transform(world, viewRotation);
            result.Z += Camera.Distance;
            return result;
        }

        PointF Flatten(Vector3 p) => new(frame.X + focal * p.X / p.Z, frame.Y - focal * p.Y / p.Z);

        static Vector3 Clip(Vector3 behind, Vector3 ahead)
        {
            var intersection = Vector3.Lerp(behind, ahead, (NearPlane - behind.Z) / (ahead.Z - behind.Z));
            intersection.Z = NearPlane;
            return intersection;
        }
    }

    private static readonly (int A, int B, int Axis)[] PlaneEdges = [(0, 1, 0), (2, 3, 0), (0, 2, 1), (1, 3, 1)];
}

internal readonly record struct ProjectedSceneEdge(PointF A, PointF B, int Axis);

internal sealed record ProjectedSceneObject(PointF? Center, ProjectedSceneEdge[] Edges, PerspectiveBoxAxis[] Axes)
{
    internal double DistanceSquared(PointF p)
    {
        double best = Center is { } center ? Distance(p, center.X, center.Y) : double.PositiveInfinity;
        foreach (var edge in Edges)
        {
            double dx = edge.B.X - edge.A.X, dy = edge.B.Y - edge.A.Y;
            double length = dx * dx + dy * dy;
            double t = length <= .0001 ? 0 : Math.Clamp(((p.X - edge.A.X) * dx + (p.Y - edge.A.Y) * dy) / length, 0, 1);
            best = Math.Min(best, Distance(p, edge.A.X + t * dx, edge.A.Y + t * dy));
        }
        return best;
    }

    private static double Distance(PointF p, double x, double y) => (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y);
}

internal static class SceneLimits
{
    internal static bool In(float value, float min, float max) => float.IsFinite(value) && value >= min && value <= max;
    internal static bool Angles(float yaw, float pitch, float roll) => In(yaw, -180, 180) && In(pitch, -180, 180) && In(roll, -180, 180);
    internal static float Radians(float value) => value * MathF.PI / 180;
    internal static Quaternion Rotation(float yaw, float pitch, float roll) =>
        Quaternion.CreateFromYawPitchRoll(Radians(yaw), Radians(pitch), Radians(roll));
}
