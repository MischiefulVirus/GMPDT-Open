using System;
using System.Collections.Generic;

namespace PaintClone
{
    public static partial class Fx
    {
        internal static IEnumerable<Effect> DenpaComputationalEffects()
        {
            yield return new Effect
            {
                Name = "Gradient Domain Reconstruction",
                Cat = "Denpa",
                Description = "Displaces and quantizes image gradients, then reconstructs luminance with a Jacobi Poisson solver.",
                Ps = new[]
                {
                    P("Gradient twist", -180, 180, 83),
                    P("Displacement", 0, 100, 38),
                    P("Quantization", 0, 100, 32),
                    P("Solver iterations", 8, 160, 56),
                    P("Edge preservation %", 0, 100, 25),
                    P("Seed", 1, 99999, 42)
                },
                Run = (s, w, h, p) => ComputeGradientDomain(s, w, h, p)
            };
            yield return new Effect
            {
                Name = "Optimal Transport",
                Cat = "Denpa",
                Description = "Maps coarse color histograms with an entropic Sinkhorn transport plan and spatial coherence.",
                Ps = new[]
                {
                    P("Transport strength %", 0, 100, 86),
                    P("Regularization", 0.03, 1.5, 0.08, false),
                    P("Histogram bins", 4, 64, 24),
                    P("Spatial coherence %", 0, 100, 74),
                    P("Iterations", 1, 64, 24),
                    P("Seed", 1, 99999, 42)
                },
                Run = (s, w, h, p) => ComputeOptimalTransport(s, w, h, p)
            };
            yield return new Effect
            {
                Name = "Differential Growth",
                Cat = "Denpa",
                DrawsOnEmptyLayer = true,
                Description = "Grows branching curves along image features. On an empty layer, spreads a seeded root network.",
                Ps = new[]
                {
                    P("Growth nodes", 32, 4000, 850),
                    P("Branch angle", 5, 80, 26),
                    P("Segment length", 1, 16, 5),
                    P("Repulsion radius", 1, 40, 9),
                    P("Feature attraction %", 0, 100, 68),
                    P("Seed", 1, 99999, 42)
                },
                Run = (s, w, h, p) => ComputeDifferentialGrowth(s, w, h, p)
            };
            yield return new Effect
            {
                Name = "Image Turing Machine",
                Cat = "Denpa",
                Description = "Turns coarse image regions into cellular states and instructions, then evolves a 2D rule system.",
                Ps = new[]
                {
                    DenpaChoice("Rule set", 0, "Cyclic totalistic", "Excitable waves", "Majority memory", "Competing waves"),
                    P("State count", 2, 16, 6),
                    P("Steps", 1, 96, 32),
                    P("Cell size", 1, 24, 4),
                    P("Instruction gain %", 0, 100, 65),
                    P("Seed", 1, 99999, 42)
                },
                Run = (s, w, h, p) => ComputeImageTuringMachine(s, w, h, p)
            };
            yield return new Effect
            {
                Name = "Wave Interference",
                Cat = "Denpa",
                DrawsOnEmptyLayer = true,
                Description = "Draws interference fringes from bright image features or seeded emitters on an empty layer.",
                Ps = new[]
                {
                    P("Emitter count", 1, 64, 14),
                    P("Wavelength", 4, 128, 28),
                    P("Phase offset", 0, 360, 35),
                    P("Falloff", 0.2, 3.0, 1.0, false),
                    P("Field gain %", 0, 200, 115),
                    P("Seed", 1, 99999, 42)
                },
                Run = (s, w, h, p) => ComputeWaveInterference(s, w, h, p)
            };
            yield return new Effect
            {
                Name = "Phototropic Growth",
                Cat = "Denpa",
                DrawsOnEmptyLayer = true,
                Description = "Grows light-seeking branches toward image features or a seeded field on an empty layer.",
                Ps = new[]
                {
                    P("Agent count", 1, 384, 72),
                    P("Growth steps", 4, 160, 64),
                    P("Sensing radius", 4, 64, 22),
                    P("Phototropism %", 0, 100, 78),
                    P("Branching %", 0, 100, 42),
                    P("Seed", 1, 99999, 42)
                },
                Run = (s, w, h, p) => ComputePhototropicGrowth(s, w, h, p)
            };
        }

        private static int[] ComputeGradientDomain(int[] source, int width, int height, double[] p)
        {
            CheckRenderCancellation();
            int twist = (int)p[0];
            int displacement = (int)p[1];
            int quantization = (int)p[2];
            int iterations = (int)p[3];
            int edgePreservation = (int)p[4];
            int seed = (int)p[5];
            if (width == 1 && height == 1) return (int[])source.Clone();

            int[] src = ComputePreview(source, width, height, 256, out int pw, out int ph);
            int n = pw * ph;
            var gx = new double[n];
            var gy = new double[n];
            var alteredX = new double[n];
            var alteredY = new double[n];
            var luma = new double[n];

            for (int y = 0; y < ph; y++)
            {
                if ((y & 15) == 0) CheckRenderCancellation();
                for (int x = 0; x < pw; x++)
                {
                    int i = y * pw + x;
                    luma[i] = DenpaLuma(src[i]);
                    gx[i] = DenpaLuma(src[y * pw + Math.Min(x + 1, pw - 1)]) - luma[i];
                    gy[i] = DenpaLuma(src[Math.Min(y + 1, ph - 1) * pw + x]) - luma[i];
                }
            }

            double displacementAmount = displacement / 100.0 * Math.Min(pw, ph) * 0.35;
            double twistRadians = twist * Math.PI / 180.0;
            double quantum = quantization / 100.0 * 0.22;
            double preserve = edgePreservation / 100.0;

            for (int y = 0; y < ph; y++)
            {
                if ((y & 15) == 0) CheckRenderCancellation();
                for (int x = 0; x < pw; x++)
                {
                    int i = y * pw + x;
                    double flow = DenpaFbm(x * 0.035, y * 0.035, seed, 3);
                    double cross = DenpaFbm(x * 0.043 + 31.7, y * 0.041 - 17.2, seed + 7919, 2);
                    double dx = displacementAmount * ((flow - 0.5) * 1.8 - gy[i] * 0.25);
                    double dy = displacementAmount * ((cross - 0.5) * 1.8 + gx[i] * 0.25);
                    double sx = ComputeSampleField(gx, pw, ph, x + dx, y + dy);
                    double sy = ComputeSampleField(gy, pw, ph, x + dx, y + dy);
                    double angle = twistRadians * (0.3 + 0.7 * cross) +
                        displacementAmount * 0.006 * Math.Sin((x + y) * 0.05);
                    double cs = Math.Cos(angle), sn = Math.Sin(angle);
                    double rx = sx * cs - sy * sn;
                    double ry = sx * sn + sy * cs;
                    if (quantum > 0.00001)
                    {
                        rx = Math.Round(rx / quantum) * quantum;
                        ry = Math.Round(ry / quantum) * quantum;
                    }
                    double edge = Math.Min(1.0, Math.Sqrt(gx[i] * gx[i] + gy[i] * gy[i]) * 3.5);
                    double keep = preserve * edge;
                    alteredX[i] = DenpaMix(rx, gx[i], keep);
                    alteredY[i] = DenpaMix(ry, gy[i], keep);
                }
            }

            var field = new double[n];
            var next = new double[n];
            double sourceMean = 0;
            for (int i = 0; i < n; i++)
            {
                field[i] = luma[i];
                sourceMean += field[i];
            }
            sourceMean /= n;

            for (int iteration = 0; iteration < iterations; iteration++)
            {
                CheckRenderCancellation();
                for (int y = 0; y < ph; y++)
                {
                    if ((y & 15) == 0) CheckRenderCancellation();
                    for (int x = 0; x < pw; x++)
                    {
                        int i = y * pw + x;
                        if (x == 0 || y == 0 || x == pw - 1 || y == ph - 1)
                        {
                            next[i] = luma[i];
                            continue;
                        }
                        double divergence = alteredX[i] - alteredX[i - 1] + alteredY[i] - alteredY[i - pw];
                        next[i] = (field[i - 1] + field[i + 1] + field[i - pw] + field[i + pw] - divergence) * 0.25;
                    }
                }
                var swap = field;
                field = next;
                next = swap;
            }

            double fieldMean = 0;
            for (int i = 0; i < n; i++) fieldMean += field[i];
            fieldMean /= n;
            double meanCorrection = DenpaClamp(sourceMean - fieldMean, -.38, .38);

            var result = new int[n];
            for (int i = 0; i < n; i++)
            {
                double delta = (field[i] + meanCorrection - luma[i]) * 255;
                result[i] = Pk(A(src[i]), R(src[i]) + delta, G(src[i]) + delta, B(src[i]) + delta);
            }
            return ComputeCompositePreview(result, pw, ph, source, width, height, 1.0);
        }

        private static int[] ComputeOptimalTransport(int[] source, int width, int height, double[] p)
        {
            CheckRenderCancellation();
            int strength = (int)p[0];
            double regularization = p[1];
            int bins = (int)p[2];
            int coherence = (int)p[3];
            int iterations = (int)p[4];
            int seed = (int)p[5];
            if (strength <= 0) return (int[])source.Clone();

            int[] src = ComputePreview(source, width, height, 24, out int cw, out int ch);
            int n = cw * ch;
            if (n <= 1) return (int[])source.Clone();

            var target = new int[n];
            int rotation = seed & 3;
            bool flip = ((seed >> 1) & 1) != 0;
            int shiftX = (int)(DenpaHash(seed, 5, 17) % (uint)cw);
            int shiftY = (int)(DenpaHash(seed, 9, 23) % (uint)ch);
            for (int y = 0; y < ch; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                for (int x = 0; x < cw; x++)
                {
                    double u = cw <= 1 ? 0.0 : x / (double)(cw - 1);
                    double v = ch <= 1 ? 0.0 : y / (double)(ch - 1);
                    double ru = u, rv = v;
                    switch (rotation)
                    {
                        case 1: ru = 1.0 - v; rv = u; break;
                        case 2: ru = 1.0 - u; rv = 1.0 - v; break;
                        case 3: ru = v; rv = 1.0 - u; break;
                    }
                    if (flip) ru = 1.0 - ru;
                    int rx = (int)Math.Round(ru * (cw - 1));
                    int ry = (int)Math.Round(rv * (ch - 1));
                    rx = (rx + shiftX) % cw;
                    ry = (ry + shiftY) % ch;
                    target[y * cw + x] = src[ry * cw + rx];
                }
            }

            var redValues = new int[n];
            var greenValues = new int[n];
            var blueValues = new int[n];
            for (int i = 0; i < n; i++)
            {
                redValues[i] = R(target[i]);
                greenValues[i] = G(target[i]);
                blueValues[i] = B(target[i]);
            }
            int[] redLut = ComputeHistogramLut(redValues, bins, 0.35);
            int[] greenLut = ComputeHistogramLut(greenValues, bins, 0.35);
            int[] blueLut = ComputeHistogramLut(blueValues, bins, 0.35);
            for (int i = 0; i < n; i++)
                target[i] = Pk(A(target[i]), redLut[R(target[i])], greenLut[G(target[i])], blueLut[B(target[i])]);

            var kernel = new double[n * n];
            double minimumCost = double.MaxValue;
            double spatialWeight = coherence / 100.0 * 1.4;
            for (int i = 0; i < n; i++)
            {
                if ((i & 31) == 0) CheckRenderCancellation();
                int xi = i % cw, yi = i / cw;
                int sourcePixel = src[i];
                int sourceR = ComputeQuantizeChannel(R(sourcePixel), bins);
                int sourceG = ComputeQuantizeChannel(G(sourcePixel), bins);
                int sourceB = ComputeQuantizeChannel(B(sourcePixel), bins);
                for (int j = 0; j < n; j++)
                {
                    int targetPixel = target[j];
                    double dr = (sourceR - ComputeQuantizeChannel(R(targetPixel), bins)) / 255.0;
                    double dg = (sourceG - ComputeQuantizeChannel(G(targetPixel), bins)) / 255.0;
                    double db = (sourceB - ComputeQuantizeChannel(B(targetPixel), bins)) / 255.0;
                    double dx = (xi - (j % cw)) / (double)Math.Max(1, cw - 1);
                    double dy = (yi - (j / cw)) / (double)Math.Max(1, ch - 1);
                    double cost = dr * dr + dg * dg + db * db + spatialWeight * Math.Sqrt(dx * dx + dy * dy);
                    kernel[i * n + j] = cost;
                    if (cost < minimumCost) minimumCost = cost;
                }
            }

            double inverseRegularization = 1.0 / Math.Max(0.015, regularization);
            for (int i = 0; i < kernel.Length; i++)
            {
                if ((i & 4095) == 0) CheckRenderCancellation();
                kernel[i] = Math.Exp(-(kernel[i] - minimumCost) * inverseRegularization);
            }

            var rowScale = new double[n];
            var columnScale = new double[n];
            double mass = 1.0 / n;
            for (int i = 0; i < n; i++)
            {
                rowScale[i] = mass;
                columnScale[i] = mass;
            }
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                CheckRenderCancellation();
                for (int i = 0; i < n; i++)
                {
                    if ((i & 63) == 0) CheckRenderCancellation();
                    double sum = 0;
                    int row = i * n;
                    for (int j = 0; j < n; j++) sum += kernel[row + j] * columnScale[j];
                    rowScale[i] = mass / Math.Max(1e-15, sum);
                }
                for (int j = 0; j < n; j++)
                {
                    if ((j & 63) == 0) CheckRenderCancellation();
                    double sum = 0;
                    for (int i = 0; i < n; i++) sum += kernel[i * n + j] * rowScale[i];
                    columnScale[j] = mass / Math.Max(1e-15, sum);
                }
            }

            var transported = new int[n];
            for (int i = 0; i < n; i++)
            {
                if ((i & 31) == 0) CheckRenderCancellation();
                double sum = 0, r = 0, g = 0, b = 0;
                int row = i * n;
                for (int j = 0; j < n; j++)
                {
                    double weight = kernel[row + j] * rowScale[i] * columnScale[j];
                    sum += weight;
                    r += weight * R(target[j]);
                    g += weight * G(target[j]);
                    b += weight * B(target[j]);
                }
                sum = Math.Max(1e-15, sum);
                transported[i] = Pk(A(src[i]), r / sum, g / sum, b / sum);
            }
            return ComputeCompositePreview(transported, cw, ch, source, width, height, strength / 100.0);
        }

        private static int[] ComputeDifferentialGrowth(int[] source, int width, int height, double[] p)
        {
            CheckRenderCancellation();
            int nodeLimit = (int)p[0];
            int branchAngle = (int)p[1];
            int segmentLength = (int)p[2];
            int repulsionRadius = (int)p[3];
            int attraction = (int)p[4];
            int seed = (int)p[5];
            if (nodeLimit <= 0) return (int[])source.Clone();

            int[] src = ComputePreview(source, width, height, 256, out int pw, out int ph);
            if (pw < 3 || ph < 3) return (int[])source.Clone();
            int n = pw * ph;
            var canvas = new int[n];
            bool hasImage = DenpaHasPixels(src);

            var candidates = new List<ComputeRoot>();
            int sampleCount = Math.Max(96, Math.Min(512, n));
            for (int i = 0; i < sampleCount; i++)
            {
                double x = DenpaHash01(i, 2, seed) * (pw - 1);
                double y = DenpaHash01(i, 7, seed + 101) * (ph - 1);
                candidates.Add(new ComputeRoot
                {
                    X = x,
                    Y = y,
                    Score = hasImage ? ComputeFeatureScore(src, pw, ph, x, y)
                        : DenpaNoise(x * .035, y * .035, seed + 29),
                    Index = i
                });
            }
            candidates.Sort((a, b) =>
            {
                int comparison = b.Score.CompareTo(a.Score);
                return comparison != 0 ? comparison : a.Index.CompareTo(b.Index);
            });

            var roots = new List<ComputeRoot>();
            int rootCount = Math.Min(9, Math.Max(1, n / 96));
            double rootSpacing = Math.Max(2.0, Math.Min(pw, ph) * .19);
            foreach (ComputeRoot candidate in candidates)
            {
                bool clear = true;
                foreach (ComputeRoot root in roots)
                {
                    double dx = candidate.X - root.X, dy = candidate.Y - root.Y;
                    if (dx * dx + dy * dy < rootSpacing * rootSpacing)
                    {
                        clear = false;
                        break;
                    }
                }
                if (clear) roots.Add(candidate);
                if (roots.Count >= rootCount) break;
            }
            if (roots.Count == 0)
                roots.Add(new ComputeRoot { X = pw * 0.5, Y = ph * 0.5, Score = 0, Index = 0 });

            var tips = new List<ComputeTip>();
            for (int i = 0; i < roots.Count; i++)
            {
                ComputeRoot root = roots[i];
                double towardCenter = Math.Atan2(ph * 0.5 - root.Y, pw * 0.5 - root.X);
                double angle = towardCenter + (DenpaHash01(i, 31, seed) - 0.5) * 0.8;
                tips.Add(new ComputeTip
                {
                    X = root.X,
                    Y = root.Y,
                    Angle = angle,
                    Width = 2.15,
                    Generation = 0,
                    Energy = 24 + (int)(DenpaHash01(i, 37, seed) * 13)
                });
            }

            var points = new List<ComputePoint>();
            var spatial = new Dictionary<long, List<int>>();
            double branchRadians = branchAngle * Math.PI / 180.0;
            double attractionAmount = attraction / 100.0;
            int cellSize = Math.Max(1, repulsionRadius);
            int nodeCount = 0;
            double[] offsets = { -1.0, -0.65, -0.3, 0.0, 0.3, 0.65, 1.0 };

            while (tips.Count > 0 && nodeCount < nodeLimit)
            {
                CheckRenderCancellation();
                var nextTips = new List<ComputeTip>();
                for (int tipIndex = 0; tipIndex < tips.Count && nodeCount < nodeLimit; tipIndex++)
                {
                    if ((tipIndex & 31) == 0) CheckRenderCancellation();
                    ComputeTip tip = tips[tipIndex];
                    double bestScore = -1e100;
                    double bestAngle = tip.Angle;
                    double bestFeature = 0;
                    for (int option = 0; option < offsets.Length; option++)
                    {
                        double noise = (DenpaHash01(nodeCount, option, seed + 200) - 0.5) * 0.18;
                        double candidateAngle = tip.Angle + offsets[option] * branchRadians + noise;
                        double lookAhead = Math.Max(1.0, segmentLength * (0.8 + 0.4 * DenpaHash01(nodeCount, option + 11, seed)));
                        double cx = tip.X + Math.Cos(candidateAngle) * lookAhead;
                        double cy = tip.Y + Math.Sin(candidateAngle) * lookAhead;
                        bool outside = cx < 0 || cy < 0 || cx > pw - 1 || cy > ph - 1;
                        double feature = hasImage ? ComputeFeatureScore(src, pw, ph, cx, cy)
                            : DenpaNoise(cx * .031, cy * .031, seed + 41);
                        int sx = Cp((int)Math.Round(cx), pw);
                        int sy = Cp((int)Math.Round(cy), ph);
                        DenpaSobel(src, pw, ph, sx, sy, out double gradientX, out double gradientY);
                        double gradientAngle = Math.Atan2(gradientY, gradientX);
                        double gradientAlignment = Math.Cos(ComputeAngleDelta(candidateAngle, gradientAngle));
                        double repulsion = ComputeRepulsion(spatial, points, cx, cy, repulsionRadius);
                        double curl = (DenpaNoise(tip.X * .033, tip.Y * .033, seed + 211) - .5) * 1.2;
                        double score = attractionAmount * (feature * 1.45 + Math.Max(0, gradientAlignment) * .18) -
                            repulsion * 1.02 + Math.Cos(candidateAngle - tip.Angle - curl) * .55 - (outside ? 4.0 : 0.0);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestAngle = candidateAngle;
                            bestFeature = feature;
                        }
                    }

                    double stepLength = DenpaClamp(
                        segmentLength * (0.55 + 0.9 * bestFeature) / (1.0 + tip.Generation * 0.07),
                        0.5, segmentLength * 1.8);
                    int subdivisions = Math.Max(1, Math.Min(6, (int)Math.Ceiling(stepLength / 1.5)));
                    double x = tip.X, y = tip.Y, heading = bestAngle;
                    bool alive = true;
                    for (int subdivision = 0; subdivision < subdivisions; subdivision++)
                    {
                        heading += (DenpaHash01(nodeCount, subdivision, seed + 401) - 0.5) * 0.06;
                        double nx = x + Math.Cos(heading) * stepLength / subdivisions;
                        double ny = y + Math.Sin(heading) * stepLength / subdivisions;
                        if (nx < 0 || ny < 0 || nx > pw - 1 || ny > ph - 1)
                        {
                            alive = false;
                            break;
                        }
                        int local = DenpaSample(src, pw, ph, x, y, true);
                        int tint = FromHsl((315 + tip.Generation * 28 + seed % 40) % 360, .76, .72);
                        int color = Px.Lerp(tint, local | AM, A(local) / 4);
                        ComputeDrawSegment(canvas, pw, ph, x, y, nx, ny, color, .94, tip.Width);
                        x = nx;
                        y = ny;
                    }
                    if (!alive) continue;

                    points.Add(new ComputePoint { X = x, Y = y });
                    ComputeInsertPoint(spatial, points, points.Count - 1, cellSize);
                    nodeCount++;
                    int energy = tip.Energy - 1;
                    if (energy > 0)
                    {
                        nextTips.Add(new ComputeTip
                        {
                            X = x,
                            Y = y,
                            Angle = heading,
                            Width = Math.Max(0.5, tip.Width * 0.985),
                            Generation = tip.Generation,
                            Energy = energy
                        });
                    }

                    double branchChance = 0.115 + 0.23 * bestFeature;
                    if (nodeCount < nodeLimit && nextTips.Count < 160 &&
                        DenpaHash01(nodeCount, 77, seed) < branchChance)
                    {
                        double sign = DenpaHash01(nodeCount, 78, seed) < 0.5 ? -1.0 : 1.0;
                        double sideAngle = heading + sign * branchRadians *
                            (0.55 + 0.5 * DenpaHash01(nodeCount, 79, seed));
                        nextTips.Add(new ComputeTip
                        {
                            X = x,
                            Y = y,
                            Angle = sideAngle,
                            Width = Math.Max(0.45, tip.Width * 0.68),
                            Generation = tip.Generation + 1,
                            Energy = Math.Max(1, tip.Energy / 2)
                        });
                    }
                }
                tips = nextTips;
            }
            return DenpaCompositeInk(canvas, pw, ph, source, width, height);
        }

        private static int[] ComputeImageTuringMachine(int[] source, int width, int height, double[] p)
        {
            CheckRenderCancellation();
            int rule = (int)p[0];
            int stateCount = Math.Max(2, (int)p[1]);
            int steps = (int)p[2];
            int cellSize = Math.Max(1, (int)p[3]);
            int instructionGain = (int)p[4];
            int seed = (int)p[5];

            int[] src = ComputePreview(source, width, height, 256, out int pw, out int ph);
            int gw = (pw + cellSize - 1) / cellSize;
            int gh = (ph + cellSize - 1) / cellSize;
            int cells = gw * gh;
            var state = new byte[cells];
            var next = new byte[cells];
            var instruction = new int[cells];
            var cellColor = new int[cells];
            int seedPhase = (int)(DenpaHash(seed, 3, 19) % (uint)stateCount);

            for (int gy = 0; gy < gh; gy++)
            {
                if ((gy & 15) == 0) CheckRenderCancellation();
                int y0 = gy * cellSize;
                int y1 = Math.Min(ph, y0 + cellSize);
                for (int gx = 0; gx < gw; gx++)
                {
                    int x0 = gx * cellSize;
                    int x1 = Math.Min(pw, x0 + cellSize);
                    long r = 0, g = 0, b = 0;
                    int count = 0;
                    for (int y = y0; y < y1; y++)
                    {
                        int row = y * pw;
                        for (int x = x0; x < x1; x++)
                        {
                            int pixel = src[row + x];
                            r += R(pixel);
                            g += G(pixel);
                            b += B(pixel);
                            count++;
                        }
                    }
                    count = Math.Max(1, count);
                    int average = Pk(255, r / count, g / count, b / count);
                    int i = gy * gw + gx;
                    cellColor[i] = average;
                    double luminance = DenpaLuma(average);
                    int baseState = Math.Min(stateCount - 1, (int)(luminance * stateCount));
                    int centerX = Math.Min(pw - 1, x0 + (x1 - x0) / 2);
                    int centerY = Math.Min(ph - 1, y0 + (y1 - y0) / 2);
                    DenpaSobel(src, pw, ph, centerX, centerY, out double edgeX, out double edgeY);
                    int edgeInstruction = (int)Math.Min(3.0, Math.Sqrt(edgeX * edgeX + edgeY * edgeY) * 6.0);
                    int colorInstruction = ((R(average) + G(average) + B(average)) / 3) % stateCount;
                    int imageInstruction = (baseState + edgeInstruction + colorInstruction) % stateCount;
                    int jitter = (int)(DenpaHash(gx, gy, seed) % (uint)stateCount);
                    instruction[i] = (imageInstruction * instructionGain + jitter * (100 - instructionGain)) / 100;
                    state[i] = (byte)((baseState + seedPhase + instruction[i]) % stateCount);
                }
            }

            var left = new int[gw];
            var right = new int[gw];
            for (int x = 0; x < gw; x++)
            {
                left[x] = (x + gw - 1) % gw;
                right[x] = (x + 1) % gw;
            }
            var neighborCounts = new int[stateCount];
            for (int step = 0; step < steps; step++)
            {
                CheckRenderCancellation();
                for (int y = 0; y < gh; y++)
                {
                    if ((y & 15) == 0) CheckRenderCancellation();
                    int up = (y + gh - 1) % gh;
                    int down = (y + 1) % gh;
                    for (int x = 0; x < gw; x++)
                    {
                        int i = y * gw + x;
                        int neighborSum = 0;
                        if (rule is 0 or 3)
                        {
                            Array.Clear(neighborCounts, 0, stateCount);
                            for (int dy = -1; dy <= 1; dy++)
                            {
                                int ny = dy < 0 ? up : dy > 0 ? down : y;
                                for (int dx = -1; dx <= 1; dx++)
                                {
                                    if (dx == 0 && dy == 0) continue;
                                    int nx = dx < 0 ? left[x] : dx > 0 ? right[x] : x;
                                    neighborCounts[state[ny * gw + nx]]++;
                                }
                            }
                        }
                        else
                        {
                            for (int dy = -1; dy <= 1; dy++)
                            {
                                int ny = dy < 0 ? up : dy > 0 ? down : y;
                                for (int dx = -1; dx <= 1; dx++)
                                {
                                    if (dx == 0 && dy == 0) continue;
                                    int nx = dx < 0 ? left[x] : dx > 0 ? right[x] : x;
                                    neighborSum += state[ny * gw + nx];
                                }
                            }
                        }

                        int current = state[i];
                        int value;
                        switch (rule)
                        {
                            case 1:
                                value = current == 0
                                    ? (neighborSum > stateCount * 2 ? 1 : 0)
                                    : (current + 1) % stateCount;
                                break;
                            case 2:
                                value = ((neighborSum + 4) / 8 + current + instruction[i]) % stateCount;
                                break;
                            case 3:
                                int dominant = 0;
                                for (int k = 1; k < stateCount; k++)
                                    if (neighborCounts[k] > neighborCounts[dominant]) dominant = k;
                                value = (dominant + instruction[i] + 1) % stateCount;
                                break;
                            default:
                                int successor = (current + 1) % stateCount;
                                value = neighborCounts[successor] >= 1 + instruction[i] % 3 ? successor : current;
                                break;
                        }
                        next[i] = (byte)value;
                    }
                }
                var swap = state;
                state = next;
                next = swap;
            }

            var display = new int[pw * ph];
            for (int y = 0; y < ph; y++)
            {
                if ((y & 15) == 0) CheckRenderCancellation();
                int gy = Math.Min(gh - 1, y / cellSize);
                for (int x = 0; x < pw; x++)
                {
                    int gx = Math.Min(gw - 1, x / cellSize);
                    int i = gy * gw + gx;
                    int current = state[i];
                    double t = current / (double)(stateCount - 1);
                    int tint = FromHsl((current * 360.0 / stateCount + seedPhase * 29.0) % 360.0, 0.62, 0.2 + 0.42 * t);
                    int baseColor = cellColor[i];
                    double tintAmount = 0.35 + 0.4 * t;
                    display[y * pw + x] = Pk(A(src[y * pw + x]),
                        DenpaMix(R(baseColor) * 0.45, R(tint), tintAmount),
                        DenpaMix(G(baseColor) * 0.45, G(tint), tintAmount),
                        DenpaMix(B(baseColor) * 0.45, B(tint), tintAmount));
                }
            }
            return ComputeCompositePreview(display, pw, ph, source, width, height, 1.0);
        }

        private static int[] ComputeWaveInterference(int[] source, int width, int height, double[] p)
        {
            CheckRenderCancellation();
            int emitterCount = (int)p[0];
            int wavelength = Math.Max(2, (int)p[1]);
            int phaseOffset = (int)p[2];
            double falloff = p[3];
            int fieldGain = (int)p[4];
            int seed = (int)p[5];
            if (fieldGain <= 0 || emitterCount <= 0) return (int[])source.Clone();

            int[] src = ComputePreview(source, width, height, 256, out int pw, out int ph);
            int n = pw * ph;
            var candidates = new List<ComputeEmitter>();
            int sampleCount = Math.Max(128, Math.Min(1024, n * 2));
            for (int i = 0; i < sampleCount; i++)
            {
                double x = DenpaHash01(i, 13, seed) * (pw - 1);
                double y = DenpaHash01(i, 29, seed + 307) * (ph - 1);
                int pixel = DenpaSample(src, pw, ph, x, y, true);
                double score = ComputeFeatureScore(src, pw, ph, x, y) + DenpaHash01(i, 41, seed) * 0.025;
                candidates.Add(new ComputeEmitter
                {
                    X = x,
                    Y = y,
                    Amplitude = Math.Max(0.05, DenpaLuma(pixel)),
                    Phase = DenpaHash01(i, 43, seed) * Math.PI * 2.0,
                    Color = pixel,
                    Score = score,
                    Index = i
                });
            }
            candidates.Sort((a, b) =>
            {
                int comparison = b.Score.CompareTo(a.Score);
                return comparison != 0 ? comparison : a.Index.CompareTo(b.Index);
            });

            var emitters = new List<ComputeEmitter>();
            double spacing = Math.Max(2.0, Math.Min(pw, ph) * 0.05);
            foreach (ComputeEmitter candidate in candidates)
            {
                bool clear = true;
                foreach (ComputeEmitter emitter in emitters)
                {
                    double dx = candidate.X - emitter.X, dy = candidate.Y - emitter.Y;
                    if (dx * dx + dy * dy < spacing * spacing)
                    {
                        clear = false;
                        break;
                    }
                }
                if (clear) emitters.Add(candidate);
                if (emitters.Count >= emitterCount) break;
            }
            if (emitters.Count < emitterCount)
            {
                foreach (ComputeEmitter candidate in candidates)
                {
                    if (emitters.Contains(candidate)) continue;
                    emitters.Add(candidate);
                    if (emitters.Count >= emitterCount) break;
                }
            }

            double falloffScale = Math.Max(2.0, Math.Min(pw, ph) * Math.Max(0.2, falloff) * 0.45);
            double waveNumber = Math.PI * 2.0 / wavelength;
            double phaseRadians = phaseOffset * Math.PI / 180.0;
            double gain = fieldGain / 100.0;
            var result = new int[n];
            for (int y = 0; y < ph; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                for (int x = 0; x < pw; x++)
                {
                    double sum = 0;
                    double weightSum = 0;
                    for (int k = 0; k < emitters.Count; k++)
                    {
                        ComputeEmitter emitter = emitters[k];
                        double dx = x - emitter.X;
                        double dy = y - emitter.Y;
                        double distance = Math.Sqrt(dx * dx + dy * dy);
                        double attenuation = 1.0 / (1.0 + distance / falloffScale);
                        double weight = emitter.Amplitude * attenuation;
                        sum += weight * Math.Cos(distance * waveNumber + emitter.Phase + phaseRadians);
                        weightSum += weight;
                    }
                    double field = weightSum > 1e-9 ? sum / weightSum : 0.0;
                    double intensity = Math.Abs(field);
                    double fringe = GrowthSmoothStep(.05, .7, intensity);
                    int tint = FromHsl(((field < 0 ? 280 : 168) + phaseOffset * .3 + intensity * 38) % 360, .88, .48 + fringe * .28);
                    result[y * pw + x] = DenpaInk(tint, Math.Min(.98, gain * fringe));
                }
            }
            return DenpaCompositeInk(result, pw, ph, source, width, height);
        }

        private static int[] ComputePhototropicGrowth(int[] source, int width, int height, double[] p)
        {
            CheckRenderCancellation();
            int agentCount = (int)p[0];
            int growthSteps = (int)p[1];
            int sensingRadius = Math.Max(2, (int)p[2]);
            int phototropism = (int)p[3];
            int branching = (int)p[4];
            int seed = (int)p[5];
            if (agentCount <= 0 || growthSteps <= 0) return (int[])source.Clone();

            int[] src = ComputePreview(source, width, height, 256, out int pw, out int ph);
            if (pw < 3 || ph < 3) return (int[])source.Clone();
            int n = pw * ph;
            var canvas = new int[n];
            bool hasImage = DenpaHasPixels(src);

            var candidates = new List<ComputeAttractor>();
            int sampleCount = Math.Max(256, Math.Min(2048, n * 3));
            for (int i = 0; i < sampleCount; i++)
            {
                double x = DenpaHash01(i, 53, seed) * (pw - 1);
                double y = DenpaHash01(i, 59, seed + 503) * (ph - 1);
                int pixel = DenpaSample(src, pw, ph, x, y, true);
                double score = hasImage ? ComputeFeatureScore(src, pw, ph, x, y) + ComputeSaturation(pixel) * .18
                    : DenpaFbm(x * .027, y * .027, seed + 283, 3) * .7;
                score += DenpaHash01(i, 61, seed) * .015;
                candidates.Add(new ComputeAttractor
                {
                    X = x,
                    Y = y,
                    Color = pixel,
                    Active = true,
                    Score = score,
                    Index = i
                });
            }
            candidates.Sort((a, b) =>
            {
                int comparison = b.Score.CompareTo(a.Score);
                return comparison != 0 ? comparison : a.Index.CompareTo(b.Index);
            });

            var attractors = new List<ComputeAttractor>();
            int attractorLimit = Math.Min(1800, Math.Max(64, n));
            double attractorSpacing = 1.25;
            long attractionComparisons = 0;
            foreach (ComputeAttractor candidate in candidates)
            {
                bool clear = true;
                foreach (ComputeAttractor attractor in attractors)
                {
                    if ((++attractionComparisons & 0xFFFF) == 0) CheckRenderCancellation();
                    double dx = candidate.X - attractor.X, dy = candidate.Y - attractor.Y;
                    if (dx * dx + dy * dy < attractorSpacing * attractorSpacing)
                    {
                        clear = false;
                        break;
                    }
                }
                if (clear) attractors.Add(candidate);
                if (attractors.Count >= attractorLimit) break;
            }
            if (attractors.Count == 0 && candidates.Count > 0) attractors.Add(candidates[0]);

            var attractorSpatial = new Dictionary<long, List<int>>();
            for (int i = 0; i < attractors.Count; i++)
            {
                ComputeAttractor attractor = attractors[i];
                long key = ComputeCellKey((int)Math.Floor(attractor.X / sensingRadius), (int)Math.Floor(attractor.Y / sensingRadius));
                if (!attractorSpatial.TryGetValue(key, out List<int> bucket))
                {
                    bucket = new List<int>();
                    attractorSpatial.Add(key, bucket);
                }
                bucket.Add(i);
            }

            var tips = new List<ComputeTip>();
            int rootCount = Math.Min(agentCount, 384);
            for (int i = 0; i < rootCount; i++)
            {
                double t = (i + 0.5) / rootCount;
                double x, y, angle;
                switch (seed & 3)
                {
                    case 1:
                        x = 0; y = t * (ph - 1); angle = 0;
                        break;
                    case 2:
                        x = pw - 1; y = t * (ph - 1); angle = Math.PI;
                        break;
                    case 3:
                        x = t * (pw - 1); y = 0; angle = Math.PI * 0.5;
                        break;
                    default:
                        x = t * (pw - 1); y = ph - 1; angle = -Math.PI * 0.5;
                        break;
                }
                x = DenpaClamp(x + (DenpaHash01(i, 67, seed) - 0.5) * 2.0, 0, pw - 1);
                y = DenpaClamp(y + (DenpaHash01(i, 71, seed) - 0.5) * 2.0, 0, ph - 1);
                angle += (DenpaHash01(i, 73, seed) - 0.5) * 0.45;
                tips.Add(new ComputeTip
                {
                    X = x,
                    Y = y,
                    Angle = angle,
                    Width = 1.15 + DenpaHash01(i, 79, seed) * 0.65,
                    Generation = 0,
                    Energy = growthSteps
                });
            }

            double photo = phototropism / 100.0;
            double branchAmount = branching / 100.0;
            int totalNodes = 0;
            const int maxNodes = 24000;
            for (int step = 0; step < growthSteps && tips.Count > 0 && totalNodes < maxNodes; step++)
            {
                CheckRenderCancellation();
                var nextTips = new List<ComputeTip>();
                for (int tipIndex = 0; tipIndex < tips.Count && totalNodes < maxNodes; tipIndex++)
                {
                    if ((tipIndex & 31) == 0) CheckRenderCancellation();
                    ComputeTip tip = tips[tipIndex];
                    int nearest = ComputeNearestAttractor(attractorSpatial, attractors, tip.X, tip.Y, sensingRadius);
                    double desiredAngle;
                    if (nearest >= 0)
                    {
                        ComputeAttractor attractor = attractors[nearest];
                        desiredAngle = Math.Atan2(attractor.Y - tip.Y, attractor.X - tip.X);
                    }
                    else
                    {
                        desiredAngle = tip.Angle + (DenpaHash01(totalNodes, 83, seed) - 0.5) * 1.2;
                    }
                    double angleDelta = ComputeAngleDelta(tip.Angle, desiredAngle);
                    double angle = tip.Angle + angleDelta * (0.25 + 0.75 * photo) +
                        (DenpaHash01(totalNodes, 89, seed) - 0.5) * 0.45 * (1.0 - 0.75 * photo);
                    double feature = ComputeFeatureScore(src, pw, ph,
                        tip.X + Math.Cos(angle) * sensingRadius * 0.25,
                        tip.Y + Math.Sin(angle) * sensingRadius * 0.25);
                    double stepLength = DenpaClamp(sensingRadius * 0.12 * (0.75 + 0.5 * feature), 1.2, 10.0);
                    double nx = tip.X + Math.Cos(angle) * stepLength;
                    double ny = tip.Y + Math.Sin(angle) * stepLength;
                    if (nx < 0 || ny < 0 || nx > pw - 1 || ny > ph - 1) continue;

                    int local = nearest >= 0
                        ? attractors[nearest].Color
                        : DenpaSample(src, pw, ph, tip.X, tip.Y, true);
                    int tint = FromHsl((97 + step * 2 + tip.Generation * 13 + seed % 35) % 360, .79, .59);
                    int color = Px.Lerp(tint, local | AM, A(local) / 4);
                    ComputeDrawSegment(canvas, pw, ph, tip.X, tip.Y, nx, ny, color, 0.92, tip.Width);
                    totalNodes++;

                    int energy = tip.Energy - 1;
                    if (energy > 0)
                    {
                        nextTips.Add(new ComputeTip
                        {
                            X = nx,
                            Y = ny,
                            Angle = angle,
                            Width = Math.Max(0.45, tip.Width * 0.99),
                            Generation = tip.Generation,
                            Energy = energy
                        });
                    }
                    ComputeConsumeAttractors(attractorSpatial, attractors, nx, ny, sensingRadius, Math.Max(1.5, stepLength * 1.2));

                    double branchChance = branchAmount * 0.18 * (0.5 + feature);
                    if (energy > 0 && nextTips.Count < 1024 && totalNodes < maxNodes &&
                        DenpaHash01(totalNodes, 97, seed) < branchChance)
                    {
                        double sign = DenpaHash01(totalNodes, 101, seed) < 0.5 ? -1.0 : 1.0;
                        nextTips.Add(new ComputeTip
                        {
                            X = nx,
                            Y = ny,
                            Angle = angle + sign * (0.4 + DenpaHash01(totalNodes, 103, seed) * 0.55),
                            Width = Math.Max(0.4, tip.Width * 0.7),
                            Generation = tip.Generation + 1,
                            Energy = Math.Max(1, energy / 2)
                        });
                    }
                }
                tips = nextTips;
            }
            return DenpaCompositeInk(canvas, pw, ph, source, width, height);
        }

        private static int[] ComputePreview(int[] source, int width, int height, int maxSide, out int previewWidth, out int previewHeight)
        {
            CheckRenderCancellation();
            maxSide = Math.Max(1, maxSide);
            double scale = Math.Min(1.0, maxSide / (double)Math.Max(width, height));
            previewWidth = Math.Max(1, (int)Math.Round(width * scale));
            previewHeight = Math.Max(1, (int)Math.Round(height * scale));
            if (previewWidth == width && previewHeight == height) return (int[])source.Clone();

            var preview = new int[previewWidth * previewHeight];
            for (int y = 0; y < previewHeight; y++)
            {
                if ((y & 15) == 0) CheckRenderCancellation();
                double sy = (y + 0.5) * height / previewHeight - 0.5;
                for (int x = 0; x < previewWidth; x++)
                {
                    double sx = (x + 0.5) * width / previewWidth - 0.5;
                    preview[y * previewWidth + x] = DenpaSample(source, width, height, sx, sy, true);
                }
            }
            return preview;
        }

        private static int[] ComputeCompositePreview(int[] preview, int previewWidth, int previewHeight,
            int[] source, int width, int height, double amount)
        {
            CheckRenderCancellation();
            amount = DenpaClamp01(amount);
            if (amount <= 0) return (int[])source.Clone();
            CheckRenderCancellation();
            var result = new int[source.Length];
            for (int y = 0; y < height; y++)
            {
                if ((y & 15) == 0) CheckRenderCancellation();
                double sy = (y + 0.5) * previewHeight / height - 0.5;
                for (int x = 0; x < width; x++)
                {
                    if ((x & 4095) == 0) CheckRenderCancellation();
                    double sx = (x + 0.5) * previewWidth / width - 0.5;
                    int transformed = DenpaSample(preview, previewWidth, previewHeight, sx, sy, true);
                    int i = y * width + x;
                    result[i] = Pk(A(source[i]),
                        DenpaMix(R(source[i]), R(transformed), amount),
                        DenpaMix(G(source[i]), G(transformed), amount),
                        DenpaMix(B(source[i]), B(transformed), amount));
                }
            }
            return result;
        }

        private static double ComputeSampleField(double[] field, int width, int height, double x, double y)
        {
            x = DenpaClamp(x, 0, width - 1);
            y = DenpaClamp(y, 0, height - 1);
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            int x1 = Math.Min(x0 + 1, width - 1), y1 = Math.Min(y0 + 1, height - 1);
            double tx = x - x0, ty = y - y0;
            return DenpaMix(
                DenpaMix(field[y0 * width + x0], field[y0 * width + x1], tx),
                DenpaMix(field[y1 * width + x0], field[y1 * width + x1], tx), ty);
        }

        private static int[] ComputeHistogramLut(int[] values, int bins, double flatten)
        {
            bins = Math.Max(2, Math.Min(256, bins));
            var histogram = new int[bins];
            for (int i = 0; i < values.Length; i++)
                histogram[Math.Min(bins - 1, values[i] * bins / 256)]++;
            var cumulative = new int[bins];
            int sum = 0;
            for (int i = 0; i < bins; i++)
            {
                sum += histogram[i];
                cumulative[i] = sum;
            }
            var lut = new int[256];
            int count = Math.Max(1, values.Length);
            for (int value = 0; value < 256; value++)
            {
                int bin = Math.Min(bins - 1, value * bins / 256);
                double rank = (cumulative[bin] - histogram[bin] + histogram[bin] * 0.5) / count;
                double uniform = (bin + 0.5) / bins;
                lut[value] = Cl(DenpaMix(rank, uniform, flatten) * 255.0);
            }
            return lut;
        }

        private static int ComputeQuantizeChannel(int value, int bins)
        {
            bins = Math.Max(2, bins);
            return (int)Math.Round(Math.Floor(value * (bins - 1) / 255.0 + 0.5) * 255.0 / (bins - 1));
        }

        private static double ComputeFeatureScore(int[] source, int width, int height, double x, double y)
        {
            int ix = Cp((int)Math.Round(x), width);
            int iy = Cp((int)Math.Round(y), height);
            double luminance = DenpaLuma(source[iy * width + ix]);
            DenpaSobel(source, width, height, ix, iy, out double gx, out double gy);
            return DenpaClamp01(luminance + Math.Min(0.3, Math.Sqrt(gx * gx + gy * gy) * 0.35));
        }

        private static double ComputeSaturation(int pixel)
        {
            int maximum = Math.Max(R(pixel), Math.Max(G(pixel), B(pixel)));
            int minimum = Math.Min(R(pixel), Math.Min(G(pixel), B(pixel)));
            return (maximum - minimum) / 255.0;
        }

        private static double ComputeAngleDelta(double from, double to) =>
            Math.Atan2(Math.Sin(to - from), Math.Cos(to - from));

        private static long ComputeCellKey(int x, int y) => ((long)y << 32) | (uint)x;

        private static void ComputeInsertPoint(Dictionary<long, List<int>> spatial, List<ComputePoint> points, int pointIndex, int cellSize)
        {
            cellSize = Math.Max(1, cellSize);
            ComputePoint point = points[pointIndex];
            long key = ComputeCellKey((int)Math.Floor(point.X / cellSize), (int)Math.Floor(point.Y / cellSize));
            if (!spatial.TryGetValue(key, out List<int> bucket))
            {
                bucket = new List<int>();
                spatial.Add(key, bucket);
            }
            bucket.Add(pointIndex);
        }

        private static double ComputeRepulsion(Dictionary<long, List<int>> spatial, List<ComputePoint> points,
            double x, double y, double radius)
        {
            if (radius <= 0 || points.Count == 0) return 0;
            int cellSize = Math.Max(1, (int)Math.Ceiling(radius));
            int cx = (int)Math.Floor(x / cellSize);
            int cy = (int)Math.Floor(y / cellSize);
            double radiusSquared = radius * radius;
            double repulsion = 0;
            for (int oy = -1; oy <= 1; oy++)
            {
                for (int ox = -1; ox <= 1; ox++)
                {
                    if (!spatial.TryGetValue(ComputeCellKey(cx + ox, cy + oy), out List<int> bucket)) continue;
                    for (int k = 0; k < bucket.Count; k++)
                    {
                        ComputePoint point = points[bucket[k]];
                        double dx = point.X - x, dy = point.Y - y;
                        double distanceSquared = dx * dx + dy * dy;
                        if (distanceSquared < radiusSquared)
                        {
                            double distance = Math.Sqrt(distanceSquared);
                            double influence = 1.0 - distance / radius;
                            repulsion += influence * influence;
                        }
                    }
                }
            }
            return repulsion;
        }

        private static int ComputeNearestAttractor(Dictionary<long, List<int>> spatial, List<ComputeAttractor> attractors,
            double x, double y, double radius)
        {
            int cx = (int)Math.Floor(x / radius);
            int cy = (int)Math.Floor(y / radius);
            double bestDistance = radius * radius;
            int nearest = -1;
            for (int oy = -1; oy <= 1; oy++)
            {
                for (int ox = -1; ox <= 1; ox++)
                {
                    if (!spatial.TryGetValue(ComputeCellKey(cx + ox, cy + oy), out List<int> bucket)) continue;
                    for (int k = 0; k < bucket.Count; k++)
                    {
                        int index = bucket[k];
                        ComputeAttractor attractor = attractors[index];
                        if (!attractor.Active) continue;
                        double dx = attractor.X - x, dy = attractor.Y - y;
                        double distanceSquared = dx * dx + dy * dy;
                        if (distanceSquared < bestDistance)
                        {
                            bestDistance = distanceSquared;
                            nearest = index;
                        }
                    }
                }
            }
            return nearest;
        }

        private static void ComputeConsumeAttractors(Dictionary<long, List<int>> spatial, List<ComputeAttractor> attractors,
            double x, double y, int cellSize, double radius)
        {
            cellSize = Math.Max(1, cellSize);
            int cx = (int)Math.Floor(x / cellSize);
            int cy = (int)Math.Floor(y / cellSize);
            double radiusSquared = radius * radius;
            int range = Math.Max(1, (int)Math.Ceiling(radius / cellSize));
            for (int oy = -range; oy <= range; oy++)
            {
                for (int ox = -range; ox <= range; ox++)
                {
                    if (!spatial.TryGetValue(ComputeCellKey(cx + ox, cy + oy), out List<int> bucket)) continue;
                    for (int k = 0; k < bucket.Count; k++)
                    {
                        int index = bucket[k];
                        ComputeAttractor attractor = attractors[index];
                        if (!attractor.Active) continue;
                        double dx = attractor.X - x, dy = attractor.Y - y;
                        if (dx * dx + dy * dy <= radiusSquared)
                        {
                            attractor.Active = false;
                            attractors[index] = attractor;
                        }
                    }
                }
            }
        }

        private static void ComputeDrawSegment(int[] canvas, int width, int height,
            double x0, double y0, double x1, double y1, int color, double opacity, double thickness)
        {
            thickness = Math.Max(0.35, thickness);
            int minX = Math.Max(0, (int)Math.Floor(Math.Min(x0, x1) - thickness - 0.5));
            int maxX = Math.Min(width - 1, (int)Math.Ceiling(Math.Max(x0, x1) + thickness + 0.5));
            int minY = Math.Max(0, (int)Math.Floor(Math.Min(y0, y1) - thickness - 0.5));
            int maxY = Math.Min(height - 1, (int)Math.Ceiling(Math.Max(y0, y1) + thickness + 0.5));
            double vx = x1 - x0, vy = y1 - y0;
            double lengthSquared = vx * vx + vy * vy;
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    double t = lengthSquared > 1e-12
                        ? DenpaClamp01(((x - x0) * vx + (y - y0) * vy) / lengthSquared)
                        : 0;
                    double dx = x - (x0 + t * vx);
                    double dy = y - (y0 + t * vy);
                    double distance = Math.Sqrt(dx * dx + dy * dy);
                    double coverage = DenpaClamp01(0.5 + thickness * 0.5 - distance) * opacity;
                    if (coverage <= 0) continue;
                    int i = y * width + x;
                    canvas[i] = Px.Over(canvas[i], DenpaInk(color, coverage));
                }
            }
        }

        private struct ComputePoint
        {
            public double X, Y;
        }

        private struct ComputeTip
        {
            public double X, Y, Angle, Width;
            public int Generation, Energy;
        }

        private struct ComputeRoot
        {
            public double X, Y, Score;
            public int Index;
        }

        private struct ComputeEmitter
        {
            public double X, Y, Amplitude, Phase, Score;
            public int Color, Index;
        }

        private struct ComputeAttractor
        {
            public double X, Y, Score;
            public int Color, Index;
            public bool Active;
        }
    }
}
