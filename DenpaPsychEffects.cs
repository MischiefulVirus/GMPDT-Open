using System;
using System.Collections.Generic;

namespace PaintClone
{
    public static partial class Fx
    {
        internal static IEnumerable<Effect> DenpaPsychEffects()
        {
            yield return new Effect
            {
                Name = "Hemorrhagic Shadows",
                Cat = "Denpa",
                Description = "Grows crimson cellular and vascular structures inside luminance-selected shadow regions.",
                Ps = new[]
                {
                    P("Contamination %", 0, 100, 86),
                    P("Vascular density %", 0, 100, 78),
                    P("Shadow threshold %", 0, 100, 42),
                    P("Boundary attraction %", 0, 100, 65),
                    P("Cellular scale", 2, 48, 10),
                    P("Seed", 1, 999, 42)
                },
                Run = (s, w, h, p) => PsychHemorrhagicShadows(s, w, h,
                    p[0] / 100.0, p[1] / 100.0, p[2] / 100.0, p[3] / 100.0, (int)p[4], (int)p[5])
            };

            yield return new Effect
            {
                Name = "Shadow Autonomy",
                Cat = "Denpa",
                DrawsOnEmptyLayer = true,
                Description = "Projects a deformed shadow from an image silhouette. On an empty layer, make a selection to cast its shadow.",
                OwnsSelection = true,
                Ps = new[]
                {
                    P("Projection angle", 0, 360, 135),
                    DenpaChoice("Silhouette source", 0, "Luminance", "Alpha", "Edges", "Selection"),
                    P("Elevation", 5, 85, 27),
                    P("Deformation %", 0, 100, 48),
                    P("Penumbra", 0, 40, 5),
                    P("Seed", 1, 999, 42)
                },
                Run = (s, w, h, p) => PsychShadowAutonomy(s, w, h,
                    p[0], (int)p[1], p[2], p[3] / 100.0, p[4], (int)p[5])
            };

            yield return new Effect
            {
                Name = "Ontological Erasure",
                Cat = "Denpa",
                Description = "Reconstructs a selected object from surrounding pixels. Without a selection, estimates the subject.",
                Ps = new[]
                {
                    P("Existence %", 0, 100, 92),
                    P("Contour persistence %", 0, 100, 22),
                    P("Reconstruction radius", 2, 40, 14),
                    P("Texture coherence %", 0, 100, 65),
                    P("Seed", 1, 999, 42)
                },
                Run = (s, w, h, p) => PsychOntologicalErasure(s, w, h,
                    p[0] / 100.0, p[1] / 100.0, (int)p[2], p[3] / 100.0, (int)p[4])
            };

            yield return new Effect
            {
                Name = "Contradictory Illumination",
                Cat = "Denpa",
                Description = "Separates a coarse reflectance estimate and relights it with conflicting local fields.",
                Ps = new[]
                {
                    P("Light direction", 0, 360, 315),
                    P("Ambient temperature", 2700, 9000, 5500),
                    P("Illumination inconsistency %", 0, 100, 60),
                    P("Reflectance preservation %", 0, 100, 80),
                    P("Seed", 1, 999, 42)
                },
                Run = (s, w, h, p) => PsychContradictoryIllumination(s, w, h,
                    p[0], p[1], p[2] / 100.0, p[3] / 100.0, (int)p[4])
            };

            yield return new Effect
            {
                Name = "Associative Memory",
                Cat = "Denpa",
                Description = "Replaces perceptually related patches using coarse propagation search and repeated reconstruction.",
                Ps = new[]
                {
                    P("Association strength %", 0, 100, 82),
                    P("Patch size", 3, 32, 21),
                    P("Structural similarity %", 0, 100, 53),
                    P("Semantic incoherence %", 0, 100, 74),
                    P("Reconstruction passes", 1, 8, 3),
                    P("Seed", 1, 999, 42)
                },
                Run = (s, w, h, p) => PsychAssociativeMemory(s, w, h,
                    p[0] / 100.0, (int)p[1], p[2] / 100.0, p[3] / 100.0, (int)p[4], (int)p[5])
            };
        }

        private static int[] PsychHemorrhagicShadows(int[] source, int width, int height,
            double contamination, double density, double shadowThreshold, double boundaryAttraction,
            int cellularScale, int seed)
        {
            if (width <= 0 || height <= 0 || source.Length == 0) return new int[0];
            if (contamination <= 0 || density <= 0) return (int[])source.Clone();

            int workWidth, workHeight;
            var work = PsychDownsample(source, width, height, out workWidth, out workHeight);
            int count = work.Length;
            var luma = new double[count];
            var shadow = new double[count];
            var shadowBytes = new byte[count];
            var edge = new double[count];

            for (int y = 0; y < workHeight; y++)
            {
                CheckRenderCancellation();
                for (int x = 0; x < workWidth; x++)
                {
                    int i = y * workWidth + x;
                    luma[i] = DenpaLuma(work[i]);
                    double threshold = DenpaClamp01(shadowThreshold);
                    shadow[i] = 1.0 - PsychSmoothstep(threshold - 0.055, threshold + 0.055, luma[i]);
                    shadow[i] *= 0.35 + 0.65 * A(work[i]) / 255.0;
                    if (shadow[i] > 0.28) shadowBytes[i] = 1;
                    DenpaSobel(work, workWidth, workHeight, x, y, out double gx, out double gy);
                    edge[i] = Math.Sqrt(gx * gx + gy * gy);
                }
            }

            var labels = PsychLabelRegions(shadowBytes, workWidth, workHeight, out int[] regionSizes);
            int largestRegion = 0;
            foreach (int size in regionSizes) largestRegion = Math.Max(largestRegion, size);
            var distance = PsychDistanceToBackground(shadowBytes, workWidth, workHeight);
            cellularScale = (int)DenpaClamp(cellularScale, 2, 64);
            double boundaryFalloff = Math.Max(1.5, cellularScale * 0.38);
            var result = new int[count];

            for (int y = 0; y < workHeight; y++)
            {
                CheckRenderCancellation();
                for (int x = 0; x < workWidth; x++)
                {
                    int i = y * workWidth + x;
                    int pixel = work[i];
                    if (shadow[i] <= 0.001 || labels[i] == 0)
                    {
                        result[i] = pixel;
                        continue;
                    }

                    double warpX = (DenpaFbm(x * 0.031, y * 0.031, seed + 101, 3) - 0.5) * cellularScale * 1.8;
                    double warpY = (DenpaFbm(x * 0.031 + 31.7, y * 0.031 - 17.3, seed + 211, 3) - 0.5) * cellularScale * 1.8;
                    double wx = x + warpX;
                    double wy = y + warpY;
                    double cells = PsychVoronoiEdge(wx, wy, cellularScale, seed + 307);
                    double flow = DenpaFbm(wx / (cellularScale * 0.72), wy / (cellularScale * 0.72), seed + 401, 4);
                    double ridge = 1.0 - Math.Abs(flow * 2.0 - 1.0);
                    double veins = PsychSmoothstep(0.66, 0.96, ridge);
                    double vessel = Math.Max(cells * 0.88, veins);
                    double vesselMask = PsychSmoothstep(0.74 - density * 0.54, 0.92 - density * 0.43, vessel) * density;

                    int region = labels[i] - 1;
                    double regionRatio = largestRegion > 0 ? regionSizes[region] / (double)largestRegion : 0;
                    double regionGate = PsychSmoothstep(0.015, 0.42, regionRatio);
                    regionGate *= 0.62 + 0.38 * DenpaHash01(region, 7, seed);

                    double boundaryProximity = Math.Exp(-distance[i] / boundaryFalloff);
                    double edgeAffinity = PsychSmoothstep(0.018, 0.24, edge[i]);
                    double affinity = DenpaClamp01(boundaryProximity * 0.72 + edgeAffinity * 0.62);
                    double constraint = DenpaMix(1.0, 0.18 + 1.75 * affinity, boundaryAttraction);
                    constraint = DenpaClamp(constraint, 0.12, 2.2);

                    double pool = PsychSmoothstep(0.4, 0.74,
                        DenpaFbm(x * 0.034 + 9.1, y * 0.034 - 4.7, seed + 503, 3)) * 0.32;
                    double strength = contamination * shadow[i] * regionGate *
                        (vesselMask * constraint * 1.54 + pool * 1.15);
                    strength = DenpaClamp01(strength);
                    if (strength <= 0.0001)
                    {
                        result[i] = pixel;
                        continue;
                    }

                    double bloodR = DenpaMix(39, 234, vessel);
                    double bloodG = DenpaMix(0, 20, vessel * vessel);
                    double bloodB = DenpaMix(7, 31, vessel);
                    result[i] = Pk(A(pixel),
                        DenpaMix(R(pixel), bloodR, strength),
                        DenpaMix(G(pixel), bloodG, strength),
                        DenpaMix(B(pixel), bloodB, strength));
                }
            }

            return PsychFinish(result, workWidth, workHeight, source, width, height, work);
        }

        private static int[] PsychShadowAutonomy(int[] source, int width, int height,
            double projectionAngle, int silhouetteSource, double elevation, double deformation,
            double penumbra, int seed)
        {
            if (width <= 0 || height <= 0 || source.Length == 0) return new int[0];
            int workWidth, workHeight;
            var work = PsychDownsample(source, width, height, out workWidth, out workHeight);
            if (!DenpaHasPixels(work))
            {
                if (renderSelection == null) return (int[])source.Clone();
                silhouetteSource = 3;
            }
            int count = work.Length;
            var silhouette = new double[count];
            var luma = new double[count];

            for (int y = 0; y < workHeight; y++)
            {
                CheckRenderCancellation();
                for (int x = 0; x < workWidth; x++)
                {
                    int i = y * workWidth + x;
                    luma[i] = DenpaLuma(work[i]);
                    if (silhouetteSource == 1)
                    {
                        silhouette[i] = A(work[i]) / 255.0;
                    }
                    else if (silhouetteSource == 2)
                    {
                        DenpaSobel(work, workWidth, workHeight, x, y, out double gx, out double gy);
                        silhouette[i] = PsychSmoothstep(0.025, 0.2, Math.Sqrt(gx * gx + gy * gy));
                        silhouette[i] *= 0.35 + 0.65 * A(work[i]) / 255.0;
                    }
                }
            }

            if (silhouetteSource == 3)
            {
                var selected = PsychSelectionMask(width, height, workWidth, workHeight);
                if (selected == null) return (int[])source.Clone();
                silhouette = selected;
            }

            if (silhouetteSource == 0)
            {
                double threshold = PsychOtsuThreshold(luma);
                double borderSum = 0, centerSum = 0;
                int borderCount = 0, centerCount = 0;
                for (int y = 0; y < workHeight; y++)
                {
                    for (int x = 0; x < workWidth; x++)
                    {
                        int i = y * workWidth + x;
                        if (x == 0 || y == 0 || x == workWidth - 1 || y == workHeight - 1)
                        {
                            borderSum += luma[i];
                            borderCount++;
                        }
                        if (x >= workWidth / 4 && x < workWidth - workWidth / 4 &&
                            y >= workHeight / 4 && y < workHeight - workHeight / 4)
                        {
                            centerSum += luma[i];
                            centerCount++;
                        }
                    }
                }
                double borderMean = borderCount > 0 ? borderSum / borderCount : 0.5;
                double centerMean = centerCount > 0 ? centerSum / centerCount : borderMean;
                bool darkObject = centerMean <= borderMean;
                for (int i = 0; i < count; i++)
                {
                    double segmented = PsychSmoothstep(threshold - 0.045, threshold + 0.045, luma[i]);
                    silhouette[i] = darkObject ? 1.0 - segmented : segmented;
                    silhouette[i] *= 0.35 + 0.65 * A(work[i]) / 255.0;
                }
            }

            silhouette = PsychBlurScalar(silhouette, workWidth, workHeight, 0.65);
            double radians = projectionAngle * Math.PI / 180.0;
            double dirX = Math.Cos(radians);
            double dirY = Math.Sin(radians);
            double elevationRadians = DenpaClamp(elevation, 5, 85) * Math.PI / 180.0;
            double objectHeight = Math.Max(1.5, Math.Min(workWidth, workHeight) * 0.22);
            double projectionLength = objectHeight / Math.Max(0.08, Math.Tan(elevationRadians));
            projectionLength = DenpaClamp(projectionLength, 0, Math.Max(workWidth, workHeight) * 1.25);
            double deformPixels = DenpaClamp01(deformation) * Math.Min(workWidth, workHeight) * 0.2;
            int steps = (int)DenpaClamp(Math.Ceiling(projectionLength * 0.55) + 8, 8, 30);
            var projected = new double[count];

            RenderRows(workWidth, workHeight, (start, end) =>
            {
                for (int y = start; y < end; y++)
                {
                    CheckRenderCancellation();
                    for (int x = 0; x < workWidth; x++)
                    {
                        if ((x & 255) == 0) CheckRenderCancellation();
                        double wobble = (DenpaNoise(x * 0.024 + 13.1, y * 0.024 - 8.3, seed + 701) - 0.5) * 2.0;
                        double coverage = 0;
                        for (int step = 0; step <= steps; step++)
                        {
                            double t = step / (double)steps;
                            double sx = x - dirX * projectionLength * t;
                            double sy = y - dirY * projectionLength * t;
                            double warp = wobble * deformPixels * Math.Sin(t * Math.PI);
                            sx += -dirY * warp;
                            sy += dirX * warp;
                            if (sx >= 0 && sy >= 0 && sx <= workWidth - 1 && sy <= workHeight - 1)
                                coverage = Math.Max(coverage, PsychSampleScalar(silhouette, workWidth, workHeight, sx, sy));
                        }
                        projected[y * workWidth + x] = coverage;
                    }
                }
            });

            for (int i = 0; i < count; i++)
                projected[i] *= 1 - silhouette[i] * (silhouetteSource is 1 or 3 ? .93 : .65);
            projected = PsychBlurScalar(projected, workWidth, workHeight, Math.Max(0.5, penumbra * 0.62));
            double opacity = 0.58 + 0.24 * (1.0 - DenpaClamp(elevation, 5, 85) / 85.0);
            var result = new int[count];
            for (int i = 0; i < count; i++)
            {
                double coverage = PsychSmoothstep(.04, .78, projected[i]) * opacity;
                result[i] = DenpaInk(0x111022, coverage);
            }

            return DenpaCompositeInk(result, workWidth, workHeight, source, width, height);
        }

        private static int[] PsychOntologicalErasure(int[] source, int width, int height,
            double existence, double contourPersistence, int reconstructionRadius,
            double textureCoherence, int seed)
        {
            if (width <= 0 || height <= 0 || source.Length == 0) return new int[0];
            if (existence <= 0) return (int[])source.Clone();
            int workWidth, workHeight;
            var work = PsychDownsample(source, width, height, out workWidth, out workHeight);
            var mask = PsychSelectionMask(width, height, workWidth, workHeight) ?? PsychSaliencyMask(work, workWidth, workHeight);
            for (int i = 0; i < mask.Length; i++) mask[i] = DenpaClamp01(mask[i] * existence);

            int scaledRadius = Math.Max(1, (int)Math.Round(reconstructionRadius *
                Math.Min(workWidth, workHeight) / 256.0));
            var filled = PsychInpaintPyramid(work, workWidth, workHeight, mask,
                scaledRadius, DenpaClamp01(textureCoherence), seed);
            var softened = Blur(work, workWidth, workHeight, Math.Max(1, scaledRadius / 3));
            var result = new int[work.Length];

            for (int y = 0; y < workHeight; y++)
            {
                CheckRenderCancellation();
                for (int x = 0; x < workWidth; x++)
                {
                    int i = y * workWidth + x;
                    int pixel = work[i];
                    DenpaSobel(work, workWidth, workHeight, x, y, out double gx, out double gy);
                    double contour = PsychSmoothstep(0.025, 0.22, Math.Sqrt(gx * gx + gy * gy));
                    double persistence = DenpaClamp01(contourPersistence * contour * mask[i]);
                    double highR = R(pixel) - R(softened[i]);
                    double highG = G(pixel) - G(softened[i]);
                    double highB = B(pixel) - B(softened[i]);
                    double reconstructedR = DenpaMix(R(filled[i]), R(pixel), persistence * 0.48) + highR * persistence * 0.32;
                    double reconstructedG = DenpaMix(G(filled[i]), G(pixel), persistence * 0.48) + highG * persistence * 0.32;
                    double reconstructedB = DenpaMix(B(filled[i]), B(pixel), persistence * 0.48) + highB * persistence * 0.32;
                    result[i] = Pk(A(pixel),
                        DenpaMix(R(pixel), reconstructedR, mask[i]),
                        DenpaMix(G(pixel), reconstructedG, mask[i]),
                        DenpaMix(B(pixel), reconstructedB, mask[i]));
                }
            }

            return PsychFinish(result, workWidth, workHeight, source, width, height);
        }

        private static int[] PsychContradictoryIllumination(int[] source, int width, int height,
            double lightDirection, double ambientTemperature, double inconsistency,
            double reflectancePreservation, int seed)
        {
            if (width <= 0 || height <= 0 || source.Length == 0) return new int[0];
            int workWidth, workHeight;
            var work = PsychDownsample(source, width, height, out workWidth, out workHeight);
            int count = work.Length;
            var baseLight = Blur(work, workWidth, workHeight,
                Math.Max(2, (int)Math.Round(Math.Min(workWidth, workHeight) / 10.0)));
            PsychTemperatureRgb(ambientTemperature, out double tempR, out double tempG, out double tempB);
            double radians = lightDirection * Math.PI / 180.0;
            double dirX = Math.Cos(radians);
            double dirY = Math.Sin(radians);
            double phase = DenpaHash01(seed, 19, 811) * Math.PI * 2.0;
            double hotX = DenpaHash01(seed, 23, 821) * 1.2 - 0.6;
            double hotY = DenpaHash01(seed, 29, 831) * 1.2 - 0.6;
            var result = new int[count];

            for (int y = 0; y < workHeight; y++)
            {
                CheckRenderCancellation();
                double ny = workHeight > 1 ? (y / (double)(workHeight - 1) - 0.5) * 2.0 : 0;
                for (int x = 0; x < workWidth; x++)
                {
                    int i = y * workWidth + x;
                    double nx = workWidth > 1 ? (x / (double)(workWidth - 1) - 0.5) * 2.0 : 0;
                    double directional = nx * dirX + ny * dirY;
                    double noise = (DenpaFbm(x * 0.019 + 5.7, y * 0.019 - 3.2, seed + 901, 4) - 0.5) * 2.0;
                    double opposing = Math.Sin((nx * 1.71 + ny * 0.93) * Math.PI + phase);
                    double hot = Math.Exp(-((nx - hotX) * (nx - hotX) + (ny - hotY) * (ny - hotY)) * 4.5);
                    double contradiction = inconsistency * (directional * 0.34 + noise * 0.62 + opposing * 0.2 + hot * 0.24);
                    double field = DenpaClamp(1.0 + contradiction, 0.32, 1.85);
                    double clash = inconsistency * Math.Tanh(opposing + directional * .35 + noise * .7);
                    double lightR = DenpaMix(1, tempR, .42) * (1 + clash * .52);
                    double lightG = DenpaMix(1, tempG, .42) * (1 - Math.Abs(clash) * .33);
                    double lightB = DenpaMix(1, tempB, .42) * (1 - clash * .68);

                    int pixel = work[i];
                    int basePixel = baseLight[i];
                    double sourceLuma = DenpaLuma(pixel);
                    double baseLuma = DenpaLuma(basePixel);
                    if (sourceLuma < 0.015)
                    {
                        result[i] = pixel;
                        continue;
                    }

                    double ambient = Math.Max(.025, baseLuma);
                    double reflectance = DenpaClamp(sourceLuma / ambient, 0, 2.8);
                    double reconstructedLuma = DenpaMix(ambient, reflectance * ambient, reflectancePreservation) * field;
                    double scale = DenpaClamp(reconstructedLuma / sourceLuma, 0.25, 2.4);
                    double reconstructedR = R(pixel) * scale * lightR;
                    double reconstructedG = G(pixel) * scale * lightG;
                    double reconstructedB = B(pixel) * scale * lightB;
                    result[i] = Pk(A(pixel), reconstructedR, reconstructedG, reconstructedB);
                }
            }

            return PsychFinish(result, workWidth, workHeight, source, width, height, work);
        }

        private static int[] PsychAssociativeMemory(int[] source, int width, int height,
            double associationStrength, int patchSize, double structuralSimilarity,
            double semanticIncoherence, int reconstructionPasses, int seed)
        {
            if (width <= 0 || height <= 0 || source.Length == 0) return new int[0];
            associationStrength = DenpaClamp01(associationStrength);
            structuralSimilarity = DenpaClamp01(structuralSimilarity);
            semanticIncoherence = DenpaClamp01(semanticIncoherence);
            if (associationStrength <= 0) return (int[])source.Clone();
            int workWidth, workHeight;
            var work = PsychDownsample(source, width, height, out workWidth, out workHeight);
            if (workWidth < 3 || workHeight < 3)
                return PsychFinish(work, workWidth, workHeight, source, width, height);

            patchSize = (int)DenpaClamp(patchSize, 3, Math.Max(3, Math.Min(workWidth, workHeight)));
            int half = patchSize / 2;
            if (workWidth <= half * 2 || workHeight <= half * 2)
                half = Math.Max(0, Math.Min(workWidth, workHeight) / 2 - 1);
            if (half <= 0) return PsychFinish(work, workWidth, workHeight, source, width, height);

            int step = Math.Max(2, patchSize / 2);
            int gridWidth = (workWidth + step - 1) / step;
            int gridHeight = (workHeight + step - 1) / step;
            int patchCount = gridWidth * gridHeight;
            var candidateX = new int[patchCount];
            var candidateY = new int[patchCount];
            var candidateCost = new double[patchCount];
            for (int i = 0; i < patchCount; i++) candidateCost[i] = double.PositiveInfinity;

            PsychPerceptualChannels(work, workWidth, workHeight,
                out double[] donorY, out double[] donorCb, out double[] donorCr,
                out double[] donorGx, out double[] donorGy);

            for (int gy = 0; gy < gridHeight; gy++)
            {
                CheckRenderCancellation();
                for (int gx = 0; gx < gridWidth; gx++)
                {
                    int patch = gy * gridWidth + gx;
                    int tx = Math.Min(workWidth - half - 1, gx * step + half);
                    int ty = Math.Min(workHeight - half - 1, gy * step + half);
                    bool found = false;
                    for (int attempt = 0; attempt < 24; attempt++)
                    {
                        int cx = half + (int)(DenpaHash01(patch, attempt, seed + 1001) * (workWidth - half * 2));
                        int cy = half + (int)(DenpaHash01(patch, attempt, seed + 2003) * (workHeight - half * 2));
                        if (!PsychCandidateAllowed(cx, cy, tx, ty, half, workWidth, workHeight, associationStrength))
                            continue;
                        candidateX[patch] = cx;
                        candidateY[patch] = cy;
                        found = true;
                        break;
                    }
                    if (!found)
                    {
                        candidateX[patch] = half + (int)(DenpaHash01(patch, 91, seed + 3001) * (workWidth - half * 2));
                        candidateY[patch] = half + (int)(DenpaHash01(patch, 93, seed + 4001) * (workHeight - half * 2));
                    }
                }
            }

            int[] current = (int[])work.Clone();
            reconstructionPasses = (int)DenpaClamp(reconstructionPasses, 1, 8);
            for (int pass = 0; pass < reconstructionPasses; pass++)
            {
                PsychPerceptualChannels(current, workWidth, workHeight,
                    out double[] targetY, out double[] targetCb, out double[] targetCr,
                    out double[] targetGx, out double[] targetGy);

                for (int iteration = 0; iteration < 2; iteration++)
                {
                    for (int gy = 0; gy < gridHeight; gy++)
                    {
                        CheckRenderCancellation();
                        for (int gx = 0; gx < gridWidth; gx++)
                        {
                            int patch = gy * gridWidth + gx;
                            int tx = Math.Min(workWidth - half - 1, gx * step + half);
                            int ty = Math.Min(workHeight - half - 1, gy * step + half);
                            int bestX = candidateX[patch];
                            int bestY = candidateY[patch];
                            double bestCost = double.PositiveInfinity;

                            if (PsychCandidateAllowed(bestX, bestY, tx, ty, half, workWidth, workHeight, associationStrength))
                            {
                                bestCost = PsychPatchMatchCost(work, current,
                                    donorY, donorCb, donorCr, donorGx, donorGy,
                                    targetY, targetCb, targetCr, targetGx, targetGy,
                                    workWidth, workHeight, tx, ty, bestX, bestY, half,
                                    structuralSimilarity, semanticIncoherence);
                            }

                            if (gx > 0)
                            {
                                int cx = candidateX[patch - 1], cy = candidateY[patch - 1];
                                if (PsychCandidateAllowed(cx, cy, tx, ty, half, workWidth, workHeight, associationStrength))
                                {
                                    double cost = PsychPatchMatchCost(work, current,
                                        donorY, donorCb, donorCr, donorGx, donorGy,
                                        targetY, targetCb, targetCr, targetGx, targetGy,
                                        workWidth, workHeight, tx, ty, cx, cy, half,
                                        structuralSimilarity, semanticIncoherence);
                                    if (cost < bestCost) { bestCost = cost; bestX = cx; bestY = cy; }
                                }
                            }
                            if (gy > 0)
                            {
                                int cx = candidateX[patch - gridWidth], cy = candidateY[patch - gridWidth];
                                if (PsychCandidateAllowed(cx, cy, tx, ty, half, workWidth, workHeight, associationStrength))
                                {
                                    double cost = PsychPatchMatchCost(work, current,
                                        donorY, donorCb, donorCr, donorGx, donorGy,
                                        targetY, targetCb, targetCr, targetGx, targetGy,
                                        workWidth, workHeight, tx, ty, cx, cy, half,
                                        structuralSimilarity, semanticIncoherence);
                                    if (cost < bestCost) { bestCost = cost; bestX = cx; bestY = cy; }
                                }
                            }

                            for (int attempt = 0; attempt < 8; attempt++)
                            {
                                int cx = half + (int)(DenpaHash01(patch, attempt, seed + pass * 101 + iteration * 31 + 5001) * (workWidth - half * 2));
                                int cy = half + (int)(DenpaHash01(patch, attempt, seed + pass * 103 + iteration * 37 + 6001) * (workHeight - half * 2));
                                if (!PsychCandidateAllowed(cx, cy, tx, ty, half, workWidth, workHeight, associationStrength))
                                    continue;
                                double cost = PsychPatchMatchCost(work, current,
                                    donorY, donorCb, donorCr, donorGx, donorGy,
                                    targetY, targetCb, targetCr, targetGx, targetGy,
                                    workWidth, workHeight, tx, ty, cx, cy, half,
                                    structuralSimilarity, semanticIncoherence);
                                if (cost < bestCost) { bestCost = cost; bestX = cx; bestY = cy; }
                            }

                            int searchRadius = Math.Max(2, (int)(Math.Max(workWidth, workHeight) * 0.16 / (iteration + 1)));
                            for (int attempt = 0; attempt < 5; attempt++)
                            {
                                int cx = bestX + (int)Math.Round((DenpaHash01(patch, attempt, seed + 7001 + pass * 17 + iteration * 7) * 2.0 - 1.0) * searchRadius);
                                int cy = bestY + (int)Math.Round((DenpaHash01(patch, attempt, seed + 8001 + pass * 19 + iteration * 11) * 2.0 - 1.0) * searchRadius);
                                if (!PsychCandidateAllowed(cx, cy, tx, ty, half, workWidth, workHeight, associationStrength))
                                    continue;
                                double cost = PsychPatchMatchCost(work, current,
                                    donorY, donorCb, donorCr, donorGx, donorGy,
                                    targetY, targetCb, targetCr, targetGx, targetGy,
                                    workWidth, workHeight, tx, ty, cx, cy, half,
                                    structuralSimilarity, semanticIncoherence);
                                if (cost < bestCost) { bestCost = cost; bestX = cx; bestY = cy; }
                            }

                            candidateX[patch] = bestX;
                            candidateY[patch] = bestY;
                            candidateCost[patch] = bestCost;
                        }
                    }
                }

                var accumulatedR = new double[work.Length];
                var accumulatedG = new double[work.Length];
                var accumulatedB = new double[work.Length];
                var accumulatedWeight = new double[work.Length];
                for (int gy = 0; gy < gridHeight; gy++)
                {
                    CheckRenderCancellation();
                    for (int gx = 0; gx < gridWidth; gx++)
                    {
                        int patch = gy * gridWidth + gx;
                        int tx = Math.Min(workWidth - half - 1, gx * step + half);
                        int ty = Math.Min(workHeight - half - 1, gy * step + half);
                        double confidence = Math.Exp(-Math.Min(12.0, candidateCost[patch]) * (4 - semanticIncoherence * 2.6));
                        if (confidence < 0.015) continue;
                        for (int dy = -half; dy <= half; dy++)
                        {
                            int targetYIndex = ty + dy;
                            if (targetYIndex < 0 || targetYIndex >= workHeight) continue;
                            double weightY = PsychSmoothstep(0, 1, 1.0 - Math.Abs(dy) / (half + 1.0));
                            for (int dx = -half; dx <= half; dx++)
                            {
                                int targetXIndex = tx + dx;
                                if (targetXIndex < 0 || targetXIndex >= workWidth) continue;
                                double weightX = PsychSmoothstep(0, 1, 1.0 - Math.Abs(dx) / (half + 1.0));
                                double weight = DenpaMix(weightX * weightY, Math.Min(weightX, weightY), semanticIncoherence) * confidence;
                                int donor = DenpaSample(work, workWidth, workHeight,
                                    candidateX[patch] + dx, candidateY[patch] + dy);
                                int index = targetYIndex * workWidth + targetXIndex;
                                accumulatedR[index] += R(donor) * weight;
                                accumulatedG[index] += G(donor) * weight;
                                accumulatedB[index] += B(donor) * weight;
                                accumulatedWeight[index] += weight;
                            }
                        }
                    }
                }

                double blend = associationStrength * (pass == 0 ? 1.0 : 0.65 / pass);
                for (int i = 0; i < current.Length; i++)
                {
                    if (accumulatedWeight[i] <= 0.0001) continue;
                    int pixel = current[i];
                    current[i] = Pk(A(pixel),
                        DenpaMix(R(pixel), accumulatedR[i] / accumulatedWeight[i], blend),
                        DenpaMix(G(pixel), accumulatedG[i] / accumulatedWeight[i], blend),
                        DenpaMix(B(pixel), accumulatedB[i] / accumulatedWeight[i], blend));
                }
            }

            return PsychFinish(current, workWidth, workHeight, source, width, height);
        }

        private static int[] PsychDownsample(int[] source, int width, int height,
            out int workWidth, out int workHeight)
        {
            double ratio = Math.Max(1.0, Math.Max(width, height) / 256.0);
            workWidth = Math.Max(1, (int)Math.Round(width / ratio));
            workHeight = Math.Max(1, (int)Math.Round(height / ratio));
            return PsychResizePremultiplied(source, width, height, workWidth, workHeight);
        }

        private static double[] PsychSelectionMask(int width, int height, int workWidth, int workHeight)
        {
            if (renderSelection == null) return null;
            var result = new double[workWidth * workHeight];
            for (int y = 0; y < workHeight; y++)
            {
                CheckRenderCancellation();
                for (int x = 0; x < workWidth; x++)
                {
                    int coverage = 0;
                    for (int sy = y * height / workHeight; sy < (y + 1) * height / workHeight; sy++)
                        for (int sx = x * width / workWidth; sx < (x + 1) * width / workWidth; sx++)
                            coverage = Math.Max(coverage, renderSelection[sy * width + sx]);
                    result[y * workWidth + x] = coverage / 255.0;
                }
            }
            return result;
        }

        private static int[] PsychFinish(int[] work, int workWidth, int workHeight,
            int[] source, int width, int height, int[] baseline = null)
        {
            var result = PsychResizePremultiplied(work, workWidth, workHeight, width, height);
            var originalLow = baseline != null && (width != workWidth || height != workHeight)
                ? PsychResizePremultiplied(baseline, workWidth, workHeight, width, height) : null;
            RenderRows(width, height, (first, end) =>
            {
                for (int i = first * width; i < end * width; i++)
                {
                    if ((i & 8191) == 0) CheckRenderCancellation();
                    int src = source[i], adjusted = result[i];
                    if (A(src) == 0) result[i] = src;
                    else if (originalLow == null) result[i] = (src & AM) | (adjusted & 0xFFFFFF);
                    else
                    {
                        int low = originalLow[i];
                        result[i] = Pk(A(src), R(src) + R(adjusted) - R(low),
                            G(src) + G(adjusted) - G(low), B(src) + B(adjusted) - B(low));
                    }
                }
            });
            return result;
        }

        private static int[] PsychResizePremultiplied(int[] source, int sourceWidth, int sourceHeight,
            int destinationWidth, int destinationHeight)
        {
            if (sourceWidth == destinationWidth && sourceHeight == destinationHeight)
                return (int[])source.Clone();
            var accelerated = GpuEffects.TryResizePremultiplied(source, sourceWidth, sourceHeight, destinationWidth, destinationHeight);
            if (accelerated != null) return accelerated;
            return PsychResizePremultipliedCpu(source, sourceWidth, sourceHeight, destinationWidth, destinationHeight);
        }

        internal static int[] PsychResizePremultipliedCpu(int[] source, int sourceWidth, int sourceHeight,
            int destinationWidth, int destinationHeight, bool allowSimd = true)
        {
            if (sourceWidth == destinationWidth && sourceHeight == destinationHeight)
                return (int[])source.Clone();
#if GMPDT_UNIFIED
            bool useSimd = allowSimd && DenpaResizeSimd.IsSupported;
#endif
            var result = new int[destinationWidth * destinationHeight];
            var left = new int[destinationWidth];
            var right = new int[destinationWidth];
            var fraction = new double[destinationWidth];
            for (int x = 0; x < destinationWidth; x++)
            {
                double sx = (x + 0.5) * sourceWidth / destinationWidth - 0.5;
                int start = (int)Math.Floor(sx);
                left[x] = Math.Clamp(start, 0, sourceWidth - 1);
                right[x] = Math.Clamp(start + 1, 0, sourceWidth - 1);
                fraction[x] = sx - start;
            }
            RenderRows(destinationWidth, destinationHeight, (first, end) =>
            {
                for (int y = first; y < end; y++)
                {
                    CheckRenderCancellation();
                    double sy = (y + 0.5) * sourceHeight / destinationHeight - 0.5;
                    int start = (int)Math.Floor(sy);
                    int top = Math.Clamp(start, 0, sourceHeight - 1) * sourceWidth;
                    int bottom = Math.Clamp(start + 1, 0, sourceHeight - 1) * sourceWidth;
                    double ty = sy - start;
                    int write = y * destinationWidth;
                    for (int x = 0; x < destinationWidth; x++)
                    {
                        if ((x & 8191) == 0) CheckRenderCancellation();
                        int p00 = source[top + left[x]], p10 = source[top + right[x]];
                        int p01 = source[bottom + left[x]], p11 = source[bottom + right[x]];
                        double tx = fraction[x];
                        double a = A(p00) * (1 - tx) * (1 - ty), b = A(p10) * tx * (1 - ty);
                        double c = A(p01) * (1 - tx) * ty, d = A(p11) * tx * ty;
                        double alpha = a + b + c + d;
                        if (alpha <= 0.5) continue;
#if GMPDT_UNIFIED
                        if (useSimd)
                        {
                            result[write + x] = DenpaResizeSimd.Pack(p00, p10, p01, p11, a, b, c, d, alpha);
                            continue;
                        }
#endif
                        result[write + x] = DenpaPack(
                            (R(p00) * a + R(p10) * b + R(p01) * c + R(p11) * d) / alpha,
                            (G(p00) * a + G(p10) * b + G(p01) * c + G(p11) * d) / alpha,
                            (B(p00) * a + B(p10) * b + B(p01) * c + B(p11) * d) / alpha, alpha);
                    }
                }
            });
            return result;
        }

        private static double[] PsychResizeScalar(double[] source, int sourceWidth, int sourceHeight,
            int destinationWidth, int destinationHeight)
        {
            if (sourceWidth == destinationWidth && sourceHeight == destinationHeight)
                return (double[])source.Clone();
            var result = new double[destinationWidth * destinationHeight];
            for (int y = 0; y < destinationHeight; y++)
            {
                CheckRenderCancellation();
                double sy = (y + 0.5) * sourceHeight / destinationHeight - 0.5;
                int y0 = (int)Math.Floor(sy);
                int y1 = Math.Min(sourceHeight - 1, y0 + 1);
                y0 = Math.Max(0, Math.Min(sourceHeight - 1, y0));
                double ty = sy - Math.Floor(sy);
                for (int x = 0; x < destinationWidth; x++)
                {
                    if ((x & 8191) == 0) CheckRenderCancellation();
                    double sx = (x + 0.5) * sourceWidth / destinationWidth - 0.5;
                    int x0 = (int)Math.Floor(sx);
                    int x1 = Math.Min(sourceWidth - 1, x0 + 1);
                    x0 = Math.Max(0, Math.Min(sourceWidth - 1, x0));
                    double tx = sx - Math.Floor(sx);
                    result[y * destinationWidth + x] = DenpaMix(
                        DenpaMix(source[y0 * sourceWidth + x0], source[y0 * sourceWidth + x1], tx),
                        DenpaMix(source[y1 * sourceWidth + x0], source[y1 * sourceWidth + x1], tx), ty);
                }
            }
            return result;
        }

        private static double PsychSampleScalar(double[] source, int width, int height, double x, double y)
        {
            x = DenpaClamp(x, 0, width - 1);
            y = DenpaClamp(y, 0, height - 1);
            int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
            int x1 = Math.Min(width - 1, x0 + 1), y1 = Math.Min(height - 1, y0 + 1);
            double tx = x - x0, ty = y - y0;
            return DenpaMix(
                DenpaMix(source[y0 * width + x0], source[y0 * width + x1], tx),
                DenpaMix(source[y1 * width + x0], source[y1 * width + x1], tx), ty);
        }

        private static double[] PsychBlurScalar(double[] source, int width, int height, double radius)
        {
            if (radius <= 0) return (double[])source.Clone();
            int blurRadius = Math.Max(1, (int)Math.Ceiling(radius));
            int count = source.Length;
            var current = (double[])source.Clone();
            var temporary = new double[count];
            var output = new double[count];
            double kernel = 1.0 / (blurRadius * 2 + 1);
            for (int pass = 0; pass < 2; pass++)
            {
                for (int y = 0; y < height; y++)
                {
                    CheckRenderCancellation();
                    int row = y * width;
                    double sum = 0;
                    for (int offset = -blurRadius; offset <= blurRadius; offset++)
                        sum += current[row + Cp(offset, width)];
                    for (int x = 0; x < width; x++)
                    {
                        temporary[row + x] = sum * kernel;
                        sum += current[row + Cp(x + blurRadius + 1, width)] -
                               current[row + Cp(x - blurRadius, width)];
                    }
                }
                for (int x = 0; x < width; x++)
                {
                    double sum = 0;
                    for (int offset = -blurRadius; offset <= blurRadius; offset++)
                        sum += temporary[Cp(offset, height) * width + x];
                    for (int y = 0; y < height; y++)
                    {
                        output[y * width + x] = sum * kernel;
                        sum += temporary[Cp(y + blurRadius + 1, height) * width + x] -
                               temporary[Cp(y - blurRadius, height) * width + x];
                    }
                }
                var swap = current;
                current = output;
                output = swap;
            }
            return current;
        }

        private static double PsychSmoothstep(double edge0, double edge1, double value)
        {
            if (edge1 <= edge0) return value < edge0 ? 0 : 1;
            double t = DenpaClamp01((value - edge0) / (edge1 - edge0));
            return t * t * (3.0 - 2.0 * t);
        }

        private static double PsychOtsuThreshold(double[] values)
        {
            var histogram = new int[256];
            int count = 0;
            double sum = 0;
            foreach (double value in values)
            {
                int bin = (int)Math.Round(DenpaClamp01(value) * 255);
                histogram[bin]++;
                count++;
                sum += value;
            }
            if (count == 0) return 0.5;
            double totalMean = sum / count;
            double leftCount = 0, leftSum = 0, bestVariance = -1;
            int bestBin = 127;
            for (int bin = 0; bin < 256; bin++)
            {
                leftCount += histogram[bin];
                leftSum += bin / 255.0 * histogram[bin];
                double rightCount = count - leftCount;
                if (leftCount == 0 || rightCount == 0) continue;
                double leftMean = leftSum / leftCount;
                double rightMean = (totalMean * count - leftSum) / rightCount;
                double variance = leftCount * rightCount * (leftMean - rightMean) * (leftMean - rightMean);
                if (variance > bestVariance)
                {
                    bestVariance = variance;
                    bestBin = bin;
                }
            }
            return (bestBin + 0.5) / 256.0;
        }

        private static int[] PsychLabelRegions(byte[] mask, int width, int height, out int[] sizes)
        {
            int count = width * height;
            var labels = new int[count];
            var queue = new int[count];
            var sizeList = new List<int>();
            int label = 0;
            for (int seed = 0; seed < count; seed++)
            {
                if (mask[seed] == 0 || labels[seed] != 0) continue;
                label++;
                int head = 0, tail = 0;
                queue[tail++] = seed;
                labels[seed] = label;
                int size = 0;
                while (head < tail)
                {
                    int index = queue[head++];
                    size++;
                    int x = index % width;
                    int y = index / width;
                    if (x > 0 && mask[index - 1] != 0 && labels[index - 1] == 0)
                    {
                        labels[index - 1] = label;
                        queue[tail++] = index - 1;
                    }
                    if (x + 1 < width && mask[index + 1] != 0 && labels[index + 1] == 0)
                    {
                        labels[index + 1] = label;
                        queue[tail++] = index + 1;
                    }
                    if (y > 0 && mask[index - width] != 0 && labels[index - width] == 0)
                    {
                        labels[index - width] = label;
                        queue[tail++] = index - width;
                    }
                    if (y + 1 < height && mask[index + width] != 0 && labels[index + width] == 0)
                    {
                        labels[index + width] = label;
                        queue[tail++] = index + width;
                    }
                    if ((size & 4095) == 0) CheckRenderCancellation();
                }
                sizeList.Add(size);
            }
            sizes = sizeList.ToArray();
            return labels;
        }

        private static byte[] PsychKeepLargeRegions(byte[] mask, int width, int height, double relativeSize)
        {
            var labels = PsychLabelRegions(mask, width, height, out int[] sizes);
            var result = new byte[mask.Length];
            int largest = 0;
            foreach (int size in sizes) largest = Math.Max(largest, size);
            if (largest == 0) return result;
            double minimum = largest * relativeSize;
            for (int i = 0; i < mask.Length; i++)
            {
                int label = labels[i];
                if (label > 0 && sizes[label - 1] >= minimum) result[i] = mask[i];
            }
            return result;
        }

        private static double[] PsychDistanceToBackground(byte[] mask, int width, int height)
        {
            int count = mask.Length;
            var distance = new double[count];
            for (int i = 0; i < count; i++) distance[i] = mask[i] == 0 ? 0 : 1000000.0;
            for (int y = 0; y < height; y++)
            {
                CheckRenderCancellation();
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    if (mask[i] == 0) continue;
                    double best = distance[i];
                    if (x > 0) best = Math.Min(best, distance[i - 1] + 1);
                    if (y > 0) best = Math.Min(best, distance[i - width] + 1);
                    if (x > 0 && y > 0) best = Math.Min(best, distance[i - width - 1] + 1.41421356);
                    if (x + 1 < width && y > 0) best = Math.Min(best, distance[i - width + 1] + 1.41421356);
                    distance[i] = best;
                }
            }
            for (int y = height - 1; y >= 0; y--)
            {
                CheckRenderCancellation();
                for (int x = width - 1; x >= 0; x--)
                {
                    int i = y * width + x;
                    if (mask[i] == 0) continue;
                    double best = distance[i];
                    if (x + 1 < width) best = Math.Min(best, distance[i + 1] + 1);
                    if (y + 1 < height) best = Math.Min(best, distance[i + width] + 1);
                    if (x + 1 < width && y + 1 < height) best = Math.Min(best, distance[i + width + 1] + 1.41421356);
                    if (x > 0 && y + 1 < height) best = Math.Min(best, distance[i + width - 1] + 1.41421356);
                    distance[i] = best;
                }
            }
            return distance;
        }

        private static double PsychVoronoiEdge(double x, double y, double scale, int seed)
        {
            double gridX = x / scale;
            double gridY = y / scale;
            int cellX = (int)Math.Floor(gridX);
            int cellY = (int)Math.Floor(gridY);
            double nearest = double.PositiveInfinity;
            double second = double.PositiveInfinity;
            for (int oy = -1; oy <= 1; oy++)
            {
                for (int ox = -1; ox <= 1; ox++)
                {
                    int cx = cellX + ox;
                    int cy = cellY + oy;
                    double featureX = cx + 0.12 + 0.76 * DenpaHash01(cx, cy, seed);
                    double featureY = cy + 0.12 + 0.76 * DenpaHash01(cx, cy, seed + 97);
                    double dx = gridX - featureX;
                    double dy = gridY - featureY;
                    double distance = dx * dx + dy * dy;
                    if (distance < nearest)
                    {
                        second = nearest;
                        nearest = distance;
                    }
                    else if (distance < second)
                    {
                        second = distance;
                    }
                }
            }
            if (double.IsPositiveInfinity(second)) return 0;
            double gap = Math.Sqrt(second) - Math.Sqrt(nearest);
            return 1.0 - PsychSmoothstep(0.015, 0.16, gap);
        }

        private static double PsychColorDistance(int first, int second)
        {
            double dr = (R(first) - R(second)) / 255.0;
            double dg = (G(first) - G(second)) / 255.0;
            double db = (B(first) - B(second)) / 255.0;
            return Math.Sqrt((dr * dr + dg * dg + db * db) / 3.0);
        }

        private static double[] PsychSaliencyMask(int[] source, int width, int height)
        {
            int count = source.Length;
            var mask = new double[count];
            if (count == 1) return mask;
            var blurred = Blur(source, width, height, Math.Max(2, (int)Math.Round(Math.Min(width, height) / 12.0)));
            double borderR = 0, borderG = 0, borderB = 0, borderA = 0;
            int borderCount = 0;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (x != 0 && y != 0 && x != width - 1 && y != height - 1) continue;
                    int pixel = source[y * width + x];
                    borderR += R(pixel);
                    borderG += G(pixel);
                    borderB += B(pixel);
                    borderA += A(pixel);
                    borderCount++;
                }
            }
            int borderColor = DenpaPack(
                borderCount > 0 ? borderR / borderCount : 0,
                borderCount > 0 ? borderG / borderCount : 0,
                borderCount > 0 ? borderB / borderCount : 0,
                borderCount > 0 ? borderA / borderCount : 0);
            double borderAlpha = borderCount > 0 ? borderA / borderCount : 0;
            var score = new double[count];
            var binary = new byte[count];
            for (int y = 0; y < height; y++)
            {
                CheckRenderCancellation();
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    int pixel = source[i];
                    double nx = width > 1 ? (x / (double)(width - 1) - 0.5) * 2.0 : 0;
                    double ny = height > 1 ? (y / (double)(height - 1) - 0.5) * 2.0 : 0;
                    double centerPrior = DenpaClamp01(1.0 - Math.Sqrt(nx * nx + ny * ny) / 1.41421356);
                    DenpaSobel(source, width, height, x, y, out double gx, out double gy);
                    double edge = PsychSmoothstep(0.02, 0.22, Math.Sqrt(gx * gx + gy * gy));
                    double borderDistance = PsychColorDistance(pixel, borderColor);
                    double localDistance = PsychColorDistance(pixel, blurred[i]);
                    double alphaDistance = Math.Abs(A(pixel) - borderAlpha) / 255.0;
                    score[i] = DenpaClamp01(borderDistance * 0.46 + localDistance * 0.34 +
                        centerPrior * 0.12 + edge * 0.05 + alphaDistance * 0.03);
                }
            }
            double threshold = PsychOtsuThreshold(score);
            for (int i = 0; i < count; i++) binary[i] = score[i] > threshold ? (byte)1 : (byte)0;
            binary = PsychKeepLargeRegions(binary, width, height, 0.18);
            var binaryDouble = new double[count];
            for (int i = 0; i < count; i++) binaryDouble[i] = binary[i];
            var softened = PsychBlurScalar(binaryDouble, width, height, 1.0);
            for (int i = 0; i < count; i++)
            {
                double detail = PsychSmoothstep(threshold, threshold + 0.12, score[i]);
                mask[i] = DenpaClamp01(softened[i] * 0.78 + detail * 0.3);
            }
            return mask;
        }

        private static int[] PsychHarmonicFill(int[] source, int width, int height, double[] mask,
            int iterations, int[] initial)
        {
            int count = source.Length;
            int blurRadius = Math.Max(1, (int)Math.Round(Math.Min(width, height) / 16.0));
            int[] anchorPixels = initial ?? Blur(source, width, height, blurRadius);
            var red = new double[count];
            var green = new double[count];
            var blue = new double[count];
            var unknown = new bool[count];
            for (int i = 0; i < count; i++)
            {
                int pixel = mask[i] > 0.02 ? anchorPixels[i] : source[i];
                red[i] = R(pixel);
                green[i] = G(pixel);
                blue[i] = B(pixel);
                unknown[i] = mask[i] > 0.02;
            }
            iterations = (int)DenpaClamp(iterations, 1, 160);
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                CheckRenderCancellation();
                for (int parity = 0; parity < 2; parity++)
                {
                    for (int y = 0; y < height; y++)
                    {
                        for (int x = 0; x < width; x++)
                        {
                            if (((x + y) & 1) != parity) continue;
                            int i = y * width + x;
                            if (!unknown[i]) continue;
                            double sumR = 0, sumG = 0, sumB = 0;
                            int neighbors = 0;
                            if (x > 0)
                            {
                                int n = i - 1;
                                sumR += unknown[n] ? red[n] : R(source[n]);
                                sumG += unknown[n] ? green[n] : G(source[n]);
                                sumB += unknown[n] ? blue[n] : B(source[n]);
                                neighbors++;
                            }
                            if (x + 1 < width)
                            {
                                int n = i + 1;
                                sumR += unknown[n] ? red[n] : R(source[n]);
                                sumG += unknown[n] ? green[n] : G(source[n]);
                                sumB += unknown[n] ? blue[n] : B(source[n]);
                                neighbors++;
                            }
                            if (y > 0)
                            {
                                int n = i - width;
                                sumR += unknown[n] ? red[n] : R(source[n]);
                                sumG += unknown[n] ? green[n] : G(source[n]);
                                sumB += unknown[n] ? blue[n] : B(source[n]);
                                neighbors++;
                            }
                            if (y + 1 < height)
                            {
                                int n = i + width;
                                sumR += unknown[n] ? red[n] : R(source[n]);
                                sumG += unknown[n] ? green[n] : G(source[n]);
                                sumB += unknown[n] ? blue[n] : B(source[n]);
                                neighbors++;
                            }
                            if (neighbors == 0)
                            {
                                red[i] = R(anchorPixels[i]);
                                green[i] = G(anchorPixels[i]);
                                blue[i] = B(anchorPixels[i]);
                            }
                            else
                            {
                                red[i] = (sumR + R(anchorPixels[i]) * 0.025) / (neighbors + 0.025);
                                green[i] = (sumG + G(anchorPixels[i]) * 0.025) / (neighbors + 0.025);
                                blue[i] = (sumB + B(anchorPixels[i]) * 0.025) / (neighbors + 0.025);
                            }
                        }
                    }
                }
            }
            var result = new int[count];
            for (int i = 0; i < count; i++)
                result[i] = Pk(A(source[i]), red[i], green[i], blue[i]);
            return result;
        }

        private static int[] PsychInpaintPyramid(int[] source, int width, int height, double[] mask,
            int radius, double coherence, int seed)
        {
            var pixelLevels = new List<int[]> { source };
            var maskLevels = new List<double[]> { mask };
            var widths = new List<int> { width };
            var heights = new List<int> { height };
            int currentWidth = width, currentHeight = height;
            while (Math.Max(currentWidth, currentHeight) > 40 && pixelLevels.Count < 3)
            {
                int nextWidth = Math.Max(1, currentWidth / 2);
                int nextHeight = Math.Max(1, currentHeight / 2);
                pixelLevels.Add(PsychResizePremultiplied(pixelLevels[pixelLevels.Count - 1],
                    currentWidth, currentHeight, nextWidth, nextHeight));
                maskLevels.Add(PsychResizeScalar(maskLevels[maskLevels.Count - 1],
                    currentWidth, currentHeight, nextWidth, nextHeight));
                widths.Add(nextWidth);
                heights.Add(nextHeight);
                currentWidth = nextWidth;
                currentHeight = nextHeight;
            }

            int last = pixelLevels.Count - 1;
            int[] filled = PsychHarmonicFill(pixelLevels[last], widths[last], heights[last],
                maskLevels[last], 90, null);
            for (int level = last; level >= 0; level--)
            {
                CheckRenderCancellation();
                if (level < last)
                {
                    filled = PsychResizePremultiplied(filled, widths[level + 1], heights[level + 1],
                        widths[level], heights[level]);
                    for (int i = 0; i < filled.Length; i++)
                        if (maskLevels[level][i] < 0.02) filled[i] = pixelLevels[level][i];
                    filled = PsychHarmonicFill(pixelLevels[level], widths[level], heights[level],
                        maskLevels[level], 12, filled);
                }
                if (coherence > 0.01)
                {
                    int levelRadius = Math.Max(1, radius >> (last - level));
                    filled = PsychPatchSynthesis(pixelLevels[level], filled, maskLevels[level],
                        widths[level], heights[level], levelRadius, coherence, seed + level * 137);
                }
            }
            return filled;
        }

        private static int[] PsychPatchSynthesis(int[] original, int[] current, double[] mask,
            int width, int height, int radius, double coherence, int seed)
        {
            int half = Math.Max(1, radius);
            var bestX = new int[current.Length];
            var bestY = new int[current.Length];
            for (int i = 0; i < current.Length; i++) { bestX[i] = -1; bestY[i] = -1; }
            PsychPerceptualChannels(original, width, height,
                out double[] donorY, out double[] donorCb, out double[] donorCr,
                out double[] donorGx, out double[] donorGy);

            for (int y = 0; y < height; y++)
            {
                CheckRenderCancellation();
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    if (mask[i] <= 0.03) continue;
                    for (int attempt = 0; attempt < 20; attempt++)
                    {
                        int cx = (int)(DenpaHash01(i, attempt, seed + 101) * width);
                        int cy = (int)(DenpaHash01(i, attempt, seed + 211) * height);
                        if (mask[cy * width + cx] > 0.03) continue;
                        bestX[i] = cx;
                        bestY[i] = cy;
                        break;
                    }
                }
            }

            for (int pass = 0; pass < 2; pass++)
            {
                PsychPerceptualChannels(current, width, height,
                    out double[] targetY, out double[] targetCb, out double[] targetCr,
                    out double[] targetGx, out double[] targetGy);
                for (int y = 0; y < height; y++)
                {
                    CheckRenderCancellation();
                    for (int x = 0; x < width; x++)
                    {
                        int i = y * width + x;
                        if (mask[i] <= 0.03) continue;
                        int localBestX = bestX[i], localBestY = bestY[i];
                        double localBestCost = double.PositiveInfinity;
                        if (localBestX >= 0)
                        {
                            localBestCost = PsychPatchMatchCost(original, current,
                                donorY, donorCb, donorCr, donorGx, donorGy,
                                targetY, targetCb, targetCr, targetGx, targetGy,
                                width, height, x, y, localBestX, localBestY, half, coherence, 0.12);
                        }
                        if (x > 0 && bestX[i - 1] >= 0)
                        {
                            int cx = bestX[i - 1], cy = bestY[i - 1];
                            double cost = PsychPatchMatchCost(original, current,
                                donorY, donorCb, donorCr, donorGx, donorGy,
                                targetY, targetCb, targetCr, targetGx, targetGy,
                                width, height, x, y, cx, cy, half, coherence, 0.12);
                            if (cost < localBestCost) { localBestCost = cost; localBestX = cx; localBestY = cy; }
                        }
                        if (y > 0 && bestX[i - width] >= 0)
                        {
                            int cx = bestX[i - width], cy = bestY[i - width];
                            double cost = PsychPatchMatchCost(original, current,
                                donorY, donorCb, donorCr, donorGx, donorGy,
                                targetY, targetCb, targetCr, targetGx, targetGy,
                                width, height, x, y, cx, cy, half, coherence, 0.12);
                            if (cost < localBestCost) { localBestCost = cost; localBestX = cx; localBestY = cy; }
                        }
                        for (int attempt = 0; attempt < 7; attempt++)
                        {
                            int cx = (int)(DenpaHash01(i, attempt, seed + 3001 + pass * 43) * width);
                            int cy = (int)(DenpaHash01(i, attempt, seed + 4001 + pass * 47) * height);
                            if (mask[cy * width + cx] > 0.03) continue;
                            double cost = PsychPatchMatchCost(original, current,
                                donorY, donorCb, donorCr, donorGx, donorGy,
                                targetY, targetCb, targetCr, targetGx, targetGy,
                                width, height, x, y, cx, cy, half, coherence, 0.12);
                            if (cost < localBestCost) { localBestCost = cost; localBestX = cx; localBestY = cy; }
                        }
                        bestX[i] = localBestX;
                        bestY[i] = localBestY;
                    }
                }
                double copyAmount = 0.3 + coherence * 0.7;
                for (int i = 0; i < current.Length; i++)
                {
                    if (mask[i] <= 0.03 || bestX[i] < 0) continue;
                    int donor = DenpaSample(original, width, height, bestX[i], bestY[i]);
                    int pixel = current[i];
                    current[i] = Pk(A(pixel),
                        DenpaMix(R(pixel), R(donor), copyAmount),
                        DenpaMix(G(pixel), G(donor), copyAmount),
                        DenpaMix(B(pixel), B(donor), copyAmount));
                }
            }
            return current;
        }

        private static void PsychPerceptualChannels(int[] source, int width, int height,
            out double[] luma, out double[] chromaB, out double[] chromaR,
            out double[] gradientX, out double[] gradientY)
        {
            int count = source.Length;
            luma = new double[count];
            chromaB = new double[count];
            chromaR = new double[count];
            gradientX = new double[count];
            gradientY = new double[count];
            for (int y = 0; y < height; y++)
            {
                CheckRenderCancellation();
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    int pixel = source[i];
                    double yValue = DenpaLuma(pixel);
                    luma[i] = yValue;
                    chromaB[i] = (B(pixel) / 255.0 - yValue) / 0.72;
                    chromaR[i] = (R(pixel) / 255.0 - yValue) / 0.72;
                    DenpaSobel(source, width, height, x, y, out gradientX[i], out gradientY[i]);
                }
            }
        }

        private static double PsychPatchMatchCost(int[] donor, int[] target,
            double[] donorY, double[] donorCb, double[] donorCr, double[] donorGx, double[] donorGy,
            double[] targetY, double[] targetCb, double[] targetCr, double[] targetGx, double[] targetGy,
            int width, int height, int targetX, int targetYPosition, int donorX, int donorYPosition,
            int half, double structuralSimilarity, double semanticIncoherence)
        {
            int stride = Math.Max(1, half / 2);
            double cost = 0;
            int samples = 0;
            double colorWeight = (1.0 - semanticIncoherence * 0.9) * (1.0 - structuralSimilarity * 0.55);
            double structureWeight = 0.12 + structuralSimilarity * 0.88;
            double weightSum = Math.Max(0.0001, colorWeight + structureWeight);
            for (int dy = -half; dy <= half; dy += stride)
            {
                int ty = Cp(targetYPosition + dy, height);
                for (int dx = -half; dx <= half; dx += stride)
                {
                    int tx = Cp(targetX + dx, width);
                    int sy = Cp(donorYPosition + dy, height);
                    int sx = Cp(donorX + dx, width);
                    int targetIndex = ty * width + tx;
                    int donorIndex = sy * width + sx;
                    double deltaY = targetY[targetIndex] - donorY[donorIndex];
                    double deltaCb = targetCb[targetIndex] - donorCb[donorIndex];
                    double deltaCr = targetCr[targetIndex] - donorCr[donorIndex];
                    double color = deltaY * deltaY + (deltaCb * deltaCb + deltaCr * deltaCr) * 0.5;
                    double targetGradient = Math.Sqrt(targetGx[targetIndex] * targetGx[targetIndex] +
                        targetGy[targetIndex] * targetGy[targetIndex]);
                    double donorGradient = Math.Sqrt(donorGx[donorIndex] * donorGx[donorIndex] +
                        donorGy[donorIndex] * donorGy[donorIndex]);
                    double dot = (targetGx[targetIndex] * donorGx[donorIndex] +
                        targetGy[targetIndex] * donorGy[donorIndex]) /
                        (targetGradient * donorGradient + 0.00001);
                    double angle = (1.0 - DenpaClamp(dot, -1, 1)) * 0.5;
                    double structure = Math.Abs(targetGradient - donorGradient) +
                        angle * Math.Min(targetGradient, donorGradient) * 0.35;
                    double alpha = Math.Abs(A(target[targetIndex]) - A(donor[donorIndex])) / 255.0;
                    cost += (colorWeight * color + structureWeight * structure) / weightSum + alpha * 0.12;
                    samples++;
                }
            }
            return samples > 0 ? cost / samples : double.PositiveInfinity;
        }

        private static bool PsychCandidateAllowed(int candidateX, int candidateY, int targetX, int targetY,
            int half, int width, int height, double associationStrength)
        {
            if (candidateX < half || candidateY < half ||
                candidateX >= width - half || candidateY >= height - half) return false;
            double dx = candidateX - targetX;
            double dy = candidateY - targetY;
            double separation = half + Math.Max(1.0, associationStrength * Math.Min(width, height) * 0.12);
            return dx * dx + dy * dy >= separation * separation;
        }

        private static void PsychTemperatureRgb(double kelvin, out double red, out double green, out double blue)
        {
            double temperature = DenpaClamp(kelvin, 1000, 40000) / 100.0;
            if (temperature <= 66)
            {
                red = 255;
                green = 99.4708025861 * Math.Log(temperature) - 161.1195681661;
                blue = temperature <= 19 ? 0 : 138.5177312231 * Math.Log(temperature - 10) - 305.0447927307;
            }
            else
            {
                red = 329.698727446 * Math.Pow(temperature - 60, -0.1332047592);
                green = 288.1221695283 * Math.Pow(temperature - 60, -0.0755148492);
                blue = 255;
            }
            red = DenpaClamp01(red / 255.0);
            green = DenpaClamp01(green / 255.0);
            blue = DenpaClamp01(blue / 255.0);
        }
    }
}
