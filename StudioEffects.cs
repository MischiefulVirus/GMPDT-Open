using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace PaintClone
{
    public static partial class Fx
    {
        private static Param Ink(string name, int rgb, int slot = 0) => new Param
        {
            Name = name, Min = int.MinValue, Max = int.MaxValue, Def = unchecked((int)(0xFF000000u | (uint)rgb)),
            Color = true, ColorSlot = slot
        };

        private static IEnumerable<Effect> StudioEffects()
        {
            Effect E(string name, string category, Param[] parameters, Func<int[], int, int, double[], int[]> render) =>
                new Effect { Name = name, Cat = category, Ps = parameters, Run = render };
            Param Strength(int value = 60) => P("Strength %", 0, 100, value);
            Param Radius(int value = 10, int max = 100) => P("Radius", 1, max, value);
            Param Cell(int value = 18) => P("Cell size", 2, 140, value);
            Param Angle(int value = 45) => P("Angle", 0, 360, value);
            Param Seed() => P("Seed", 1, 9999, 42);
            int C(double value) => (int)value;
            double Q(double value) => value / 100;

            yield return E("Color Balance", "Color", new[] { P("Red / Cyan", -100, 100, 0), P("Green / Magenta", -100, 100, 0), P("Blue / Yellow", -100, 100, 0) },
                (s,w,h,p) => Map(s, c => Pk(A(c), R(c) + p[0], G(c) + p[1], B(c) + p[2])));
            yield return E("Binary Black and White", "Color", new[] { P("Threshold", 0, 255, 128) },
                (s,w,h,p) => Map(s, c => (c & AM) | (Lm(c) >= p[0] ? 0xFFFFFF : 0)));
            yield return E("Change Drawing Color", "Color", new[] { Ink("Ink", 0x30204d, 1) },
                (s,w,h,p) => Map(s, c => (c & AM) | (C(p[0]) & 0xFFFFFF)));
            yield return E("Mono Color", "Color", new[] { Ink("Tint", 0xe68f38, 1), Strength(100) },
                (s,w,h,p) => Map(s, c => Px.Lerp(c, Pk(A(c), R(C(p[0])) * Lm(c) / 255, G(C(p[0])) * Lm(c) / 255,
                    B(C(p[0])) * Lm(c) / 255), Cl(p[1] * 2.55))));
            yield return E("Gradient Map", "Color", new[] { Ink("Shadows", 0x20122d), Ink("Midtones", 0xc95d76),
                Ink("Highlights", 0xffe9a9), P("Midpoint %", 1, 99, 50), Strength(100) },
                (s,w,h,p) =>
                {
                    var lut = new int[256];
                    double mid = p[3] * 2.55;
                    for (int i = 0; i < 256; i++)
                        lut[i] = (i <= mid ? Px.Lerp(C(p[0]), C(p[1]), Cl(i / mid * 255)) :
                            Px.Lerp(C(p[1]), C(p[2]), Cl((i - mid) / (255 - mid) * 255))) & 0xFFFFFF;
                    return Map(s, c => Px.Lerp(c, (c & AM) | lut[Cl(Lm(c))], Cl(p[4] * 2.55)));
                });
            yield return E("Replace Color", "Color", new[] { Ink("Source", 0xffffff, 2), Ink("Replacement", 0x000000, 1),
                P("Tolerance", 0, 255, 24), P("Feather", 0, 100, 12) },
                (s,w,h,p) => Map(s, c => Px.Lerp(c, (c & AM) | (C(p[1]) & 0xFFFFFF), Cl(ColorMatch(c, C(p[0]), p[2], p[3]) * 255))));
            yield return E("Remove Background Color", "Color", new[] { Ink("Background", 0xffffff, 2),
                P("Tolerance", 0, 255, 20), P("Feather", 0, 100, 14) },
                (s,w,h,p) => Map(s, c => (c & 0xFFFFFF) | (Cl(A(c) * (1 - ColorMatch(c, C(p[0]), p[1], p[2]))) << 24)));
            yield return E("Extract Line Drawing", "Color", new[] { P("Paper white", 1, 255, 245), Ink("Ink", 0x000000, 1) },
                (s,w,h,p) => Map(s, c => (C(p[1]) & 0xFFFFFF) | (Cl(A(c) * (1 - Math.Min(1, Lm(c) / p[0]))) << 24)));
            yield return E("Handwriting Edges", "Color", new[] { P("Threshold", 2, 125, 28), Ink("Ink", 0x000000, 1) },
                (s,w,h,p) => SketchEdges(s,w,h,p[0],C(p[1]),false));

            yield return E("Stroke (Inner and Outer)", "Object", new[] { Radius(5, 45), Ink("Ink", 0x000000, 1), Strength(100) },
                (s,w,h,p) => AlphaStroke(s,w,h,C(p[0]),C(p[1]),Q(p[2]),true));
            yield return E("Stroke (Outer, Color)", "Object", new[] { Radius(5, 45), Ink("Ink", 0x000000, 1), Strength(100) },
                (s,w,h,p) => AlphaStroke(s,w,h,C(p[0]),C(p[1]),Q(p[2]),false));
            yield return E("Inner Glow", "Object", new[] { Radius(), Ink("Glow color", 0xffff90), Strength() },
                (s,w,h,p) => AlphaGlow(s,w,h,C(p[0]),C(p[1]),Q(p[2]),true));
            yield return E("Outer Glow", "Object", new[] { Radius(), Ink("Glow color", 0xffb54a), Strength(100) },
                (s,w,h,p) => AlphaGlow(s,w,h,C(p[0]),C(p[1]),Q(p[2]),false));
            yield return E("Wet Edge", "Object", new[] { Radius(4), Strength() },
                (s,w,h,p) => AlphaGlow(s,w,h,C(p[0]),unchecked((int)0xff1c0d16),Q(p[1]),true));
            yield return E("Inner Bevel", "Object", new[] { Radius(6, 20), Strength(70), Angle(135) },
                (s,w,h,p) => BevelObject(s,w,h,C(p[0]),p[1] * 2.55,(100 - p[1]) * 2.55,p[2]));
            yield return E("Outer Bevel", "Object", new[] { Radius(6, 30), Strength(80), Angle(135) },
                (s,w,h,p) => OuterRelief(s,w,h,C(p[0]),Q(p[1]),p[2]));
            yield return E("Relief HQ", "Object", new[] { Radius(3, 20), Strength(80), Angle(135) },
                (s,w,h,p) => ShadedSurface(s,w,h,C(p[0]),Q(p[1]),p[2],1));
            yield return E("Rounded Waterdrop", "Object", new[] { Radius(8, 30), Strength(55), Angle(135) },
                (s,w,h,p) => ShadedSurface(s,w,h,C(p[0]),Q(p[1]),p[2],3));
            yield return E("Satin", "Object", new[] { Radius(8, 30), Strength(55), Angle(45) },
                (s,w,h,p) => ShadedSurface(s,w,h,C(p[0]),Q(p[1]),p[2],2));
            yield return E("Extrude", "Object", new[] { P("Depth", 1, 100, 20), Angle(), Ink("Side color", 0x443b5f) },
                (s,w,h,p) => Extruded(s,w,h,C(p[0]),p[1],C(p[2])));

            yield return E("Chromatic Aberration", "Artistic", new[] { P("Offset", 0, 100, 4), Angle(0) },
                (s,w,h,p) => Chromatic(s,w,h,p[0],p[1]));
            yield return E("Glitch", "Artistic", new[] { P("Offset", 0, 300, 24), P("Band height", 1, 150, 12), Seed() },
                (s,w,h,p) => Glitched(s,w,h,C(p[0]),C(p[1]),C(p[2])));
            yield return E("Retro Game", "Artistic", new[] { Cell(7), P("Color levels", 2, 16, 5) },
                (s,w,h,p) => GridEffect(s,w,h,p[0],0,C(p[1]),unchecked((int)0x00000000)));
            yield return E("Chrome", "Artistic", new[] { Radius(3, 20), Strength(80), Angle(135) },
                (s,w,h,p) => ShadedSurface(s,w,h,C(p[0]),Q(p[1]),p[2],0));
            yield return E("Bloom", "Artistic", new[] { P("Threshold", 0, 254, 150), Radius(12, 50), Strength() },
                (s,w,h,p) => StudioBloom(s,w,h,C(p[0]),C(p[1]),Q(p[2]),false,p[1]));
            yield return E("Cross Filter", "Artistic", new[] { P("Threshold", 0, 254, 200), Radius(16, 70), Strength() },
                (s,w,h,p) => StudioBloom(s,w,h,C(p[0]),C(p[1]),Q(p[2]),true,p[1]));
            yield return E("Sheer", "Artistic", new[] { Ink("Veil color", 0xffffff, 1), Strength(28) },
                (s,w,h,p) => Map(s, c => Px.Lerp(c, (c & AM) | (C(p[0]) & 0xFFFFFF), Cl(p[1] * 2.55))));
            yield return E("Stained Glass", "Artistic", new[] { Cell(20), Seed(), Strength(75) },
                (s,w,h,p) => Crystalize(s,w,h,C(p[0]),C(p[1]),Q(p[2])));
            yield return E("Anime Background", "Artistic", new[] { Radius(4, 25), P("Color levels", 3, 32, 10), P("Edge threshold", 2, 125, 27) },
                (s,w,h,p) => Cartoon(s,w,h,C(p[0]),C(p[1]),p[2],false));
            yield return E("Manga Background", "Artistic", new[] { Radius(2, 25), P("Tone levels", 2, 16, 5), P("Edge threshold", 2, 125, 24) },
                (s,w,h,p) => Cartoon(s,w,h,C(p[0]),C(p[1]),p[2],true));

            yield return E("Hexagonal Pixelate", "Pixelation", new[] { Cell(15) }, (s,w,h,p) => GridEffect(s,w,h,p[0],1,0,0));
            yield return E("Dots (Hexagonal)", "Pixelation", new[] { Cell(15), P("Dot size %", 1, 100, 70), Ink("Paper", 0xffffff, 2) },
                (s,w,h,p) => GridEffect(s,w,h,p[0],2,C(p[1]),C(p[2])));
            yield return E("Dots (Square)", "Pixelation", new[] { Cell(15), P("Dot size %", 1, 100, 70), Ink("Paper", 0xffffff, 2) },
                (s,w,h,p) => GridEffect(s,w,h,p[0],3,C(p[1]),C(p[2])));
            yield return E("Pointillize", "Pixelation", new[] { Cell(12), P("Dot size %", 1, 100, 72), Ink("Paper", 0xffffff, 2) },
                (s,w,h,p) => GridEffect(s,w,h,p[0],4,C(p[1]),C(p[2])));
            yield return E("Expansion Lens", "Distort", new[] { Strength(), P("Radius %", 3, 100, 70) },
                (s,w,h,p) => StudioLens(s,w,h,Q(p[0]),Q(p[1]),0));
            yield return E("Fisheye Lens", "Distort", new[] { Strength(), P("Radius %", 3, 100, 100) },
                (s,w,h,p) => StudioLens(s,w,h,Q(p[0]),Q(p[1]),1));
            yield return E("Sphere Lens", "Distort", new[] { Strength(), P("Radius %", 3, 100, 85) },
                (s,w,h,p) => StudioLens(s,w,h,Q(p[0]),Q(p[1]),2));

            yield return E("Radial Line Gradation", "Comic", new[] { P("Line count", 8, 400, 64), P("Open center %", 0, 98, 45), Strength(90), Ink("Ink", 0x000000, 1), Seed() },
                (s,w,h,p) => ComicLines(s,w,h,C(p[0]),Q(p[1]),Q(p[2]),C(p[3]),C(p[4]),0));
            yield return E("Radial Lines", "Comic", new[] { P("Line count", 8, 400, 76), P("Open center %", 0, 98, 47), Strength(90), Ink("Ink", 0x000000, 1), Seed() },
                (s,w,h,p) => ComicLines(s,w,h,C(p[0]),Q(p[1]),Q(p[2]),C(p[3]),C(p[4]),1));
            yield return E("Speed Lines", "Comic", new[] { P("Line count", 8, 400, 70), P("Open center %", 0, 98, 38), Strength(95), Ink("Ink", 0x000000, 1), Seed() },
                (s,w,h,p) => ComicLines(s,w,h,C(p[0]),Q(p[1]),Q(p[2]),C(p[3]),C(p[4]),2));
            yield return E("God Rays", "Render", new[] { P("Ray count", 8, 400, 44), Strength(65), Ink("Light", 0xffe5b2), Seed() },
                (s,w,h,p) => ComicLines(s,w,h,C(p[0]),0,Q(p[1]),C(p[2]),C(p[3]),3));
            yield return E("Table Grid", "Comic", new[] { P("Columns", 1, 30, 3), P("Rows", 1, 30, 2), P("Border", 1, 50, 4), Ink("Border color", 0x000000, 1) },
                (s,w,h,p) => TableGrid(s,w,h,C(p[0]),C(p[1]),C(p[2]),C(p[3])));
            yield return E("Blur Frame", "Render", new[] { Radius(20, 65), P("Frame %", 1, 48, 12) },
                (s,w,h,p) => FrameBlur(s,w,h,C(p[0]),Q(p[1])));
            yield return E("Rain Streaks", "Render", new[] { P("Density %", 1, 100, 18), P("Length", 3, 160, 26), Angle(64),
                Strength(50), Seed() }, (s,w,h,p) => Rain(s,w,h,Q(p[0]),p[1],p[2],Q(p[3]),C(p[4])));
        }

        // Display-referred sRGB white balance for ordinary photo layers (not a RAW converter).
        // Gains are applied in linear light, with a neutral reference corrected to its original luminance.
        private static int[] ApplyPhotoWhiteBalance(int[] pixels, int w, int h, double[] values)
        {
            double strength = Math.Clamp(values[4] / 100, 0, 1);
            if (strength == 0) return (int[])pixels.Clone();
            double warm = Math.Clamp(values[2] / 100, -1, 1), tint = Math.Clamp(values[3] / 100, -1, 1);
            double red = Math.Pow(2, .75 * warm + .35 * tint);
            double green = Math.Pow(2, -.65 * tint);
            double blue = Math.Pow(2, -.75 * warm + .35 * tint);
            double brightness = .2126 * red + .7152 * green + .0722 * blue;
            red /= brightness; green /= brightness; blue /= brightness;

            int sample = (int)(long)values[1];
            if (values[0] >= .5 && A(sample) != 0 && Math.Min(R(sample), Math.Min(G(sample), B(sample))) >= 4)
            {
                double r = Decode(R(sample)), g = Decode(G(sample)), b = Decode(B(sample));
                double luminance = .2126 * r + .7152 * g + .0722 * b;
                red *= Math.Clamp(luminance / r, .25, 4);
                green *= Math.Clamp(luminance / g, .25, 4);
                blue *= Math.Clamp(luminance / b, .25, 4);
            }
            int[] redLut = Table(red), greenLut = Table(green), blueLut = Table(blue);
            return Map(pixels, c => A(c) == 0 ? c :
                (c & AM) | (redLut[R(c)] << 16) | (greenLut[G(c)] << 8) | blueLut[B(c)]);

            static double Decode(int value)
            {
                double s = value / 255d;
                return s <= .04045 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4);
            }
            int[] Table(double gain)
            {
                gain = 1 + (gain - 1) * strength;
                var table = new int[256];
                for (int i = 0; i < table.Length; ++i)
                {
                    double linear = Math.Clamp(Decode(i) * gain, 0, 1);
                    table[i] = Cl(255 * (linear <= .0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - .055));
                }
                return table;
            }
        }

        private static double ColorMatch(int c, int target, double tol, double feather)
        {
            double distance = Math.Max(Math.Abs(R(c) - R(target)),
                Math.Max(Math.Abs(G(c) - G(target)), Math.Abs(B(c) - B(target))));
            return distance <= tol ? 1 : feather == 0 ? 0 : Math.Max(0, 1 - (distance - tol) / feather);
        }

        private static int[] PerPixel(int[] source, int w, int h, Func<int, int, int, int> render)
        {
            var output = new int[source.Length];
            RenderRows(w,h,(start,end) =>
            {
                for (int y = start; y < end; y++)
                    for (int x = 0; x < w; x++) output[y*w+x] = render(x,y,y*w+x);
            });
            return output;
        }

        private static double LumaGradient(int[] s, int w, int h, int x, int y)
        {
            double dx = Lm(s[y*w+Cp(x+1,w)]) - Lm(s[y*w+Cp(x-1,w)]);
            double dy = Lm(s[Cp(y+1,h)*w+x]) - Lm(s[Cp(y-1,h)*w+x]);
            return Math.Sqrt(dx*dx+dy*dy);
        }

        private static int[] SketchEdges(int[] s, int w, int h, double threshold, int ink, bool opaque)
        {
            return PerPixel(s,w,h,(x,y,i) =>
            {
                int weight = Cl(Math.Clamp((LumaGradient(s,w,h,x,y)-threshold)/(threshold+2),0,1)*A(s[i]));
                return opaque ? Px.Lerp(s[i], (s[i] & AM) | (ink & 0xFFFFFF), weight)
                    : (ink & 0xFFFFFF) | (weight << 24);
            });
        }

        private static int[] AlphaGlow(int[] s, int w, int h, int radius, int rgb, double strength, bool inner)
        {
            var blurred = BlurAlpha(s,w,h,radius);
            return PerPixel(s,w,h,(x,y,i) => inner
                ? Px.Lerp(s[i], (s[i]&AM)|(rgb&0xFFFFFF), Cl((255-blurred[i])*strength*(A(s[i])/255.0)))
                : Px.Over((rgb&0xFFFFFF)|(Cl(blurred[i]*strength)<<24),s[i]));
        }

        private static int[] AlphaStroke(int[] s, int w, int h, int radius, int ink, double strength, bool inner)
        {
            var alpha = s.Select(c => (byte)A(c)).ToArray();
            var outer = SelectionMask.Morph(alpha,w,h,radius,true);
            var inside = inner ? SelectionMask.Morph(alpha,w,h,radius,false) : null;
            int rgb = ink & 0xFFFFFF;
            return PerPixel(s,w,h,(x,y,i) =>
            {
                int pixel = Px.Over(rgb | (Cl(outer[i]*strength) << 24), s[i]);
                if (inner) pixel = Px.Lerp(pixel,(pixel&AM)|rgb,Cl((alpha[i]-inside[i])*strength));
                return pixel;
            });
        }

        private static int[] OuterRelief(int[] s,int w,int h,int radius,double strength,double angle)
        {
            var a = BlurAlpha(s,w,h,radius);
            double r = angle*Math.PI/180, dx = Math.Cos(r), dy = Math.Sin(r);
            return PerPixel(s,w,h,(x,y,i) =>
            {
                double gx=a[y*w+Cp(x+1,w)]-a[y*w+Cp(x-1,w)], gy=a[Cp(y+1,h)*w+x]-a[Cp(y-1,h)*w+x];
                int shade=Cl(127+1.6*(dx*gx+dy*gy));
                return Px.Over(Pk(Cl(a[i]*strength),shade,shade,shade),s[i]);
            });
        }

        private static int[] ShadedSurface(int[] s,int w,int h,int radius,double amount,double angle,int mode)
        {
            var soft = Blur(s,w,h,radius);
            double dir = angle*Math.PI/180, vx = Math.Cos(dir), vy = Math.Sin(dir);
            return PerPixel(s,w,h,(x,y,i) =>
            {
                double dx=Lm(soft[y*w+Cp(x+1,w)])-Lm(soft[y*w+Cp(x-1,w)]);
                double dy=Lm(soft[Cp(y+1,h)*w+x])-Lm(soft[Cp(y-1,h)*w+x]);
                double light=(dx*vx+dy*vy)*2.5;
                int old=s[i];
                double level= mode switch
                {
                    0 => 127 + 125*Math.Cos((Lm(soft[i])+light)*Math.PI/68),
                    1 => 127 + light,
                    2 => Lm(old) + 62*Math.Sin((light+Lm(soft[i]))/36),
                    _ => Lm(old)+light+44*Math.Pow(Math.Clamp(light/65,0,1),2.5)
                };
                int effect = mode < 2 ? Pk(A(old),level,level,level) :
                    Pk(A(old),R(old)+level-Lm(old),G(old)+level-Lm(old),B(old)+level-Lm(old));
                return Px.Lerp(old,effect,Cl(amount*255));
            });
        }

        private static int[] Extruded(int[] s,int w,int h,int depth,double angle,int side)
        {
            double dir=angle*Math.PI/180;
            int rgb=side&0xFFFFFF;
            var output=new int[s.Length];
            var shifts=Enumerable.Range(1,depth).Select(i => ((int)Math.Round(Math.Cos(dir)*i),(int)Math.Round(Math.Sin(dir)*i))).Distinct().ToArray();
            RenderRows(w,h,(start,end) =>
            {
                for(int y=start;y<end;y++)
                for(int x=0;x<w;x++)
                {
                    int i=y*w+x;
                    if(A(s[i])==255) { output[i]=s[i]; continue; }
                    int opacity=0;
                    foreach(var (dx,dy) in shifts)
                    {
                        int xx=x-dx, yy=y-dy;
                        if((uint)xx<(uint)w && (uint)yy<(uint)h) opacity=Math.Max(opacity,A(s[yy*w+xx]));
                        if(opacity==255) break;
                    }
                    output[i]=Px.Over((opacity<<24)|rgb,s[i]);
                }
            });
            return output;
        }

        private static int[] Chromatic(int[] s,int w,int h,double distance,double angle)
        {
            double dir=angle*Math.PI/180, dx=Math.Cos(dir)*distance, dy=Math.Sin(dir)*distance;
            return PerPixel(s,w,h,(x,y,i) => Pk(A(s[i]), R(SamplePixel(s,w,h,x+dx,y+dy,true)),
                G(s[i]), B(SamplePixel(s,w,h,x-dx,y-dy,true))));
        }

        private static int[] Glitched(int[] s,int w,int h,int distance,int band,int seed)
        {
            var offsets=Enumerable.Range(0,(h+band-1)/band).Select(y=>(int)(ValueNoise(seed,y,0)*distance*2-distance)).ToArray();
            return PerPixel(s,w,h,(x,y,i) =>
            {
                int d=offsets[y/band];
                return Pk(A(s[i]),R(s[y*w+Cp(x+d,w)]),G(s[y*w+Cp(x-d/4,w)]),B(s[y*w+Cp(x-d,w)]));
            });
        }

        private static int[] StudioBloom(int[] s,int w,int h,int cutoff,int radius,double amount,bool cross,double size)
        {
            var highlights=Map(s,c => Lm(c) <= cutoff ? 0 : Pk(Cl((Lm(c)-cutoff)*A(c)/(255-cutoff)),R(c),G(c),B(c)));
            var soft=cross ? MotionBlur(highlights,w,h,Math.PI/4,radius) : Blur(highlights,w,h,radius);
            var other=cross ? MotionBlur(highlights,w,h,-Math.PI/4,radius) : null;
            return PerPixel(s,w,h,(x,y,i) =>
            {
                int shine=other==null ? soft[i] : Px.Over(soft[i],other[i]);
                double alpha=Math.Min(1,A(shine)*amount/255.0*(cross?3:2));
                int c=s[i];
                return Pk(A(c),R(c)+(255-R(c))*R(shine)/255*alpha,G(c)+(255-G(c))*G(shine)/255*alpha,
                    B(c)+(255-B(c))*B(shine)/255*alpha);
            });
        }

        private static int[] Cartoon(int[] s,int w,int h,int radius,int levels,double threshold,bool mono)
        {
            var smooth=Blur(s,w,h,radius);
            double step=255.0/(levels-1);
            double Quant(double channel)=>Math.Round(channel/step)*step;
            var quant=Map(smooth,c => mono ? Pk(A(c),Quant(Lm(c)),Quant(Lm(c)),Quant(Lm(c))) :
                Pk(A(c),Quant(R(c)),Quant(G(c)),Quant(B(c))));
            return SketchEdges(quant,w,h,threshold,unchecked((int)0xff242131),true);
        }

        private static int[] GridEffect(int[] s,int w,int h,double size,int mode,int amount,int paper)
        {
            double yStep=mode is 1 or 2 ? size * .8660254038 : size;
            return PerPixel(s,w,h,(x,y,i) =>
            {
                int row=(int)Math.Floor(y/yStep), col=(int)Math.Floor(x/size);
                double cx=0, cy=0, hit=double.MaxValue;
                if(mode is 1 or 2 or 4)
                {
                    for(int dy=-1;dy<=1;dy++)
                    for(int dx=-1;dx<=1;dx++)
                    {
                        int r=row+dy,c=col+dx;
                        double xx=(c+.5+(mode is 1 or 2 ? (r&1)*.5 : (ValueNoise(21,c,r)-.5)*.62))*size;
                        double yy=(r+.5+(mode==4 ? (ValueNoise(622,c,r)-.5)*.62 : 0))*yStep;
                        double d=(x-xx)*(x-xx)+(y-yy)*(y-yy);
                        if(d<hit){hit=d;cx=xx;cy=yy;}
                    }
                }
                else
                {
                    cx=(col+.5)*size;cy=(row+.5)*yStep;
                    hit=(x-cx)*(x-cx)+(y-cy)*(y-cy);
                }
                int sample=s[Cp((int)cy,h)*w+Cp((int)cx,w)];
                if(mode==0)
                {
                    double step=255.0/(amount-1);
                    return Pk(A(sample),Math.Round(R(sample)/step)*step,Math.Round(G(sample)/step)*step,
                        Math.Round(B(sample)/step)*step);
                }
                if(mode==1)return sample;
                double radius=size*.005*amount;
                double coverage=Math.Clamp(radius+.5-Math.Sqrt(hit),0,1);
                return Px.Lerp((s[i]&AM)|(paper&0xFFFFFF),sample,Cl(coverage*255));
            });
        }

        private static int[] StudioLens(int[] s,int w,int h,double strength,double scale,int mode)
        {
            double cx=(w-1)/2.0,cy=(h-1)/2.0,radius=Math.Max(1,Math.Min(w,h)*scale/2);
            return PerPixel(s,w,h,(x,y,i) =>
            {
                double dx=x-cx,dy=y-cy,r=Math.Sqrt(dx*dx+dy*dy)/radius;
                if(r>=1)return s[i];
                double q=mode switch {0=>1-strength*(1-r)*(1-r),1=>1-strength*(1-r*r),_=>1-strength*Math.Sqrt(1-r*r)};
                return SamplePixel(s,w,h,cx+dx*q,cy+dy*q,true);
            });
        }

        private static int[] ComicLines(int[] s,int w,int h,int count,double hole,double amount,int ink,int seed,int mode)
        {
            double rx=Math.Max(1,w/2.0),ry=Math.Max(1,h/2.0);
            return PerPixel(s,w,h,(x,y,i) =>
            {
                double dx=(x-rx)/rx,dy=(y-ry)/ry;
                double r=mode==2 ? Math.Abs(dx) : Math.Sqrt(dx*dx+dy*dy);
                double at=mode==2 ? (y+.5)*count/h : (Math.Atan2(dy,dx)/(2*Math.PI)+.5)*count;
                int index=(int)Math.Floor(at);
                double random=ValueNoise(seed,index,0), wave=Math.Abs(at-index-.5);
                double edge=Math.Max(0,1-wave/(.06+.22*random));
                double start=hole*(.75+.35*random);
                double fade=Math.Clamp((r-start)/Math.Max(.01,1-start),0,1);
                double weight=mode==1||mode==2 ? (r>=start?edge:0) :
                    mode==3 ? Math.Pow(Math.Max(0,1-wave*2),3)*(1-Math.Min(1,r*.66))*random : fade*edge;
                return Px.Over(s[i],(ink&0xFFFFFF)|(Cl(weight*amount*255)<<24));
            });
        }

        private static int[] TableGrid(int[] s,int w,int h,int columns,int rows,int border,int ink)
        {
            double cw=(double)w/columns,ch=(double)h/rows;
            return PerPixel(s,w,h,(x,y,i) =>
            {
                double a=x%cw,b=y%ch;
                return Math.Min(a,cw-a) < border*.5 || Math.Min(b,ch-b) < border*.5 ? Px.Over(s[i],ink) : s[i];
            });
        }

        private static int[] FrameBlur(int[] s,int w,int h,int radius,double percent)
        {
            var blurred=Blur(s,w,h,radius);
            double margin=Math.Max(1,Math.Min(w,h)*percent);
            return PerPixel(s,w,h,(x,y,i) =>
            {
                double d=Math.Min(Math.Min(x,w-1-x),Math.Min(y,h-1-y));
                return Px.Lerp(s[i],blurred[i],Cl((1-Math.Clamp(d/margin,0,1))*255));
            });
        }

        private static int[] Rain(int[] s,int w,int h,double density,double distance,double angle,double strength,int seed)
        {
            var noise=new int[s.Length];
            RenderRows(w,h,(start,end) =>
            {
                for(int y=start;y<end;y++)
                for(int x=0;x<w;x++)
                    if(ValueNoise(seed,x,y)>1-density*.12)noise[y*w+x]=unchecked((int)0xffffffff);
            });
            var streaks=MotionBlur(noise,w,h,angle*Math.PI/180,(int)Math.Min(100,distance));
            return PerPixel(s,w,h,(x,y,i) => Px.Over(s[i],0xE3ECFF|(Cl(A(streaks[i])*strength*5)<<24)));
        }
    }
}
