using System;

namespace PaintClone
{
    public static partial class Fx
    {
        static double[] BlurAlpha(int[] source, int width, int height, int radius)
        {
            var alpha = new double[source.Length];
            for (int i = 0; i < alpha.Length; i++) alpha[i] = A(source[i]);
            if (radius == 0) return alpha;

            var intermediate = new double[alpha.Length];
            int half = Math.Max(1, (int)Math.Round(radius * 0.6));
            double divisor = 2 * half + 1;
            for (int pass = 0; pass < 3; pass++)
            {
                for (int y = 0; y < height; y++)
                {
                    int row = y * width;
                    double sum = 0;
                    for (int x = 0; x < Math.Min(width, half); x++) sum += alpha[row + x];
                    for (int x = 0; x < width; x++)
                    {
                        if (x + half < width) sum += alpha[row + x + half];
                        intermediate[row + x] = Math.Clamp(sum / divisor, 0, 255);
                        if (x >= half) sum -= alpha[row + x - half];
                    }
                }
                for (int x = 0; x < width; x++)
                {
                    double sum = 0;
                    for (int y = 0; y < Math.Min(height, half); y++) sum += intermediate[y * width + x];
                    for (int y = 0; y < height; y++)
                    {
                        if (y + half < height) sum += intermediate[(y + half) * width + x];
                        alpha[y * width + x] = Math.Clamp(sum / divisor, 0, 255);
                        if (y >= half) sum -= intermediate[(y - half) * width + x];
                    }
                }
            }
            return alpha;
        }

        static int[] ObjectShadow(int[] source, int w, int h, int dx, int dy, int blur, double opacity, bool inner)
        {
            var alpha = BlurAlpha(source, w, h, blur);
            var result = new int[source.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int sx = x - dx, sy = y - dy;
                    double sample = (uint)sx < (uint)w && (uint)sy < (uint)h ? alpha[sy * w + sx] : 0;
                    int i = y * w + x;
                    int pixel = source[i];
                    if (inner)
                    {
                        double light = 1 - (1 - sample / 255) * opacity;
                        result[i] = Pk(A(pixel), R(pixel) * light, G(pixel) * light, B(pixel) * light);
                    }
                    else
                        result[i] = Px.Over(Cl(sample * opacity) << 24, pixel);
                }
            return result;
        }

        static int[] ObjectOutline(int[] source, int w, int h, int radius, int gray, double opacity)
        {
            var result = (int[])source.Clone();
            var rowSpan = new int[2 * radius + 1];
            for (int dy = -radius; dy <= radius; dy++)
                rowSpan[dy + radius] = (int)Math.Sqrt(radius * radius - dy * dy);
            int left = w, top = h, right = -1, bottom = -1;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (A(source[y * w + x]) == 0) continue;
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = y;
                }
            if (right < 0) return result;
            for (int y = Math.Max(0, top - radius); y <= Math.Min(h - 1, bottom + radius); y++)
                for (int x = Math.Max(0, left - radius); x <= Math.Min(w - 1, right + radius); x++)
                {
                    int i = y * w + x;
                    int pixel = source[i];
                    int coverage = A(pixel);
                    if (coverage == 255) continue;

                    for (int sy = Math.Max(0, y - radius); sy <= Math.Min(h - 1, y + radius) && coverage < 255; sy++)
                    {
                        int span = rowSpan[sy - y + radius];
                        for (int sx = Math.Max(0, x - span); sx <= Math.Min(w - 1, x + span) && coverage < 255; sx++)
                            coverage = Math.Max(coverage, A(source[sy * w + sx]));
                    }
                    int alpha = Cl(coverage * opacity);
                    if (alpha > 0) result[i] = Px.Over(Pk(alpha, gray, gray, gray), pixel);
                }
            return result;
        }

        static int[] FeatherEdges(int[] source, int w, int h, int radius)
        {
            var alpha = BlurAlpha(source, w, h, radius);
            var result = new int[source.Length];
            for (int i = 0; i < result.Length; i++)
                result[i] = (source[i] & 0xFFFFFF) | (Math.Min(A(source[i]), Cl(alpha[i])) << 24);
            return result;
        }
    }
}

