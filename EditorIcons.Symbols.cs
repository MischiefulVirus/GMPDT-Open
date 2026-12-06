using System;
using System.Collections.Generic;
using System.Drawing;

namespace PaintClone
{
    internal static partial class EditorIcons
    {
        // Grid coordinates run from 0 to 8. A slash begins a separate stroke, and
        // the optional second group draws the part of the symbol changed by the effect.
        static readonly Dictionary<string, (string Outline, string Change)> symbols = new()
        {
            ["Glyph Mosaic"] = ("0080880800/034182/2640506586", "112132/444645/627475"),
            ["Wired Skyline"] = ("208831/406261/8168/081830", "13435383/255587/306088"),
            ["VHS Tracking Failure"] = ("10808808/0113/6575", "03335373/05456685/174777"),
            ["Signal Ghosting"] = ("1040441401/53838747", "2252522622"),
            ["Circuit Bending"] = ("01313656/436383", "2627272626/5225453462"),
            ["Sync Collapse"] = ("023242526282/0525466585/07374767", "4052637240"),
            ["Identity Fragmentation"] = ("214061744725124121/234463/4657", "2050416348586150"),
            ["Luminance Collapse"] = ("0818048448/063646", "0345728003/445477"),
            ["Corrupted Dithering"] = ("011122233334454556677788", "063646275788/603361"),
            ["Entropy Displacement"] = ("1131311311/33533353/5676765656", "4060604077/077782"),
            ["Cellular Automata"] = ("1131331311/3553573735/5575775755", "355537/424354/606263"),
            ["Fractal Displacement"] = ("0826466888/1625446386", "071623344052617487"),
            ["Stride Corruption"] = ("014181/034383/054585/074787", "223334455667"),
            ["FFT Corruption"] = ("000888/073344556777", "174461/304443/464748"),
            ["Hilbert Curve Sorting"] = ("0011120204434445242627374757586888", "617172/627182"),
            ["Hilbert Remap"] = ("001011010302121323243434454444", "45567686/755687"),
            ["Advanced Dithering"] = ("00088880/01236587", "406060/437383/163656/2757"),
            ["Binary Black and White"] = ("0080880800/4404/4484", "024222/466686"),
            ["Stroke (Outer, Color)"] = ("11517177171711/235363652523", "0030608088/1868"),
            ["Relief HQ"] = ("0830405488/1738455677", "60234467/005078"),
            ["Rotated Bayer Dither"] = ("407480440040/04484844", "425364/243546/465768"),
            ["Byte Stream Databend"] = ("0121416101/235373/064686", "2242365456/6667"),
            ["Overflow Color Wrap"] = ("03216084766827/122034", "4021536584"),
            ["Adaptive Block Corruption"] = ("0121414181/0323436383/0525456585/074787", "234145655647"),
            ["Macroblock Desync"] = ("0020220200/4060624240/4464664644", "5474765654/1636381816"),
            ["JPEG DC Predictor Fault"] = ("027282/064686/008088", "0634365884/3474"),
            ["JPEG Recompression"] = ("1141441411/4464774744", "5372838172/262736"),
            ["Packet Loss and Scanline Tear"] = ("0121416181/0626466686", "042424464684/674767"),
            ["Chroma Subsample Damage"] = ("004480/024682/044884", "151526/354647/556667"),
            ["Scanline Phase Modulation"] = ("0131436581/0333456783/0535476985", "074787"),
            ["CRT Signal Damage"] = ("1080880810/0323436383/0525456585", "325445455677"),
            ["Channel Field Warp"] = ("0123426486/0224436587", "0526476685/6083"),
            ["Channel Cross-Contamination"] = ("11363311/51636651/26648426", "214465/434647"),
            ["Spatial Permutation"] = ("0020200200/4666684846/60708082", "022646/104453"),
            ["Wavelet Band Damage"] = ("004888/083746556477", "2527263836/505152"),
            ["Palette Feedback"] = ("3141113325556633/23324262", "6575766655"),
            ["Palette Index Damage"] = ("0020200200/3050523230/6070826260", "1444547628/536476"),
            ["Moiré Interference"] = ("1131517184/1325476483/1734517587", "0133567380/05254867"),
            ["Self Displacement"] = ("1030517157341410/183858", "2234446665/445454"),
            ["Gradient Pixel Flow"] = ("0837476586/0727466585/0626456484", "468643/728384"),
            ["Quantization Contour Explosion"] = ("024242666686/043434565676", "311010/545151/676878"),
            ["Voronoi Fracture"] = ("1041638758280310/415828/415224", "526573/2426"),
            ["Modular Coordinate Folding"] = ("0141818848/454244/0323436383", "1081543846"),
            ["Luminance Coordinate Folding"] = ("086866444200/0868", "10446577/01234567"),
            ["Edge Map Hallucination"] = ("022342637485/1632536788", "2050657452"),
            ["Distance Field Distortion"] = ("103050718385675717130110/3553553735", "27486073"),
            ["Recursive Image Feedback"] = ("0080880800/2161652521/3242433332", "162826/687757"),
            ["Luma-Keyed Feedback"] = ("0151515101/2454765624", "822533/824748"),
            ["Spectral Echo"] = ("0232648684/0333658785", "0444668843/5181"),
            ["Reaction-Diffusion"] = ("1031312123244646567575/066586", "25536774/303243"),
            ["Stateful Databend"] = ("0121416181/0424446484/0727476787", "211536477264"),
            ["JPEG Mosh Sort"] = ("0121416181/0323436383/0525456585", "0646567868/6575"),
            ["Content-Aware Destruction"] = ("00424082588408/24546668", "032524277588"),
            ["Seeded Corruption"] = ("01418188480801", "2224/4234/6264/4737/5658"),
            ["Manage Plugins"] = ("1131313050505353737575575758383811", "234443/624456"),
            ["Import tip or brush preset"] = ("01515156060701/27345775", "406277/112142"),
            ["Edit brush dynamics"] = ("0131415151718171/0323436383/064686", "3032/5355/2628"),
            ["Timelapse"] = ("01818187070701/22446222", "657487"),
            ["Record edits"] = ("1040708485744817140110", "33435354353533"),
            ["Export Timelapse"] = ("1040708485744817140110/333655", "5272728162"),
            ["Create Comic Page"] = ("10408088080810/134375/572747", "404240/3050"),
            ["Export Open Tabs as Comic Pages"] = ("0030300500/2343472723", "4767776877/6848"),
            ["Place QR Code"] = ("0022220200/4070734340/0525270705", "453638/557586/5777"),
            ["Export CMYK TIFF"] = ("10408088080810", "1323/3343/5353/6364/256575"),
            ["Local Artwork Gallery"] = ("024282880802/0523456686", "1131312311/6052"),
            ["Theme"] = ("0080880800/043464", "122232/526272/16365676"),
            ["Save As"] = ("10408088080810/215161", "5673846576"),
            ["Copy Merged"] = ("0141414501/245474782824", "143456"),
            ["Paste Into New Layer"] = ("01418188080801/223242", "347456/5666"),
            ["Paste Into New Image"] = ("01418188080801/223242", "263646/3648"),
            ["Artwork Category"] = ("0080880800/05345778", "213132/436384"),
            ["Photo Category"] = ("0282880802/204050", "224465624222"),
            ["Color Category"] = ("1040708585754616140110", "2224/4546/6264"),
            ["Analog Category"] = ("0282880802/01205081", "0332446584"),
            ["Experimental Category"] = ("3050505357787818383330", "244464/455475"),
            ["Plugin Category"] = ("1131313050505353737575575758383811", "406253"),
            ["Stack Category"] = ("004080/025482/045684/065886", "053646"),
            ["Object Category"] = ("1040708585744817140110/1044", "4470/4448"),
            ["Render Category"] = ("0080880800/0224466887", "223142/526372"),
            ["Fill Category"] = ("0133436201/344467/0727476787", "416282"),
            ["Stylize Category"] = ("4017542740/6084886760", "3064/4788"),
            ["Other Effects Category"] = ("0020200200/4060604240/0525270705", "576768"),
            ["Wired Decomposition Category"] = ("0121416181/0525456585", "2216476267/204675"),
            ["Warps Category"] = ("011222334455666787/0526466686", "2024426478"),
            ["Feedback Category"] = ("01718187070701/224262662622", "41536375"),
            ["Signal Category"] = ("0282880802/0434447484", "006082"),
            ["Animation Timeline"] = ("01818187070701", "253545/445464/637383"),
            ["Datamosh Motion Vectors"] = ("0020200200/4060604240/0525270705", "1444687658")
        };

        static bool DrawSymbol(string name, Graphics graphics, Pen outline, Pen change)
        {
            if (!symbols.TryGetValue(name, out var glyph)) return false;
            Draw(glyph.Outline, outline);
            Draw(glyph.Change, change);
            return true;

            void Draw(string source, Pen pen)
            {
                foreach (var stroke in source.Split('/'))
                    for (int i = 0; i + 3 < stroke.Length; i += 2)
                        graphics.DrawLine(pen, 2 + (stroke[i] - '0') * 2, 2 + (stroke[i + 1] - '0') * 2,
                            2 + (stroke[i + 2] - '0') * 2, 2 + (stroke[i + 3] - '0') * 2);
            }
        }
    }
}
