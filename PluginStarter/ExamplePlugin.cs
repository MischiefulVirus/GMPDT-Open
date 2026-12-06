using PaintClone.PluginSdk;

namespace PaintClone.Example;

public sealed class ExamplePlugin : IPaintClonePlugin
{
    public void Register(IPluginRegistrar registrar)
    {
        registrar.AddEffect(new EffectDefinition("tint", "Example Tint", "Color",
            "Blend a color into the layer while keeping its alpha.", new[]
            {
                EffectParameter.Color("Tint", unchecked((int)0xFFEF7651)),
                EffectParameter.Number("Strength", 0, 1, 0.5),
                EffectParameter.Choice("Mode", 0, "Mix", "Multiply")
            }, SupportsLiveLayers: true), Tint);
        registrar.AddEffect(new EffectDefinition("checker", "Example Checkerboard", "Render",
            "Generate an opaque checkerboard with two configurable colors.", new[]
            {
                EffectParameter.Integer("Cell size", 1, 256, 32),
                EffectParameter.Color("First", unchecked((int)0xFF222222)),
                EffectParameter.Color("Second", unchecked((int)0xFFEEEEEE))
            }, EffectKind.Generator), Checkerboard);
    }

    static void Tint(RenderContext context, Memory<int> output)
    {
        var values = context.Values.Span;
        int tint = (int)values[0];
        double strength = values[1];
        bool multiply = values[2] == 1;
        var source = context.Source.Span;
        var target = output.Span;
        for (int y = 0; y < context.Height; y++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            int start = y * context.Width;
            for (int i = start; i < start + context.Width; i++)
            {
                int pixel = source[i];
                int red = Mix((pixel >>> 16) & 255, (tint >>> 16) & 255, strength, multiply);
                int green = Mix((pixel >>> 8) & 255, (tint >>> 8) & 255, strength, multiply);
                int blue = Mix(pixel & 255, tint & 255, strength, multiply);
                target[i] = (pixel & unchecked((int)0xFF000000)) | (red << 16) | (green << 8) | blue;
            }
        }
    }

    static int Mix(int source, int tint, double strength, bool multiply)
    {
        double applied = multiply ? source * tint / 255d : tint;
        return (int)Math.Round(source + (applied - source) * strength);
    }

    static void Checkerboard(RenderContext context, Memory<int> output)
    {
        var values = context.Values.Span;
        int cellSize = (int)values[0];
        int first = unchecked((int)0xFF000000) | (int)values[1];
        int second = unchecked((int)0xFF000000) | (int)values[2];
        var target = output.Span;
        for (int y = 0; y < context.Height; y++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < context.Width; x++)
                target[y * context.Width + x] = ((x / cellSize + y / cellSize) & 1) == 0 ? first : second;
        }
    }
}
