using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PaintClone
{
    public static partial class Fx
    {
        private static Effect DenpaPowerlines() => new()
        {
            Name = "Wired Skyline", Cat = "Denpa",
            DrawsOnEmptyLayer = true,
            Description = "Procedural utility poles and sagging cable runs. Wires only leaves a transparent backdrop.",
            Ps = new[]
            {
                DenpaChoice("Preset", 0, "Silent Street", "Transformer Close-Up", "Crossed Signals",
                    "Bleached Noon", "Red Interference", "Midnight Feeder"),
                DenpaChoice("Output", 0, "Wires over image", "Full sky scene", "Bright areas only", "Wires only (transparent)"),
                P("Pole count", 1, 16, 7), P("Wires per span", 1, 20, 7),
                P("Perspective %", 0, 100, 75), P("Horizon %", 15, 95, 72),
                P("Cable sag %", 0, 100, 24), P("Hardware %", 0, 100, 65),
                P("Line weight %", 20, 240, 100), P("Signal grain %", 0, 100, 22),
                P("Sky mask threshold", 0, 255, 140), P("Opacity %", 0, 100, 100), P("Seed", 1, 99999, 42)
            },
            Run = RenderDenpaPowerlines
        };

        private static int[] RenderDenpaPowerlines(int[] input, int width, int height, double[] p)
        {
            int preset = (int)p[0], mode = (int)p[1], count = (int)p[2], strands = (int)p[3], seed = (int)p[12];
            double depth = p[4] / 100, horizon = p[5] / 100, sag = p[6] / 100, hardware = p[7] / 100;
            double grain = p[9] / 100;
            int opacity = Cl(p[11] * 2.55);
            if (opacity == 0) return mode == 3 ? new int[input.Length] : (int[])input.Clone();
            int foreground = preset switch { 4 => 0x240B20, 5 => 0x080E1C, _ => 0x161819 };
            (int sky, int haze) = preset switch
            {
                1 => (0x969E91, 0xEAE5CC), 2 => (0x77828D, 0xC6CACC), 3 => (0xBCBDAD, 0xFFF3D7),
                4 => (0x702636, 0xE48166), 5 => (0x232942, 0x687088), _ => (0x8C9C93, 0xE0DCC5)
            };
            double scale = Math.Min(1, 1600d / Math.Max(width, height));
            int w = Math.Max(1, (int)Math.Round(width * scale)), h = Math.Max(1, (int)Math.Round(height * scale));
            int[] raster;
            using (var bitmap = Px.Make(w, h))
            using (var g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                var poles = new (PointF Top, PointF Base, float Size)[count];
                double vanishingX = preset == 1 ? .27 : .53;
                float unit = Math.Max(.7f, (float)(Math.Min(w, h) / 650d * p[8] / 100));
                float X(double x) => (float)(x * w);
                float Y(double y) => (float)(y * h);
                for (int i = 0; i < count; i++)
                {
                    int rank = i / 2, ranks = (count + 1) / 2;
                    double distance = ranks == 1 ? 0 : rank / (double)(ranks - 1);
                    double perspective = 1 / (1 + distance * depth * 8);
                    double sign = (i & 1) == 0 ? 1 : -1;
                    double x = vanishingX + sign * (.31 * perspective + .027) +
                               (DenpaHash01(i, 0, seed) - .5) * .045;
                    double bottom = horizon + (.32 + .035 * sign) * perspective;
                    double top = bottom - (.90 + .11 * sign) * perspective;
                    if (preset == 1 && i == 0) { x = .84; top = -.24; bottom = 1.12; perspective = 1.3; }
                    if (preset == 2) { x += sign * .08; top -= .15; }
                    if (preset == 4) top += sign * .1;
                    poles[i] = (new PointF(X(x - .025 * sign * perspective), Y(top)),
                        new PointF(X(x), Y(bottom)), (float)perspective);
                }

                void Wire(PointF from, PointF to, float weight, double droop, int alpha)
                {
                    using var pen = new Pen(Color.FromArgb(alpha, Color.FromArgb(foreground)), Math.Max(.45f, weight));
                    float drop = (float)(Math.Abs(to.X - from.X) * droop);
                    g.DrawBezier(pen, from, new PointF((2 * from.X + to.X) / 3, (2 * from.Y + to.Y) / 3 + drop),
                        new PointF((from.X + 2 * to.X) / 3, (from.Y + 2 * to.Y) / 3 + drop), to);
                }

                for (int i = count - 1; i >= 0; i--)
                {
                    CheckRenderCancellation();
                    var pole = poles[i];
                    float weight = unit * pole.Size;
                    int alpha = Cl(120 + 135 * Math.Min(1, pole.Size));
                    for (int wire = 0; wire < strands; wire++)
                    {
                        float level = (wire % 5) * Y(.014) + (wire / 5) * Y(.056);
                        float across = ((wire % 5) - 2) * X(.02);
                        PointF from = new(pole.Top.X + across * pole.Size,
                            pole.Top.Y + (Y(.09) + level) * pole.Size);
                        int neighbor = i + 2;
                        PointF to = neighbor < count
                            ? new PointF(poles[neighbor].Top.X + across * poles[neighbor].Size,
                                poles[neighbor].Top.Y + (Y(.09) + level) * poles[neighbor].Size)
                            : new PointF(X(vanishingX), Y(horizon - .035) + level * .09f);
                        Wire(from, to, weight * (wire % 3 == 0 ? 1.4f : .72f), sag * .28, alpha);
                        if (i < 2 || preset == 2 && wire % 2 == 0)
                        {
                            float edgeX = (i & 1) == 0 ? X(-.08) : X(1.08);
                            float edgeY = from.Y + Y((DenpaHash01(i, wire, seed + 11) - .5) * (preset == 2 ? 1.18 : .67));
                            Wire(from, new PointF(edgeX, edgeY), weight, sag * .2, alpha);
                        }
                    }
                    using var ink = new SolidBrush(Color.FromArgb(alpha, Color.FromArgb(foreground)));
                    float poleWidth = Math.Max(.8f, weight * (preset == 1 && i == 0 ? 10 : 6));
                    g.FillPolygon(ink, new[]
                    {
                        new PointF(pole.Top.X - poleWidth * .32f, pole.Top.Y),
                        new PointF(pole.Top.X + poleWidth * .32f, pole.Top.Y),
                        new PointF(pole.Base.X + poleWidth * .5f, pole.Base.Y),
                        new PointF(pole.Base.X - poleWidth * .5f, pole.Base.Y)
                    });
                    int arms = hardware > 0 ? 1 + (int)(hardware * 3) : 0;
                    for (int arm = 0; arm < arms; arm++)
                    {
                        float y = pole.Top.Y + Y(.09 + arm * .055) * pole.Size;
                        float span = X(.115) * pole.Size;
                        g.FillRectangle(ink, pole.Top.X - span / 2, y, Math.Max(1, span), Math.Max(1, weight * 2));
                        for (int insulator = -2; insulator <= 2; insulator++)
                        {
                            float x = pole.Top.X + span * insulator / 5;
                            g.FillEllipse(ink, x - weight, y - weight * 3, weight * 2.2f, weight * 3);
                        }
                    }
                    if (hardware > .3 && (i < 2 || DenpaHash01(i, 24, seed) < hardware * .28))
                    {
                        float tx = pole.Top.X - poleWidth * 2.8f, ty = pole.Top.Y + Y(.25) * pole.Size;
                        g.FillRectangle(ink, tx, ty, poleWidth * 2.2f, poleWidth * 3.3f);
                        g.FillEllipse(ink, tx, ty - poleWidth * .45f, poleWidth * 2.2f, poleWidth);
                        for (int loop = 0; loop < 3; loop++)
                            Wire(new PointF(tx + loop * poleWidth * .6f, ty),
                                new PointF(pole.Top.X + poleWidth, ty - poleWidth * (1 + loop)),
                                weight, .64 + loop * .16, alpha);
                    }
                }
                raster = Px.Get(bitmap);
            }

            if (w != width || h != height) raster = PsychResizePremultiplied(raster, w, h, width, height);
            RenderRows(width, height, (start, end) =>
            {
                for (int y = start; y < end; y++)
                {
                    CheckRenderCancellation();
                    double t = Math.Clamp(y / (height * Math.Max(.15, horizon)), 0, 1);
                    double rr = DenpaMix(R(sky), R(haze), t), gg = DenpaMix(G(sky), G(haze), t), bb = DenpaMix(B(sky), B(haze), t);
                    for (int x = 0; x < width; x++)
                    {
                        int i = y * width + x, original = input[i], ink = raster[i];
                        if (mode == 1)
                        {
                            double noise = grain * ((DenpaHash01(x, y, seed + 7) - .5) * 36 - (y % 3 == 0 ? 8 : 0));
                            double ground = 0;
                            if (preset is 0 or 3 or 5 && y > height * horizon)
                            {
                                double distance = (y / (double)height - horizon) / (1 - horizon);
                                double road = Math.Abs(x / (double)width - .53) - (.02 + distance * .32);
                                ground = 13 + distance * 24 + (road > 0 ? distance * 31 : 0);
                            }
                            int skyPixel = Pk(255, rr + noise - ground, gg + noise - ground, bb + noise - ground);
                            raster[i] = Px.Over(original, DenpaInk(Px.Over(skyPixel, ink), opacity / 255d));
                        }
                        else
                        {
                            if (mode == 3) original = 0;
                            double coverage = mode == 2 ? Math.Clamp((DenpaLuma(original) * 255 - p[10] + 20) / 40, 0, 1)
                                * A(original) / 255d : 1;
                            int alpha = Cl(A(ink) * opacity * coverage / 255);
                            raster[i] = alpha == 0 ? original : Px.Over(original, (ink & 0xFFFFFF) | (alpha << 24));
                        }
                    }
                }
            });
            return raster;
        }
    }
}
