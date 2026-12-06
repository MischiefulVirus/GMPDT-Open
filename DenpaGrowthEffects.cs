using System;
using System.Collections.Generic;
using System.Numerics;

namespace PaintClone
{
    public static partial class Fx
    {
        internal static IEnumerable<Effect> DenpaGrowthEffects()
        {
            yield return new Effect
            {
                Name = "Stress Fracture",
                Cat = "Denpa",
                DrawsOnEmptyLayer = true,
                Description = "Propagates branching cracks from image edges or seeded stress points on an empty layer.",
                Ps = new[]
                {
                    P("Stress concentration", 0, 100, 65),
                    P("Propagation steps", 4, 128, 48),
                    P("Branch probability %", 0, 100, 28),
                    P("Fracture width", 1, 16, 2),
                    P("Seed", 1, 999999, 42)
                },
                Run = (s, w, h, p) => GrowthStressFracture(s, w, h, p)
            };

            yield return new Effect
            {
                Name = "Chromatic Chromatography",
                Cat = "Denpa",
                Description = "Separates RGB pigments with channel-specific capillary mobility.",
                Ps = new[]
                {
                    P("Solvent strength", 0, 100, 78),
                    P("Pigment mobility", 0, 200, 135),
                    P("Separation %", 0, 100, 84),
                    P("Paper wick", 0, 100, 35),
                    P("Pigment density", 0, 100, 80),
                    P("Seed", 1, 999999, 42)
                },
                Run = (s, w, h, p) => GrowthChromaticChromatography(s, w, h, p)
            };

            yield return new Effect
            {
                Name = "Image Sonification Reconstruction",
                Cat = "Denpa",
                Description = "FFT-processes image scan lines as spectral oscillators and reconstructs them.",
                Ps = new[]
                {
                    DenpaChoice("Scan axis", 0, "Horizontal", "Vertical", "Radial"),
                    P("Frequency bands", 2, 64, 16),
                    P("Spectral gain %", 0, 200, 112),
                    P("Phase mixing %", 0, 100, 37),
                    P("Harmonics", 1, 8, 4),
                    P("Seed", 1, 999999, 42)
                },
                Run = (s, w, h, p) => GrowthImageSonification(s, w, h, p)
            };

            yield return new Effect
            {
                Name = "Wave Function Collapse",
                Cat = "Denpa",
                Description = "Learns source tiles and reassembles them with edge-adjacency constraints.",
                Ps = new[]
                {
                    P("Tile size", 2, 64, 8),
                    P("Output scale", 25, 300, 100),
                    P("Adjacency strictness %", 0, 100, 52),
                    P("Iterations", 1, 32, 8),
                    P("Seed", 1, 999999, 42)
                },
                Run = (s, w, h, p) => GrowthWaveFunctionCollapse(s, w, h, p)
            };

            yield return new Effect
            {
                Name = "Lichtenberg Growth",
                Cat = "Denpa",
                DrawsOnEmptyLayer = true,
                Description = "Grows electric discharge trees across the image or from seeded electrodes on an empty layer.",
                Ps = new[]
                {
                    P("Charge", 0, 100, 70),
                    P("Breakdown threshold", 0, 100, 35),
                    P("Branch bias %", 0, 100, 45),
                    P("Growth steps", 4, 160, 96),
                    P("Discharge width", 1, 16, 1),
                    P("Seed", 1, 999999, 42)
                },
                Run = (s, w, h, p) => GrowthLichtenbergGrowth(s, w, h, p)
            };

            yield return new Effect
            {
                Name = "Physarum Simulation",
                Cat = "Denpa",
                DrawsOnEmptyLayer = true,
                Description = "Grows slime-mold trails from image features or seeded nutrients on an empty layer.",
                Ps = new[]
                {
                    P("Agent count", 100, 20000, 1800),
                    P("Sensor angle", 5, 90, 25),
                    P("Sensor distance", 1, 20, 5),
                    P("Deposit rate", 0, 100, 60),
                    P("Evaporation %", 0, 50, 9),
                    P("Trail gain %", 0, 300, 116),
                    P("Seed", 1, 999999, 42)
                },
                Run = (s, w, h, p) => GrowthPhysarumSimulation(s, w, h, p)
            };
        }

        private static int[] GrowthDownsample(int[] source, int width, int height,
            out int previewWidth, out int previewHeight)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (width <= 0 || height <= 0 || (long)width * height > source.Length)
                throw new ArgumentException("Invalid source dimensions.");

            double scale = Math.Min(1.0, 256.0 / Math.Max(width, height));
            previewWidth = Math.Max(1, (int)Math.Round(width * scale));
            previewHeight = Math.Max(1, (int)Math.Round(height * scale));
            if (previewWidth == width && previewHeight == height) return source;

            var preview = new int[previewWidth * previewHeight];
            for (int y = 0; y < previewHeight; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                double sy = (y + 0.5) * height / previewHeight - 0.5;
                for (int x = 0; x < previewWidth; x++)
                {
                    double sx = (x + 0.5) * width / previewWidth - 0.5;
                    preview[y * previewWidth + x] = DenpaSample(source, width, height, sx, sy);
                }
            }
            return preview;
        }

        private static int[] GrowthUpsample(int[] preview, int previewWidth, int previewHeight,
            int[] source, int width, int height)
        {
            CheckRenderCancellation();
            var result = new int[width * height];
            for (int y = 0; y < height; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                double sy = (y + 0.5) * previewHeight / height - 0.5;
                for (int x = 0; x < width; x++)
                {
                    if ((x & 4095) == 0) CheckRenderCancellation();
                    double sx = (x + 0.5) * previewWidth / width - 0.5;
                    int c = DenpaSample(preview, previewWidth, previewHeight, sx, sy);
                    result[y * width + x] = Pk(A(source[y * width + x]), R(c), G(c), B(c));
                }
            }
            return result;
        }

        private static double GrowthSmoothStep(double edge0, double edge1, double value)
        {
            if (edge1 <= edge0) return value >= edge1 ? 1 : 0;
            double t = DenpaClamp01((value - edge0) / (edge1 - edge0));
            return t * t * (3 - 2 * t);
        }

        private static float GrowthSampleField(float[] field, int width, int height, double x, double y)
        {
            x = DenpaClamp(x, 0, width - 1);
            y = DenpaClamp(y, 0, height - 1);
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            int x1 = Math.Min(x0 + 1, width - 1), y1 = Math.Min(y0 + 1, height - 1);
            double tx = x - x0, ty = y - y0;
            return (float)DenpaMix(
                DenpaMix(field[y0 * width + x0], field[y0 * width + x1], tx),
                DenpaMix(field[y1 * width + x0], field[y1 * width + x1], tx), ty);
        }

        private static float[] GrowthBlurField(float[] source, int width, int height, int passes)
        {
            var current = (float[])source.Clone();
            var next = new float[current.Length];
            for (int pass = 0; pass < passes; pass++)
            {
                CheckRenderCancellation();
                for (int y = 0; y < height; y++)
                {
                    if ((y & 15) == 0) CheckRenderCancellation();
                    int row = y * width;
                    for (int x = 0; x < width; x++)
                    {
                        int i = row + x;
                        double sum = current[i] * 4;
                        sum += current[row + Math.Max(0, x - 1)];
                        sum += current[row + Math.Min(width - 1, x + 1)];
                        sum += current[Math.Max(0, y - 1) * width + x];
                        sum += current[Math.Min(height - 1, y + 1) * width + x];
                        next[i] = (float)(sum / 8);
                    }
                }
                var swap = current;
                current = next;
                next = swap;
            }
            return current;
        }

        private sealed class GrowthPathTip
        {
            public double X;
            public double Y;
            public double Dx;
            public double Dy;
            public int Life;
        }

        private static void GrowthStampSegment(float[] distance, float[] energy,
            int width, int height, double x0, double y0, double x1, double y1,
            double radius, double strength)
        {
            CheckRenderCancellation();
            double vx = x1 - x0, vy = y1 - y0;
            double lengthSquared = vx * vx + vy * vy;
            if (lengthSquared < 1e-12) lengthSquared = 1;
            double reach = Math.Max(2.0, radius * 3.0);
            int minX = Math.Max(0, (int)Math.Floor(Math.Min(x0, x1) - reach));
            int maxX = Math.Min(width - 1, (int)Math.Ceiling(Math.Max(x0, x1) + reach));
            int minY = Math.Max(0, (int)Math.Floor(Math.Min(y0, y1) - reach));
            int maxY = Math.Min(height - 1, (int)Math.Ceiling(Math.Max(y0, y1) + reach));
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    double t = DenpaClamp(((x - x0) * vx + (y - y0) * vy) / lengthSquared, 0, 1);
                    double dx = x - (x0 + vx * t), dy = y - (y0 + vy * t);
                    double d = Math.Sqrt(dx * dx + dy * dy);
                    if (d > reach) continue;
                    int i = y * width + x;
                    if (d < distance[i]) distance[i] = (float)d;
                    double e = (1 - d / Math.Max(0.001, radius * 2.5)) * strength;
                    if (e > energy[i]) energy[i] = (float)e;
                }
            }
        }

        private static int[] GrowthStressFracture(int[] source, int width, int height, double[] p)
        {
            int[] preview = GrowthDownsample(source, width, height, out int w, out int h);
            int n = w * h;
            int seed = (int)p[4];
            double concentration = DenpaClamp01(p[0] / 100.0);
            int steps = (int)p[1];
            double branchProbability = DenpaClamp01(p[2] / 100.0);
            double fractureWidth = Math.Max(1, (int)p[3]);
            var stress = new float[n];
            var seedScore = new float[n];

            for (int y = 0; y < h; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    DenpaSobel(preview, w, h, x, y, out double gx, out double gy);
                    double edge = Math.Min(1, Math.Sqrt(gx * gx + gy * gy) * 1.35);
                    double luma = DenpaLuma(preview[i]);
                    double grain = DenpaFbm(x * 0.085, y * 0.085, seed + 31, 3);
                    double boundary = x == 0 || y == 0 || x == w - 1 || y == h - 1 ? 0.28 : 0;
                    stress[i] = (float)DenpaClamp01(edge * 0.82 + luma * 0.16 + grain * 0.07 + boundary);
                    seedScore[i] = (float)(stress[i] + DenpaHash01(x, y, seed + 97) * 0.16);
                }
            }

            var candidates = new List<int>(n);
            for (int i = 0; i < n; i++) candidates.Add(i);
            candidates.Sort((a, b) =>
            {
                int cmp = seedScore[b].CompareTo(seedScore[a]);
                return cmp != 0 ? cmp : a.CompareTo(b);
            });

            int seedCount = Math.Min(n, 2 + (int)Math.Round(concentration * 20));
            int spacing = Math.Max(2, Math.Min(w, h) / 10);
            var seeds = new List<int>();
            int candidateVisits = 0;
            for (int pass = 0; pass < 2 && seeds.Count < seedCount; pass++)
            {
                foreach (int index in candidates)
                {
                    if (((++candidateVisits) & 1023) == 0) CheckRenderCancellation();
                    int x = index % w, y = index / w;
                    bool far = true;
                    foreach (int other in seeds)
                    {
                        int ox = other % w, oy = other / w;
                        if ((x - ox) * (x - ox) + (y - oy) * (y - oy) < spacing * spacing)
                        {
                            far = false;
                            break;
                        }
                    }
                    if (pass == 0 && !far) continue;
                    seeds.Add(index);
                    if (seeds.Count >= seedCount) break;
                }
            }

            var random = new Random(unchecked(seed * 7919 + 13));
            var tips = new List<GrowthPathTip>();
            foreach (int index in seeds)
            {
                int x = index % w, y = index / w;
                DenpaSobel(preview, w, h, x, y, out double gx, out double gy);
                double dx = -gy, dy = gx;
                if (dx * dx + dy * dy < 0.0001)
                {
                    double angle = DenpaHash01(x, y, seed + 211) * Math.PI * 2;
                    dx = Math.Cos(angle);
                    dy = Math.Sin(angle);
                }
                if (x < w * 0.18) dx = Math.Abs(dx) + 0.35;
                if (x > w * 0.82) dx = -Math.Abs(dx) - 0.35;
                if (y < h * 0.18) dy = Math.Abs(dy) + 0.35;
                if (y > h * 0.82) dy = -Math.Abs(dy) - 0.35;
                double length = Math.Sqrt(dx * dx + dy * dy);
                tips.Add(new GrowthPathTip
                {
                    X = x,
                    Y = y,
                    Dx = dx / length,
                    Dy = dy / length,
                    Life = steps
                });
            }

            var distance = new float[n];
            var energy = new float[n];
            for (int i = 0; i < n; i++) distance[i] = float.MaxValue;
            double radius = Math.Max(0.65, fractureWidth * 0.55);
            double stepLength = 1.25 + concentration * 1.15;
            double[] offsets = { -1.08, -0.72, -0.36, 0, 0.36, 0.72, 1.08 };

            for (int step = 0; step < steps; step++)
            {
                CheckRenderCancellation();
                int activeCount = tips.Count;
                for (int tipIndex = 0; tipIndex < activeCount; tipIndex++)
                {
                    GrowthPathTip tip = tips[tipIndex];
                    if (tip.Life <= 0) continue;
                    double heading = Math.Atan2(tip.Dy, tip.Dx);
                    double bestScore = double.NegativeInfinity;
                    int bestX = -1, bestY = -1;
                    foreach (double offset in offsets)
                    {
                        double angle = heading + offset;
                        int nx = (int)Math.Round(tip.X + Math.Cos(angle) * stepLength);
                        int ny = (int)Math.Round(tip.Y + Math.Sin(angle) * stepLength);
                        if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                        int ni = ny * w + nx;
                        double novelty = distance[ni] > radius * 2 ? 1 : 0.12;
                        double score = stress[ni] * (0.55 + concentration * 1.9)
                            + Math.Cos(offset) * 0.42 + novelty * 0.28
                            + DenpaHash01(nx, ny, seed + step * 1009 + tipIndex * 37) * 0.34;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestX = nx;
                            bestY = ny;
                        }
                    }
                    if (bestX < 0 || bestScore < 0.08) continue;

                    double oldX = tip.X, oldY = tip.Y;
                    double dx = bestX - oldX, dy = bestY - oldY;
                    double length = Math.Sqrt(dx * dx + dy * dy);
                    if (length < 1e-8) continue;
                    dx /= length;
                    dy /= length;
                    tip.X = bestX;
                    tip.Y = bestY;
                    tip.Dx = tip.Dx * 0.68 + dx * 0.32;
                    tip.Dy = tip.Dy * 0.68 + dy * 0.32;
                    double directionLength = Math.Sqrt(tip.Dx * tip.Dx + tip.Dy * tip.Dy);
                    tip.Dx /= directionLength;
                    tip.Dy /= directionLength;
                    tip.Life--;
                    double localRadius = radius * (0.72 + DenpaHash01(bestX, bestY, seed + step) * 0.55);
                    GrowthStampSegment(distance, energy, w, h, oldX, oldY, bestX, bestY,
                        localRadius, 0.7 + stress[bestY * w + bestX] * 0.3);

                    double branchChance = branchProbability * (0.3 + stress[bestY * w + bestX] * 0.7);
                    if (tip.Life > 1 && tips.Count < 192 && random.NextDouble() < branchChance)
                    {
                        double sign = random.NextDouble() < 0.5 ? -1 : 1;
                        double branchAngle = Math.Atan2(tip.Dy, tip.Dx)
                            + sign * (0.55 + random.NextDouble() * 0.75);
                        tips.Add(new GrowthPathTip
                        {
                            X = bestX,
                            Y = bestY,
                            Dx = Math.Cos(branchAngle),
                            Dy = Math.Sin(branchAngle),
                            Life = Math.Max(1, tip.Life - 1)
                        });
                    }
                }
            }

            var result = new int[n];
            for (int y = 0; y < h; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    double d = distance[i];
                    double core = 1 - GrowthSmoothStep(radius * 0.18, radius, d);
                    double rim = Math.Max(0, 1 - Math.Abs(d - radius * 1.08) / Math.Max(.65, radius * .7));
                    result[i] = Px.Over(DenpaInk(0xE4D9CC, rim * .82), DenpaInk(0x1D1019, core * .98));
                }
            }
            return DenpaCompositeInk(result, w, h, source, width, height);
        }

        private static int[] GrowthChromaticChromatography(int[] source, int width, int height, double[] p)
        {
            int[] preview = GrowthDownsample(source, width, height, out int w, out int h);
            int n = w * h;
            int seed = (int)p[5];
            double solvent = DenpaClamp01(p[0] / 100.0);
            double mobility = p[1] / 100.0;
            double separation = DenpaClamp01(p[2] / 100.0);
            double wick = DenpaClamp01(p[3] / 100.0);
            double density = DenpaClamp01(p[4] / 100.0);
            var r = new float[n];
            var g = new float[n];
            var b = new float[n];
            for (int i = 0; i < n; i++)
            {
                r[i] = R(preview[i]) / 255f;
                g[i] = G(preview[i]) / 255f;
                b[i] = B(preview[i]) / 255f;
            }
            var nr = new float[n];
            var ng = new float[n];
            var nb = new float[n];
            const int iterations = 28;
            double speed = 0.35 + mobility * 1.45;
            double mobilityR = 1 - separation * 0.93;
            double mobilityB = 1 + separation * 1.20;

            for (int iteration = 1; iteration <= iterations; iteration++)
            {
                CheckRenderCancellation();
                double progress = iteration / (double)iterations;
                for (int y = 0; y < h; y++)
                {
                    if ((y & 7) == 0) CheckRenderCancellation();
                    double waviness = (DenpaFbm(0.5, y * 0.045, seed + 401, 4) - 0.5)
                        * wick * Math.Max(w, h) * 0.32;
                    double front = solvent * (w * 1.18 * progress + waviness + h * 0.08);
                    for (int x = 0; x < w; x++)
                    {
                        int i = y * w + x;
                        double wet = GrowthSmoothStep(-2.5, 2.5, front - x) * solvent;
                        if (wet <= 0)
                        {
                            nr[i] = r[i];
                            ng[i] = g[i];
                            nb[i] = b[i];
                            continue;
                        }
                        int left = y * w + Math.Max(0, x - 1);
                        int right = y * w + Math.Min(w - 1, x + 1);
                        int up = Math.Max(0, y - 1) * w + x;
                        int down = Math.Min(h - 1, y + 1) * w + x;
                        double advect = wet * (0.3 + progress * 0.7);
                        double flow = Math.Sin(x * .055 + y * .035 + seed * .01) * wick * 1.25;
                        double sr = GrowthSampleField(r, w, h, x - speed * mobilityR * advect, y + flow * separation);
                        double sg = GrowthSampleField(g, w, h, x - speed * advect, y - flow);
                        double sb = GrowthSampleField(b, w, h, x - speed * mobilityB * advect, y - flow * (1 + separation));
                        double dr = (r[left] + r[right] + r[up] + r[down]) * 0.25;
                        double dg = (g[left] + g[right] + g[up] + g[down]) * 0.25;
                        double db = (b[left] + b[right] + b[up] + b[down]) * 0.25;
                        double diffuse = wick * 0.24;
                        double vr = DenpaMix(r[i], DenpaMix(sr, dr, diffuse), 0.72);
                        double vg = DenpaMix(g[i], DenpaMix(sg, dg, diffuse), 0.72);
                        double vb = DenpaMix(b[i], DenpaMix(sb, db, diffuse), 0.72);
                        double wash = wet * (0.0015 + (1 - density) * 0.006);
                        nr[i] = (float)DenpaMix(vr, 0.96, wash);
                        ng[i] = (float)DenpaMix(vg, 0.955, wash);
                        nb[i] = (float)DenpaMix(vb, 0.92, wash);
                    }
                }
                var swap = r; r = nr; nr = swap;
                swap = g; g = ng; ng = swap;
                swap = b; b = nb; nb = swap;
            }

            var result = new int[n];
            for (int y = 0; y < h; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                double waviness = (DenpaFbm(0.5, y * 0.045, seed + 401, 4) - 0.5)
                    * wick * Math.Max(w, h) * 0.32;
                double front = solvent * (w * 1.18 + waviness + h * 0.08);
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    int c = preview[i];
                    double wet = GrowthSmoothStep(-2.5, 2.5, front - x) * solvent;
                    double paperNoise = (DenpaFbm(x * 0.07, y * 0.07, seed + 907, 3) - 0.5) * 0.07;
                    double paperR = 0.95 + paperNoise;
                    double paperG = 0.935 + paperNoise;
                    double paperB = 0.86 + paperNoise;
                    double contrast = 0.65 + density * 0.95;
                    double pr = DenpaClamp01(0.5 + (r[i] - 0.5) * contrast);
                    double pg = DenpaClamp01(0.5 + (g[i] - 0.5) * contrast);
                    double pb = DenpaClamp01(0.5 + (b[i] - 0.5) * contrast);
                    double cr = DenpaMix(paperR, pr, density);
                    double cg = DenpaMix(paperG, pg, density);
                    double cb = DenpaMix(paperB, pb, density);
                    double frontBand = Math.Exp(-Math.Pow((x - front) / 2.4, 2)) * solvent * 0.09;
                    double blend = GrowthSmoothStep(0, .65, wet);
                    result[i] = Pk(A(c),
                        DenpaMix(R(c) / 255.0, cr, blend) * 255 - frontBand * 18,
                        DenpaMix(G(c) / 255.0, cg, blend) * 255 - frontBand * 8,
                        DenpaMix(B(c) / 255.0, cb, blend) * 255 + frontBand * 12);
                }
            }
            return GrowthUpsample(result, w, h, source, width, height);
        }

        private static int GrowthNextPowerOfTwo(int value)
        {
            int result = 1;
            while (result < value) result <<= 1;
            return result;
        }

        private static void GrowthFft(Complex[] buffer, bool inverse)
        {
            int n = buffer.Length;
            if (n <= 1) return;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                while ((j & bit) != 0)
                {
                    j ^= bit;
                    bit >>= 1;
                }
                j ^= bit;
                if (i < j)
                {
                    Complex temp = buffer[i];
                    buffer[i] = buffer[j];
                    buffer[j] = temp;
                }
            }
            for (int length = 2; length <= n; length <<= 1)
            {
                double angle = 2 * Math.PI / length * (inverse ? 1 : -1);
                Complex root = new Complex(Math.Cos(angle), Math.Sin(angle));
                int half = length >> 1;
                for (int start = 0; start < n; start += length)
                {
                    Complex factor = Complex.One;
                    for (int offset = 0; offset < half; offset++)
                    {
                        Complex even = buffer[start + offset];
                        Complex odd = buffer[start + offset + half] * factor;
                        buffer[start + offset] = even + odd;
                        buffer[start + offset + half] = even - odd;
                        factor *= root;
                    }
                }
            }
            if (inverse)
            {
                double scale = 1.0 / n;
                for (int i = 0; i < n; i++) buffer[i] *= scale;
            }
        }

        private static double GrowthAngleDelta(double a, double b)
        {
            double delta = a - b;
            while (delta > Math.PI) delta -= Math.PI * 2;
            while (delta < -Math.PI) delta += Math.PI * 2;
            return delta;
        }

        private static double[] GrowthSpectralLine(double[] input, int validLength,
            int bands, double gain, double phaseMix, int harmonics, int seed, int channel, int lineIndex)
        {
            int n = input.Length;
            var spectrum = new Complex[n];
            for (int i = 0; i < n; i++) spectrum[i] = new Complex(input[i], 0);
            GrowthFft(spectrum, false);
            int half = n / 2;
            var bandEnergy = new double[bands];
            var bandCount = new int[bands];
            double totalEnergy = 0;
            for (int k = 1; k <= half; k++)
            {
                int band = Math.Min(bands - 1, (k - 1) * bands / Math.Max(1, half));
                double e = spectrum[k].Magnitude;
                bandEnergy[band] += e;
                bandCount[band]++;
                totalEnergy += e;
            }

            var processed = new Complex[n];
            processed[0] = spectrum[0];
            for (int k = 1; k < half; k++)
            {
                int band = Math.Min(bands - 1, (k - 1) * bands / Math.Max(1, half));
                double average = bandEnergy[band] / Math.Max(1, bandCount[band]);
                double energyRatio = average / Math.Max(1e-9, totalEnergy / Math.Max(1, half));
                double filter = 1 + gain * (energyRatio * 5.5 - 0.22);
                filter = DenpaClamp(filter, 0.06, 4.5);
                double amplitude = spectrum[k].Magnitude * filter;
                double phase = spectrum[k].Phase;
                double oscillator = DenpaHash01(k, band, seed + channel * 7919 + lineIndex * 131)
                    * Math.PI * 2;
                phase += phaseMix * GrowthAngleDelta(oscillator, phase);
                processed[k] += Complex.FromPolarCoordinates(amplitude, phase);
                for (int harmonic = 2; harmonic <= harmonics; harmonic++)
                {
                    int target = k * harmonic;
                    if (target >= half) break;
                    double harmonicAmplitude = amplitude / (harmonic * harmonic * 0.7);
                    processed[target] += Complex.FromPolarCoordinates(harmonicAmplitude,
                        phase * harmonic + channel * 0.17);
                }
            }
            if (half > 0 && (n & 1) == 0) processed[half] = spectrum[half];
            for (int k = 1; k < half; k++) processed[n - k] = Complex.Conjugate(processed[k]);
            GrowthFft(processed, true);

            double inputMean = 0, outputMean = 0, inputPower = 0, outputPower = 0;
            for (int i = 0; i < validLength; i++)
            {
                inputMean += input[i];
                outputMean += processed[i].Real;
                inputPower += input[i] * input[i];
                outputPower += processed[i].Real * processed[i].Real;
            }
            inputMean /= Math.Max(1, validLength);
            outputMean /= Math.Max(1, validLength);
            double inputRms = Math.Sqrt(Math.Max(0, inputPower / Math.Max(1, validLength) - inputMean * inputMean));
            double outputRms = Math.Sqrt(Math.Max(0, outputPower / Math.Max(1, validLength) - outputMean * outputMean));
            double normalize = DenpaClamp(inputRms / Math.Max(1e-8, outputRms), 0.2, 5);
            var result = new double[validLength];
            for (int i = 0; i < validLength; i++)
                result[i] = DenpaClamp01(inputMean + (processed[i].Real - outputMean) * normalize);
            return result;
        }

        private static double GrowthSampleRgbChannel(int[] source, int width, int height,
            double x, double y, int channel)
        {
            int c = DenpaSample(source, width, height, x, y);
            if (channel == 0) return R(c) / 255.0;
            if (channel == 1) return G(c) / 255.0;
            return B(c) / 255.0;
        }

        private static int[] GrowthImageSonification(int[] source, int width, int height, double[] p)
        {
            int[] preview = GrowthDownsample(source, width, height, out int w, out int h);
            int n = w * h;
            int seed = (int)p[5];
            int bands = (int)p[1];
            double gain = p[2] / 100.0;
            double phaseMix = DenpaClamp01(p[3] / 100.0);
            int harmonics = (int)p[4];
            int axis = (int)p[0];
            var channels = new[] { new float[n], new float[n], new float[n] };

            if (axis == 0 || axis == 1)
            {
                bool horizontal = axis == 0;
                int length = horizontal ? w : h;
                int lines = horizontal ? h : w;
                int fftLength = GrowthNextPowerOfTwo(length);
                for (int channel = 0; channel < 3; channel++)
                {
                    for (int line = 0; line < lines; line++)
                    {
                        if ((line & 7) == 0) CheckRenderCancellation();
                        var input = new double[fftLength];
                        for (int i = 0; i < length; i++)
                        {
                            int x = horizontal ? i : line;
                            int y = horizontal ? line : i;
                            input[i] = channel == 0 ? R(preview[y * w + x]) / 255.0
                                : channel == 1 ? G(preview[y * w + x]) / 255.0
                                : B(preview[y * w + x]) / 255.0;
                        }
                        for (int i = length; i < fftLength; i++) input[i] = input[length - 1];
                        double[] reconstructed = GrowthSpectralLine(input, length, bands, gain,
                            phaseMix, harmonics, seed, channel, line);
                        for (int i = 0; i < length; i++)
                        {
                            int x = horizontal ? i : line;
                            int y = horizontal ? line : i;
                            channels[channel][y * w + x] = (float)reconstructed[i];
                        }
                    }
                }
            }
            else
            {
                int radiusCount = GrowthNextPowerOfTwo(Math.Max(w, h));
                int angleCount = GrowthNextPowerOfTwo(Math.Min(128, Math.Max(16, Math.Min(w, h))));
                double cx = (w - 1) * 0.5, cy = (h - 1) * 0.5;
                double maxRadius = Math.Max(0.001, Math.Sqrt(cx * cx + cy * cy));
                for (int channel = 0; channel < 3; channel++)
                {
                    var polar = new float[angleCount * radiusCount];
                    var restored = new float[polar.Length];
                    for (int angleIndex = 0; angleIndex < angleCount; angleIndex++)
                    {
                        if ((angleIndex & 7) == 0) CheckRenderCancellation();
                        double angle = angleIndex / (double)angleCount * Math.PI * 2;
                        var input = new double[radiusCount];
                        for (int radiusIndex = 0; radiusIndex < radiusCount; radiusIndex++)
                        {
                            double radius = radiusCount == 1 ? 0
                                : radiusIndex / (double)(radiusCount - 1) * maxRadius;
                            input[radiusIndex] = GrowthSampleRgbChannel(preview, w, h,
                                cx + Math.Cos(angle) * radius, cy + Math.Sin(angle) * radius, channel);
                        }
                        double[] reconstructed = GrowthSpectralLine(input, radiusCount, bands, gain,
                            phaseMix, harmonics, seed, channel, angleIndex);
                        for (int radiusIndex = 0; radiusIndex < radiusCount; radiusIndex++)
                            restored[angleIndex * radiusCount + radiusIndex] = (float)reconstructed[radiusIndex];
                    }
                    for (int y = 0; y < h; y++)
                    {
                        if ((y & 7) == 0) CheckRenderCancellation();
                        for (int x = 0; x < w; x++)
                        {
                            double dx = x - cx, dy = y - cy;
                            double angle = Math.Atan2(dy, dx);
                            if (angle < 0) angle += Math.PI * 2;
                            double ai = angle / (Math.PI * 2) * angleCount;
                            double ri = Math.Sqrt(dx * dx + dy * dy) / maxRadius * (radiusCount - 1);
                            channels[channel][y * w + x] = GrowthSampleField(
                                restored, angleCount, radiusCount, ai, ri);
                        }
                    }
                }
            }

            var result = new int[n];
            for (int i = 0; i < n; i++)
            {
                if ((i & 4095) == 0) CheckRenderCancellation();
                result[i] = Pk(A(preview[i]), channels[0][i] * 255,
                    channels[1][i] * 255, channels[2][i] * 255);
            }
            return GrowthUpsample(result, w, h, source, width, height);
        }

        private static ulong GrowthFilterDomain(ulong domain, ulong[] compatibility, ulong neighborDomain)
        {
            ulong result = 0;
            ulong remaining = domain;
            while (remaining != 0)
            {
                int index = BitOperations.TrailingZeroCount(remaining);
                ulong bit = 1UL << index;
                remaining &= remaining - 1;
                if ((compatibility[index] & neighborDomain) != 0) result |= bit;
            }
            return result;
        }

        private static void GrowthScheduleWfc(PriorityQueue<(int Index, int Version), long> pending,
            int[] versions, int index, ulong domain)
        {
            versions[index]++;
            long priority = ((long)BitOperations.PopCount(domain) << 32) | DenpaHash(index, 0, 1709);
            pending.Enqueue((index, versions[index]), priority);
        }

        private static void GrowthPropagateWfc(ulong[] domains, Queue<int> queue, bool[] queued,
            PriorityQueue<(int Index, int Version), long> pending, int[] versions,
            int gridWidth, int gridHeight, ulong[] left, ulong[] right, ulong[] up, ulong[] down,
            ulong allMask)
        {
            int processed = 0;
            while (queue.Count > 0)
            {
                if ((processed++ & 255) == 0) CheckRenderCancellation();
                int index = queue.Dequeue();
                queued[index] = false;
                ulong domain = domains[index];
                if (domain == 0)
                {
                    domain = allMask;
                    domains[index] = allMask;
                }
                int x = index % gridWidth, y = index / gridWidth;
                if (x > 0)
                {
                    int neighbor = index - 1;
                    ulong next = GrowthFilterDomain(domains[neighbor], right, domain);
                    if (next != 0 && next != domains[neighbor])
                    {
                        domains[neighbor] = next;
                        GrowthScheduleWfc(pending, versions, neighbor, next);
                        if (!queued[neighbor]) { queued[neighbor] = true; queue.Enqueue(neighbor); }
                    }
                }
                if (x + 1 < gridWidth)
                {
                    int neighbor = index + 1;
                    ulong next = GrowthFilterDomain(domains[neighbor], left, domain);
                    if (next != 0 && next != domains[neighbor])
                    {
                        domains[neighbor] = next;
                        GrowthScheduleWfc(pending, versions, neighbor, next);
                        if (!queued[neighbor]) { queued[neighbor] = true; queue.Enqueue(neighbor); }
                    }
                }
                if (y > 0)
                {
                    int neighbor = index - gridWidth;
                    ulong next = GrowthFilterDomain(domains[neighbor], down, domain);
                    if (next != 0 && next != domains[neighbor])
                    {
                        domains[neighbor] = next;
                        GrowthScheduleWfc(pending, versions, neighbor, next);
                        if (!queued[neighbor]) { queued[neighbor] = true; queue.Enqueue(neighbor); }
                    }
                }
                if (y + 1 < gridHeight)
                {
                    int neighbor = index + gridWidth;
                    ulong next = GrowthFilterDomain(domains[neighbor], up, domain);
                    if (next != 0 && next != domains[neighbor])
                    {
                        domains[neighbor] = next;
                        GrowthScheduleWfc(pending, versions, neighbor, next);
                        if (!queued[neighbor]) { queued[neighbor] = true; queue.Enqueue(neighbor); }
                    }
                }
            }
        }

        private static double GrowthEdgeError(int[] a, int[] b, int tile, bool horizontal)
        {
            double error = 0;
            for (int i = 0; i < tile; i++)
            {
                int pa = horizontal ? a[i * tile + tile - 1] : a[(tile - 1) * tile + i];
                int pb = horizontal ? b[i * tile] : b[i];
                error += Math.Abs(R(pa) - R(pb)) + Math.Abs(G(pa) - G(pb)) + Math.Abs(B(pa) - B(pb));
            }
            return error / (tile * 3 * 255.0);
        }

        private static int[] GrowthWaveFunctionCollapse(int[] source, int width, int height, double[] p)
        {
            int[] preview = GrowthDownsample(source, width, height, out int w, out int h);
            int seed = (int)p[4];
            int tile = Math.Max(1, Math.Min((int)p[0], Math.Min(w, h)));
            int maxPatterns = 48;
            var positions = new List<int>();
            var seen = new HashSet<int>();
            int stride = Math.Max(Math.Max(1, tile / 3),
                (int)Math.Ceiling(Math.Sqrt((w - tile + 1d) * (h - tile + 1) / 640)));
            for (int y = 0; y <= h - tile && positions.Count < 1024; y += stride)
            {
                for (int x = 0; x <= w - tile && positions.Count < 1024; x += stride)
                {
                    int index = y * w + x;
                    if (seen.Add(index)) positions.Add(index);
                }
            }
            int attempts = maxPatterns * (12 + (int)p[3]);
            for (int attempt = 0; attempt < attempts && positions.Count < 1024; attempt++)
            {
                int x = Math.Min(w - tile, (int)(DenpaHash01(attempt, 11, seed + 17) * (w - tile + 1)));
                int y = Math.Min(h - tile, (int)(DenpaHash01(attempt, 29, seed + 23) * (h - tile + 1)));
                int index = y * w + x;
                if (seen.Add(index)) positions.Add(index);
            }
            if (positions.Count == 0) positions.Add(0);
            positions.Sort((a, b) =>
            {
                int ax = a % w, ay = a / w, bx = b % w, by = b / w;
                double ha = DenpaHash01(ax, ay, seed + 101);
                double hb = DenpaHash01(bx, by, seed + 101);
                int cmp = ha.CompareTo(hb);
                return cmp != 0 ? cmp : a.CompareTo(b);
            });
            if (positions.Count > maxPatterns) positions.RemoveRange(maxPatterns, positions.Count - maxPatterns);
            int patternCount = positions.Count;
            var patterns = new int[patternCount][];
            for (int pattern = 0; pattern < patternCount; pattern++)
            {
                if ((pattern & 7) == 0) CheckRenderCancellation();
                int start = positions[pattern];
                int sx = start % w, sy = start / w;
                var pixels = new int[tile * tile];
                for (int y = 0; y < tile; y++)
                    for (int x = 0; x < tile; x++)
                        pixels[y * tile + x] = preview[(sy + y) * w + sx + x];
                patterns[pattern] = pixels;
            }

            var right = new ulong[patternCount];
            var down = new ulong[patternCount];
            var rightError = new double[patternCount, patternCount];
            var downError = new double[patternCount, patternCount];
            double strictness = DenpaClamp01(p[2] / 100.0);
            double threshold = 0.008 + (1 - strictness) * 0.17 - (int)p[3] * 0.0007;
            threshold = Math.Max(0.004, threshold);
            for (int a = 0; a < patternCount; a++)
            {
                if ((a & 7) == 0) CheckRenderCancellation();
                double bestRight = double.MaxValue, bestDown = double.MaxValue;
                int bestRightIndex = a, bestDownIndex = a;
                for (int b = 0; b < patternCount; b++)
                {
                    double er = rightError[a, b] = GrowthEdgeError(patterns[a], patterns[b], tile, true);
                    double ed = downError[a, b] = GrowthEdgeError(patterns[a], patterns[b], tile, false);
                    if (er < threshold) right[a] |= 1UL << b;
                    if (ed < threshold) down[a] |= 1UL << b;
                    if (er < bestRight) { bestRight = er; bestRightIndex = b; }
                    if (ed < bestDown) { bestDown = ed; bestDownIndex = b; }
                }
                right[a] |= (1UL << a) | (1UL << bestRightIndex);
                down[a] |= (1UL << a) | (1UL << bestDownIndex);
            }
            var left = new ulong[patternCount];
            var up = new ulong[patternCount];
            for (int a = 0; a < patternCount; a++)
            {
                for (int b = 0; b < patternCount; b++)
                {
                    if ((right[a] & (1UL << b)) != 0) left[b] |= 1UL << a;
                    if ((down[a] & (1UL << b)) != 0) up[b] |= 1UL << a;
                }
            }

            double outputScale = Math.Max(0.25, p[1] / 100.0);
            int maxCellsX = Math.Max(1, 256 / tile);
            int maxCellsY = Math.Max(1, 256 / tile);
            int gridWidth = Math.Max(1, Math.Min(maxCellsX, (int)Math.Round(w * outputScale / tile)));
            int gridHeight = Math.Max(1, Math.Min(maxCellsY, (int)Math.Round(h * outputScale / tile)));
            int cells = gridWidth * gridHeight;
            ulong allMask = patternCount >= 64 ? ulong.MaxValue : (1UL << patternCount) - 1;
            var domains = new ulong[cells];
            var assigned = new bool[cells];
            var usage = new int[patternCount];
            var versions = new int[cells];
            var pending = new PriorityQueue<(int Index, int Version), long>();
            var queue = new Queue<int>();
            var queued = new bool[cells];
            int zoneSize = Math.Max(6, Math.Min(gridWidth, gridHeight) / 4);
            for (int i = 0; i < cells; i++)
            {
                domains[i] = allMask;
                int x = i % gridWidth, y = i / gridWidth;
                if (strictness < .95 && x % zoneSize == zoneSize / 2 && y % zoneSize == zoneSize / 2)
                {
                    int anchor = (int)(DenpaHash(x / zoneSize, y / zoneSize, seed + 901) % (uint)patternCount);
                    domains[i] = 1UL << anchor;
                }
                queued[i] = true;
                queue.Enqueue(i);
                GrowthScheduleWfc(pending, versions, i, domains[i]);
            }
            GrowthPropagateWfc(domains, queue, queued, pending, versions,
                gridWidth, gridHeight, left, right, up, down, allMask);

            int iterations = Math.Max(1, (int)p[3]);
            int batchSize = Math.Max(1, (cells + iterations - 1) / iterations);
            int collapsed = 0, sincePropagation = 0;
            while (collapsed < cells)
            {
                if ((collapsed & 255) == 0) CheckRenderCancellation();
                if (sincePropagation == 0)
                    GrowthPropagateWfc(domains, queue, queued, pending, versions,
                        gridWidth, gridHeight, left, right, up, down, allMask);
                int index = -1;
                while (pending.Count > 0)
                {
                    var entry = pending.Dequeue();
                    if (!assigned[entry.Index] && versions[entry.Index] == entry.Version)
                    {
                        index = entry.Index;
                        break;
                    }
                }
                if (index < 0)
                {
                    for (int i = 0; i < cells; i++)
                    {
                        if (!assigned[i]) { index = i; break; }
                    }
                }
                if (index < 0) break;
                int x = index % gridWidth, y = index / gridWidth;
                ulong domain = domains[index];
                if (domain == 0) domain = allMask;
                int chosen = -1;
                double bestScore = double.NegativeInfinity;
                ulong remaining = domain;
                while (remaining != 0)
                {
                    int candidate = BitOperations.TrailingZeroCount(remaining);
                    ulong bit = 1UL << candidate;
                    remaining &= remaining - 1;
                    double support = 0;
                    if (x > 0) support += BitOperations.PopCount(right[candidate] & domains[index - 1]);
                    if (x + 1 < gridWidth) support += BitOperations.PopCount(left[candidate] & domains[index + 1]);
                    if (y > 0) support += BitOperations.PopCount(down[candidate] & domains[index - gridWidth]);
                    if (y + 1 < gridHeight) support += BitOperations.PopCount(up[candidate] & domains[index + gridWidth]);
                    double seam = 0, repeats = 0;
                    if (x > 0 && assigned[index - 1])
                    {
                        int neighbor = BitOperations.TrailingZeroCount(domains[index - 1]);
                        seam += rightError[neighbor, candidate];
                        if (neighbor == candidate) repeats++;
                    }
                    if (y > 0 && assigned[index - gridWidth])
                    {
                        int neighbor = BitOperations.TrailingZeroCount(domains[index - gridWidth]);
                        seam += downError[neighbor, candidate];
                        if (neighbor == candidate) repeats++;
                    }
                    if (x + 1 < gridWidth && assigned[index + 1])
                    {
                        int neighbor = BitOperations.TrailingZeroCount(domains[index + 1]);
                        seam += rightError[candidate, neighbor];
                        if (neighbor == candidate) repeats++;
                    }
                    if (y + 1 < gridHeight && assigned[index + gridWidth])
                    {
                        int neighbor = BitOperations.TrailingZeroCount(domains[index + gridWidth]);
                        seam += downError[candidate, neighbor];
                        if (neighbor == candidate) repeats++;
                    }
                    double score = support / patternCount * .22 - seam * (1 + strictness * 3)
                        - repeats * (1 - strictness) * .64 - Math.Log(1 + usage[candidate]) * .26
                        + DenpaHash01(candidate, index, seed + 503);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        chosen = candidate;
                    }
                }
                if (chosen < 0) chosen = BitOperations.TrailingZeroCount(domain);
                domains[index] = 1UL << chosen;
                assigned[index] = true;
                usage[chosen]++;
                collapsed++;
                sincePropagation++;
                if (x > 0)
                {
                    GrowthScheduleWfc(pending, versions, index - 1, domains[index - 1]);
                    if (!queued[index - 1]) { queued[index - 1] = true; queue.Enqueue(index - 1); }
                }
                if (x + 1 < gridWidth)
                {
                    GrowthScheduleWfc(pending, versions, index + 1, domains[index + 1]);
                    if (!queued[index + 1]) { queued[index + 1] = true; queue.Enqueue(index + 1); }
                }
                if (y > 0)
                {
                    GrowthScheduleWfc(pending, versions, index - gridWidth, domains[index - gridWidth]);
                    if (!queued[index - gridWidth]) { queued[index - gridWidth] = true; queue.Enqueue(index - gridWidth); }
                }
                if (y + 1 < gridHeight)
                {
                    GrowthScheduleWfc(pending, versions, index + gridWidth, domains[index + gridWidth]);
                    if (!queued[index + gridWidth]) { queued[index + gridWidth] = true; queue.Enqueue(index + gridWidth); }
                }
                if (sincePropagation >= batchSize)
                {
                    GrowthPropagateWfc(domains, queue, queued, pending, versions,
                        gridWidth, gridHeight, left, right, up, down, allMask);
                    sincePropagation = 0;
                }
            }

            int generatedWidth = gridWidth * tile;
            int generatedHeight = gridHeight * tile;
            var generated = new int[generatedWidth * generatedHeight];
            for (int y = 0; y < gridHeight; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                for (int x = 0; x < gridWidth; x++)
                {
                    int cell = y * gridWidth + x;
                    ulong domain = domains[cell];
                    int pattern = domain == 0 ? 0 : BitOperations.TrailingZeroCount(domain);
                    int[] pixels = patterns[pattern];
                    for (int py = 0; py < tile; py++)
                        for (int px = 0; px < tile; px++)
                            generated[(y * tile + py) * generatedWidth + x * tile + px] = pixels[py * tile + px];
                }
            }
            return GrowthUpsample(generated, generatedWidth, generatedHeight, source, width, height);
        }

        private static int[] GrowthLichtenbergGrowth(int[] source, int width, int height, double[] p)
        {
            int[] preview = GrowthDownsample(source, width, height, out int w, out int h);
            int n = w * h;
            int seed = (int)p[5];
            double charge = DenpaClamp01(p[0] / 100.0);
            double threshold = DenpaClamp01(p[1] / 100.0);
            double branchBias = DenpaClamp01(p[2] / 100.0);
            int steps = (int)p[3];
            double dischargeWidth = Math.Max(1, (int)p[4]);
            if (charge <= 0) return (int[])source.Clone();
            bool hasImage = DenpaHasPixels(preview);
            var luma = new float[n];
            int seedIndex = 0;
            double bestSeed = double.NegativeInfinity;
            for (int y = 0; y < h; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    luma[i] = (float)(hasImage ? DenpaLuma(preview[i]) : .35 + DenpaFbm(x * .046, y * .046, seed + 83, 3) * .58);
                    double u = (x + .5) / w - .5, v = (y + .5) / h - .5;
                    double score = luma[i] * .45 - (u * u + v * v) + DenpaHash01(x, y, seed + 71) * .002;
                    if (score > bestSeed) { bestSeed = score; seedIndex = i; }
                }
            }
            float[] field = GrowthBlurField(luma, w, h, 5);
            var visited = new bool[n];
            var distance = new float[n];
            var energy = new float[n];
            for (int i = 0; i < n; i++) distance[i] = float.MaxValue;
            double radius = Math.Max(0.65, dischargeWidth * 0.6);
            int seedX = seedIndex % w, seedY = seedIndex / w;
            visited[seedIndex] = true;
            GrowthStampSegment(distance, energy, w, h, seedX, seedY, seedX, seedY,
                radius * 1.4, 1.0);
            double seedAngle = DenpaHash01(seedX, seedY, seed + 109) * Math.PI * 2;
            var tips = new List<GrowthPathTip>();
            for (int spoke = 0; spoke < 5; spoke++)
            {
                double angle = seedAngle + spoke * Math.Tau / 5;
                tips.Add(new GrowthPathTip
                {
                    X = seedX,
                    Y = seedY,
                    Dx = Math.Cos(angle),
                    Dy = Math.Sin(angle),
                    Life = steps
                });
            }
            var random = new Random(unchecked(seed * 3571 + 7));
            int[] dxs = { -1, 0, 1, -1, 1, -1, 0, 1 };
            int[] dys = { -1, -1, -1, 0, 0, 1, 1, 1 };

            for (int step = 0; step < steps; step++)
            {
                CheckRenderCancellation();
                int activeCount = tips.Count;
                for (int tipIndex = 0; tipIndex < activeCount; tipIndex++)
                {
                    GrowthPathTip tip = tips[tipIndex];
                    if (tip.Life <= 0) continue;
                    int cx = (int)Math.Round(tip.X), cy = (int)Math.Round(tip.Y);
                    double bestScore = double.NegativeInfinity;
                    int bestX = -1, bestY = -1;
                    for (int direction = 0; direction < 8; direction++)
                    {
                        int nx = cx + dxs[direction], ny = cy + dys[direction];
                        if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                        int ni = ny * w + nx;
                        if (visited[ni]) continue;
                        double length = Math.Sqrt(dxs[direction] * dxs[direction] + dys[direction] * dys[direction]);
                        double alignment = (dxs[direction] * tip.Dx + dys[direction] * tip.Dy) / length;
                        double outward = ((nx - seedX) * tip.Dx + (ny - seedY) * tip.Dy)
                            / Math.Max(1, Math.Sqrt((nx - seedX) * (nx - seedX) + (ny - seedY) * (ny - seedY)));
                        double score = field[ni] * (0.32 + charge * .8)
                            + alignment * .55 + outward * .48
                            + DenpaHash01(nx, ny, seed + step * 997 + tipIndex * 41) * 0.38
                            - threshold * (1 - field[ni]) * 0.38;
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestX = nx;
                            bestY = ny;
                        }
                    }
                    if (bestX < 0 || bestScore < 0.04 + threshold * 0.16) continue;
                    int nextIndex = bestY * w + bestX;
                    double oldX = tip.X, oldY = tip.Y;
                    double dx = bestX - oldX, dy = bestY - oldY;
                    double moveLength = Math.Sqrt(dx * dx + dy * dy);
                    if (moveLength < 1e-8) continue;
                    tip.X = bestX;
                    tip.Y = bestY;
                    tip.Dx = tip.Dx * 0.62 + dx / moveLength * 0.38;
                    tip.Dy = tip.Dy * 0.62 + dy / moveLength * 0.38;
                    double directionLength = Math.Sqrt(tip.Dx * tip.Dx + tip.Dy * tip.Dy);
                    tip.Dx /= directionLength;
                    tip.Dy /= directionLength;
                    tip.Life--;
                    visited[nextIndex] = true;
                    GrowthStampSegment(distance, energy, w, h, oldX, oldY, bestX, bestY,
                        radius * (0.75 + field[nextIndex] * 0.5), 0.75 + charge * 0.5);
                    double branchChance = branchBias * (.05 + field[nextIndex] * .28);
                    if (tip.Life > 1 && tips.Count < 192 && random.NextDouble() < branchChance)
                    {
                        double sign = random.NextDouble() < 0.5 ? -1 : 1;
                        double angle = Math.Atan2(tip.Dy, tip.Dx)
                            + sign * (0.5 + random.NextDouble() * 0.9);
                        tips.Add(new GrowthPathTip
                        {
                            X = bestX,
                            Y = bestY,
                            Dx = Math.Cos(angle),
                            Dy = Math.Sin(angle),
                            Life = Math.Max(1, (int)(tip.Life * .58))
                        });
                    }
                }
            }

            float[] glow = GrowthBlurField(energy, w, h, 3);
            var result = new int[n];
            for (int y = 0; y < h; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    double core = 1 - GrowthSmoothStep(radius * 0.15, radius, distance[i]);
                    double halo = Math.Min(.8, glow[i] * (.55 + charge * .8));
                    result[i] = Px.Over(DenpaInk(0x5425E5, halo),
                        DenpaInk(0xE7F9FF, core * (.62 + charge * .38)));
                }
            }
            return DenpaCompositeInk(result, w, h, source, width, height);
        }

        private static int[] GrowthPhysarumSimulation(int[] source, int width, int height, double[] p)
        {
            int[] preview = GrowthDownsample(source, width, height, out int w, out int h);
            int n = w * h;
            int seed = (int)p[6];
            int agentCount = Math.Max(100, Math.Min(20000, (int)p[0]));
            double sensorAngle = DenpaClamp(p[1], 5, 90) * Math.PI / 180.0;
            double sensorDistance = DenpaClamp(p[2], 1, 20);
            double deposit = DenpaClamp01(p[3] / 100.0);
            double evaporation = DenpaClamp01(p[4] / 100.0);
            double trailGain = Math.Max(0, p[5] / 100.0);
            if (deposit <= 0 || trailGain <= 0) return (int[])source.Clone();
            bool hasImage = DenpaHasPixels(preview);
            var attractant = new float[n];
            for (int y = 0; y < h; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    DenpaSobel(preview, w, h, x, y, out double gx, out double gy);
                    double edge = Math.Min(1, Math.Sqrt(gx * gx + gy * gy));
                    attractant[i] = (float)(hasImage
                        ? DenpaClamp01(.06 + DenpaLuma(preview[i]) * .69 + edge * .22)
                        : DenpaFbm(x * .031, y * .031, seed + 151, 3));
                }
            }
            attractant = GrowthBlurField(attractant, w, h, 2);
            var random = new Random(unchecked(seed * 6151 + 19));
            var agentX = new float[agentCount];
            var agentY = new float[agentCount];
            var heading = new float[agentCount];
            int colonyCount = Math.Clamp((int)Math.Ceiling(Math.Sqrt(agentCount) / 4), 3, 30);
            var colonies = new (double X, double Y)[colonyCount];
            for (int colony = 0; colony < colonyCount; colony++)
            {
                double baseX = DenpaHash01(colony, 17, seed) * w;
                double baseY = DenpaHash01(colony, 23, seed) * h;
                double x = baseX, y = baseY, best = -1;
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    double cx = DenpaClamp(baseX + (random.NextDouble() - .5) * w * .2, 0, w - 1);
                    double cy = DenpaClamp(baseY + (random.NextDouble() - .5) * h * .2, 0, h - 1);
                    double score = GrowthSampleField(attractant, w, h, cx, cy);
                    if (score > best) { best = score; x = cx; y = cy; }
                }
                colonies[colony] = (x, y);
            }
            for (int agent = 0; agent < agentCount; agent++)
            {
                if ((agent & 2047) == 0) CheckRenderCancellation();
                int colony = agent % colonyCount;
                var (cx, cy) = colonies[colony];
                double angle = (agent / colonyCount % 7) * Math.Tau / 7 + colony + random.NextDouble() * .45;
                double radius = random.NextDouble() * Math.Min(w, h) * .044;
                agentX[agent] = (float)DenpaClamp(cx + Math.Cos(angle) * radius, 0, w - 1);
                agentY[agent] = (float)DenpaClamp(cy + Math.Sin(angle) * radius, 0, h - 1);
                heading[agent] = (float)angle;
            }

            var trail = new float[n];
            var nextTrail = new float[n];
            double speed = 0.7 + sensorDistance * 0.075;
            int steps = agentCount <= 6000 ? 108 : 84;
            for (int step = 0; step < steps; step++)
            {
                CheckRenderCancellation();
                for (int agent = 0; agent < agentCount; agent++)
                {
                    if ((agent & 2047) == 0) CheckRenderCancellation();
                    double x = agentX[agent], y = agentY[agent], angle = heading[agent];
                    double leftAngle = angle - sensorAngle;
                    double rightAngle = angle + sensorAngle;
                    double lx = x + Math.Cos(leftAngle) * sensorDistance;
                    double ly = y + Math.Sin(leftAngle) * sensorDistance;
                    double fx = x + Math.Cos(angle) * sensorDistance;
                    double fy = y + Math.Sin(angle) * sensorDistance;
                    double rx = x + Math.Cos(rightAngle) * sensorDistance;
                    double ry = y + Math.Sin(rightAngle) * sensorDistance;
                    double left = GrowthSampleField(trail, w, h, lx, ly) * 1.5
                        + GrowthSampleField(attractant, w, h, lx, ly) * 0.75;
                    double forward = GrowthSampleField(trail, w, h, fx, fy) * 1.5
                        + GrowthSampleField(attractant, w, h, fx, fy) * 0.75;
                    double right = GrowthSampleField(trail, w, h, rx, ry) * 1.5
                        + GrowthSampleField(attractant, w, h, rx, ry) * 0.75;
                    if (forward >= left && forward >= right)
                    {
                        angle += (random.NextDouble() - .5) * .055;
                    }
                    else if (left > right)
                    {
                        angle += sensorAngle * (.65 + random.NextDouble() * .45);
                    }
                    else
                    {
                        angle -= sensorAngle * (.65 + random.NextDouble() * .45);
                    }
                    angle += (random.NextDouble() - 0.5) * 0.12;
                    x += Math.Cos(angle) * speed;
                    y += Math.Sin(angle) * speed;
                    x = (x % w + w) % w;
                    y = (y % h + h) % h;
                    agentX[agent] = (float)x;
                    agentY[agent] = (float)y;
                    heading[agent] = (float)angle;
                    int ix = Cp((int)Math.Floor(x), w);
                    int iy = Cp((int)Math.Floor(y), h);
                    int index = iy * w + ix;
                    trail[index] = Math.Min(4f, trail[index] + (float)(deposit * (0.35 + attractant[index])));
                }
                double decay = 1 - evaporation;
                for (int y = 0; y < h; y++)
                {
                    if ((y & 15) == 0) CheckRenderCancellation();
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        int i = row + x;
                        double diffuse = (trail[row + Math.Max(0, x - 1)]
                            + trail[row + Math.Min(w - 1, x + 1)]
                            + trail[Math.Max(0, y - 1) * w + x]
                            + trail[Math.Min(h - 1, y + 1) * w + x]) * 0.25;
                        nextTrail[i] = (float)Math.Min(4, (trail[i] * 0.88 + diffuse * 0.12) * decay);
                    }
                }
                var swap = trail;
                trail = nextTrail;
                nextTrail = swap;
            }

            var result = new int[n];
            for (int y = 0; y < h; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    double t = GrowthSmoothStep(.045, .97, Math.Sqrt(trail[i] * trailGain));
                    double a = attractant[i];
                    result[i] = DenpaInk(Pk(255, 65 + t * 139 + a * 34, 124 + 122 * t, 34 + 125 * t), t * .94);
                }
            }
            return DenpaCompositeInk(result, w, h, source, width, height);
        }
    }
}
