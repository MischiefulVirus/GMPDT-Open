using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace PaintClone
{
    public static partial class Fx
    {
        private static uint GlitchHash(int seed, int x, int y, int lane = 0)
        {
            unchecked
            {
                uint a = (uint)seed + (uint)x * 0x9E3779B9u + (uint)y * 0x85EBCA6Bu + (uint)lane * 0xC2B2AE35u;
                a = (a ^ (a >> 16)) * 0x7FEB352Du;
                a = (a ^ (a >> 15)) * 0x846CA68Bu;
                return a ^ (a >> 16);
            }
        }

        private static float Chance(int seed, int x, int y, int lane = 0) =>
            (GlitchHash(seed, x, y, lane) >> 8) / 16777216f;

        private static float SignedNoise(int seed, int x, int y, int lane = 0) => 2 * Chance(seed, x, y, lane) - 1;

        private static int Wrap(int value, int size)
        {
            int r = value % size;
            return r < 0 ? r + size : r;
        }

        private static double Wrap(double value, double size) => value - Math.Floor(value / size) * size;
        private static int MixPixel(int a, int b, double amount) => Px.Lerp(a, b, Cl(255 * amount));
        private static int At(int[] source, int w, int h, int x, int y) => source[Cp(y, h) * w + Cp(x, w)];
        private static float StudioY(int c) => .299f * R(c) + .587f * G(c) + .114f * B(c);
        private static float StudioCb(int c) => (B(c) - StudioY(c)) * .564334f;
        private static float StudioCr(int c) => (R(c) - StudioY(c)) * .713267f;
        private static int Ycc(int alpha, double y, double cb, double cr) =>
            Pk(alpha, y + 1.402 * cr, y - .344136 * cb - .714136 * cr, y + 1.772 * cb);

        private static (double X, double Y) Sobel(int[] source, int w, int h, int x, int y)
        {
            int x0 = Cp(x - 1, w), x1 = Cp(x + 1, w);
            int y0 = Cp(y - 1, h) * w, y1 = Cp(y + 1, h) * w, row = y * w;
            double tl = StudioY(source[y0 + x0]), tr = StudioY(source[y0 + x1]);
            double bl = StudioY(source[y1 + x0]), br = StudioY(source[y1 + x1]);
            return ((tr + 2 * StudioY(source[row + x1]) + br - tl - 2 * StudioY(source[row + x0]) - bl) / 4,
                (bl + 2 * StudioY(source[y1 + x]) + br - tl - 2 * StudioY(source[y0 + x]) - tr) / 4);
        }

        private static int[] VectorMosh(int[] source, int w, int h, int block, double distance, double degrees,
            double follow, int taps, double amount, int seed)
        {
            if (amount == 0 || distance == 0) return (int[])source.Clone();
            var dest = new int[source.Length];
            double angle = degrees * Math.PI / 180, dx = Math.Cos(angle), dy = Math.Sin(angle);
            int columns = (w + block - 1) / block, rows = (h + block - 1) / block;
            int tapCount = Math.Max(1, taps);
            int sampleCount = checked(Math.Min(block, w) * tapCount);
            RenderRows(w * block, rows, (start, end) =>
            {
                // One small scratch set per row partition, not per block or pixel.
                // The editor's range tops out at 8 taps and a 128-pixel block.
                Span<int> xOffsets = tapCount <= 8 ? stackalloc int[tapCount] : new int[tapCount];
                Span<int> yOffsets = tapCount <= 8 ? stackalloc int[tapCount] : new int[tapCount];
                Span<int> sampleRows = tapCount <= 8 ? stackalloc int[tapCount] : new int[tapCount];
                Span<int> weights = tapCount <= 8 ? stackalloc int[tapCount] : new int[tapCount];
                Span<double> sweeps = tapCount <= 8 ? stackalloc double[tapCount] : new double[tapCount];
                Span<int> xSamples = sampleCount <= 1024 ? stackalloc int[sampleCount] : new int[sampleCount];
                for (int tap = 1; tap < tapCount; tap++)
                {
                    sweeps[tap] = 1 - .8 * tap / taps;
                    weights[tap] = 120 / (tap + 1);
                }
                for (int by = start; by < end; by++)
                {
                    for (int bx = 0; bx < columns; bx++)
                    {
                        if ((bx & 15) == 0) CheckRenderCancellation();
                        int left = bx * block, top = by * block, right = Math.Min(left + block, w), bottom = Math.Min(top + block, h);
                        var edge = Sobel(source, w, h, Math.Min(left + block / 2, w - 1), Math.Min(top + block / 2, h - 1));
                        double length = Math.Sqrt(edge.X * edge.X + edge.Y * edge.Y);
                        double turn = follow * Math.Min(1, length / 45);
                        double tangent = edge.X * dy - edge.Y * dx < 0 ? -1 : 1;
                        double nx = SignedNoise(seed, bx / 3, by / 2, 1), ny = SignedNoise(seed, bx / 3, by / 2, 2);
                        double vx = distance * ((dx * .58 + nx * .75) * (1 - turn) - tangent * turn * edge.Y / Math.Max(1, length));
                        double vy = distance * ((dy * .58 + ny * .42) * (1 - turn) + tangent * turn * edge.X / Math.Max(1, length));
                        int mix = Cl(255 * (amount * (.45 + .55 * Chance(seed, bx / 2, by / 2, 5))));

                        // Precompute the same clamped x addresses once for the whole
                        // block. Each scanline then needs only one clamped source row per tap.
                        xOffsets[0] = (int)Math.Round(vx);
                        yOffsets[0] = (int)Math.Round(vy);
                        for (int tap = 1; tap < tapCount; tap++)
                        {
                            xOffsets[tap] = (int)Math.Round(vx * sweeps[tap]);
                            yOffsets[tap] = (int)Math.Round(vy * sweeps[tap]);
                        }
                        int blockWidth = right - left;
                        for (int dxIndex = 0, index = 0; dxIndex < blockWidth; dxIndex++)
                        for (int tap = 0; tap < tapCount; tap++, index++)
                            xSamples[index] = Cp(left + dxIndex + xOffsets[tap], w);

                        for (int y = top; y < bottom; y++)
                        {
                            if (block >= 64 && ((y - top) & 15) == 0) CheckRenderCancellation();
                            for (int tap = 0; tap < tapCount; tap++)
                                sampleRows[tap] = Cp(y + yOffsets[tap], h) * w;
                            int destIndex = y * w + left;
                            for (int dxIndex = 0, lookup = 0; dxIndex < blockWidth; dxIndex++, lookup += tapCount, destIndex++)
                            {
                                int pixel = source[sampleRows[0] + xSamples[lookup]];
                                for (int tap = 1; tap < tapCount; tap++)
                                    pixel = Px.Lerp(pixel, source[sampleRows[tap] + xSamples[lookup + tap]], weights[tap]);
                                dest[destIndex] = Px.Lerp(source[destIndex], pixel, mix);
                            }
                        }
                    }
                }
            });
            return dest;
        }

        private static int[] Desync(int[] source, int w, int h, int block, int distance, double amount, int mode,
            int seed, bool[] damaged)
        {
            var output = (int[])source.Clone();
            if (amount == 0 || distance == 0) return output;
            int columns = (w + block - 1) / block;
            int count = (h + block - 1) / block, displacement = Math.Max(1, distance / block);
            RenderRows(w * block, count, (start, end) =>
            {
                for (int by = start; by < end; by++)
                for (int bx = 0; bx < columns; bx++)
                {
                    double chance = .78 * Chance(seed, bx / 3, by / 3) + .22 * Chance(seed, bx, by, 3);
                    if (chance >= amount) continue;
                    int sx = (int)Math.Round(SignedNoise(seed, bx / 3, by / 3, 1) * displacement);
                    int sy = (int)Math.Round(SignedNoise(seed, bx / 3, by / 3, 2) * displacement);
                    if (mode == 2) { sy = -1 - Math.Abs(sy); sx /= 2; }
                    if (sx == 0 && sy == 0) sx = bx == 0 ? 1 : -1;
                    int referenceX = Math.Clamp((mode == 1 ? bx / 3 * 3 : bx) + sx, 0, columns - 1) * block;
                    int referenceY = Math.Clamp((mode == 1 ? by / 3 * 3 : by) + sy, 0, count - 1) * block;
                    int left = bx * block, top = by * block, width = Math.Min(block, w - left), height = Math.Min(block, h - top);
                    if (damaged != null) damaged[by * columns + bx] = true;
                    for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                        output[(top + y) * w + left + x] = At(source, w, h, referenceX + x, referenceY + y);
                }
            });
            return output;
        }

        private static int[] Tear(int[] source, int w, int h, int band, int distance, double amount, int mode, int seed)
        {
            return PerPixel(source, w, h, (x, y, i) =>
            {
                int packet = y / band;
                double bad = .72 * Chance(seed, packet / 3, 0) + .28 * Chance(seed, packet, 0, 1);
                if (bad >= amount) return source[i];
                int lost = mode == 0 ? (int)(GlitchHash(seed, packet, 0, 2) % 3) + 1 : mode;
                int shift = (int)Math.Round(distance * (SignedNoise(seed, packet, 0, 3) * .86 +
                    SignedNoise(seed, packet / 4, 0, 4) * .14));
                int sx = Wrap(x + shift, w);
                if (lost == 3) return (source[i] & AM) | ((GlitchHash(seed, x / 8, y, 4) & 3) == 0 ? 0x1C2230 : 0);
                int sy = lost == 1 ? packet * band : Cp(y - band * (1 + (int)(GlitchHash(seed, packet, 0, 5) % 8)), h);
                return source[sy * w + sx];
            });
        }

        private static int[] DamageChroma(int[] source, int w, int h, int cbCell, int crCell, int cbShift, int crShift,
            int mode, int levels)
        {
            var blue = ChromaGrid(false, cbCell);
            var red = ChromaGrid(true, crCell);
            double step = 255.0 / (levels - 1);
            double Quantize(double v) => Math.Round(v / step) * step;
            return PerPixel(source, w, h, (x, y, i) =>
            {
                double cb = Read(blue, cbCell, x + cbShift, y, mode == 2, false);
                double cr = Read(red, crCell, x, y + crShift, mode != 1, true);
                return Ycc(A(source[i]), StudioY(source[i]), Quantize(cb), Quantize(cr));
            });

            (float[] Values, int W, int H) ChromaGrid(bool useCr, int size)
            {
                if (size == 1) return (null, w, h);
                int cols = (w + size - 1) / size, rows = (h + size - 1) / size;
                var low = new float[cols * rows];
                RenderRows(w * size, rows, (start, end) =>
                {
                    for (int gy = start; gy < end; gy++)
                    for (int gx = 0; gx < cols; gx++)
                    {
                        int x0 = gx * size, y0 = gy * size, x1 = Math.Min(w, x0 + size), y1 = Math.Min(h, y0 + size);
                        float sum = 0;
                        int weight = 0;
                        for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++)
                        {
                            int c = source[y * w + x], a = A(c);
                            sum += a * (useCr ? StudioCr(c) : StudioCb(c));
                            weight += a;
                        }
                        low[gy * cols + gx] = weight == 0 ? 0 : sum / weight;
                    }
                });
                return (low, cols, rows);
            }

            double Read((float[] Values, int W, int H) field, int size, int x, int y, bool linear, bool useCr)
            {
                if (size == 1)
                {
                    int p = At(source, w, h, x, y);
                    return useCr ? StudioCr(p) : StudioCb(p);
                }
                if (!linear) return field.Values[Cp((int)Math.Floor((double)y / size), field.H) * field.W +
                    Cp((int)Math.Floor((double)x / size), field.W)];
                double ax = (x + .5) / size - .5, ay = (y + .5) / size - .5;
                int ix = (int)Math.Floor(ax), iy = (int)Math.Floor(ay);
                double fx = ax - ix, fy = ay - iy;
                int x0 = Cp(ix, field.W), x1 = Cp(ix + 1, field.W);
                int y0 = Cp(iy, field.H) * field.W, y1 = Cp(iy + 1, field.H) * field.W;
                return (field.Values[y0 + x0] * (1-fx) + field.Values[y0 + x1] * fx) * (1-fy)
                    + (field.Values[y1 + x0] * (1-fx) + field.Values[y1 + x1] * fx) * fy;
            }
        }

        private static readonly float[] Cosine8 = BuildCosine8(false);
        private static readonly float[] InverseCosine8 = BuildCosine8(true);
        // Example baseline tables from JPEG T.81 Annex K.
        private static readonly byte[] JpegLuma =
        {
            16,11,10,16,24,40,51,61, 12,12,14,19,26,58,60,55, 14,13,16,24,40,57,69,56, 14,17,22,29,51,87,80,62,
            18,22,37,56,68,109,103,77, 24,35,55,64,81,104,113,92, 49,64,78,87,103,121,120,101, 72,92,95,98,112,100,103,99
        };
        private static readonly byte[] JpegChroma =
        {
            17,18,24,47,99,99,99,99, 18,21,26,66,99,99,99,99, 24,26,56,99,99,99,99,99, 47,66,99,99,99,99,99,99,
            99,99,99,99,99,99,99,99, 99,99,99,99,99,99,99,99, 99,99,99,99,99,99,99,99, 99,99,99,99,99,99,99,99
        };

        private static float[] BuildCosine8(bool inverse)
        {
            var matrix = new float[64];
            for (int k = 0; k < 8; k++)
            for (int i = 0; i < 8; i++)
                matrix[inverse ? i * 8 + k : k * 8 + i] =
                    (float)(.5 * (k == 0 ? 1 / Math.Sqrt(2) : 1) * Math.Cos((2 * i + 1) * k * Math.PI / 16));
            return matrix;
        }

        private static void Transform8(ReadOnlySpan<float> input, Span<float> output, float[] matrix)
        {
            if (Vector256.IsHardwareAccelerated)
            {
                ref float pixels = ref MemoryMarshal.GetReference(input);
                for (int row = 0; row < 8; row++)
                {
                    var vector = Vector256.LoadUnsafe(ref pixels, (nuint)(row * 8));
                    for (int k = 0; k < 8; k++)
                        output[k * 8 + row] = Vector256.Dot(vector, Vector256.LoadUnsafe(ref matrix[0], (nuint)(k * 8)));
                }
                return;
            }
            for (int row = 0; row < 8; row++)
            for (int k = 0; k < 8; k++)
            {
                float sum = 0;
                for (int i = 0; i < 8; i++) sum += input[row * 8 + i] * matrix[k * 8 + i];
                output[k * 8 + row] = sum;
            }
        }

        private static int[] DctDamage(int[] source, int w, int h, int lumaQuality, int chromaQuality,
            int mode, double damage, int seed, int restart = 1)
        {
            var dest = new int[source.Length];
            float[] luma = Quantization(JpegLuma, lumaQuality), chroma = Quantization(JpegChroma, chromaQuality);
            RenderRows(w * 8, (h + 7) / 8, (start, end) =>
            {
                Span<float> yPlane = stackalloc float[64];
                Span<float> cb = stackalloc float[64];
                Span<float> cr = stackalloc float[64];
                Span<float> temp = stackalloc float[64];
                Span<float> coeff = stackalloc float[64];
                Span<float> predictorError = stackalloc float[3];
                predictorError.Clear();
                for (int by = start; by < end; by++)
                for (int bx = 0; bx < (w + 7) / 8; bx++)
                {
                    if (mode == 5)
                    {
                        if (bx % restart == 0) predictorError.Clear();
                        for (int channel = 0; channel < predictorError.Length; channel++)
                        {
                            if (Chance(seed, bx, by, channel + 3) < damage * .44)
                                predictorError[channel] += SignedNoise(seed, bx, by, channel + 8) * (float)damage * 170;
                            predictorError[channel] = Math.Clamp(predictorError[channel], -1180, 1180);
                        }
                    }
                    for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                    {
                        int i = y * 8 + x, c = At(source, w, h, bx * 8 + x, by * 8 + y);
                        float yValue = A(c) == 0 ? 128 : StudioY(c);
                        yPlane[i] = yValue - 128;
                        cb[i] = A(c) == 0 ? 0 : (B(c) - yValue) * .564334f;
                        cr[i] = A(c) == 0 ? 0 : (R(c) - yValue) * .713267f;
                    }

                    CorruptDctBlock(yPlane, temp, coeff, luma, bx, by, mode, (float)damage, seed, 0, predictorError[0]);
                    CorruptDctBlock(cb, temp, coeff, chroma, bx, by, mode, (float)damage, seed, 1, predictorError[1]);
                    CorruptDctBlock(cr, temp, coeff, chroma, bx, by, mode, (float)damage, seed, 2, predictorError[2]);
                    for (int y = 0; y < 8 && by * 8 + y < h; y++)
                    for (int x = 0; x < 8 && bx * 8 + x < w; x++)
                    {
                        int i = y * 8 + x, index = (by * 8 + y) * w + bx * 8 + x;
                        int c = source[index];
                        dest[index] = A(c) == 0 ? c : Ycc(A(c), yPlane[i] + 128, cb[i], cr[i]);
                    }
                }
            });
            return dest;

            static float[] Quantization(byte[] values, int quality)
            {
                double scale = quality < 50 ? 5000.0 / quality : 200 - 2 * quality;
                return values.Select(v => (float)Math.Clamp((int)((v * scale + 50) / 100), 1, 255)).ToArray();
            }
        }

        private static void CorruptDctBlock(Span<float> plane, Span<float> temp, Span<float> coeff, float[] table,
            int bx, int by, int mode, float strength, int seed, int channel, float predictorError)
        {
            Transform8(plane, temp, Cosine8);
            Transform8(temp, coeff, Cosine8);
            int operation = strength == 0 ? 0 : mode == 4
                ? 1 + (int)(GlitchHash(seed, bx / 2, by / 2, channel) % 3) : mode;
            float variance = operation is 0 or 5 ? 1 : 1 + strength * SignedNoise(seed, bx, by, channel + 4) * .85f;
            for (int i = 0; i < 64; i++)
            {
                float step = Math.Max(1, table[i] * variance);
                int frequency = (i & 7) + (i >> 3);
                float c = MathF.Round(coeff[i] / step) * step;
                if (operation == 1 && frequency >= 2 &&
                    Chance(seed, bx, by, channel * 64 + i + 10) < strength * Math.Min(1, frequency / 8f)) c = 0;
                if (operation == 2 && frequency <= 2 && Chance(seed, bx, by, channel * 64 + i + 10) < strength)
                    c += SignedNoise(seed, bx, by, i + 400 + channel * 64) * (i == 0 ? 540 : 225) * strength;
                if (operation == 3 && frequency is >= 2 and <= 8 &&
                    Chance(seed, bx, by, channel * 64 + i + 10) < strength * .65f)
                    c = c * (1 + 4 * strength) + SignedNoise(seed, bx, by, i + 800 + channel * 64) * 135 * strength;
                coeff[i] = c;
            }
            if (operation == 5) coeff[0] += predictorError;
            Transform8(coeff, temp, InverseCosine8);
            Transform8(temp, plane, InverseCosine8);
        }

        private static int[] RecompressJpeg(int[] source, int w, int h, int quality, int passes, int drift, int seed)
        {
            var encoder = ImageCodecInfo.GetImageEncoders().FirstOrDefault(e => e.FormatID == ImageFormat.Jpeg.Guid);
            if (encoder == null) throw new InvalidOperationException("The Windows JPEG encoder is unavailable.");
            using var options = new EncoderParameters(1);
            options.Param[0] = new EncoderParameter(Encoder.Quality, (long)quality);
            using var bitmap = Px.Make(w, h);
            var buffer = new int[source.Length];
            int[] current = source;
            for (int pass = 0; pass < passes; pass++)
            {
                CheckRenderCancellation();
                int dx = pass == 0 ? 0 : (int)Math.Round(drift * SignedNoise(seed, pass, 0));
                int dy = pass == 0 ? 0 : (int)Math.Round(drift * SignedNoise(seed, pass, 1));
                for (int y = 0; y < h; y++)
                {
                    if ((y & 31) == 0) CheckRenderCancellation();
                    int row = Wrap(y - dy, h) * w;
                    for (int x = 0; x < w; x++)
                    {
                        int i = row + Wrap(x - dx, w), c = current[i];
                        int a = pass == 0 ? A(source[i]) : 255;
                        buffer[y * w + x] = Px.Lerp(unchecked((int)0xff808080), c | AM, a);
                    }
                }
                Px.Set(bitmap, buffer);
                using var stream = new MemoryStream();
                bitmap.Save(stream, encoder, options);
                stream.Position = 0;
                using var decoded = new Bitmap(stream);
                var compressed = Px.Get(decoded);
                for (int y = 0; y < h; y++)
                {
                    if ((y & 31) == 0) CheckRenderCancellation();
                    int row = Wrap(y + dy, h) * w;
                    for (int x = 0; x < w; x++)
                        buffer[y * w + x] = compressed[row + Wrap(x + dx, w)];
                }
                current = buffer;
                buffer = compressed;
            }
            for (int i = 0; i < current.Length; i++)
                current[i] = A(source[i]) == 0 ? source[i] : (source[i] & AM) | (current[i] & 0xFFFFFF);
            return current;
        }

        private static int[] AdaptiveBlocks(int[] source, int w, int h, int block, int minBlock, double threshold,
            double amount, int mode, int seed)
        {
            var dest = (int[])source.Clone();
            if (amount == 0) return dest;
            RenderRows(w * block, (h + block - 1) / block, (start, end) =>
            {
                for (int by = start; by < end; by++)
                for (int x = 0; x < w; x += block)
                    Visit(x, by * block, Math.Min(block, w - x), Math.Min(block, h - by * block));
            });
            return dest;

            void Visit(int x, int y, int width, int height)
            {
                double min = 255, max = 0;
                for (int iy = 0; iy < 4; iy++)
                for (int ix = 0; ix < 4; ix++)
                {
                    double value = StudioY(source[(y + (height - 1) * iy / 3) * w + x + (width - 1) * ix / 3]);
                    min = Math.Min(min, value);
                    max = Math.Max(max, value);
                }
                if (max - min > threshold && Math.Min(width, height) >= 2 * minBlock)
                {
                    int hw = width / 2, hh = height / 2;
                    Visit(x, y, hw, hh);
                    Visit(x + hw, y, width - hw, hh);
                    Visit(x, y + hh, hw, height - hh);
                    Visit(x + hw, y + hh, width - hw, height - hh);
                    return;
                }
                if (Chance(seed, x, y) >= amount) return;
                int op = mode == 0 ? 1 + (int)(GlitchHash(seed, x, y, 4) % 3) : mode;
                int refX = Cp(x + (int)(SignedNoise(seed, x, y, 1) * block * 3), w);
                int refY = Cp(y + (int)(SignedNoise(seed, x, y, 2) * block * 3), h);
                bool flip = (GlitchHash(seed, x, y, 8) & 1) == 0;
                int levels = 2 + (int)(GlitchHash(seed, x, y, 6) % 6);
                int Quant(int c) => ((c * levels + 127) / 255) * 255 / levels;
                for (int yy = 0; yy < height; yy++)
                for (int xx = 0; xx < width; xx++)
                {
                    int i = (y + yy) * w + x + xx;
                    int rotatedX = yy * width / Math.Max(1, height), rotatedY = xx * height / Math.Max(1, width);
                    dest[i] = op switch
                    {
                        1 => At(source, w, h, refX + xx, refY + yy),
                        2 => source[(y + (flip ? height - 1 - rotatedY : rotatedY)) * w + x +
                            (flip ? rotatedX : width - 1 - rotatedX)],
                        _ => Pk(A(source[i]), Quant(R(source[i])), Quant(G(source[i])), Quant(B(source[i])))
                    };
                }
            }
        }
    }
}

