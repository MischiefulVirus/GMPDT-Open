using System;
using System.Collections.Generic;
using System.Numerics;

namespace PaintClone
{
    public static partial class Fx
    {
        static IEnumerable<Effect> ExperimentalGlitches()
        {
            Param Seed() => P("Seed", 1, 99999, 42);
            Param Amount() => P("Amount %", 0, 100, 65);
            Param Distance() => P("Distance", 1, 256, 32);
            Effect Add(string group, string name, Func<int[], int, int, double[], int[]> run, params Param[] options) =>
                new() { Cat = "Glitch/" + group, Name = name, Run = run, Ps = options };

            yield return Add("Analog", "VHS Tracking Failure", (s,w,h,p) => AnalogFault(s,w,h,p,0), Amount(), Distance(), Seed());
            yield return Add("Analog", "Signal Ghosting", (s,w,h,p) => AnalogFault(s,w,h,p,1), Amount(), Distance(), Seed());
            yield return Add("Analog", "Circuit Bending", (s,w,h,p) => AnalogFault(s,w,h,p,2), Amount(), Distance(), Seed());
            yield return Add("Analog", "Sync Collapse", (s,w,h,p) => AnalogFault(s,w,h,p,3), Amount(), Distance(), Seed());
            yield return Add("Experimental", "Identity Fragmentation", FragmentIdentity, Amount(), Distance(), Seed(), P("Fragment size", 4, 240, 42));
            yield return Add("Experimental", "Luminance Collapse", CollapseLuminance, Amount(), P("Pivot", 0, 255, 128), P("Color intensity %", 0, 100, 90));
            yield return Add("Experimental", "Corrupted Dithering", BrokenDiffusion, Amount(), P("Levels", 2, 12, 3), Seed(),
                Choice("Propagation", 0, "Reverse", "Amplify", "Cross channels"));
            yield return Add("Experimental", "Entropy Displacement", (s,w,h,p) => NoiseWarp(s,w,h,p,true), Amount(), Distance(), Seed(), P("Scale", 4, 300, 64), P("Octaves", 1, 6, 4));
            yield return Add("Warps", "Fractal Displacement", (s,w,h,p) => NoiseWarp(s,w,h,p,false), Amount(), Distance(), Seed(), P("Scale", 4, 300, 64), P("Octaves", 1, 6, 4));
            yield return Add("Pixel Data", "Stride Corruption", CorruptStride, Amount(), P("Stride offset", -256, 256, 13), Seed(),
                Choice("Addressing", 0, "Wrap", "Clamp", "Drop"));
            yield return Add("Pixel Data", "FFT Corruption", CorruptFft, Amount(), Choice("Tile size", 1, "16×16", "32×32", "64×64"), Seed(),
                Choice("Band", 1, "Low", "Mid", "High", "All"), Choice("Fault", 0, "Drop bins", "Overdrive", "Phase reversal"));
            yield return Add("Experimental", "Cellular Automata", CellularDecay, Amount(), P("Generations", 1, 30, 8), Seed(), P("Threshold", 0, 255, 128),
                Choice("Rule", 0, "Life", "Majority", "Erosion"));
            yield return Add("Pixel Data", "Hilbert Curve Sorting", SortHilbert, P("Run length", 2, 4096, 130), P("Minimum luminance", 0, 255, 32),
                P("Maximum luminance", 0, 255, 224), Choice("Sort by", 0, "Luminance", "Red", "Green", "Blue"), Choice("Order", 0, "Ascending", "Descending"));
        }

        static float NoiseFault(int x, int y, int seed) => DitherHash(x, y, seed);
        static int BlendFault(int source, int value, double amount) => Px.Lerp(source, value, Cl(amount * 255));
        static int FaultPixel(int[] s, int w, int h, int x, int y) => s[Wrap(y,h) * w + Wrap(x,w)];

        static int[] FaultRows(int[] source, int w, int h, Func<int,int,int,int> evaluate)
        {
            var dst = new int[source.Length];
            RenderRows(w,h,(lo,hi) =>
            {
                for (int y=lo; y<hi; y++)
                    for (int x=0; x<w; x++) dst[y*w+x] = evaluate(x,y,source[y*w+x]);
            });
            return dst;
        }

        static int[] AnalogFault(int[] s,int w,int h,double[] p,int mode)
        {
            double amount = p[0]/100, distance = p[1];
            int seed = (int)p[2];
            var dx = new int[h]; var sy = new int[h]; var noise = new double[h];
            for (int y=0;y<h;y++)
            {
                double n = NoiseFault(0,y/3,seed)-.5, wave = Math.Sin(y * .12 + seed);
                double head = Math.Clamp((y - h * .87) / Math.Max(1,h*.13),0,1);
                dx[y] = (int)(distance * (wave * (.2 + head) + n * (.5 + head)));
                sy[y] = mode == 3 ? y + (int)(distance * (Math.Sin(y*.055) + n*.4)) :
                    mode == 2 ? y + (int)(distance * Math.Sin(y*.08)*.5) : y;
                noise[y] = mode == 0 ? head : n;
            }
            return FaultRows(s,w,h,(x,y,original) =>
            {
                int Read(int offset) => FaultPixel(s,w,h,x+offset,sy[y]);
                int shift = dx[y], separation = Math.Max(1,(int)distance/5);
                if (mode == 1)
                {
                    int echo = Pk(A(original),R(Read(-(int)distance+shift)), G(Read(-(int)distance)),B(Read(-(int)distance-separation)));
                    return BlendFault(BlendFault(original,Read((int)distance*2),amount*.16),echo,amount*.48);
                }
                int value = Read(shift);
                if (mode == 3) return BlendFault(original,value,amount);
                int red = R(Read(shift+separation)), blue = B(Read(shift-separation));
                double staticLevel = (NoiseFault(x,y,seed+10)-.5)*noise[y]*85;
                if (mode == 2 && noise[y] > .12)
                    return BlendFault(original,Pk(A(value),255-blue,(G(value)*2+red)&255,red),amount);
                double line = (y & 1) == 0 ? 1 : .83;
                return BlendFault(original,Pk(A(value),red*line+staticLevel,G(value)*line+staticLevel,blue*line+staticLevel),amount);
            });
        }

        static int[] FragmentIdentity(int[] s,int w,int h,double[] p)
        {
            if (p[0] == 0) return (int[])s.Clone();
            int cell = (int)p[3], seed = (int)p[2];
            double amount = p[0] / 100;
            var fragments = Fracture(s,w,h,cell,p[1]*amount,p[0]*.33,(int)(p[0]/18),seed);
            return FaultRows(s,w,h,(x,y,original) =>
            {
                int value = fragments[y*w+x];
                float region = FractalField(x/(float)cell,y/(float)cell,seed+151,2);
                if (region < .30f) return original;
                if (region < .48f)
                {
                    int duplicate = FaultPixel(s,w,h,x+(int)(p[1]*amount),y-(int)(p[1]*amount*.5));
                    value = BlendFault(value,duplicate,.55);
                }
                else if (region > .64f)
                    value = Pk(A(value),(R(value)&224)|16,(G(value)&192)|24,B(value)*.66+52);
                return BlendFault(original,value,amount);
            });
        }

        static int[] CollapseLuminance(int[] s,int w,int h,double[] p)
        {
            double mix=p[0]/100, pivot=p[1], color=p[2]/100;
            return FaultRows(s,w,h,(_,_,value) =>
            {
                double light = Lm(value), t = Math.Clamp(.5+(light-pivot)/(255*(1-.94*mix)),0,1);
                int tinted = FromHsl((light*2.2+195)%360,color,t*.54);
                return BlendFault(value,Pk(A(value),R(tinted),G(tinted),B(tinted)),mix);
            });
        }

        static int[] BrokenDiffusion(int[] s,int w,int h,double[] p)
        {
            if (p[0] == 0) return (int[])s.Clone();
            var output = new int[s.Length];
            var row = new float[w+2]; var next = new float[w+2];
            float amount=(float)p[0]/100, step=255f/((int)p[1]-1);
            int seed=(int)p[2], mode=(int)p[3];
            for (int y=0;y<h;y++)
            {
                CheckRenderCancellation();
                int dir=(y&1)==0?1:-1;
                for(int x=dir>0?0:w-1;(uint)x<(uint)w;x+=dir)
                {
                    int i=y*w+x, value=s[i], j=x+1;
                    if(A(value)==0){output[i]=value;continue;}
                    float v=Math.Clamp((float)Lm(value)+row[j],0,255), q=MathF.Round(v/step)*step;
                    float error=(v-q)*amount, variation=NoiseFault(x,y,seed);
                    row[j+dir]+=error*(mode==1?1.45f:variation-.8f);
                    next[j-dir]+=error*(variation+.4f);
                    next[j]+=error*(mode==0?-.7f:.7f);
                    output[i]=mode==2?Pk(A(value),q+error,q-error,q+row[j]*.55):Pk(A(value),q,q,q);
                }
                (row,next)=(next,row);
                Array.Clear(next);
            }
            return output;
        }

        static float FractalField(float x,float y,int seed,int octaves)
        {
            float value=0, weight=.5f, total=0;
            for(int i=0;i<octaves;i++)
            {
                int u=(int)MathF.Floor(x),v=(int)MathF.Floor(y);
                float a=x-u,b=y-v;
                a=a*a*(3-2*a); b=b*b*(3-2*b);
                float top=NoiseFault(u,v,seed)+(NoiseFault(u+1,v,seed)-NoiseFault(u,v,seed))*a;
                float bottom=NoiseFault(u,v+1,seed)+(NoiseFault(u+1,v+1,seed)-NoiseFault(u,v+1,seed))*a;
                value+=(top+(bottom-top)*b)*weight; total+=weight;
                x*=2; y*=2; weight*=.5f; seed+=31;
            }
            return value/total;
        }

        static int[] NoiseWarp(int[] s,int w,int h,double[] p,bool entropy)
        {
            float scale=(float)p[3], distance=(float)(p[1]*p[0]/50);
            int seed=(int)p[2], octaves=(int)p[4];
            return FaultRows(s,w,h,(x,y,original) =>
            {
                float u=x/scale,v=y/scale;
                if(entropy)
                {
                    u=MathF.Floor(u*5)/5; v=MathF.Floor(v*5)/5;
                    if(FractalField(u,v,seed+999,octaves) > p[0]/100) return original;
                }
                int dx=(int)((FractalField(u,v,seed,octaves)-.5f)*distance);
                int dy=(int)((FractalField(u,v,seed+419,octaves)-.5f)*distance);
                return FaultPixel(s,w,h,x+dx,y+dy);
            });
        }

        static int[] CorruptStride(int[] s,int w,int h,double[] p) => FaultRows(s,w,h,(x,y,original) =>
        {
            long index=(long)y*(w+(int)p[1])+x;
            int mode=(int)p[3];
            if(mode==2 && (index<0 || index>=s.Length)) return BlendFault(original,0,p[0]/100);
            int offset=mode==1?(int)Math.Clamp(index,0,s.Length-1):(int)((index%s.Length+s.Length)%s.Length);
            return BlendFault(original,s[offset],p[0]/100*(.65+.35*NoiseFault(0,y,(int)p[2])));
        });

        static int[] CellularDecay(int[] s,int w,int h,double[] p)
        {
            var current=new byte[s.Length]; var next=new byte[s.Length];
            for(int i=0;i<s.Length;i++) current[i]=(byte)(Lm(s[i])+30*(NoiseFault(i%w,i/w,(int)p[2])-.5)>p[3]?1:0);
            for(int generation=0;generation<(int)p[1];generation++)
            {
                RenderRows(w,h,(lo,hi) =>
                {
                    for(int y=lo;y<hi;y++)
                    for(int x=0;x<w;x++)
                    {
                        int count=0,i=y*w+x;
                        for(int dy=-1;dy<=1;dy++)
                        for(int dx=-1;dx<=1;dx++) if(dx!=0 || dy!=0) count+=current[Wrap(y+dy,h)*w+Wrap(x+dx,w)];
                        next[i]=(byte)((int)p[4] switch {1=>count>=5?1:0,2=>count>=7?current[i]:0,
                            _=>count==3 || count==2 && current[i]==1?1:0});
                    }
                });
                (current,next)=(next,current);
            }
            return FaultRows(s,w,h,(x,y,original) => BlendFault(original,current[y*w+x]==0?
                Pk(A(original),R(original)*.15,G(original)*.1,B(original)*.27):
                Pk(A(original),R(original)+62,G(original)+25,B(original)+85),p[0]/100));
        }

        static int[] SortHilbert(int[] s,int w,int h,double[] p)
        {
            var path=BuildHilbertPath(w,h);
            var dst=(int[])s.Clone();
            var run=new int[Math.Min(path.Length,(int)p[0])];
            double low=Math.Min(p[1],p[2]),high=Math.Max(p[1],p[2]);
            int i=0;
            bool Included(int color) => A(color)>0 && Lm(color)>=low && Lm(color)<=high;
            int Channel(int c) => (int)p[3] switch {1=>R(c),2=>G(c),3=>B(c),_=>(int)Lm(c)};
            var comparer = Comparer<int>.Create((a,b)=>Channel(a).CompareTo(Channel(b)));
            while(i<path.Length)
            {
                CheckRenderCancellation();
                if(!Included(s[path[i]])){i++;continue;}
                int n=0;
                while(i+n<path.Length && n<run.Length && Included(s[path[i+n]])){run[n]=s[path[i+n]];n++;}
                Array.Sort(run,0,n,comparer);
                for(int j=0;j<n;j++) dst[path[i+j]]=run[p[4]==0?j:n-1-j];
                i+=n;
            }
            return dst;
        }

        static int[] CorruptFft(int[] s,int w,int h,double[] p)
        {
            int side=16 << (int)p[1], seed=(int)p[2], band=(int)p[3], fault=(int)p[4];
            double amount=p[0]/100;
            var output=new int[s.Length];
            int rows=(h+side-1)/side;
            RenderRows(w,rows,(lo,hi) =>
            {
                var tile=new Complex[side*side]; var line=new Complex[side];
                for(int by=lo;by<hi;by++)
                for(int bx=0;bx<w;bx+=side)
                {
                    CheckRenderCancellation();
                    int y0=by*side;
                    for(int y=0;y<side;y++)
                    for(int x=0;x<side;x++) tile[y*side+x]=Lm(s[Math.Min(h-1,y0+y)*w+Math.Min(w-1,bx+x)]);
                    Transform(false);
                    for(int y=0;y<side;y++)
                    for(int x=0;x<side;x++)
                    {
                        int u=Math.Min(x,side-x),v=Math.Min(y,side-y);
                        double radius=Math.Sqrt(u*u+v*v)/(side*.7071);
                        if(radius==0 || (band!=3 && (radius<.19?0:radius<.48?1:2)!=band)) continue;
                        if(NoiseFault(u+bx,v+by*17,seed)>=amount) continue;
                        tile[y*side+x]*=fault switch {1=>1+amount*3,2=>-1,_=>0};
                    }
                    Transform(true);
                    for(int y=0;y<side && y0+y<h;y++)
                    for(int x=0;x<side && bx+x<w;x++)
                    {
                        int i=(y0+y)*w+bx+x,v=s[i];
                        double difference=tile[y*side+x].Real-Lm(v);
                        output[i]=A(v)==0 || amount==0?v:Pk(A(v),R(v)+difference,G(v)+difference,B(v)+difference);
                    }
                }
                void Transform(bool inverse)
                {
                    for(int y=0;y<side;y++)
                    {
                        Array.Copy(tile,y*side,line,0,side); FftLine(line,inverse); Array.Copy(line,0,tile,y*side,side);
                    }
                    for(int x=0;x<side;x++)
                    {
                        for(int y=0;y<side;y++) line[y]=tile[y*side+x];
                        FftLine(line,inverse);
                        for(int y=0;y<side;y++) tile[y*side+x]=line[y];
                    }
                }
            });
            return output;
        }

        static void FftLine(Complex[] values,bool inverse)
        {
            int n=values.Length;
            for(int i=1,j=0;i<n;i++)
            {
                int bit=n>>1;
                while((j&bit)!=0){j^=bit;bit>>=1;}
                j^=bit;
                if(i<j)(values[i],values[j])=(values[j],values[i]);
            }
            for(int size=2;size<=n;size<<=1)
            {
                Complex increment=Complex.FromPolarCoordinates(1,(inverse?2:-2)*Math.PI/size);
                for(int start=0;start<n;start+=size)
                {
                    Complex rotation=Complex.One;
                    for(int i=0;i<size/2;i++)
                    {
                        int a=start+i,b=a+size/2;
                        Complex first=values[a],second=values[b]*rotation;
                        values[a]=first+second; values[b]=first-second;
                        rotation*=increment;
                    }
                }
            }
            if(inverse) for(int i=0;i<n;i++) values[i]/=n;
        }
    }
}
