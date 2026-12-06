using System;
using System.Collections.Generic;

namespace PaintClone
{
    public static partial class Fx
    {
        // Choice indices are kept stable so repeat, adjustment layers and MCP can share settings.
        private static Param Choice(string name, int initial, params string[] choices) =>
            new Param { Name = name, Min = 0, Max = choices.Length - 1, Def = initial, Choices = choices };

        private static IEnumerable<Effect> GlitchEffects()
        {
            Effect Effect(string group, string name, Func<int[], int, int, double[], int[]> run, params Param[] options) =>
                new Effect { Name = name, Cat = "Glitch/" + group, Ps = options, Run = run };

            Param Amount(int value = 65) => P("Amount %", 0, 100, value);
            Param Seed() => P("Seed", 1, 99999, 42);
            Param Block(int value = 16, int max = 128) => P("Block size", 2, max, value);
            Param Distance(int value = 45, int max = 600) => P("Distance", 0, max, value);
            Param Angle(int value = 0) => P("Angle °", -180, 180, value);
            Param Period(int value = 48) => P("Period", 2, 480, value);
            Param Low(int value = 32) => P("Start luminance", 0, 255, value);
            Param High(int value = 210) => P("End luminance", 0, 255, value);
            int I(double v) => (int)v;
            double F(double v) => v / 100;

            yield return Effect("Compression", "Datamosh Motion Vectors",
                (s,w,h,p) => VectorMosh(s,w,h,I(p[0]),p[1],p[2],F(p[3]),I(p[4]),F(p[5]),I(p[6])),
                Block(), Distance(55), Angle(), P("Follow edges %", 0, 100, 55),
                P("Reference taps", 1, 8, 3), Amount(85), Seed());
            yield return Effect("Compression", "Macroblock Desync",
                (s,w,h,p) => Desync(s,w,h,I(p[0]),I(p[1]),F(p[2]),I(p[3]),I(p[4]),null),
                Block(), Distance(135), Amount(48), Choice("Reference",0,"Displaced region","Repeated block","Previous block row"), Seed());
            yield return Effect("Compression", "JPEG DCT Damage",
                (s,w,h,p) => DctDamage(s,w,h,I(p[0]),I(p[1]),I(p[2]),F(p[3]),I(p[4])),
                P("Luma quality",1,100,28), P("Chroma quality",1,100,12),
                Choice("Coefficient damage",4,"Quantization only","Drop high frequencies","Drift low frequencies","Amplify ringing","Mixed"),
                Amount(42), Seed());
            yield return Effect("Compression", "JPEG DC Predictor Fault",
                (s,w,h,p) => DctDamage(s,w,h,I(p[0]),I(p[1]),5,F(p[3]),I(p[4]),I(p[2])),
                P("Luma quality",1,100,24), P("Chroma quality",1,100,20), P("Restart interval (blocks)",1,240,18), Amount(65), Seed());
            yield return Effect("Compression", "JPEG Recompression",
                (s,w,h,p) => RecompressJpeg(s,w,h,I(p[0]),I(p[1]),I(p[2]),I(p[3])),
                P("JPEG quality",0,100,6), P("Generations",1,12,4), P("Shift block grid",0,7,3), Seed());
            yield return Effect("Compression", "Chroma Subsample Damage",
                (s,w,h,p) => DamageChroma(s,w,h,I(p[0]),I(p[1]),I(p[2]),I(p[3]),I(p[4]),I(p[5])),
                P("Cb cell",1,96,12), P("Cr cell",1,96,30), P("Cb horizontal shift",-200,200,9),
                P("Cr vertical shift",-200,200,-5), Choice("Sampling",0,"Hard Cb / soft Cr","Hard on both","Soft on both"),
                P("Chroma levels",2,256,36));
            yield return Effect("Compression", "Packet Loss and Scanline Tear",
                (s,w,h,p) => Tear(s,w,h,I(p[0]),I(p[1]),F(p[2]),I(p[3]),I(p[4])),
                P("Band height",1,150,10), Distance(130), Amount(39),
                Choice("Lost rows",0,"Mix freeze, jump and blackout","Freeze at packet boundary","Read an earlier row","Blackout"), Seed());
            yield return Effect("Compression", "Adaptive Block Corruption",
                (s,w,h,p) => AdaptiveBlocks(s,w,h,I(p[0]),I(p[1]),p[2],F(p[3]),I(p[4]),I(p[5])),
                Block(48), P("Smallest block",2,48,5), P("Split contrast",1,255,48),
                Amount(72), Choice("Damage",0,"Mixed","Swap blocks","Rotate tiles","Crush color"), Seed());

            yield return Effect("Pixel Data", "Pixel Sort",
                (s,w,h,p) => SortPixels(s,w,h,I(p[0]),I(p[1]),I(p[2]),I(p[3]),I(p[4]),I(p[5])),
                Low(30), High(200), Choice("Direction",0,"Horizontal","Vertical","Concentric rings","Rays"),
                Choice("Sort by",0,"Luminance","Hue","Saturation","Red","Alpha"),
                Choice("Order",0,"Ascending","Descending","Alternate runs"), P("Protect edges %",0,100,0));
            yield return Effect("Pixel Data", "Bit Plane Corruption",
                (s,w,h,p) => BitDamage(s,w,h,I(p[0]),I(p[1]),I(p[2]),F(p[3]),I(p[4])),
                P("Start bit",0,7,5), P("Number of bits",1,8,2),
                Choice("Operation",0,"Flip","Clear","Set","Rotate channel bits","Borrow next channel"), Amount(45), Seed());
            yield return Effect("Pixel Data", "Byte Stream Databend",
                (s,w,h,p) => ByteDatabend(s,w,h,I(p[0]),I(p[1]),I(p[2]),F(p[3]),I(p[4])),
                P("Packet bytes",3,8192,137), P("Shift bytes",0,8192,29),
                Choice("Byte stream",0,"Drop bytes","Repeat previous packet","Misread row stride","Swap neighboring bytes"), Amount(63), Seed());
            yield return Effect("Pixel Data", "Spatial Permutation",
                (s,w,h,p) => PermuteTiles(s,w,h,I(p[0]),I(p[1]),F(p[2]),I(p[3])),
                Block(28), Choice("Shuffle",0,"Block mosaic","Within blocks","Row bands","Column bands"), Amount(85), Seed());
            yield return Effect("Pixel Data", "Overflow Color Wrap",
                (s,w,h,p) => Overflow(s,w,h,p[0],p[1],I(p[2]),I(p[3])),
                P("Gain",0,6,1.7,false), Period(54), Choice("Operation",0,"Multiply and wrap","Subtract neighbor channel","XOR with pattern"), Seed());
            yield return Effect("Pixel Data", "Wavelet Band Damage",
                (s,w,h,p) => WaveletDamage(s,w,h,I(p[0]),I(p[1]),F(p[2]),I(p[3]),I(p[4])),
                P("Analysis levels",1,5,4), Choice("Bands",0,"All details","Fine","Middle","Coarse detail","Approximation"),
                Amount(68), Choice("Change",0,"Crush","Boost","Scramble sign and magnitude"), Seed());
            yield return Effect("Pixel Data", "Hilbert Remap",
                (s,w,h,p) => HilbertRemap(s,w,h,I(p[0]),I(p[1]),I(p[2])),
                Choice("Read → write",0,"Hilbert → rows","Rows → Hilbert","Hilbert → columns","Hilbert → reflected Hilbert"),
                P("Stream offset %",-99,99,0), Choice("Stream direction",0,"Forward","Reverse"));
            yield return Effect("Pixel Data", "Palette Index Damage",
                (s,w,h,p) => IndexDamage(s,w,h,I(p[0]),I(p[1]),I(p[2]),I(p[3]),I(p[4])),
                P("Palette colors",2,96,16), P("Index shift",-95,95,4),
                Choice("Index operation",0,"Wrap by stripes","XOR per tile","Permute palette","Brightness phases"), Block(24), Seed());

            yield return Effect("Signal", "Channel Field Warp",
                (s,w,h,p) => WarpChannels(s,w,h,p[0],p[1],I(p[2]),I(p[3])),
                Distance(29), Period(61), Choice("Signal",0,"Waves","Noise field","Edge curl"), Seed());
            yield return Effect("Signal", "Channel Cross-Contamination",
                (s,w,h,p) => Contaminate(s,w,h,p),
                Distance(25), Period(50), P("Out red ← red %",-100,100,5), P("Out red ← green %",-100,100,0), P("Out red ← blue %",-100,100,95),
                P("Out green ← red %",-100,100,-100), P("Out green ← green %",-100,100,15), P("Out green ← blue %",-100,100,0),
                P("Out blue ← red %",-100,100,5), P("Out blue ← green %",-100,100,80), P("Out blue ← blue %",-100,100,15));
            yield return Effect("Signal", "Moiré Interference",
                (s,w,h,p) => Interfere(s,w,h,p[0],p[1],p[2],p[3],I(p[4]),false,I(p[5])),
                Period(26), P("Frequency ratio",.35,3,1.12,false), Angle(22), Amount(56),
                Choice("Apply to",0,"Color","Luminance","Coordinates"), Seed());
            yield return Effect("Signal", "Scanline Phase Modulation",
                (s,w,h,p) => Interfere(s,w,h,p[0],p[1],p[2],p[3],I(p[4]),true,I(p[5])),
                Period(19), P("Phase rate",.1,4,1.25,false), Angle(12), Amount(62),
                Choice("Apply to",0,"Color","Luminance","Coordinates"), Seed());
            yield return Effect("Signal", "Rotated Bayer Dither",
                (s,w,h,p) => Bayer(s,w,h,I(p[0]),2<<I(p[1]),p[2],p[3],I(p[4]),F(p[5])),
                P("Levels",2,16,4), Choice("Matrix",2,"2 × 2","4 × 4","8 × 8"),
                P("Pixel scale",1,24,2), Angle(15), Choice("Channels",1,"Luminance","RGB offsets"), Amount(100));
            yield return Effect("Signal", "CRT Signal Damage",
                (s,w,h,p) => DistressCrt(s,w,h,p[0],p[1],F(p[2]),I(p[3])),
                Distance(16), Period(17), Amount(65), Seed());

            yield return Effect("Warps", "Self Displacement",
                (s,w,h,p) => SelfDisplace(s,w,h,p[0],p[1],I(p[2]),I(p[3])),
                Distance(82), Period(45), Choice("Displacement map",0,"Red / blue","Smooth noise","Sine field","Luminance gradient"), Seed());
            yield return Effect("Warps", "Gradient Pixel Flow",
                (s,w,h,p) => Flow(s,w,h,p[0],I(p[1]),I(p[2]),p[3]),
                Distance(42), P("Steps",1,14,6), Choice("Flow",1,"Toward edges","Along contours","Away from edges"),
                P("Minimum edge",0,255,10));
            yield return Effect("Warps", "Quantization Contour Explosion",
                (s,w,h,p) => QuantizedContours(s,w,h,I(p[0]),p[1],p[2],I(p[3]),I(p[4])),
                P("Levels",2,22,6), P("Threshold drift",0,190,65), Period(),
                Choice("Field",0,"Channel noise","Periodic bands","Luminance"), Seed());
            yield return Effect("Warps", "Voronoi Fracture",
                (s,w,h,p) => Fracture(s,w,h,I(p[0]),p[1],p[2],I(p[3]),I(p[4])),
                Block(45,200), Distance(63), P("Rotation °",0,180,32), P("Visible seams",0,12,2), Seed());
            yield return Effect("Warps", "Modular Coordinate Folding",
                (s,w,h,p) => FoldCoordinates(s,w,h,p[0],p[1],p[2],I(p[3]),0),
                Period(96), Angle(18), P("Period variation %",0,90,38), Choice("Fold",1,"Wrap horizontally","Mirror both axes","Wrap both axes"));
            yield return Effect("Warps", "Luminance Coordinate Folding",
                (s,w,h,p) => FoldCoordinates(s,w,h,p[0],p[1],p[2],I(p[3]),1),
                Period(92), Angle(0), P("Period variation %",0,90,70), Choice("Fold",1,"Wrap horizontally","Mirror both axes","Wrap both axes"));
            yield return Effect("Warps", "Edge Map Hallucination",
                (s,w,h,p) => EdgeEcho(s,w,h,p[0],p[1],p[2],F(p[3]),I(p[4])),
                Distance(39), Angle(25), P("Edge threshold",0,250,25), Amount(79),
                Choice("Output",0,"Chromatic edge echoes","Luminous contours","Edge displacement"));
            yield return Effect("Warps", "Distance Field Distortion",
                (s,w,h,p) => WarpDistance(s,w,h,I(p[0]),p[1],p[2],I(p[3])),
                P("Field radius",2,240,50), Distance(52), P("Edge threshold",1,250,60),
                Choice("Flow",0,"Away from contours","Toward contours","Along contours"));

            yield return Effect("Feedback", "Recursive Image Feedback",
                (s,w,h,p) => Feedback(s,w,h,I(p[0]),F(p[1]),p[2],p[3],p[4],0,0),
                P("Passes",1,24,9), Amount(54), P("Zoom step %",-35,35,10), Angle(11), Distance(9,140));
            yield return Effect("Feedback", "Luma-Keyed Feedback",
                (s,w,h,p) => Feedback(s,w,h,I(p[0]),F(p[1]),p[2],p[3],p[4],I(p[5])+1,I(p[6])),
                P("Passes",1,24,9), Amount(70), P("Zoom step %",-35,35,8), Angle(-5), Distance(12,140),
                Choice("Key",0,"Highlights","Shadows"), P("Luma threshold",1,254,125));
            yield return Effect("Feedback", "Spectral Echo",
                (s,w,h,p) => Spectral(s,w,h,I(p[0]),p[1],p[2],p[3],F(p[4])),
                P("Copies",1,12,5), Distance(13,90), Angle(9), P("Scale step %",-20,20,5), Amount(65));
            yield return Effect("Feedback", "Stateful Databend",
                (s,w,h,p) => Databend(s,w,h,I(p[0]),I(p[1]),I(p[2]),F(p[3]),I(p[4])),
                P("Passes",1,20,8), Block(), Distance(90,300), Amount(72), Seed());
            yield return Effect("Feedback", "Palette Feedback",
                (s,w,h,p) => PaletteFeedback(s,w,h,I(p[0]),I(p[1]),I(p[2]),I(p[3])),
                P("Passes",1,12,5), P("Palette colors",2,96,18), Block(25), Seed());
            yield return Effect("Feedback", "Reaction-Diffusion",
                (s,w,h,p) => Reaction(s,w,h,I(p[0]),F(p[1]),F(p[2]),I(p[3]),F(p[4]),I(p[5])),
                P("Steps",1,260,95), P("Feed × 100",1,9,3.7,false), P("Kill × 100",3,8,6.1,false),
                P("Simulation size",64,640,300), Amount(82), Seed());

            yield return Effect("Stacks", "JPEG Mosh Sort",
                (s,w,h,p) => MoshSort(s,w,h,I(p[0]),I(p[1]),I(p[2]),I(p[3]),I(p[4]),F(p[5])),
                P("JPEG quality",1,100,15), Block(16), Distance(100,350), Low(22), Seed(), Amount(69));
            yield return Effect("Stacks", "Content-Aware Destruction",
                (s,w,h,p) => AwareDestruction(s,w,h,I(p[0]),p[1],I(p[2]),F(p[3]),I(p[4])),
                Block(30), Distance(72,300), P("Preserve edges %",0,100,30), Amount(70), Seed());
            yield return Effect("Stacks", "Seeded Corruption",
                (s,w,h,p) => CorruptSeeded(s,w,h,I(p[0]),p[1],I(p[2]),F(p[3]),I(p[4])),
                Block(23), Distance(86,300), P("Operator passes",1,6,3), Amount(78), Seed());
        }
    }
}
