using System;

namespace PaintClone
{
    public static partial class Fx
    {
        private static int[] WarpChannels(int[] source, int w, int h, double distance, double period, int mode, int seed)
        {
            if (distance == 0) return (int[])source.Clone();
            double f = Math.Tau / period;
            return PerPixel(source, w, h, (x, y, i) =>
            {
                var edge = mode == 2 ? Sobel(source, w, h, x, y) : (0, 0);
                double Offset(int channel, bool vertical)
                {
                    if (mode == 1)
                        return distance * (2 * SmoothNoise(seed + channel * 117 + (vertical ? 1131 : 0), x / period, y / period) - 1);
                    if (mode == 2) return distance * Math.Clamp((vertical ? edge.Item1 : -edge.Item2) / 65, -1, 1)
                        * (channel - 1);
                    return (vertical ? .46 : 1) * distance * Math.Sin(f * (vertical ? x + .35 * y : y + .27 * x) + channel * 2.05);
                }

                int r = SamplePixel(source, w, h, x + Offset(0, false), y + Offset(0, true), true);
                int g = SamplePixel(source, w, h, x + Offset(1, false), y + Offset(1, true), true);
                int b = SamplePixel(source, w, h, x + Offset(2, false), y + Offset(2, true), true);
                return (source[i] & AM) | (r & 0xFF0000) | (g & 0xFF00) | (b & 255);
            });
        }

        private static int[] Contaminate(int[] source, int w, int h, double[] p)
        {
            double frequency = Math.Tau / p[1], offset = p[0];
            return PerPixel(source, w, h, (x, y, i) =>
            {
                double wave = Math.Sin(y * frequency + .28 * x * frequency);
                double cross = Math.Cos(x * frequency - .34 * y * frequency);
                int fromR = SamplePixel(source, w, h, x + offset * wave, y - offset * .38 * cross, true);
                int fromG = SamplePixel(source, w, h, x - offset * .65 * cross, y + offset * .62 * wave, true);
                int fromB = SamplePixel(source, w, h, x - offset * wave, y + offset * .54 * cross, true);
                double Mix(int ix)
                {
                    double sum = 0;
                    // A negative matrix entry uses the inverted channel, weighted by its magnitude.
                    sum += (p[ix] < 0 ? 255 - R(fromR) : R(fromR)) * Math.Abs(p[ix]);
                    sum += (p[ix + 1] < 0 ? 255 - G(fromG) : G(fromG)) * Math.Abs(p[ix + 1]);
                    return (sum + (p[ix + 2] < 0 ? 255 - B(fromB) : B(fromB)) * Math.Abs(p[ix + 2])) / 100;
                }
                return Pk(A(source[i]), Mix(2), Mix(5), Mix(8));
            });
        }

        private static int[] Interfere(int[] s, int w, int h, double period, double ratio, double degrees,
            double intensity, int mode, bool scan, int seed)
        {
            double f = Math.Tau / period, angle = degrees * Math.PI / 180;
            double ca = Math.Cos(angle), sa = Math.Sin(angle), amount = intensity / 100;
            var phase = new double[h];
            for (int y = 0; y < h; y++) phase[y] = scan
                ? (1.5 * SignedNoise(seed, y, 0) + 2 * Math.Sin(y * ratio * f * .31))
                : Chance(seed, 0, 0) * Math.Tau;
            return PerPixel(s, w, h, (x, y, i) =>
            {
                double a = f * (x * ca + y * sa) + phase[y];
                double b = f * (x * (ca - .095) + y * (sa + .013)) * ratio;
                double carrier = (Math.Sin(a) + Math.Sin(b)) / 2;
                int c = s[i];
                if (mode == 2) return SamplePixel(s, w, h, x + period * amount * carrier, y + period * amount * Math.Sin(a - b) * .25, true);
                if (mode == 1)
                {
                    double change = carrier * amount * 135;
                    return Pk(A(c), R(c) + change, G(c) + change, B(c) + change);
                }
                double interference = 118 * amount;
                return Pk(A(c), R(c) + interference * carrier, G(c) + interference * (Math.Sin(a + 2) + Math.Sin(b - .25)) / 2,
                    B(c) + interference * (Math.Sin(a + 4) + Math.Sin(b + 1.35)) / 2);
            });
        }

        private static int[] Bayer(int[] source, int w, int h, int levels, int size, double scale,
            double angle, int mode, double amount)
        {
            var matrix = new int[size * size];
            for (int n = 1; n < size; n *= 2)
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                int old = matrix[y * size + x] * 4;
                matrix[y * size + x] = old;
                matrix[y * size + x + n] = old + 2;
                matrix[(y + n) * size + x] = old + 3;
                matrix[(y + n) * size + x + n] = old + 1;
            }
            double radians = angle * Math.PI / 180, ca = Math.Cos(radians), sa = Math.Sin(radians);
            double step = 255.0 / (levels - 1);
            return PerPixel(source, w, h, (x, y, i) =>
            {
                int xx = (int)Math.Floor((x * ca - y * sa) / scale);
                int yy = (int)Math.Floor((x * sa + y * ca) / scale);
                int c = source[i];
                double Value(double v, int index) => step * Math.Floor(v / step + (matrix[index] + .5) / matrix.Length);
                int Index(int a, int b) => Wrap(b, size) * size + Wrap(a, size);
                int result;
                if (mode == 0)
                {
                    double yValue = Value(StudioY(c), Index(xx, yy));
                    result = Pk(A(c), yValue, yValue, yValue);
                }
                else
                    result = Pk(A(c), Value(R(c), Index(xx, yy)), Value(G(c), Index(xx + size / 2, yy + 1)),
                        Value(B(c), Index(xx + 1, yy + size / 2)));
                return MixPixel(c, result, amount);
            });
        }

        private static int[] DistressCrt(int[] source, int w, int h, double distance, double period, double amount, int seed)
        {
            if (amount == 0) return (int[])source.Clone();
            return PerPixel(source, w, h, (x, y, i) =>
            {
                double pull = distance * (.85 * Math.Sin(y * Math.Tau / period) + .3 * SignedNoise(seed, y / 4, 0));
                int baseX = Wrap(x + (int)Math.Round(pull), w);
                int off = (int)(distance * .3);
                int left = source[y * w + Wrap(baseX - off, w)];
                int middle = source[y * w + baseX];
                int right = source[y * w + Wrap(baseX + off, w)];
                double band = (y & 1) == 0 ? .99 : .73;
                double grain = 32 * SignedNoise(seed, x, y);
                int ghost = Pk(A(middle), (R(left) + grain) * band, (G(middle) + grain) * band, (B(right) + grain) * band);
                return MixPixel(source[i], ghost, amount);
            });
        }

        private static int[] SelfDisplace(int[] source, int w, int h, double amount, double period, int mode, int seed)
        {
            if (amount == 0) return (int[])source.Clone();
            double f = Math.Tau / period;
            return PerPixel(source, w, h, (x, y, i) =>
            {
                int c = source[i];
                double dx, dy;
                if (mode == 1)
                {
                    dx = 2 * SmoothNoise(seed, x / period, y / period) - 1;
                    dy = 2 * SmoothNoise(seed + 7919, x / period, y / period) - 1;
                }
                else if (mode == 2)
                {
                    dx = Math.Sin(y * f);
                    dy = Math.Cos(x * f);
                }
                else if (mode == 3)
                {
                    var edge = Sobel(source, w, h, x, y);
                    dx = Math.Clamp(edge.X / 120, -1, 1);
                    dy = Math.Clamp(edge.Y / 120, -1, 1);
                }
                else { dx = (R(c) - 127.5) / 127.5; dy = (B(c) - 127.5) / 127.5; }
                return SamplePixel(source, w, h, x + amount * dx, y + amount * dy, true);
            });
        }

        private static int[] Flow(int[] source, int w, int h, double distance, int steps, int mode, double low)
        {
            if (distance == 0) return (int[])source.Clone();
            int cell = Math.Max(1, (int)Math.Ceiling(Math.Max(w, h) / 1400.0));
            int cols = (w + cell - 1) / cell, rows = (h + cell - 1) / cell;
            var vectors = new (float X, float Y)[cols * rows];
            double stride = distance / steps;
            RenderRows(cols, rows, (start, end) =>
            {
                for (int y = start; y < end; y++)
                for (int x = 0; x < cols; x++)
                {
                    var g = Sobel(source, w, h, x * cell, y * cell);
                    double len = Math.Sqrt(g.X * g.X + g.Y * g.Y);
                    if (len < low || len < .001) continue;
                    double f = Math.Min(1, len / 60) * stride / len;
                    vectors[y * cols + x] = mode switch
                    {
                        0 => ((float)(f * g.X), (float)(f * g.Y)),
                        1 => ((float)(-f * g.Y), (float)(f * g.X)),
                        _ => ((float)(-f * g.X), (float)(-f * g.Y))
                    };
                }
            });
            return PerPixel(source, w, h, (x, y, i) =>
            {
                double px = x, py = y;
                for (int step = 0; step < steps; step++)
                {
                    var g = vectors[Cp((int)Math.Round(py / cell), rows) * cols + Cp((int)Math.Round(px / cell), cols)];
                    if (g == (0, 0)) break;
                    px += g.X;
                    py += g.Y;
                }
                return SamplePixel(source, w, h, px, py, true);
            });
        }

        private static int[] QuantizedContours(int[] source, int w, int h, int levels, double power,
            double period, int mode, int seed)
        {
            double step = 255.0 / (levels - 1);
            return PerPixel(source, w, h, (x, y, i) =>
            {
                int c = source[i];
                double Quant(double value, int channel)
                {
                    double wave = mode switch
                    {
                        1 => Math.Sin((x + y * .72) * Math.Tau / period + channel * 1.9),
                        2 => Math.Sin(StudioY(c) / 120 * Math.PI + y * Math.Tau / period + channel * 1.85),
                        _ => 2 * SmoothNoise(seed + channel * 131, x / period, y / period) - 1
                    };
                    return Math.Round((value + power * wave) / step) * step;
                }
                return Pk(A(c), Quant(R(c), 0), Quant(G(c), 1), Quant(B(c), 2));
            });
        }

        private readonly record struct FractureCell(double X, double Y, double ShiftX, double ShiftY, double Cos, double Sin, double Tint);

        private static int[] Fracture(int[] source, int w, int h, int cell, double distance, double rotation, int seam, int seed)
        {
            int columns = (w + cell - 1) / cell + 2, rows = (h + cell - 1) / cell + 2;
            var centers = new FractureCell[columns * rows];
            for (int y = 0; y < rows; y++)
            for (int x = 0; x < columns; x++)
            {
                int i = y * columns + x;
                double angle = rotation * Math.PI / 180 * SignedNoise(seed, x, y, 4);
                centers[i] = new FractureCell((x - .5 + .37 * SignedNoise(seed, x, y)) * cell,
                    (y - .5 + .37 * SignedNoise(seed, x, y, 1)) * cell, distance * SignedNoise(seed, x, y, 2),
                    distance * SignedNoise(seed, x, y, 3), Math.Cos(angle), Math.Sin(angle), .9 + .2 * Chance(seed, x, y, 5));
            }
            return PerPixel(source, w, h, (x, y, i) =>
            {
                int col = x / cell, row = y / cell;
                FractureCell closest = default;
                double first = double.MaxValue, next = double.MaxValue;
                for (int dy = 0; dy < 3; dy++)
                for (int dx = 0; dx < 3; dx++)
                {
                    var center = centers[(row + dy) * columns + col + dx];
                    double a = center.X - x, b = center.Y - y, d = a * a + b * b;
                    if (d < first) { next = first; first = d; closest = center; }
                    else if (d < next) next = d;
                }
                double lx = x - closest.X, ly = y - closest.Y;
                int c = SamplePixel(source, w, h, closest.X + closest.Cos * lx - closest.Sin * ly + closest.ShiftX,
                    closest.Y + closest.Sin * lx + closest.Cos * ly + closest.ShiftY, true);
                double shade = seam == 0 ? closest.Tint : closest.Tint *
                    (.25 + .75 * Math.Min(1, (Math.Sqrt(next) - Math.Sqrt(first)) / seam));
                return Pk(A(c), R(c) * shade, G(c) * shade, B(c) * shade);
            });
        }

        private static int[] FoldCoordinates(int[] source, int w, int h, double period, double angle,
            double variation, int mode, int signal)
        {
            double r = angle * Math.PI / 180, ca = Math.Cos(r), sa = Math.Sin(r), cx = (w - 1) / 2.0, cy = (h - 1) / 2.0;
            return PerPixel(source, w, h, (x, y, i) =>
            {
                double u = (x - cx) * ca + (y - cy) * sa, v = -(x - cx) * sa + (y - cy) * ca;
                double field = signal == 0 ? Math.Sin(v * Math.Tau / (3 * period)) : 2 * StudioY(source[i]) / 255 - 1;
                double pitch = Math.Max(1, period * (1 + variation / 100 * field));
                double Fold(double coord)
                {
                    if (mode != 1) return Wrap(coord + pitch / 2, pitch) - pitch / 2;
                    double p = Wrap(coord + pitch / 2, 2 * pitch);
                    return (p < pitch ? p : 2 * pitch - p) - pitch / 2;
                }
                u = Fold(u);
                if (mode != 0) v = Fold(v);
                return SamplePixel(source, w, h, cx + u * ca - v * sa, cy + u * sa + v * ca, true);
            });
        }

        private static int[] EdgeEcho(int[] source, int w, int h, double offset, double angle,
            double threshold, double amount, int mode)
        {
            if (amount == 0) return (int[])source.Clone();
            double direction = angle * Math.PI / 180, vx = Math.Cos(direction), vy = Math.Sin(direction);
            return PerPixel(source, w, h, (x, y, i) =>
            {
                var g = Sobel(source, w, h, x, y);
                double edge = Math.Clamp((Math.Sqrt(g.X * g.X + g.Y * g.Y) - threshold) / 62, 0, 1);
                if (edge <= 0) return source[i];
                int c = source[i];
                double dx = offset * edge * vx, dy = offset * edge * vy;
                int forward = SamplePixel(source, w, h, x + dx, y + dy, true);
                if (mode == 2) return MixPixel(c, forward, amount * edge);
                int back = SamplePixel(source, w, h, x - dx, y - dy, true);
                int echo = mode == 1 ? Pk(A(c), R(forward) * .5 + 120, G(c) + 70, B(back) * .6 + 100)
                    : Pk(A(c), R(forward), G(c), B(back));
                return MixPixel(c, echo, amount * edge);
            });
        }

        private static int[] WarpDistance(int[] source, int w, int h, int radius, double distance, double threshold, int mode)
        {
            if (distance == 0) return (int[])source.Clone();
            var distances = new float[source.Length];
            RenderRows(w, h, (begin, end) =>
            {
                for (int y = begin; y < end; y++)
                for (int x = 0; x < w; x++)
                    distances[y * w + x] = LumaGradient(source, w, h, x, y) >= threshold ? 0 : radius;
            });

            for (int pass = 0; pass < 2; pass++)
            {
                int sign = pass == 0 ? -1 : 1;
                for (int row = 0; row < h; row++)
                {
                    if ((row & 15) == 0) CheckRenderCancellation();
                    int y = pass == 0 ? row : h - 1 - row, neighbor = y + sign;
                    for (int col = 0; col < w; col++)
                    {
                        int x = pass == 0 ? col : w - 1 - col;
                        int i = y * w + x;
                        float d = distances[i];
                        if (d == 0) continue;
                        if ((uint)(x + sign) < (uint)w) d = Math.Min(d, distances[i + sign] + 1);
                        if ((uint)neighbor < (uint)h)
                        {
                            int j = neighbor * w + x;
                            d = Math.Min(d, distances[j] + 1);
                            if (x > 0) d = Math.Min(d, distances[j - 1] + 1.4142136f);
                            if (x + 1 < w) d = Math.Min(d, distances[j + 1] + 1.4142136f);
                        }
                        distances[i] = d;
                    }
                }
            }
            return PerPixel(source, w, h, (x, y, i) =>
            {
                double d = distances[i];
                if (d >= radius) return source[i];
                double dx = distances[y * w + Cp(x + 1, w)] - distances[y * w + Cp(x - 1, w)];
                double dy = distances[Cp(y + 1, h) * w + x] - distances[Cp(y - 1, h) * w + x];
                double len = Math.Sqrt(dx * dx + dy * dy);
                if (len < .001) return source[i];
                if (mode == 2) (dx, dy) = (-dy, dx);
                double change = (mode == 0 ? -1 : 1) * distance * (1 - d / radius) / len;
                return SamplePixel(source, w, h, x + dx * change, y + dy * change, true);
            });
        }
    }
}
