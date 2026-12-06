using System;
using System.Collections.Generic;
using System.Numerics;

namespace PaintClone
{
    public static partial class Fx
    {
        internal static IEnumerable<Effect> DenpaOpticsEffects()
        {
            yield return new Effect
            {
                Name = "Chemical Solarization",
                Cat = "Denpa",
                Description = "Partial Sabattier tone reversal with two exposures, development contrast, and edge-localized emulsion reaction.",
                Ps = new[]
                {
                    P("Initial exposure", 0, 300, 110),
                    P("Secondary exposure", 0, 300, 124),
                    P("Development time", 0, 100, 68),
                    P("Edge reaction %", 0, 100, 72),
                    P("Emulsion sensitivity", 25, 200, 100),
                    P("Seed", 1, 999, 42)
                },
                Run = OpticsChemicalSolarization
            };

            yield return new Effect
            {
                Name = "Emulsion Delamination",
                Cat = "Denpa",
                Description = "Lifts and stretches an emulsion membrane along noisy adhesion failures, curling rims, and detached fragments.",
                Ps = new[]
                {
                    P("Adhesion %", 0, 100, 33),
                    P("Elasticity %", 0, 100, 53),
                    P("Moisture %", 0, 100, 71),
                    P("Surface tension %", 0, 100, 50),
                    P("Delamination points", 0, 48, 17),
                    P("Seed", 1, 999, 42)
                },
                Run = OpticsEmulsionDelamination
            };

            yield return new Effect
            {
                Name = "Holographic Encoding",
                Cat = "Denpa",
                Description = "Encodes image amplitude and phase into a Fresnel-inspired interference field with selectable reconstruction planes.",
                Ps = new[]
                {
                    P("Wavelength", 380, 750, 532, false),
                    P("Propagation distance", 0, 1000, 180, false),
                    P("Reference angle", -60, 60, 24, false),
                    P("Coherence %", 0, 100, 85),
                    DenpaChoice("Reconstruction plane", 1, "Object plane", "Fresnel plane", "Fourier plane"),
                    P("Seed", 1, 999, 42)
                },
                Run = OpticsHolographicEncoding
            };

            yield return new Effect
            {
                Name = "Retinal Persistence",
                Cat = "Denpa",
                Description = "Builds local opponent-color adaptation and recovery fields, leaving soft complementary afterimages.",
                Ps = new[]
                {
                    P("Exposure duration", 1, 100, 74),
                    P("Adaptation strength %", 0, 100, 84),
                    P("Retinal recovery %", 0, 100, 26),
                    P("Spatial sensitivity", 1, 100, 45),
                    P("Seed", 1, 999, 42)
                },
                Run = OpticsRetinalPersistence
            };

            yield return new Effect
            {
                Name = "Photochemical Development",
                Cat = "Denpa",
                Description = "Develops image density through process-specific curves, Beer-Lambert pigment absorption, exhaustion, and paper response.",
                Ps = new[]
                {
                    DenpaChoice("Process", 0, "Silver Gelatin", "Cyanotype", "Anthotype", "Fictional"),
                    P("Chemical sensitivity", 25, 200, 100),
                    P("Exposure", 0, 300, 110),
                    P("Developer exhaustion %", 0, 100, 25),
                    P("Pigment absorption %", 0, 100, 75),
                    P("Paper reflectance %", 0, 100, 94),
                    P("Seed", 1, 999, 42)
                },
                Run = OpticsPhotochemicalDevelopment
            };
        }

        private static int[] OpticsChemicalSolarization(int[] s, int w, int h, double[] p)
        {
            int n = w * h;
            var d = new int[n];
            var (gw, gh) = OpticsGrid(w, h, 192);
            var fog = new double[gw * gh];
            var edge = new double[gw * gh];
            int seed = (int)p[5];
            double edgeAmount = DenpaClamp01(p[3] / 100.0);
            double sampleStep = Math.Max(1.0, Math.Max(w, h) / 160.0);

            for (int gy = 0; gy < gh; gy++)
            {
                if ((gy & 7) == 0) CheckRenderCancellation();
                double sy = (gy + 0.5) * h / gh - 0.5;
                for (int gx = 0; gx < gw; gx++)
                {
                    double sx = (gx + 0.5) * w / gw - 0.5;
                    int i = gy * gw + gx;
                    int c = DenpaSample(s, w, h, sx, sy);
                    double l = DenpaLuma(c);
                    double lx = DenpaLuma(DenpaSample(s, w, h, sx + sampleStep, sy));
                    double ly = DenpaLuma(DenpaSample(s, w, h, sx, sy + sampleStep));
                    fog[i] = DenpaFbm(gx * 0.055, gy * 0.055, seed, 4);
                    edge[i] = DenpaClamp01(Math.Abs(lx - l) + Math.Abs(ly - l));
                }
            }

            double sensitivity = DenpaClamp(p[4] / 100.0, 0.25, 2.0);
            double development = DenpaClamp01(p[2] / 100.0);
            double initial = p[0] / 100.0 * sensitivity;
            double secondary = p[1] / 100.0 * sensitivity;

            RenderRows(w, h, (start, end) =>
            {
                for (int y = start; y < end; y++)
                {
                    if ((y & 7) == 0) CheckRenderCancellation();
                    double fy = (y + 0.5) * gh / h - 0.5;
                    for (int x = 0; x < w; x++)
                    {
                        if ((x & 4095) == 0) CheckRenderCancellation();
                        int i = y * w + x;
                        int c = s[i];
                        double fx = (x + 0.5) * gw / w - 0.5;
                        double localFog = OpticsSampleField(fog, gw, gh, fx, fy);
                        double localEdge = OpticsSampleField(edge, gw, gh, fx, fy);
                        double e1 = initial * (0.88 + 0.24 * localFog) * (1.0 + localEdge * edgeAmount * 0.35);
                        double e2 = secondary * (0.82 + 0.36 * localFog) * (1.0 + localEdge * edgeAmount * 1.10);
                        double grain = (DenpaHash01(x, y, seed + 17) - 0.5) * (0.012 + development * 0.026);
                        double r = OpticsSolarChannel(R(c) / 255.0, e1 * 1.02, e2, development, localEdge, edgeAmount, grain);
                        double g = OpticsSolarChannel(G(c) / 255.0, e1, e2 * 0.98, development, localEdge, edgeAmount, grain);
                        double b = OpticsSolarChannel(B(c) / 255.0, e1 * 0.96, e2 * 1.03, development, localEdge, edgeAmount, grain);
                        double rim = localEdge * edgeAmount;
                        d[i] = Pk(A(c), r * 255 + rim * 96, g * 255 + rim * 45, b * 255 + rim * 72);
                    }
                }
            });
            return d;
        }

        private static double OpticsSolarChannel(double value, double initial, double secondary,
            double development, double edge, double edgeAmount, double grain)
        {
            double rate = 0.8 + development * 2.4;
            double exposed = 1.0 - Math.Exp(-Math.Max(0.0, value) * Math.Max(0.0, initial) * rate);
            double pivot = DenpaClamp(0.12 + secondary * 0.26, 0.10, 0.58);
            double width = .39 - development * .22;
            double reversal = OpticsSmoothstep(pivot, pivot + width, exposed);
            double strength = DenpaClamp(secondary * (0.65 + development * 0.35), 0.0, 0.95);
            double solar = DenpaMix(exposed, 1.0 - exposed, reversal * strength);
            double reExposure = (1.0 - solar) * (1.0 - Math.Exp(-secondary * (0.2 + development) * 0.45));
            solar += reExposure * 0.25;
            solar = Math.Pow(DenpaClamp01(solar), 1.0 / (0.70 + development * 0.60));
            solar += edge * edgeAmount * (solar - 0.5) * 0.35;
            return DenpaClamp01(solar + grain);
        }

        private static int[] OpticsEmulsionDelamination(int[] s, int w, int h, double[] p)
        {
            int n = w * h;
            int pointCount = (int)Math.Round(p[4]);
            if (pointCount <= 0) return (int[])s.Clone();

            var d = new int[n];
            var (gw, gh) = OpticsGrid(w, h, 160);
            int fieldLength = gw * gh;
            var noise = new double[fieldLength];
            var detail = new double[fieldLength];
            var lift = new double[fieldLength];
            var dx = new double[fieldLength];
            var dy = new double[fieldLength];
            var core = new double[fieldLength];
            int seed = (int)p[5];
            double adhesion = DenpaClamp01(p[0] / 100.0);
            double elasticity = DenpaClamp01(p[1] / 100.0);
            double moisture = DenpaClamp01(p[2] / 100.0);
            double tension = DenpaClamp01(p[3] / 100.0);
            double minSide = Math.Min(w, h);

            for (int gy = 0; gy < gh; gy++)
            {
                if ((gy & 7) == 0) CheckRenderCancellation();
                double sy = (gy + 0.5) * h / gh - 0.5;
                for (int gx = 0; gx < gw; gx++)
                {
                    double sx = (gx + 0.5) * w / gw - 0.5;
                    int i = gy * gw + gx;
                    int c = DenpaSample(s, w, h, sx, sy);
                    double l = DenpaLuma(c);
                    double step = Math.Max(1.0, minSide / 100.0);
                    double lx = DenpaLuma(DenpaSample(s, w, h, sx + step, sy));
                    double ly = DenpaLuma(DenpaSample(s, w, h, sx, sy + step));
                    noise[i] = DenpaFbm(gx * 0.07, gy * 0.07, seed, 4);
                    detail[i] = DenpaClamp01(Math.Abs(lx - l) + Math.Abs(ly - l));
                }
            }

            pointCount = Math.Min(pointCount, 64);
            for (int point = 0; point < pointCount; point++)
            {
                if ((point & 3) == 0) CheckRenderCancellation();
                double centerX = 0, centerY = 0, bestScore = -1;
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    double cx = DenpaHash01(point, attempt * 31 + 3, seed);
                    double cy = DenpaHash01(point, attempt * 31 + 4, seed);
                    int ix = Math.Min(gw - 1, (int)(cx * gw));
                    int iy = Math.Min(gh - 1, (int)(cy * gh));
                    double score = detail[iy * gw + ix] * 0.65 + noise[iy * gw + ix] * 0.35 +
                                   DenpaHash01(point, attempt + 97, seed) * 0.18;
                    if (score <= bestScore) continue;
                    bestScore = score;
                    centerX = cx;
                    centerY = cy;
                }

                double radius = minSide * (0.055 + 0.17 * DenpaHash01(point, 21, seed)) * (1.10 - tension * 0.30);
                double centerNoise = DenpaNoise(centerX * 9.0, centerY * 9.0, seed + point * 29);
                double amplitude = (0.25 + 0.75 * (1.0 - adhesion)) * (0.55 + moisture * 0.90) *
                                   (0.70 + centerNoise * 0.60);
                double radiusSafe = Math.Max(1.0, radius);

                double reach = radiusSafe * 1.65;
                int minY = Math.Max(0, (int)Math.Floor((centerY - reach / h) * gh));
                int maxY = Math.Min(gh - 1, (int)Math.Ceiling((centerY + reach / h) * gh));
                int minX = Math.Max(0, (int)Math.Floor((centerX - reach / w) * gw));
                int maxX = Math.Min(gw - 1, (int)Math.Ceiling((centerX + reach / w) * gw));
                for (int gy = minY; gy <= maxY; gy++)
                {
                    if ((gy & 7) == 0) CheckRenderCancellation();
                    double py = gy * h / gh;
                    for (int gx = minX; gx <= maxX; gx++)
                    {
                        double px = gx * w / gw;
                        double rx = (px - centerX * w) / radiusSafe;
                        double ry = (py - centerY * h) / radiusSafe;
                        double distance = Math.Sqrt(rx * rx + ry * ry);
                        double influence = Math.Exp(-distance * distance * 2.3);
                        if (influence < 0.002) continue;
                        int i = gy * gw + gx;
                        double angle = noise[i] * Math.PI * 4.0 + point * 1.73;
                        double radialX = rx / (distance + 0.001);
                        double radialY = ry / (distance + 0.001);
                        lift[i] += influence * amplitude;
                        dx[i] += influence * amplitude * (radialX * 0.70 + Math.Cos(angle) * 0.45);
                        dy[i] += influence * amplitude * (radialY * 0.70 + Math.Sin(angle) * 0.45);
                        double irregular = 0.35 + 0.65 * DenpaNoise(gx * 0.19, gy * 0.19, seed + point * 47);
                        core[i] = Math.Max(core[i], OpticsSmoothstep(0.22, 0.88, influence) * irregular);
                    }
                }
            }

            int blurRadius = 1 + (int)Math.Round(tension * 2.0);
            lift = OpticsBlurField(lift, gw, gh, blurRadius);
            dx = OpticsBlurField(dx, gw, gh, blurRadius);
            dy = OpticsBlurField(dy, gw, gh, blurRadius);
            core = OpticsBlurField(core, gw, gh, blurRadius);
            double displacement = minSide * (.023 + moisture * .13) * (1.06 - elasticity * .35);

            RenderRows(w, h, (start, end) =>
            {
                for (int y = start; y < end; y++)
                {
                    if ((y & 7) == 0) CheckRenderCancellation();
                    double fy = (y + 0.5) * gh / h - 0.5;
                    for (int x = 0; x < w; x++)
                    {
                        if ((x & 4095) == 0) CheckRenderCancellation();
                        int i = y * w + x;
                        int c = s[i];
                        double fx = (x + 0.5) * gw / w - 0.5;
                        double localLift = DenpaClamp01(OpticsSampleField(lift, gw, gh, fx, fy));
                        double localDx = OpticsSampleField(dx, gw, gh, fx, fy);
                        double localDy = OpticsSampleField(dy, gw, gh, fx, fy);
                        double localCore = OpticsSampleField(core, gw, gh, fx, fy);
                        double stretch = 0.60 + localLift * (0.80 + elasticity * 0.55);
                        int warped = DenpaSample(s, w, h, x + localDx * displacement * stretch,
                            y + localDy * displacement * stretch, false);
                        double gradientX = OpticsSampleField(lift, gw, gh, fx + 1, fy) -
                                           OpticsSampleField(lift, gw, gh, fx - 1, fy);
                        double gradientY = OpticsSampleField(lift, gw, gh, fx, fy + 1) -
                                           OpticsSampleField(lift, gw, gh, fx, fy - 1);
                        double rim = DenpaClamp01((Math.Abs(gradientX) + Math.Abs(gradientY)) * 2.4);
                        double shade = DenpaClamp(1.0 - rim * 0.28 + (gradientX - gradientY) * 0.75, 0.70, 1.30);
                        double r = R(warped) * shade;
                        double g = G(warped) * shade;
                        double b = B(warped) * shade;

                        double fragmentNoise = DenpaNoise(x * 0.11, y * 0.11, seed + 911);
                        double fragment = OpticsSmoothstep(.41, .68,
                            localCore + (fragmentNoise - 0.5) * 0.28 + moisture * 0.08);
                        if (fragment > 0.001)
                        {
                            int piece = DenpaSample(s, w, h,
                                x + localDx * displacement * 2.35 + minSide * 0.006,
                                y + localDy * displacement * 2.35 + minSide * 0.004, false);
                            double substrate = DenpaLuma(c) * 255.0 * 0.52;
                            r = DenpaMix(substrate, R(piece), fragment);
                            g = DenpaMix(substrate, G(piece), fragment);
                            b = DenpaMix(substrate, B(piece), fragment);
                            double outline = fragment * (1.0 - fragment) * 4.0;
                            r *= 1.0 - outline * 0.38;
                            g *= 1.0 - outline * 0.38;
                            b *= 1.0 - outline * 0.38;
                        }

                        double flash = rim * (.28 + fragment * .72);
                        d[i] = Pk(A(c), r + flash * 93, g + flash * 48, b + flash * 115);
                    }
                }
            });
            return d;
        }

        private static int[] OpticsHolographicEncoding(int[] s, int w, int h, double[] p)
        {
            int n = w * h;
            var d = new int[n];
            int size = OpticsFftSize(Math.Max(w, h));
            int length = size * size;
            int seed = (int)p[5];
            int plane = (int)Math.Round(p[4]);
            double wavelength = DenpaClamp(p[0], 380.0, 750.0) / 550.0;
            double distance = DenpaClamp(p[1], 0.0, 1000.0);
            double angle = DenpaClamp(p[2], -60.0, 60.0) * Math.PI / 180.0;
            double coherence = DenpaClamp01(p[3] / 100.0);
            double visibility = coherence;
            var field = new Complex[length];
            var referencePhase = new double[length];
            var transfer = new Complex[length];
            double carrier = Math.PI * 2.0 * size / (22.0 * wavelength);
            double propagation = 0.15 + distance / 80.0;

            for (int y = 0; y < size; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                double sy = (y + 0.5) * h / size - 0.5;
                for (int x = 0; x < size; x++)
                {
                    int i = y * size + x;
                    double sx = (x + 0.5) * w / size - 0.5;
                    int c = DenpaSample(s, w, h, sx, sy);
                    double luma = DenpaLuma(c);
                    double red = R(c) / 255.0;
                    double green = G(c) / 255.0;
                    double blue = B(c) / 255.0;
                    double chromaPhase = Math.Atan2(green - blue, red - luma + 0.000001);
                    double phaseNoise = (DenpaNoise(x * 0.16, y * 0.16, seed) - 0.5) *
                                        (0.35 + (1.0 - coherence) * 1.8);
                    double objectPhase = chromaPhase * 0.42 + phaseNoise;
                    double amplitude = 0.18 + luma * 0.82;
                    field[i] = new Complex(amplitude * Math.Cos(objectPhase), amplitude * Math.Sin(objectPhase));
                    double nx = x / (double)size - 0.5;
                    double ny = y / (double)size - 0.5;
                    referencePhase[i] = carrier * (Math.Sin(angle) * nx + Math.Cos(angle) * ny * 0.12) +
                                        (DenpaHash01(x, y, seed + 73) - 0.5) * (1.0 - coherence) * 0.55;
                    double fx = (x <= size / 2 ? x : x - size) / (double)size;
                    double fy = (y <= size / 2 ? y : y - size) / (double)size;
                    double fresnelPhase = -Math.PI * wavelength * propagation * (fx * fx + fy * fy) * 4.0;
                    transfer[i] = new Complex(Math.Cos(fresnelPhase), Math.Sin(fresnelPhase));
                }
            }

            if (plane != 0)
            {
                OpticsFft2D(field, size, false);
                if (plane == 1)
                    for (int i = 0; i < length; i++) field[i] *= transfer[i];
                OpticsFft2D(field, size, true);
            }

            var hologram = new double[length];
            var fringeCos = new double[length];
            var fringeSin = new double[length];
            double hologramMin = double.MaxValue, hologramMax = double.MinValue;
            const double referenceAmplitude = 1.15;
            for (int i = 0; i < length; i++)
            {
                if ((i & 4095) == 0) CheckRenderCancellation();
                double phase = Math.Atan2(field[i].Imaginary, field[i].Real) - referencePhase[i];
                double magnitude = field[i].Magnitude;
                double intensity = magnitude * magnitude + referenceAmplitude * referenceAmplitude +
                                   2.0 * referenceAmplitude * magnitude * Math.Cos(phase) * visibility;
                hologram[i] = intensity;
                fringeCos[i] = Math.Cos(phase);
                fringeSin[i] = Math.Sin(phase);
                hologramMin = Math.Min(hologramMin, intensity);
                hologramMax = Math.Max(hologramMax, intensity);
            }

            double hologramRange = Math.Max(0.000001, hologramMax - hologramMin);
            var reconstructed = new Complex[length];
            for (int i = 0; i < length; i++)
            {
                hologram[i] = (hologram[i] - hologramMin) / hologramRange;
                reconstructed[i] = new Complex(hologram[i] * Math.Cos(referencePhase[i]),
                    -hologram[i] * Math.Sin(referencePhase[i]));
            }

            if (plane == 1)
            {
                OpticsFft2D(reconstructed, size, false);
                for (int i = 0; i < length; i++) reconstructed[i] *= Complex.Conjugate(transfer[i]);
                OpticsFft2D(reconstructed, size, true);
            }
            else if (plane == 2)
            {
                OpticsFft2D(reconstructed, size, true);
            }

            var reconstructionReal = new double[length];
            var reconstructionImaginary = new double[length];
            double reconstructionMax = 0.000001;
            for (int i = 0; i < length; i++)
            {
                reconstructionReal[i] = reconstructed[i].Real;
                reconstructionImaginary[i] = reconstructed[i].Imaginary;
                reconstructionMax = Math.Max(reconstructionMax, reconstructed[i].Magnitude);
            }
            reconstructionReal = OpticsBlurField(reconstructionReal, size, size, 1);
            reconstructionImaginary = OpticsBlurField(reconstructionImaginary, size, size, 1);
            var reconstructionAmplitude = new double[length];
            for (int i = 0; i < length; i++)
            {
                double real = reconstructionReal[i];
                double imaginary = reconstructionImaginary[i];
                reconstructionAmplitude[i] = DenpaClamp01(Math.Sqrt(real * real + imaginary * imaginary) / reconstructionMax);
            }

            double reconstructionMix = plane == 0 ? 0.18 : plane == 1 ? 0.38 : 0.50;
            double spectral = wavelength - 1.0;
            RenderRows(w, h, (start, end) =>
            {
                for (int y = start; y < end; y++)
                {
                    if ((y & 7) == 0) CheckRenderCancellation();
                    double fy = (y + 0.5) * size / h - 0.5;
                    for (int x = 0; x < w; x++)
                    {
                        if ((x & 4095) == 0) CheckRenderCancellation();
                        int i = y * w + x;
                        int c = s[i];
                        double fx = (x + 0.5) * size / w - 0.5;
                        double holo = OpticsSampleField(hologram, size, size, fx, fy);
                        double cosine = OpticsSampleField(fringeCos, size, size, fx, fy);
                        double sine = OpticsSampleField(fringeSin, size, size, fx, fy);
                        double rec = OpticsSampleField(reconstructionAmplitude, size, size, fx, fy);
                        double luma = DenpaLuma(c);
                        double reconstructedLuma = DenpaMix(luma, DenpaClamp01(rec * 1.15), reconstructionMix);
                        double luminanceScale = DenpaClamp(reconstructedLuma / Math.Max(0.04, luma), 0.35, 2.20);
                        double offsetR = spectral * 0.80 + 0.12;
                        double offsetG = 0.02;
                        double offsetB = -spectral * 0.80 - 0.12;
                        double fringeR = 0.5 + 0.5 * (cosine * Math.Cos(offsetR) + sine * Math.Sin(offsetR));
                        double fringeG = 0.5 + 0.5 * (cosine * Math.Cos(offsetG) + sine * Math.Sin(offsetG));
                        double fringeB = 0.5 + 0.5 * (cosine * Math.Cos(offsetB) + sine * Math.Sin(offsetB));
                        double structure = 0.85 + holo * 0.30;
                        double modR = structure * (1.0 + visibility * (fringeR - 0.5) * .73);
                        double modG = structure * (1.0 + visibility * (fringeG - 0.5) * .73);
                        double modB = structure * (1.0 + visibility * (fringeB - 0.5) * .73);
                        double speckle = (DenpaHash01(x, y, seed + 211) - 0.5) * visibility * 2.2;
                        double glint = Math.Pow(Math.Max(0.0, fringeG), 10.0) * visibility * 32;
                        double diffraction = visibility * rec * 51;
                        d[i] = Pk(A(c), R(c) * luminanceScale * modR + speckle + glint + diffraction * fringeR,
                            G(c) * luminanceScale * modG + speckle + glint + diffraction * fringeG * .6,
                            B(c) * luminanceScale * modB + speckle + glint + diffraction * fringeB);
                    }
                }
            });
            return d;
        }

        private static int[] OpticsRetinalPersistence(int[] s, int w, int h, double[] p)
        {
            int n = w * h;
            var d = new int[n];
            var (gw, gh) = OpticsGrid(w, h, 192);
            int fieldLength = gw * gh;
            var exposureRg = new double[fieldLength];
            var exposureYellow = new double[fieldLength];
            var exposureLuma = new double[fieldLength];
            var sensitivity = new double[fieldLength];
            var recovery = new double[fieldLength];
            int seed = (int)p[4];
            double duration = DenpaClamp01((p[0] - 1.0) / 99.0);
            double adaptation = DenpaClamp01(p[1] / 100.0);
            double recoveryAmount = DenpaClamp01(p[2] / 100.0);
            double spatial = DenpaClamp01((p[3] - 1.0) / 99.0);

            for (int gy = 0; gy < gh; gy++)
            {
                if ((gy & 7) == 0) CheckRenderCancellation();
                double sy = (gy + 0.5) * h / gh - 0.5;
                for (int gx = 0; gx < gw; gx++)
                {
                    double sx = (gx + 0.5) * w / gw - 0.5;
                    int i = gy * gw + gx;
                    int c = DenpaSample(s, w, h, sx, sy);
                    double r = R(c) / 255.0;
                    double g = G(c) / 255.0;
                    double b = B(c) / 255.0;
                    exposureRg[i] = r - g;
                    exposureYellow[i] = (r + g) * 0.5 - b;
                    exposureLuma[i] = DenpaLuma(c) - 0.5;
                    sensitivity[i] = 0.72 + DenpaFbm(gx * 0.08, gy * 0.08, seed + 5, 3) * 0.56;
                    recovery[i] = 0.82 + DenpaNoise(gx * 0.13, gy * 0.13, seed + 19) * 0.36;
                }
            }

            int blurRadius = 1 + (int)Math.Round(spatial * 5.0);
            exposureRg = OpticsBlurField(exposureRg, gw, gh, blurRadius);
            exposureYellow = OpticsBlurField(exposureYellow, gw, gh, blurRadius);
            exposureLuma = OpticsBlurField(exposureLuma, gw, gh, blurRadius);
            var adaptedRg = new double[fieldLength];
            var adaptedYellow = new double[fieldLength];
            var adaptedLuma = new double[fieldLength];
            double exposureResponse = 1.0 - Math.Exp(-(0.2 + duration * 2.5));
            double heading = DenpaHash01(seed, 31, 443) * Math.Tau;
            double distance = Math.Max(1, Math.Min(gw, gh) * (.025 + duration * .14));
            double trailX = Math.Cos(heading) * distance, trailY = Math.Sin(heading) * distance;
            double persistence = (1 - recoveryAmount) * adaptation;
            for (int i = 0; i < fieldLength; i++)
            {
                if ((i & 4095) == 0) CheckRenderCancellation();
                double localExposure = exposureResponse * sensitivity[i];
                double localRecovery = Math.Exp(-recoveryAmount * 1.25 * recovery[i]);
                adaptedRg[i] = exposureRg[i] * localExposure * localRecovery;
                adaptedYellow[i] = exposureYellow[i] * localExposure * localRecovery;
                adaptedLuma[i] = exposureLuma[i] * localExposure * localRecovery;
            }

            RenderRows(w, h, (start, end) =>
            {
                for (int y = start; y < end; y++)
                {
                    if ((y & 7) == 0) CheckRenderCancellation();
                    double fy = (y + 0.5) * gh / h - 0.5;
                    for (int x = 0; x < w; x++)
                    {
                        if ((x & 4095) == 0) CheckRenderCancellation();
                        int i = y * w + x;
                        int c = s[i];
                        double fx = (x + 0.5) * gw / w - 0.5;
                        double rg = OpticsSampleField(adaptedRg, gw, gh, fx - trailX, fy - trailY)
                            + OpticsSampleField(adaptedRg, gw, gh, fx + trailX * .48, fy + trailY * .48) * .48;
                        double yellow = OpticsSampleField(adaptedYellow, gw, gh, fx - trailX, fy - trailY);
                        double luma = OpticsSampleField(adaptedLuma, gw, gh, fx - trailX, fy - trailY)
                            - OpticsSampleField(adaptedLuma, gw, gh, fx, fy);
                        double shiftR = (-rg * .91 - yellow * .50 - luma * .86) * persistence * 1.8;
                        double shiftG = (rg * 1.12 - yellow * .35 - luma * .46) * persistence * 1.8;
                        double shiftB = (yellow * 1.18 - luma * 1.05) * persistence * 1.8;
                        d[i] = Pk(A(c), R(c) + shiftR * 255.0, G(c) + shiftG * 255.0, B(c) + shiftB * 255.0);
                    }
                }
            });
            return d;
        }

        private static int[] OpticsPhotochemicalDevelopment(int[] s, int w, int h, double[] p)
        {
            int n = w * h;
            var d = new int[n];
            var (gw, gh) = OpticsGrid(w, h, 160);
            int fieldLength = gw * gh;
            var load = new double[fieldLength];
            var paperNoise = new double[fieldLength];
            int seed = (int)p[6];
            int process = (int)Math.Round(p[0]);
            double sensitivity = DenpaClamp(p[1] / 100.0, 0.25, 2.0);
            double exposureAmount = DenpaClamp(p[2], 0.0, 300.0) / 100.0;
            double exhaustionAmount = DenpaClamp01(p[3] / 100.0);
            double absorptionAmount = DenpaClamp01(p[4] / 100.0);
            double paperAmount = DenpaClamp01(p[5] / 100.0);

            for (int gy = 0; gy < gh; gy++)
            {
                if ((gy & 7) == 0) CheckRenderCancellation();
                double sy = (gy + 0.5) * h / gh - 0.5;
                for (int gx = 0; gx < gw; gx++)
                {
                    double sx = (gx + 0.5) * w / gw - 0.5;
                    int i = gy * gw + gx;
                    int c = DenpaSample(s, w, h, sx, sy);
                    load[i] = DenpaLuma(c) * (0.65 + DenpaNoise(gx * 0.09, gy * 0.09, seed) * 0.35);
                    paperNoise[i] = DenpaFbm(gx * 0.06, gy * 0.06, seed + 31, 4);
                }
            }
            load = OpticsBlurField(load, gw, gh, 2);
            double absorption = 0.25 + absorptionAmount * 1.75;
            double paper = 0.45 + paperAmount * 0.55;

            RenderRows(w, h, (start, end) =>
            {
                for (int y = start; y < end; y++)
                {
                    if ((y & 7) == 0) CheckRenderCancellation();
                    double fy = (y + 0.5) * gh / h - 0.5;
                    for (int x = 0; x < w; x++)
                    {
                        if ((x & 4095) == 0) CheckRenderCancellation();
                        int i = y * w + x;
                        int c = s[i];
                        double fx = (x + 0.5) * gw / w - 0.5;
                        double localLoad = OpticsSampleField(load, gw, gh, fx, fy);
                        double localPaper = OpticsSampleField(paperNoise, gw, gh, fx, fy);
                        double exhaustion = DenpaClamp01(exhaustionAmount * (0.45 + localLoad * 0.75) +
                                                         (localPaper - 0.5) * 0.12);
                        double exposure = DenpaLuma(c) * exposureAmount * sensitivity;
                        double density;
                        double pigmentR, pigmentG, pigmentB;
                        double paperR, paperG, paperB;
                        double grainAmount;
                        switch (process)
                        {
                            case 1:
                                density = 1.0 - Math.Exp(-2.0 * Math.Pow(Math.Max(0.0, exposure), 0.75) *
                                                         (1.0 - exhaustion * 0.45));
                                density = Math.Pow(DenpaClamp01(density), 0.90);
                                pigmentR = 0.025; pigmentG = 0.16; pigmentB = 0.42;
                                paperR = 0.92; paperG = 0.94; paperB = 0.88;
                                grainAmount = 0.012;
                                break;
                            case 2:
                                density = Math.Pow(DenpaClamp01(exposure * 1.30), 0.65) *
                                          (0.55 + absorptionAmount * 0.45) * (1.0 - exhaustion * 0.30);
                                pigmentR = DenpaMix(0.62, 0.20, density);
                                pigmentG = DenpaMix(0.34, 0.075, density);
                                pigmentB = DenpaMix(0.055, 0.018, density);
                                paperR = 0.97; paperG = 0.93; paperB = 0.78;
                                grainAmount = 0.008;
                                break;
                            case 3:
                                density = 1.0 - Math.Exp(-2.2 * exposure * (0.60 + absorption) *
                                                         (1.0 - exhaustion * 0.40));
                                int spectralPigment = FromHsl((0.56 + exposure * 0.32 + localPaper * 0.12) * 360.0,
                                    0.68, 0.30);
                                pigmentR = R(spectralPigment) / 255.0;
                                pigmentG = G(spectralPigment) / 255.0;
                                pigmentB = B(spectralPigment) / 255.0;
                                paperR = 0.91; paperG = 0.89; paperB = 0.95;
                                grainAmount = 0.016;
                                break;
                            default:
                                double silverExposure = (1 - DenpaLuma(c)) * exposureAmount * sensitivity;
                                density = 1.0 - Math.Exp(-2.9 * silverExposure * (1.0 - exhaustion * 0.35));
                                density = Math.Pow(DenpaClamp01(density), 0.85);
                                pigmentR = 0.075; pigmentG = 0.080; pigmentB = 0.090;
                                paperR = 1.00; paperG = 0.98; paperB = 0.92;
                                grainAmount = 0.026;
                                break;
                        }

                        double developed = DenpaClamp01(density * (1.0 - exhaustion * 0.55));
                        double transmission = Math.Exp(-absorption * developed * 1.40);
                        double paperRgb = paper * (0.96 + localPaper * 0.08);
                        double r = DenpaMix(pigmentR, paperRgb * paperR, transmission);
                        double g = DenpaMix(pigmentG, paperRgb * paperG, transmission);
                        double b = DenpaMix(pigmentB, paperRgb * paperB, transmission);
                        double grain = (DenpaHash01(x, y, seed + process * 101) - 0.5) * grainAmount *
                                       (0.35 + Math.Sin(Math.PI * developed) * 0.65);
                        r += grain + (localPaper - 0.5) * 0.018;
                        g += grain + (localPaper - 0.5) * 0.018;
                        b += grain + (localPaper - 0.5) * 0.018;
                        d[i] = Pk(A(c), r * 255.0, g * 255.0, b * 255.0);
                    }
                }
            });
            return d;
        }

        private static (int Width, int Height) OpticsGrid(int width, int height, int maxSide)
        {
            double scale = Math.Max(1.0, Math.Max(width, height) / (double)maxSide);
            return (Math.Max(1, (int)Math.Ceiling(width / scale)),
                Math.Max(1, (int)Math.Ceiling(height / scale)));
        }

        private static double OpticsSampleField(double[] field, int width, int height, double x, double y)
        {
            if (width == 1 && height == 1) return field[0];
            x = DenpaClamp(x, 0.0, width - 1.0);
            y = DenpaClamp(y, 0.0, height - 1.0);
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            int x1 = Math.Min(x0 + 1, width - 1), y1 = Math.Min(y0 + 1, height - 1);
            double tx = x - x0, ty = y - y0;
            double a = DenpaMix(field[y0 * width + x0], field[y0 * width + x1], tx);
            double b = DenpaMix(field[y1 * width + x0], field[y1 * width + x1], tx);
            return DenpaMix(a, b, ty);
        }

        private static double[] OpticsBlurField(double[] source, int width, int height, int radius)
        {
            var result = (double[])source.Clone();
            if (radius <= 0 || (width == 1 && height == 1)) return result;
            var temp = new double[source.Length];
            double inverse = 1.0 / (radius * 2.0 + 1.0);

            for (int y = 0; y < height; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                int row = y * width;
                double sum = 0;
                for (int j = -radius; j <= radius; j++) sum += source[row + Cp(j, width)];
                for (int x = 0; x < width; x++)
                {
                    temp[row + x] = sum * inverse;
                    sum += source[row + Cp(x + radius + 1, width)] - source[row + Cp(x - radius, width)];
                }
            }

            for (int x = 0; x < width; x++)
            {
                if ((x & 7) == 0) CheckRenderCancellation();
                double sum = 0;
                for (int j = -radius; j <= radius; j++) sum += temp[Cp(j, height) * width + x];
                for (int y = 0; y < height; y++)
                {
                    result[y * width + x] = sum * inverse;
                    sum += temp[Cp(y + radius + 1, height) * width + x] -
                           temp[Cp(y - radius, height) * width + x];
                }
            }
            return result;
        }

        private static double OpticsSmoothstep(double edge0, double edge1, double value)
        {
            double t = DenpaClamp01((value - edge0) / Math.Max(0.000001, edge1 - edge0));
            return t * t * (3.0 - 2.0 * t);
        }

        private static int OpticsFftSize(int maxSide)
        {
            int target = Math.Min(128, Math.Max(1, maxSide));
            int size = 1;
            while (size < target) size <<= 1;
            return size;
        }

        private static void OpticsFft2D(Complex[] data, int size, bool inverse)
        {
            for (int y = 0; y < size; y++)
            {
                if ((y & 7) == 0) CheckRenderCancellation();
                OpticsFft(data, y * size, 1, size, inverse);
            }
            for (int x = 0; x < size; x++)
            {
                if ((x & 7) == 0) CheckRenderCancellation();
                OpticsFft(data, x, size, size, inverse);
            }
        }

        private static void OpticsFft(Complex[] data, int start, int stride, int count, bool inverse)
        {
            int j = 0;
            for (int i = 1; i < count; i++)
            {
                int bit = count >> 1;
                while ((j & bit) != 0)
                {
                    j ^= bit;
                    bit >>= 1;
                }
                j ^= bit;
                if (i >= j) continue;
                int a = start + i * stride;
                int b = start + j * stride;
                Complex swap = data[a];
                data[a] = data[b];
                data[b] = swap;
            }

            for (int length = 2; length <= count; length <<= 1)
            {
                if ((length & 63) == 0) CheckRenderCancellation();
                double phase = (inverse ? 2.0 : -2.0) * Math.PI / length;
                Complex step = new Complex(Math.Cos(phase), Math.Sin(phase));
                int half = length >> 1;
                for (int offset = 0; offset < count; offset += length)
                {
                    Complex factor = Complex.One;
                    for (int k = 0; k < half; k++)
                    {
                        int even = start + (offset + k) * stride;
                        int odd = even + half * stride;
                        Complex evenValue = data[even];
                        Complex oddValue = data[odd] * factor;
                        data[even] = evenValue + oddValue;
                        data[odd] = evenValue - oddValue;
                        factor *= step;
                    }
                }
            }

            if (!inverse) return;
            double inverseCount = 1.0 / count;
            for (int i = 0; i < count; i++)
            {
                int index = start + i * stride;
                data[index] *= inverseCount;
            }
        }
    }
}
