using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PaintClone
{
    partial class MainForm
    {
        private bool TryStudioAutomation(string command, JsonElement args, out object result)
        {
            result = null;
            switch (command)
            {
                case "list_palettes":
                    result = new
                    {
                        activeId = colors.PaletteId,
                        activeName = colors.PaletteName,
                        defaultPalette = PaletteInfo(PaletteLibrary.DefaultPalette),
                        professional = PaletteLibrary.BuiltIns.Select(PaletteInfo).ToArray(),
                        imported = PaletteLibrary.LoadImported().Select(PaletteInfo).ToArray()
                    };
                    return true;
                case "select_palette":
                    string requestedPalette = String(args, "id");
                    var selectedPalette = PaletteLibrary.DefaultPalette.Id.Equals(requestedPalette, StringComparison.OrdinalIgnoreCase)
                        ? PaletteLibrary.DefaultPalette
                        : PaletteLibrary.BuiltIns.Concat(PaletteLibrary.LoadImported())
                            .FirstOrDefault(preset => preset.Id.Equals(requestedPalette, StringComparison.OrdinalIgnoreCase));
                    if (selectedPalette == null) throw new ArgumentException("Unknown palette id. Use list_palettes.");
                    colors.SetPalette(selectedPalette.Name, selectedPalette.Colors, false, selectedPalette.Id);
                    result = new { id = selectedPalette.Id, name = selectedPalette.Name, count = selectedPalette.Colors.Length };
                    return true;
                case "get_palette":
                    result = new { name = colors.PaletteName, colors = colors.Swatches.Select((c,i) => new
                    {
                        index=i, name=c.Name, hex=PaletteFiles.Hex(c.Color),
                        argb="#" + unchecked((uint)c.Color.ToArgb()).ToString("X8")
                    }).ToArray() };
                    return true;
                case "load_palette":
                    var palette = PaletteFiles.Load(LocalPath(args));
                    var imported = PaletteLibrary.RememberImported(palette.Name, palette.Colors);
                    bool append = Boolean(args,"append",false);
                    colors.SetPalette(imported.Name,palette.Colors,append,append ? null : imported.Id);
                    result = new { name=colors.PaletteName,count=colors.Swatches.Count };
                    return true;
                case "save_palette":
                    string output = LocalPath(args);
                    PaletteFiles.Save(output, colors.PaletteName, colors.Swatches, Boolean(args,"overwrite",false));
                    result = new { path=output };
                    return true;
                case "use_swatch":
                    colors.UseSwatch(Integer(args,"index",0,colors.Swatches.Count-1),Boolean(args,"secondary",false));
                    result = new { ok=true };
                    return true;
                case "load_brush":
                    var brush=BrushPreset.Load(LocalPath(args));
                    SelectBrushPreset(brush);
                    result=new { name=brush.Name, hasTip=brush.Tip!=null };
                    return true;
                case "select_brush":
                    string preset=String(args,"name");
                    var selected=BrushPreset.Builtins.Concat(customBrushes).FirstOrDefault(b=>b.Name.Equals(preset,StringComparison.OrdinalIgnoreCase));
                    if(selected==null)throw new ArgumentException("Unknown brush preset. Use list_brushes.");
                    SelectBrushPreset(selected);
                    result=new { name=selected.Name };
                    return true;
            }

            if (command is not ("set_adjustment" or "set_layer_effect" or "edit_text_layer" or "edit_vector_layer" or
                "warp_layer" or "export_layer_png" or "export_cmyk" or "place_qr" or "resize_selection")) return false;
            var doc = Doc ?? throw new InvalidOperationException("Open or create an image first.");
            if (HasPendingOperation) throw new InvalidOperationException("Finish or cancel the pending canvas edit first.");
            switch (command)
            {
                case "set_adjustment":
                    bool create=Boolean(args,"create",true);
                    if(!create && doc.Active.Settings.Adjustment==null)
                        throw new InvalidOperationException("Select an existing adjustment layer first.");
                    PutAdjustment(doc,ReadEffectSettings(args, requireLive: true),create);
                    result=new { index=doc.Cur,name=doc.Active.Name };
                    break;
                case "set_layer_effect":
                    if(doc.Active.Settings.Adjustment!=null)throw new InvalidOperationException("Choose a raster, text, or vector layer.");
                    var settings=Boolean(args,"remove",false)?null:ReadEffectSettings(args, requireLive: true);
                    doc.Active.Settings=doc.Active.Settings with { LayerEffect=settings };
                    doc.Commit("Editable Layer Effect",false);
                    result=new { effect=settings?.Effect };
                    break;
                case "edit_text_layer":
                    if(doc.Active.Settings.Text==null)throw new InvalidOperationException("No editable text on the active layer.");
                    OpenTextLayer();
                    result=new { pending=HasCanvasEdit };
                    break;
                case "edit_vector_layer":
                    if(doc.Active.Settings.Shape==null)throw new InvalidOperationException("No editable shape on the active layer.");
                    OpenShapeLayer();
                    result=new { pending=HasCanvasEdit };
                    break;
                case "warp_layer":
                    if(doc.Active.Settings.Adjustment!=null)throw new InvalidOperationException("Choose a raster layer first.");
                    bool perspective=Boolean(args,"perspective",false);
                    bool finish=Boolean(args,"finish",false);
                    var knots=args.GetProperty("points");
                    if(knots.ValueKind!=JsonValueKind.Array || knots.GetArrayLength()!=(perspective?4:9))
                        throw new ArgumentException("Provide 4 perspective points or 9 mesh points in row-major order.");
                    var points=knots.EnumerateArray().Select(Position).ToArray();
                    StartWarp(perspective);
                    if(pendingEdit is not WarpCanvasEdit draft)throw new InvalidOperationException("Could not start the warp.");
                    for(int i=0;i<points.Length;i++)draft.Move(i,points[i],PointF.Empty);
                    if(finish)FinishCanvasEdit();else Canvas.Invalidate();
                    result=new { pending=HasCanvasEdit };
                    break;
                case "place_qr":
                    string text=String(args,"text");
                    if(text.Length==0 || text.Length>1000)throw new ArgumentException("Provide 1 to 1000 characters.");
                    var image=MakeQrCode(text,Integer(args,"scale",1,20,6));
                    PlaceBitmap(image,"QR Code",true,Position(args),Boolean(args,"expand",false));
                    if(Boolean(args,"finish",false))FinishCanvasEdit();
                    result=new { pending=HasCanvasEdit };
                    break;
                case "export_layer_png":
                case "export_cmyk":
                    string path=LocalPath(args);
                    if(command=="export_layer_png" && doc.Active.Settings.Adjustment!=null)
                        throw new InvalidOperationException("Adjustment layers contain effects. Export the composite to include them.");
                    string ext=Path.GetExtension(path).ToLowerInvariant();
                    if(command=="export_cmyk"?ext is not (".tif" or ".tiff"):ext!=".png")
                        throw new ArgumentException("Choose the expected export extension.");
                    bool overwrite=Boolean(args,"overwrite",false);
                    string temp=Path.Combine(Path.GetDirectoryName(path),".paintclone-"+Guid.NewGuid().ToString("N")+".tmp");
                    try
                    {
                        if(command=="export_cmyk") CmykTiff.Save(temp,doc.Composite());
                        else doc.Active.Bmp.Save(temp,ImageFormat.Png);
                        File.Move(temp,path,overwrite);
                    }
                    finally{if(File.Exists(temp))File.Delete(temp);}
                    result=new { path };
                    break;
                case "resize_selection":
                    if(doc.Mask==null)throw new InvalidOperationException("Create a selection first.");
                    bool expand=Boolean(args,"expand",true);
                    var resized=SelectionMask.Morph(doc.Mask,doc.W,doc.H,Integer(args,"radius",1,400),expand);
                    doc.Mask=resized.Any(m=>m!=0)?resized:null;
                    doc.Commit(expand?"Expand Selection":"Contract Selection",false,selectionOnly:true);
                    result=new { selected=doc.HasSel };
                    break;
            }
            return true;
        }

        private static object PaletteInfo(PalettePreset preset) => new
        {
            id = preset.Id,
            name = preset.Name,
            count = preset.Colors.Length,
            credit = preset.Credit,
            source = preset.Source,
            description = preset.Description
        };

        private LiveAdjustment ReadEffectSettings(JsonElement args, bool requireLive = false)
        {
            var effect = Fx.FindEffect(String(args, "effect"));
            if (effect == null) throw new ArgumentException("Unknown effect ID or built-in name. Use list_effects.");
            if (requireLive && !effect.SupportsLiveLayers)
                throw new ArgumentException("This effect does not support editable layer effects or adjustment layers.");
            var values = effect.Ps.Select(p => EffectParameter(p).Def).ToArray();
            bool positional = args.TryGetProperty("values", out var input);
            bool named = args.TryGetProperty("parameters", out var parameters);
            if (positional && named) throw new ArgumentException("Use either values or parameters.");
            if (positional)
            {
                if (input.ValueKind != JsonValueKind.Array || input.GetArrayLength() != values.Length)
                    throw new ArgumentException("Supply one value for each effect parameter.");
                int i = 0;
                foreach (var item in input.EnumerateArray())
                    values[i] = ReadEffectValue(effect.Ps[i++], item);
            }
            if (named)
            {
                if (parameters.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException("Parameters must be an object keyed by parameter name.");
                var seen = new System.Collections.Generic.HashSet<int>();
                foreach (var item in parameters.EnumerateObject())
                {
                    int index = Array.FindIndex(effect.Ps, p => string.Equals(p.Name, item.Name, StringComparison.OrdinalIgnoreCase));
                    if (index < 0 || !seen.Add(index)) throw new ArgumentException("Unknown or duplicate parameter: " + item.Name);
                    values[index] = ReadEffectValue(effect.Ps[index], item.Value);
                }
            }
            return new LiveAdjustment(effect.Key, values);
        }

        private static double ReadEffectValue(Param parameter, JsonElement item)
        {
            double value;
            if (item.ValueKind == JsonValueKind.String && parameter.Color)
                value = ColorValue(JsonSerializer.SerializeToElement(new { color = item.GetString() }), "color", 0);
            else if (item.ValueKind == JsonValueKind.String && parameter.Choices != null)
                value = Array.FindIndex(parameter.Choices, choice => string.Equals(choice, item.GetString(), StringComparison.OrdinalIgnoreCase));
            else if (item.ValueKind != JsonValueKind.Number || !item.TryGetDouble(out value))
                throw new ArgumentException("Invalid value for " + parameter.Name + ".");
            if (!Fx.IsValidParameter(parameter, value))
                throw new ArgumentException("Invalid value for " + parameter.Name + ".");
            return value;
        }
    }
}
