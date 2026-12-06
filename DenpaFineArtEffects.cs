using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace PaintClone
{
    public static partial class Fx
    {
        internal static IEnumerable<Effect> DenpaFineArtEffects()
        {
            yield return new Effect
            {
                Name = "Ornamental Assimilation",
                Cat = "Denpa",
                DrawsOnEmptyLayer = true,
                Description = "Draws spirals, eyes, gilded panels and botanical filigree. Uses image contours when present.",
                Ps = new[]
                {
                    DenpaChoice("Motif family", 4, "Spirals", "Eyes", "Gold rectangles", "Botanical", "Mixed"),
                    P("Ornamental density %", 0, 100, 70),
                    P("Directional alignment %", 0, 100, 64),
                    P("Gilding %", 0, 100, 75),
                    P("Structural preservation %", 0, 100, 40),
                    P("Seed", 1, 9999, 42)
                },
                Run = FineArtOrnamental
            };

            yield return new Effect
            {
                Name = "Capillary Ink Simulation",
                Cat = "Denpa",
                DrawsOnEmptyLayer = true,
                Description = "Simulates moisture transport, pigment pooling and dried edges. On an empty layer, seeds ink blooms.",
                Ps = new[]
                {
                    P("Paper porosity %", 0, 100, 62),
                    P("Moisture %", 0, 100, 68),
                    P("Pigment weight %", 0, 100, 58),
                    P("Evaporation %", 0, 100, 42),
                    P("Fiber direction", 0, 180, 35),
                    P("Seed", 1, 9999, 42)
                },
                Run = FineArtCapillary
            };

            yield return new Effect
            {
                Name = "Dream Substitution",
                Cat = "Denpa",
                Description = "Warps shifted source content into a new texture and reconstructs it with Poisson-like gradients.",
                Ps = new[]
                {
                    P("Texture inheritance %", 0, 100, 83),
                    P("Gradient dominance %", 0, 100, 65),
                    P("Lighting preservation %", 0, 100, 48),
                    P("Boundary permeability %", 0, 100, 60),
                    P("Seed", 1, 9999, 42)
                },
                Run = FineArtDream
            };

            yield return new Effect
            {
                Name = "Textual Reconstruction",
                Cat = "Denpa",
                DrawsOnEmptyLayer = true,
                Description = "Weaves readable text through image contours. On an empty layer, generates floating text with no backdrop.",
                Ps = new[]
                {
                    DenpaChoice("Text corpus", 0, "Lain", "English", "Japanese", "Binary"),
                    P("Glyph density", 0, 100, 78),
                    DenpaChoice("Orientation", 0, "Structure", "Horizontal", "Vertical", "Radial"),
                    P("Legibility %", 0, 100, 72),
                    P("Structural adherence %", 0, 100, 78),
                    P("Seed", 1, 9999, 42)
                },
                Run = FineArtTextual
            };
        }

        private static double FineArtValue(double[] values, int index, double fallback) =>
            values != null && index < values.Length && double.IsFinite(values[index]) ? values[index] : fallback;

        private static double FineArtUnit(double value) => DenpaClamp01(value / 100.0);

        private static double FineArtSmooth(double edge0, double edge1, double value)
        {
            double t = DenpaClamp01((value - edge0) / Math.Max(1e-9, edge1 - edge0));
            return t * t * (3 - 2 * t);
        }

        private static double[] FineArtField(int[] source, int width, int height, int maxSide, out int fw, out int fh)
        {
            double scale = Math.Min(1.0, maxSide / (double)Math.Max(width, height));
            fw = Math.Max(1, (int)Math.Round(width * scale));
            fh = Math.Max(1, (int)Math.Round(height * scale));
            var field = new double[fw * fh];
            for (int y = 0; y < fh; y++)
            {
                if ((y & 15) == 0) CheckRenderCancellation();
                double sy = height == 1 ? 0 : y * (height - 1) / (double)Math.Max(1, fh - 1);
                int row = y * fw;
                for (int x = 0; x < fw; x++)
                {
                    double sx = width == 1 ? 0 : x * (width - 1) / (double)Math.Max(1, fw - 1);
                    field[row + x] = DenpaLuma(DenpaSample(source, width, height, sx, sy));
                }
            }
            return field;
        }

        private static void FineArtDerivatives(double[] field, int width, int height, out double[] gx, out double[] gy)
        {
            gx = new double[field.Length];
            gy = new double[field.Length];
            for (int y = 0; y < height; y++)
            {
                if ((y & 15) == 0) CheckRenderCancellation();
                int row = y * width;
                int up = Math.Max(0, y - 1) * width, down = Math.Min(height - 1, y + 1) * width;
                for (int x = 0; x < width; x++)
                {
                    int left = row + Math.Max(0, x - 1), right = row + Math.Min(width - 1, x + 1);
                    gx[row + x] = (field[right] - field[left]) * 0.5;
                    gy[row + x] = (field[down + x] - field[up + x]) * 0.5;
                }
            }
        }

        private static double[] FineArtBox(double[] input, int width, int height, int radius)
        {
            if (radius <= 0) return (double[])input.Clone();
            var temp = new double[input.Length];
            var output = new double[input.Length];
            double kernel = 1.0 / (2 * radius + 1);
            for (int y = 0; y < height; y++)
            {
                if ((y & 15) == 0) CheckRenderCancellation();
                int row = y * width;
                double sum = 0;
                for (int k = -radius; k <= radius; k++) sum += input[row + Cp(k, width)];
                for (int x = 0; x < width; x++)
                {
                    temp[row + x] = sum * kernel;
                    sum += input[row + Math.Min(width - 1, x + radius + 1)] - input[row + Math.Max(0, x - radius)];
                }
            }
            for (int x = 0; x < width; x++)
            {
                if ((x & 31) == 0) CheckRenderCancellation();
                double sum = 0;
                for (int k = -radius; k <= radius; k++) sum += temp[Cp(k, height) * width + x];
                for (int y = 0; y < height; y++)
                {
                    output[y * width + x] = sum * kernel;
                    sum += temp[Math.Min(height - 1, y + radius + 1) * width + x] - temp[Math.Max(0, y - radius) * width + x];
                }
            }
            return output;
        }

        // Returns orientation in radians and coherence in [0,1].
        private static void FineArtStructure(double[] gx, double[] gy, int width, int height, int radius,
            out double[] orientation, out double[] coherence, out double[] magnitude)
        {
            int n = width * height;
            var xx = new double[n];
            var xy = new double[n];
            var yy = new double[n];
            magnitude = new double[n];
            for (int i = 0; i < n; i++)
            {
                xx[i] = gx[i] * gx[i];
                xy[i] = gx[i] * gy[i];
                yy[i] = gy[i] * gy[i];
                magnitude[i] = Math.Sqrt(xx[i] + yy[i]);
            }
            xx = FineArtBox(xx, width, height, radius);
            xy = FineArtBox(xy, width, height, radius);
            yy = FineArtBox(yy, width, height, radius);
            orientation = new double[n];
            coherence = new double[n];
            for (int i = 0; i < n; i++)
            {
                if ((i & 8191) == 0) CheckRenderCancellation();
                orientation[i] = 0.5 * Math.Atan2(2 * xy[i], xx[i] - yy[i]);
                double trace = xx[i] + yy[i];
                coherence[i] = trace > 1e-12 ? Math.Sqrt(Math.Max(0, (xx[i] - yy[i]) * (xx[i] - yy[i]) + 4 * xy[i] * xy[i])) /
                    Math.Max(1e-12, trace) : 0;
            }
        }

        private static int[] FineArtOrnamental(int[] source, int width, int height, double[] p)
        {
            var result = (int[])source.Clone();
            int density = (int)FineArtValue(p, 1, 55);
            if (density == 0) return result;
            double alignment = FineArtUnit(FineArtValue(p, 2, 75));
            double gilding = FineArtUnit(FineArtValue(p, 3, 45));
            double preservation = FineArtUnit(FineArtValue(p, 4, 70));
            int family = (int)FineArtValue(p, 0, 4);
            int seed = (int)FineArtValue(p, 5, 42);
            var field = FineArtField(source, width, height, 520, out int fw, out int fh);
            FineArtDerivatives(field, fw, fh, out double[] gx, out double[] gy);
            int tensorRadius = Math.Max(1, Math.Min(fw, fh) / 48);
            FineArtStructure(gx, gy, fw, fh, tensorRadius, out double[] angle, out double[] coherence, out double[] magnitude);
            var ornament = new double[field.Length];
            var gold = new double[field.Length];
            double step = Math.Max(9, Math.Min(fw, fh) * (0.27 - density * 0.0019));
            int columns = (int)Math.Ceiling(fw / step) + 1;
            int rows = (int)Math.Ceiling(fh / step) + 1;
            for (int cy = 0; cy < rows; cy++)
            {
                if ((cy & 3) == 0) CheckRenderCancellation();
                for (int cx = 0; cx < columns; cx++)
                {
                    double occupancy = DenpaHash01(cx, cy, seed + 17);
                    if (occupancy > 0.16 + density * 0.0082) continue;
                    int chosen = family == 4 ? (int)(DenpaHash01(cx, cy, seed + 91) * 4) : family;
                    double jitterX = (DenpaHash01(cx, cy, seed + 31) - 0.5) * step * 0.45;
                    double jitterY = (DenpaHash01(cx, cy, seed + 47) - 0.5) * step * 0.45;
                    double centerX = (cx + 0.5) * step + jitterX;
                    double centerY = (cy + 0.5) * step + jitterY;
                    int ci = Cp((int)Math.Round(centerY), fh) * fw + Cp((int)Math.Round(centerX), fw);
                    double freeRotation = (DenpaHash01(cx, cy, seed + 59) - .5) * 2.4;
                    double rotation = DenpaMix(freeRotation, angle[ci], coherence[ci] * alignment);
                    double radius = step * (0.52 + DenpaHash01(cx, cy, seed + 63) * 0.28);
                    int minX = Math.Max(0, (int)Math.Floor(centerX - radius));
                    int maxX = Math.Min(fw - 1, (int)Math.Ceiling(centerX + radius));
                    int minY = Math.Max(0, (int)Math.Floor(centerY - radius));
                    int maxY = Math.Min(fh - 1, (int)Math.Ceiling(centerY + radius));
                    double cs = Math.Cos(rotation), sn = Math.Sin(rotation);
                    for (int y = minY; y <= maxY; y++)
                    {
                        if ((y & 63) == 0) CheckRenderCancellation();
                        for (int x = minX; x <= maxX; x++)
                        {
                            double dx = x - centerX, dy = y - centerY;
                            double u = (dx * cs + dy * sn) / radius;
                            double v = (-dx * sn + dy * cs) / radius;
                            double radial = Math.Sqrt(u * u + v * v);
                            if (radial > 1) continue;
                            double shape = 0;
                            double metal = 0;
                            if (chosen == 0)
                            {
                                double phase = Math.Atan2(v, u) * 1.5 - radial * 12;
                                shape = (1 - FineArtSmooth(0.05, 0.28, Math.Abs(Math.Sin(phase)))) * (1 - FineArtSmooth(0.72, 1, radial));
                                metal = shape * DenpaHash01(x, y, seed + 71);
                            }
                            else if (chosen == 1)
                            {
                                double eye = Math.Sqrt(u * u / 0.72 + v * v / 0.30);
                                shape = Math.Max(1 - FineArtSmooth(0.035, 0.11, Math.Abs(eye - 0.72)),
                                    (1 - FineArtSmooth(0.12, 0.25, Math.Abs(eye - 0.25))) * 0.85);
                                shape = Math.Max(shape, (1 - FineArtSmooth(0.08, 0.20, radial)) * 0.35);
                                metal = shape * 0.35;
                            }
                            else if (chosen == 2)
                            {
                                double box = Math.Max(Math.Abs(u), Math.Abs(v) * 1.35);
                                double border = 1 - FineArtSmooth(0.025, 0.085, Math.Abs(box - 0.68));
                                double inset = 1 - FineArtSmooth(0.02, 0.07, Math.Abs(box - 0.47));
                                shape = Math.Max(border, inset * 0.65);
                                metal = border;
                            }
                            else
                            {
                                double stem = 1 - FineArtSmooth(0.018, 0.065, Math.Abs(u - Math.Sin(v * 5) * 0.07));
                                double leaves = 0;
                                for (int leaf = -2; leaf <= 2; leaf++)
                                {
                                    double ly = leaf * 0.29;
                                    double side = leaf % 2 == 0 ? 1 : -1;
                                    double lx = (u - side * 0.17 - Math.Sin(ly * 5) * 0.07) / 0.20;
                                    double lv = (v - ly) / 0.09;
                                    leaves = Math.Max(leaves, (1 - FineArtSmooth(0.55, 1, lx * lx + lv * lv)) * 0.8);
                                }
                                shape = Math.Max(stem, leaves) * (1 - FineArtSmooth(0.82, 1, radial));
                            }
                            int i = y * fw + x;
                            ornament[i] = Math.Max(ornament[i], shape);
                            gold[i] = Math.Max(gold[i], metal);
                        }
                    }
                }
            }
            double xs = fw > 1 ? (width - 1) / (double)(fw - 1) : 0;
            double ys = fh > 1 ? (height - 1) / (double)(fh - 1) : 0;
            for (int y = 0; y < height; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    if ((x & 4095) == 0) CheckRenderCancellation();
                    int i = row + x;
                    int original = source[i];
                    double fx = xs > 0 ? x / xs : 0, fy = ys > 0 ? y / ys : 0;
                    int x0 = Cp((int)Math.Floor(fx), fw), y0 = Cp((int)Math.Floor(fy), fh);
                    int x1 = Math.Min(fw - 1, x0 + 1), y1 = Math.Min(fh - 1, y0 + 1);
                    double tx = fx - Math.Floor(fx), ty = fy - Math.Floor(fy);
                    double cover = DenpaMix(DenpaMix(ornament[y0 * fw + x0], ornament[y0 * fw + x1], tx),
                        DenpaMix(ornament[y1 * fw + x0], ornament[y1 * fw + x1], tx), ty);
                    double metal = DenpaMix(DenpaMix(gold[y0 * fw + x0], gold[y0 * fw + x1], tx),
                        DenpaMix(gold[y1 * fw + x0], gold[y1 * fw + x1], tx), ty) * gilding;
                    double edge = DenpaClamp01(magnitude[y0 * fw + x0] * 2.4);
                    double glint = .55 + .45 * DenpaNoise(fx * .17, fy * .17, seed + 61);
                    int pigment = Pk(255, 177 + metal * 78, 133 + metal * 88, 94 + metal * 45);
                    double outline = cover * (1 - cover) * 1.7;
                    cover *= (1 - edge * preservation * .72) * (.55 + glint * .45);
                    result[i] = Px.Over(Px.Over(original, DenpaInk(0x251A2A, outline)), DenpaInk(pigment, cover));
                }
            }
            return result;
        }

        private static int[] FineArtCapillary(int[] source, int width, int height, double[] p)
        {
            var result = (int[])source.Clone();
            double porosity = FineArtUnit(FineArtValue(p, 0, 62));
            double moisture = FineArtUnit(FineArtValue(p, 1, 68));
            double weight = FineArtUnit(FineArtValue(p, 2, 58));
            double evaporation = FineArtUnit(FineArtValue(p, 3, 42));
            double fiberAngle = FineArtValue(p, 4, 35) * Math.PI / 180.0;
            int seed = (int)FineArtValue(p, 5, 42);
            bool hasImage = DenpaHasPixels(source);
            var field = FineArtField(source, width, height, 400, out int fw, out int fh);
            FineArtDerivatives(field, fw, fh, out double[] gx, out double[] gy);
            int n = field.Length;
            var water = new double[n];
            var pigment = new double[n];
            var deposit = new double[n];
            var fiber = new double[n];
            for (int y = 0; y < fh; y++)
            {
                if ((y & 15) == 0) CheckRenderCancellation();
                for (int x = 0; x < fw; x++)
                {
                    int i = y * fw + x;
                    double broad = DenpaFbm(x / 34.0, y / 34.0, seed, 3);
                    double grain = DenpaNoise(x / 2.7, y / 2.7, seed + 211);
                    double bloom = FineArtSmooth(.49, .72, broad + (grain - .5) * .13);
                    water[i] = DenpaClamp01((hasImage ? .1 + broad * .72 + grain * .18 : bloom)
                        * (.25 + moisture * .95));
                    pigment[i] = hasImage ? DenpaClamp01((1 - field[i]) * (.35 + weight * .95) + broad * weight * .20)
                        : bloom * weight;
                    fiber[i] = 0.5 + 0.5 * Math.Sin((x * Math.Cos(fiberAngle) + y * Math.Sin(fiberAngle)) * 1.7 +
                        DenpaNoise(x / 18.0, y / 18.0, seed + 401) * 7);
                }
            }
            int iterations = 14 + (int)Math.Round(porosity * 18);
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                CheckRenderCancellation();
                double mobility = (0.025 + porosity * 0.16) * (0.35 + moisture * 0.9);
                for (int y = 0; y < fh; y++)
                {
                    if ((y & 31) == 0) CheckRenderCancellation();
                    for (int x = 0; x < fw; x++)
                    {
                        int i = y * fw + x;
                        if (x + 1 < fw) FineArtCapillaryFlux(water, pigment, i, i + 1,
                            mobility * (0.45 + 0.9 * Math.Abs(Math.Cos(fiberAngle))));
                        if (y + 1 < fh) FineArtCapillaryFlux(water, pigment, i, i + fw,
                            mobility * (0.45 + 0.9 * Math.Abs(Math.Sin(fiberAngle))));
                        double oldWater = water[i];
                        double localDry = (0.0015 + evaporation * 0.014) * (0.6 + fiber[i] * 0.8);
                        water[i] = Math.Max(0, oldWater * (1 - localDry));
                        double drying = Math.Max(0, oldWater - water[i]);
                        double edgeBoost = 0.35 + DenpaClamp01(Math.Sqrt(gx[i] * gx[i] + gy[i] * gy[i]) * 3);
                        deposit[i] += drying * pigment[i] * (1.5 + weight * 2.5) * edgeBoost;
                    }
                }
                if (iteration == iterations / 2)
                {
                    // Re-wet the remaining dry pockets slightly to keep late blooms connected.
                    for (int i = 0; i < n; i++) water[i] += moisture * 0.0025 * (1 - water[i]);
                }
            }
            double xs = fw > 1 ? (width - 1) / (double)(fw - 1) : 0;
            double ys = fh > 1 ? (height - 1) / (double)(fh - 1) : 0;
            for (int y = 0; y < height; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                for (int x = 0; x < width; x++)
                {
                    if ((x & 4095) == 0) CheckRenderCancellation();
                    int i = y * width + x;
                    int original = source[i];
                    double fx = xs > 0 ? x / xs : 0, fy = ys > 0 ? y / ys : 0;
                    int x0 = Cp((int)Math.Floor(fx), fw), y0 = Cp((int)Math.Floor(fy), fh);
                    int x1 = Math.Min(fw - 1, x0 + 1), y1 = Math.Min(fh - 1, y0 + 1);
                    double tx = fx - Math.Floor(fx), ty = fy - Math.Floor(fy);
                    double wet = DenpaMix(DenpaMix(water[y0 * fw + x0], water[y0 * fw + x1], tx),
                        DenpaMix(water[y1 * fw + x0], water[y1 * fw + x1], tx), ty);
                    double pool = DenpaMix(DenpaMix(pigment[y0 * fw + x0], pigment[y0 * fw + x1], tx),
                        DenpaMix(pigment[y1 * fw + x0], pigment[y1 * fw + x1], tx), ty);
                    double dry = DenpaMix(DenpaMix(deposit[y0 * fw + x0], deposit[y0 * fw + x1], tx),
                        DenpaMix(deposit[y1 * fw + x0], deposit[y1 * fw + x1], tx), ty);
                    double fibers = DenpaMix(DenpaMix(fiber[y0 * fw + x0], fiber[y0 * fw + x1], tx),
                        DenpaMix(fiber[y1 * fw + x0], fiber[y1 * fw + x1], tx), ty);
                    double stain = DenpaClamp01(pool * (0.45 + weight * 0.75));
                    double rim = DenpaClamp01(dry * 2.8);
                    double bloom = DenpaClamp01((wet - 0.48) * (fibers - 0.35) * 0.9);
                    double lum = DenpaLuma(original);
                    double paper = 0.94 + fibers * 0.06 + (1 - lum) * 0.03;
                    double ink = DenpaClamp01(stain * 0.82 + rim * 0.72 + bloom * 0.16);
                    if (!hasImage)
                    {
                        result[i] = DenpaInk(Pk(255, 22 + fibers * 36, 36 + fibers * 46, 67 + fibers * 65),
                            FineArtSmooth(.018, .68, ink + dry * .85));
                        continue;
                    }
                    result[i] = DenpaPack(
                        DenpaMix(R(original) * paper, 24 + lum * 36, ink),
                        DenpaMix(G(original) * paper, 28 + lum * 31, ink),
                        DenpaMix(B(original) * paper, 37 + lum * 27, ink), A(original));
                }
            }
            return result;
        }

        private static void FineArtCapillaryFlux(double[] water, double[] pigment, int a, int b, double mobility)
        {
            double difference = water[a] - water[b];
            double flux = DenpaClamp(difference * mobility, -water[b] * 0.18, water[a] * 0.18);
            double carried = flux >= 0 ? pigment[a] : pigment[b];
            water[a] -= flux;
            water[b] += flux;
            pigment[a] -= flux * carried * 0.85;
            pigment[b] += flux * carried * 0.85;
            pigment[a] = DenpaClamp01(pigment[a]);
            pigment[b] = DenpaClamp01(pigment[b]);
        }

        private static int[] FineArtDream(int[] source, int width, int height, double[] p)
        {
            var result = (int[])source.Clone();
            double inheritance = FineArtUnit(FineArtValue(p, 0, 72));
            double dominance = FineArtUnit(FineArtValue(p, 1, 55));
            double lighting = FineArtUnit(FineArtValue(p, 2, 65));
            double permeability = FineArtUnit(FineArtValue(p, 3, 60));
            int seed = (int)FineArtValue(p, 4, 42);
            var field = FineArtField(source, width, height, 384, out int fw, out int fh);
            int n = field.Length;
            var texture = new int[n];
            var alternate = new double[n];
            for (int y = 0; y < fh; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                for (int x = 0; x < fw; x++)
                {
                    double nx = x / (double)Math.Max(1, fw), ny = y / (double)Math.Max(1, fh);
                    double wx = (DenpaFbm(nx * 3.1 + 4.7, ny * 3.1 - 2.3, seed, 3) - 0.5) * 0.30;
                    double wy = (DenpaFbm(nx * 3.1 - 8.1, ny * 3.1 + 5.4, seed + 97, 3) - 0.5) * 0.30;
                    double sx = DenpaClamp((x + wx * fw - fw * 0.08) * 1.16 - fw * 0.08, 0, fw - 1);
                    double sy = DenpaClamp((y + wy * fh + fh * 0.06) * 0.84 - fh * 0.06, 0, fh - 1);
                    texture[y * fw + x] = DenpaSample(source, width, height,
                        sx * (width - 1) / (double)Math.Max(1, fw - 1), sy * (height - 1) / (double)Math.Max(1, fh - 1));
                    alternate[y * fw + x] = DenpaLuma(texture[y * fw + x]);
                }
            }
            var inheritanceMask = new double[n];
            var rhs = new double[n];
            double edgeDistance = Math.Max(2, Math.Min(fw, fh) * 0.12);
            for (int y = 0; y < fh; y++)
            {
                if ((y & 15) == 0) CheckRenderCancellation();
                for (int x = 0; x < fw; x++)
                {
                    int i = y * fw + x;
                    double border = Math.Min(x, Math.Min(y, Math.Min(fw - 1 - x, fh - 1 - y))) / edgeDistance;
                    double allowed = inheritance * DenpaMix(1 - permeability * 0.75, 1, FineArtSmooth(0, 1, border));
                    inheritanceMask[i] = allowed;
                }
            }
            FineArtDerivatives(alternate, fw, fh, out double[] tgx, out double[] tgy);
            FineArtDerivatives(field, fw, fh, out double[] sgx, out double[] sgy);
            for (int y = 1; y < fh - 1; y++)
            {
                if ((y & 15) == 0) CheckRenderCancellation();
                for (int x = 1; x < fw - 1; x++)
                {
                    int i = y * fw + x;
                    double dx = DenpaMix(sgx[i], DenpaMix(sgx[i], tgx[i], dominance), inheritanceMask[i]);
                    double dy = DenpaMix(sgy[i], DenpaMix(sgy[i], tgy[i], dominance), inheritanceMask[i]);
                    double leftDx = DenpaMix(sgx[i - 1], DenpaMix(sgx[i - 1], tgx[i - 1], dominance), inheritanceMask[i - 1]);
                    double upDy = DenpaMix(sgy[i - fw], DenpaMix(sgy[i - fw], tgy[i - fw], dominance), inheritanceMask[i - fw]);
                    rhs[i] = dx - leftDx + dy - upDy;
                }
            }
            // Dirichlet source-valued edges anchor the otherwise homogeneous Poisson solution.
            for (int x = 0; x < fw; x++)
            {
                rhs[x] = field[x]; rhs[(fh - 1) * fw + x] = field[(fh - 1) * fw + x];
            }
            for (int y = 0; y < fh; y++)
            {
                rhs[y * fw] = field[y * fw]; rhs[y * fw + fw - 1] = field[y * fw + fw - 1];
            }
            var solved = FineArtPoisson(rhs, fw, fh, 72);
            double meanField = 0, meanSolved = 0;
            for (int i = 0; i < n; i++) { meanField += field[i]; meanSolved += solved[i]; }
            meanField /= n; meanSolved /= n;
            var lowFrequency = FineArtBox(field, fw, fh, Math.Max(1, Math.Min(fw, fh) / 28));
            double xs = fw > 1 ? (width - 1) / (double)(fw - 1) : 0;
            double ys = fh > 1 ? (height - 1) / (double)(fh - 1) : 0;
            for (int y = 0; y < height; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                for (int x = 0; x < width; x++)
                {
                    if ((x & 4095) == 0) CheckRenderCancellation();
                    int i = y * width + x, original = source[i];
                    double fx = xs > 0 ? x / xs : 0, fy = ys > 0 ? y / ys : 0;
                    int tx = Cp((int)Math.Round(fx), fw), ty = Cp((int)Math.Round(fy), fh);
                    int ti = ty * fw + tx;
                    double reconstructed = DenpaClamp01(solved[ti] + meanField - meanSolved);
                    double shading = DenpaMix(reconstructed, lowFrequency[ti], lighting);
                    double sourceLum = DenpaLuma(original);
                    double finalLum = DenpaMix(sourceLum, shading, 0.35 + inheritance * 0.65);
                    double scale = finalLum / Math.Max(0.08, DenpaLuma(texture[ti]));
                    int alternatePixel = texture[ti];
                    result[i] = DenpaPack(
                        DenpaMix(R(original), DenpaClamp(R(alternatePixel) * scale, 0, 255), inheritance),
                        DenpaMix(G(original), DenpaClamp(G(alternatePixel) * scale, 0, 255), inheritance),
                        DenpaMix(B(original), DenpaClamp(B(alternatePixel) * scale, 0, 255), inheritance), A(original));
                }
            }
            return result;
        }

        // Successive over-relaxation for Laplace(u) = rhs, with the RHS supplying edge values.
        private static double[] FineArtPoisson(double[] rhs, int width, int height, int iterations)
        {
            var u = (double[])rhs.Clone();
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                CheckRenderCancellation();
                for (int y = 1; y < height - 1; y++)
                {
                    if ((y & 15) == 0) CheckRenderCancellation();
                    for (int x = 1; x < width - 1; x++)
                    {
                        int i = y * width + x;
                        double average = 0.25 * (u[i - 1] + u[i + 1] + u[i - width] + u[i + width] - rhs[i]);
                        u[i] += 1.65 * (average - u[i]);
                    }
                }
            }
            return u;
        }

        private static int[] FineArtTextual(int[] source, int width, int height, double[] p)
        {
            int corpus = (int)FineArtValue(p, 0, 0);
            double density = FineArtUnit(FineArtValue(p, 1, 58));
            if (density == 0) return (int[])source.Clone();
            bool hasImage = DenpaHasPixels(source);
            int orientationMode = (int)FineArtValue(p, 2, 0);
            double legibility = FineArtUnit(FineArtValue(p, 3, 72));
            double adherence = FineArtUnit(FineArtValue(p, 4, 78));
            int seed = (int)FineArtValue(p, 5, 42);
            var field = FineArtField(source, width, height, 640, out int fw, out int fh);
            FineArtDerivatives(field, fw, fh, out double[] derivativeX, out double[] derivativeY);
            FineArtStructure(derivativeX, derivativeY, fw, fh, Math.Max(1, Math.Min(fw, fh) / 42),
                out double[] orientation, out double[] coherence, out double[] magnitude);
            using var bitmap = new Bitmap(fw, fh, PixelFormat.Format32bppArgb);
            using var graphics = Graphics.FromImage(bitmap);
            graphics.Clear(Color.Transparent);
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var format = new StringFormat(StringFormat.GenericTypographic);
            format.FormatFlags |= StringFormatFlags.NoWrap;
            string familyName = corpus == 2 ? "Yu Gothic" : corpus == 1 ? "Georgia" : "Consolas";
            float fontSize = (float)Math.Max(6, Math.Min(fw, fh) * (.027 + legibility * .037));
            using var font = new Font(familyName, fontSize, FontStyle.Regular, GraphicsUnit.Pixel);
            string[] tokens = corpus switch
            {
                1 => new[] { "dream", "memory", "signal", "layer", "border", "protocol", "echo", "absent" },
                2 => new[] { "電波", "記憶", "境界", "夢", "意識", "断片", "孤独", "観測" },
                3 => new[] { "0010", "1101", "0101", "1110", "1001", "0001", "0110", "1011" },
                _ => new[] { "NO SIGNAL", "NODE//07", "[WIRED]", "ECHO_01", "接続", "記憶", "trace", "0001" }
            };
            using var lightBrush = new SolidBrush(Color.FromArgb(242, 248, 224));
            using var darkBrush = new SolidBrush(Color.FromArgb(239, 24, 25, 39));
            double stepX = font.Size * (4.1 - density * 1.55);
            double stepY = font.Size * (1.68 - density * .42);
            double centerX = fw * 0.5, centerY = fh * 0.5;
            int placed = 0;
            for (int gy = 0; gy * stepY < fh + font.Size; gy++)
            {
                if ((gy & 1) == 0) CheckRenderCancellation();
                int row = gy;
                for (int gx = 0; gx * stepX < fw + font.Size; gx++)
                {
                    double pick = DenpaHash01(gx, row, seed + 501);
                    if (gx + gy > 0 && pick > .16 + density * .84) continue;
                    double px = (gx + .18) * stepX + (DenpaHash01(gx, row, seed + 502) - .5) * stepX * .34;
                    double py = (gy + .42) * stepY + (DenpaHash01(gx, row, seed + 503) - .5) * stepY * .36;
                    if (px < -font.Size || py < -font.Size || px > fw + font.Size || py > fh + font.Size) continue;
                    int ix = Cp((int)Math.Round(px), fw), iy = Cp((int)Math.Round(py), fh);
                    int fieldIndex = iy * fw + ix;
                    double edge = DenpaClamp01(magnitude[fieldIndex] * 3.2);
                    if (hasImage && gx + gy > 0 && DenpaHash01(gx, row, seed + 504) > .54 + edge * adherence * .46) continue;
                    double rotation = orientation[fieldIndex] * coherence[fieldIndex] * adherence;
                    if (orientationMode == 1) rotation = 0;
                    else if (orientationMode == 2) rotation = Math.PI * 0.5;
                    else if (orientationMode == 3) rotation = Math.Atan2(py - centerY, px - centerX);
                    rotation += (DenpaHash01(gx, row, seed + 505) - 0.5) * (1 - legibility) * 1.4 *
                        (1.2 - coherence[fieldIndex] * adherence);
                    string text = tokens[(int)(DenpaHash01(gx, row, seed + 506) * tokens.Length)];
                    bool lightInk = hasImage ? field[fieldIndex] < .58 : DenpaHash01(gx, row, seed + 508) < .75;
                    Brush brush = lightInk ? lightBrush : darkBrush;
                    var state = graphics.Save();
                    graphics.TranslateTransform((float)px, (float)py);
                    graphics.RotateTransform((float)(rotation * 180 / Math.PI));
                    graphics.DrawString(text, font, brush, -font.Size * 0.5f, -font.Size * 0.5f, format);
                    graphics.Restore(state);
                    if ((++placed & 127) == 0) CheckRenderCancellation();
                }
            }
            return DenpaCompositeInk(FineArtBitmapPixels(bitmap), fw, fh, source, width, height);
        }

        private static int[] FineArtBitmapPixels(Bitmap bitmap)
        {
            var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var pixels = new int[bitmap.Width * bitmap.Height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                return pixels;
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }
    }
}
