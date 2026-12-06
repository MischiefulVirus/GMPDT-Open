namespace PaintClone.PluginSdk;

public interface IPaintClonePlugin
{
    void Register(IPluginRegistrar registrar);
}

public interface IPluginRegistrar
{
    void AddEffect(EffectDefinition effect, EffectRenderer render);
}

public enum EffectKind { Filter, Generator }
public enum ParameterKind { Integer, Number, Choice, Color }

public sealed record EffectDefinition(string Id, string Name, string Category, string Description,
    IReadOnlyList<EffectParameter> Parameters, EffectKind Kind = EffectKind.Filter, bool SupportsLiveLayers = false);

public sealed record EffectParameter(string Name, ParameterKind Kind, double Min, double Max, double Default,
    IReadOnlyList<string>? Choices = null)
{
    public static EffectParameter Integer(string name, int min, int max, int value) =>
        new(name, ParameterKind.Integer, min, max, value);
    public static EffectParameter Number(string name, double min, double max, double value) =>
        new(name, ParameterKind.Number, min, max, value);
    public static EffectParameter Choice(string name, int index, params string[] choices) =>
        new(name, ParameterKind.Choice, 0, choices.Length - 1, index, choices);
    public static EffectParameter Color(string name, int argb) =>
        new(name, ParameterKind.Color, int.MinValue, int.MaxValue, argb);
}

/// <summary>Render into the output buffer before returning. Pixels use straight alpha, 0xAARRGGBB.</summary>
public delegate void EffectRenderer(RenderContext context, Memory<int> output);

public sealed record RenderContext(int Width, int Height, ReadOnlyMemory<int> Source,
    ReadOnlyMemory<double> Values, CancellationToken CancellationToken);
