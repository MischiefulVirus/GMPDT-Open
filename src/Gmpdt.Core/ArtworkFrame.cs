// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.Threading.Tasks;

namespace PaintClone;

internal sealed record ArtworkPoint(double X, double Y);
/// <summary>Projective destination in canvas-edge coordinates, in source raster corner order.</summary>
internal sealed record ArtworkFrame(ArtworkPoint TopLeft, ArtworkPoint TopRight, ArtworkPoint BottomLeft,
    ArtworkPoint BottomRight, double SourceAspect)
{
    private const double MaxCoordinate = 1 << 24;
    private const double CoordinateEpsilon = 1e-8;

    internal static ArtworkFrame FromBounds(Rectangle bounds) => new(
        new(bounds.Left, bounds.Top), new(bounds.Right, bounds.Top),
        new(bounds.Left, bounds.Bottom), new(bounds.Right, bounds.Bottom), (double)bounds.Width / bounds.Height);

    internal ArtworkFrame Map(Func<double, double, ArtworkPoint> map) => new(
        map(TopLeft.X, TopLeft.Y), map(TopRight.X, TopRight.Y),
        map(BottomLeft.X, BottomLeft.Y), map(BottomRight.X, BottomRight.Y), SourceAspect);

    internal bool IsValid() => TryMatrix(out _);

    internal ArtworkFrame ProjectFrame(ArtworkFrame original, int canvasWidth, int canvasHeight)
    {
        if (!TryMatrix(out var matrix) || 1 + matrix.G <= .001 || 1 + matrix.H <= .001 ||
            1 + matrix.G + matrix.H <= .001) return null;
        var mapped = original.Map((x, y) =>
        {
            double u = x / canvasWidth, v = y / canvasHeight;
            double denominator = 1 + matrix.G * u + matrix.H * v;
            if (denominator <= .001) return null;
            return new ArtworkPoint(TopLeft.X + (matrix.XU * u + matrix.XV * v) / denominator,
                TopLeft.Y + (matrix.YU * u + matrix.YV * v) / denominator);
        });
        return mapped.IsValid() ? mapped : null;
    }

    internal void Render(Bitmap source, Bitmap destination)
    {
        if (!TryMatrix(out var matrix))
            throw new ArgumentException("The artwork frame does not have valid corners.");

        int sw = source.Width, sh = source.Height, width = destination.Width, height = destination.Height;
        var input = Px.Get(source);
        var output = new int[checked(width * height)];
        double minX = Math.Min(Math.Min(TopLeft.X, TopRight.X), Math.Min(BottomLeft.X, BottomRight.X));
        double maxX = Math.Max(Math.Max(TopLeft.X, TopRight.X), Math.Max(BottomLeft.X, BottomRight.X));
        double minY = Math.Min(Math.Min(TopLeft.Y, TopRight.Y), Math.Min(BottomLeft.Y, BottomRight.Y));
        double maxY = Math.Max(Math.Max(TopLeft.Y, TopRight.Y), Math.Max(BottomLeft.Y, BottomRight.Y));
        int left = (int)Math.Clamp(Math.Floor(minX), 0, width);
        int right = (int)Math.Clamp(Math.Ceiling(maxX), 0, width);
        int top = (int)Math.Clamp(Math.Floor(minY), 0, height);
        int bottom = (int)Math.Clamp(Math.Ceiling(maxY), 0, height);

        // Fill the frame without distorting the replacement's aspect before projection.
        double aspect = (double)sw / sh;
        double cropWidth = Math.Min(sw, sh * SourceAspect);
        double cropHeight = Math.Min(sh, sw / SourceAspect);
        if (Math.Abs(aspect - SourceAspect) < CoordinateEpsilon)
        {
            cropWidth = sw;
            cropHeight = sh;
        }
        double offsetX = (sw - cropWidth) * .5, offsetY = (sh - cropHeight) * .5;

        void RenderRow(int y)
        {
            // The inverse homography's first two rows recover source U and V.
            double yy = y + .5 - TopLeft.Y;
            int offset = y * width;
            for (int x = left; x < right; x++)
            {
                double xx = x + .5 - TopLeft.X;
                double r = matrix.YV * xx - matrix.XV * yy;
                double s = matrix.XU * yy - matrix.YU * xx;
                double d = matrix.Determinant - matrix.G * r - matrix.H * s;
                if (Math.Abs(d) < CoordinateEpsilon) continue;
                double u = r / d, v = s / d;
                if (u < 0 || u >= 1 || v < 0 || v >= 1) continue;
                output[offset + x] = Sample(input, sw, sh,
                    offsetX + u * cropWidth - .5, offsetY + v * cropHeight - .5);
            }
        }
        if ((long)(right - left) * (bottom - top) >= 1024 * 1024)
            Parallel.For(top, bottom, RenderRow);
        else
            for (int y = top; y < bottom; y++) RenderRow(y);
        Px.Set(destination, output);
    }

    private readonly record struct ProjectiveMatrix(double XU, double XV, double YU, double YV,
        double G, double H, double Determinant);

    private bool TryMatrix(out ProjectiveMatrix matrix)
    {
        matrix = default;
        if (!InRange(TopLeft) || !InRange(TopRight) || !InRange(BottomLeft) || !InRange(BottomRight) ||
            !double.IsFinite(SourceAspect) || SourceAspect < 1.0 / MaxCoordinate || SourceAspect > MaxCoordinate)
            return false;

        // Reject singular, concave, and crossed quadrilaterals; flips retain valid winding.
        double a = Cross(TopLeft, TopRight, BottomRight), b = Cross(TopRight, BottomRight, BottomLeft);
        double c = Cross(BottomRight, BottomLeft, TopLeft), d = Cross(BottomLeft, TopLeft, TopRight);
        if (Math.Abs(a) < CoordinateEpsilon || Math.Abs(b) < CoordinateEpsilon ||
            Math.Abs(c) < CoordinateEpsilon || Math.Abs(d) < CoordinateEpsilon ||
            Math.Sign(a) != Math.Sign(b) || Math.Sign(a) != Math.Sign(c) || Math.Sign(a) != Math.Sign(d))
            return false;

        double ax = TopRight.X - BottomRight.X, bx = BottomLeft.X - BottomRight.X;
        double ay = TopRight.Y - BottomRight.Y, by = BottomLeft.Y - BottomRight.Y;
        double dx = TopLeft.X - TopRight.X - BottomLeft.X + BottomRight.X;
        double dy = TopLeft.Y - TopRight.Y - BottomLeft.Y + BottomRight.Y;
        double p = ax * by - bx * ay;
        if (Math.Abs(p) < CoordinateEpsilon) return false;
        double g = (dx * by - bx * dy) / p, h = (ax * dy - dx * ay) / p;
        if (1 + g <= CoordinateEpsilon || 1 + h <= CoordinateEpsilon || 1 + g + h <= CoordinateEpsilon)
            return false;

        double xu = (TopRight.X - TopLeft.X) * (1 + g), xv = (BottomLeft.X - TopLeft.X) * (1 + h);
        double yu = (TopRight.Y - TopLeft.Y) * (1 + g), yv = (BottomLeft.Y - TopLeft.Y) * (1 + h);
        double determinant = xu * yv - yu * xv;
        if (Math.Abs(determinant) < CoordinateEpsilon) return false;
        matrix = new(xu, xv, yu, yv, g, h, determinant);
        return true;
    }

    private static bool InRange(ArtworkPoint point) => point != null &&
        Math.Abs(point.X) <= MaxCoordinate && Math.Abs(point.Y) <= MaxCoordinate;
    private static double Cross(ArtworkPoint a, ArtworkPoint b, ArtworkPoint c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    private static int Sample(int[] input, int width, int height, double x, double y)
    {
        x = Math.Clamp(x, 0, width - 1);
        y = Math.Clamp(y, 0, height - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, width - 1), y1 = Math.Min(y0 + 1, height - 1);
        double fx = x - x0, fy = y - y0;
        int p00 = input[y0 * width + x0], p10 = input[y0 * width + x1];
        int p01 = input[y1 * width + x0], p11 = input[y1 * width + x1];
        if (p00 == p10 && p00 == p01 && p00 == p11) return p00;
        // Interpolate in premultiplied space; hidden RGB must not tint the edge.
        double a = (1 - fx) * (1 - fy) * (p00 >>> 24), b = fx * (1 - fy) * (p10 >>> 24);
        double c = (1 - fx) * fy * (p01 >>> 24), d = fx * fy * (p11 >>> 24);
        double alpha = a + b + c + d;
        if (alpha < .5) return 0;
        int Channel(int shift) => (int)Math.Clamp(Math.Round(
            (((p00 >> shift) & 255) * a + ((p10 >> shift) & 255) * b +
            ((p01 >> shift) & 255) * c + ((p11 >> shift) & 255) * d) / alpha), 0, 255);
        return ((int)Math.Round(alpha) << 24) | (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }
}
