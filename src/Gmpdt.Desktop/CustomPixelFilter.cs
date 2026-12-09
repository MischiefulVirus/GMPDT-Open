// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace PaintClone;

/// <summary>Local, data-only authoring preset. Text has no ambient authority.</summary>
internal sealed record CustomPixelFilterPreset(int Version, string Source, double P, double Q, double T)
{
    internal const int MaxFileBytes = 16 * 1024;
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true, MaxDepth = 4 };
    internal static readonly CustomPixelFilterPreset Example = new(1, """
        # Cross-process colors; p mixes the original back in.
        r = mix(r, r * 1.17 + 0.08 * y, p)
        g = mix(g, 1 - pow(1 - g, 1.3), p)
        b = mix(b, b * 0.75 + 0.10 * x, p)
        """, .7, .5, .5);

    internal static CustomPixelFilterPreset Load(Stream input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var buffer = new byte[MaxFileBytes + 1];
        int size = input.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        if (size > MaxFileBytes) throw new InvalidDataException("Pixel-filter preset files are limited to 16 KiB.");
        try
        {
            var preset = JsonSerializer.Deserialize<CustomPixelFilterPreset>(buffer.AsSpan(0, size), Format)
                ?? throw new InvalidDataException("Missing pixel-filter preset.");
            preset.Validate();
            return preset;
        }
        catch (JsonException e) { throw new InvalidDataException("Invalid pixel-filter preset JSON.", e); }
    }

    internal void Save(Stream output)
    {
        Validate();
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(this, Format);
        if (bytes.Length > MaxFileBytes) throw new InvalidDataException("Pixel-filter preset files are limited to 16 KiB.");
        output.Write(bytes);
    }

    internal CustomPixelFilter Compile()
    {
        if (Version != 1) throw new InvalidDataException("Unsupported pixel-filter preset version.");
        if (!IsSlider(P) || !IsSlider(Q) || !IsSlider(T))
            throw new InvalidDataException("Filter sliders must be finite numbers between 0 and 1.");
        return CustomPixelFilter.Parse(Source);
    }

    private void Validate() => Compile();
    private static bool IsSlider(double value) => double.IsFinite(value) && value >= 0 && value <= 1;
}

/// <summary>One bounded, deterministic pass over immutable straight-alpha 8-bit RGB pixels.</summary>
internal sealed class CustomPixelFilter
{
    internal const int MaxCharacters = 2048;
    internal const int MaxPixels = 16_777_216;
    private const int MaxOpsPerOutput = 64, MaxDepth = 16, MaxSampleOffset = 16;
    private const long MaxWeightedWork = 192_000_000;
    private const float MaxIntermediate = 1_000_000;

    private enum Op : byte
    {
        Const, Red, Green, Blue, Alpha, X, Y, P, Q, T, Luma,
        Add, Subtract, Multiply, Divide, Remainder, Negate,
        Sin, Cos, Abs, Floor, Fract, Clamp, Min, Max, Pow, Mix,
        SampleR, SampleG, SampleB, SampleA,
    }

    private readonly record struct Instruction(Op Code, float Constant = 0);
    private readonly Instruction[][] outputs;
    private readonly int weightedOps;
    private CustomPixelFilter(Instruction[][] outputs, int weightedOps) =>
        (this.outputs, this.weightedOps) = (outputs, weightedOps);

    internal static CustomPixelFilter Parse(string text)
    {
        if (text == null || text.Length > MaxCharacters)
            throw new FormatException($"Enter up to {MaxCharacters} characters of filter formulas.");

        var formulas = new Instruction[4][];
        int work = 0, lineNumber = 0;
        foreach (string raw in text.Split('\n'))
        {
            lineNumber++;
            int comment = raw.IndexOf('#');
            string line = (comment < 0 ? raw : raw[..comment]).Trim();
            if (line.Length == 0) continue;
            try
            {
                int equals = line.IndexOf('=');
                int output = (equals < 0 ? "" : line[..equals].Trim()) switch
                {
                    "r" => 0, "g" => 1, "b" => 2, "a" => 3, _ => -1,
                };
                if (output < 0) throw new FormatException("Use r, g, b or a = an expression.");
                if (formulas[output] != null) throw new FormatException("Define a channel only once.");
                formulas[output] = new Parser(line[(equals + 1)..]).Parse();
                foreach (var instruction in formulas[output])
                    work += instruction.Code switch
                    {
                        Op.Pow => 8, Op.Sin or Op.Cos => 5,
                        Op.SampleR or Op.SampleG or Op.SampleB or Op.SampleA => 4,
                        _ => 1,
                    };
            }
            catch (FormatException error) { throw new FormatException($"Line {lineNumber}: {error.Message}", error); }
        }

        if (work == 0) throw new FormatException("Enter at least one output formula.");
        return new CustomPixelFilter(formulas, work);
    }

    internal Effect ToEffect() => new AuthoredEffect(this);

    internal sealed class AuthoredEffect : Effect
    {
        internal AuthoredEffect(CustomPixelFilter filter)
        {
            Name = "Custom Pixel Filter";
            Cat = "Custom";
            SupportsLiveLayers = false;
            Ps = new[] { Slider("p"), Slider("q"), Slider("t") };
            Run = (source, w, h, values) => filter.Render(source, w, h, values, Fx.RenderCancellation);
        }
    }

    internal int[] Render(int[] source, int width, int height, double[] values, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        long length = (long)width * height;
        if (width <= 0 || height <= 0 || length != source.Length)
            throw new ArgumentException("Source image dimensions do not match its pixel count.");
        if (length > MaxPixels || length * weightedOps > MaxWeightedWork)
            throw new InvalidOperationException("The image and formulas exceed the pixel-filter work budget. Use simpler formulas or a smaller image.");
        if (values?.Length != 3) throw new ArgumentException("Pixel filters require p, q and t.");
        float p = Unit(values[0]), q = Unit(values[1]), t = Unit(values[2]);
        cancellation.ThrowIfCancellationRequested();
        var result = new int[source.Length];
        Span<float> stack = stackalloc float[MaxOpsPerOutput];
        for (int y = 0, index = 0; y < height; y++)
            for (int x = 0; x < width; x++, index++)
            {
                if ((index & 255) == 0) cancellation.ThrowIfCancellationRequested();
                int pixel = source[index];
                var input = new Input(source, width, height, x, y, pixel, p, q, t);
                int red = outputs[0] != null ? Quantize(Eval(outputs[0], stack, in input)) : (pixel >> 16) & 255;
                int green = outputs[1] != null ? Quantize(Eval(outputs[1], stack, in input)) : (pixel >> 8) & 255;
                int blue = outputs[2] != null ? Quantize(Eval(outputs[2], stack, in input)) : pixel & 255;
                int alpha = outputs[3] != null ? Quantize(Eval(outputs[3], stack, in input)) : pixel >>> 24;
                result[index] = (alpha << 24) | (red << 16) | (green << 8) | blue;
            }
        cancellation.ThrowIfCancellationRequested();
        return result;
    }

    private readonly record struct Input(int[] Source, int Width, int Height, int X, int Y, int Pixel, float P, float Q, float T)
    {
        internal int Sample(float dx, float dy)
        {
            int x = Math.Clamp(X + Offset(dx), 0, Width - 1);
            int y = Math.Clamp(Y + Offset(dy), 0, Height - 1);
            return Source[y * Width + x];
        }

        private static int Offset(float value) =>
            (int)MathF.Round(Math.Clamp(value, -MaxSampleOffset, MaxSampleOffset), MidpointRounding.AwayFromZero);
    }

    private static float Eval(Instruction[] instructions, Span<float> stack, in Input input)
    {
        int top = 0;
        foreach (var instruction in instructions)
        {
            float a, b, c, value;
            switch (instruction.Code)
            {
                case Op.Const: stack[top++] = instruction.Constant; continue;
                case Op.Red: stack[top++] = Channel(input.Pixel, 16); continue;
                case Op.Green: stack[top++] = Channel(input.Pixel, 8); continue;
                case Op.Blue: stack[top++] = Channel(input.Pixel, 0); continue;
                case Op.Alpha: stack[top++] = Channel(input.Pixel, 24); continue;
                case Op.X: stack[top++] = input.X / (float)Math.Max(1, input.Width - 1); continue;
                case Op.Y: stack[top++] = input.Y / (float)Math.Max(1, input.Height - 1); continue;
                case Op.P: stack[top++] = input.P; continue;
                case Op.Q: stack[top++] = input.Q; continue;
                case Op.T: stack[top++] = input.T; continue;
                case Op.Luma:
                    stack[top++] = .2126f * Channel(input.Pixel, 16) + .7152f * Channel(input.Pixel, 8) + .0722f * Channel(input.Pixel, 0);
                    continue;
                case Op.Negate: value = -stack[--top]; break;
                case Op.Sin: value = MathF.Sin(stack[--top]); break;
                case Op.Cos: value = MathF.Cos(stack[--top]); break;
                case Op.Abs: value = MathF.Abs(stack[--top]); break;
                case Op.Floor: value = MathF.Floor(stack[--top]); break;
                case Op.Fract: a = stack[--top]; value = a - MathF.Floor(a); break;
                case Op.Clamp: value = Math.Clamp(stack[--top], 0, 1); break;
                case Op.Mix:
                    c = Math.Clamp(stack[--top], 0, 1);
                    b = stack[--top];
                    a = stack[--top];
                    value = a + (b - a) * c;
                    break;
                case Op.SampleR: case Op.SampleG: case Op.SampleB: case Op.SampleA:
                    b = stack[--top]; a = stack[--top];
                    int shift = instruction.Code switch { Op.SampleR => 16, Op.SampleG => 8, Op.SampleA => 24, _ => 0 };
                    value = Channel(input.Sample(a, b), shift);
                    break;
                default:
                    b = stack[--top]; a = stack[--top];
                    value = instruction.Code switch
                    {
                        Op.Add => a + b, Op.Subtract => a - b, Op.Multiply => a * b,
                        Op.Divide => b == 0 ? 0 : a / b, Op.Remainder => b == 0 ? 0 : a % b,
                        Op.Min => Math.Min(a, b), Op.Max => Math.Max(a, b), Op.Pow => MathF.Pow(a, b), _ => 0,
                    };
                    break;
            }
            stack[top++] = float.IsNaN(value) ? 0 : Math.Clamp(value, -MaxIntermediate, MaxIntermediate);
        }
        return stack[0];
    }

    private static Param Slider(string name) => new() { Name = name, Min = 0, Max = 1, Def = .5, Int = false };
    private static float Unit(double value) => double.IsFinite(value) ? (float)Math.Clamp(value, 0, 1) : 0;
    private static float Channel(int pixel, int shift) => (pixel >> shift & 255) * (1f / 255f);
    private static int Quantize(float value) => (int)(Math.Clamp(value, 0, 1) * 255f + .5f);

    private sealed class Parser(string source)
    {
        private readonly List<Instruction> instructions = new();
        private int pos;

        internal Instruction[] Parse()
        {
            Expression(0, 0);
            Skip();
            if (pos != source.Length) throw new FormatException("Unexpected text after the expression.");
            return instructions.ToArray();
        }

        private void Expression(int precedence, int depth)
        {
            if (depth >= MaxDepth) throw new FormatException("Expression nesting limit exceeded.");
            if (Take('-')) { Expression(3, depth + 1); Add(Op.Negate); }
            else if (Take('+')) Expression(3, depth + 1);
            else if (Take('(')) { Expression(0, depth + 1); Require(')'); }
            else if (pos < source.Length && (char.IsAsciiDigit(source[pos]) || source[pos] == '.')) Number();
            else Identifier(depth);
            while (true)
            {
                Skip();
                char symbol = pos < source.Length ? source[pos] : '\0';
                int rank = symbol is '+' or '-' ? 1 : symbol is '*' or '/' or '%' ? 2 : 0;
                if (rank <= precedence) break;
                pos++;
                Expression(rank, depth + 1);
                Add(symbol switch { '+' => Op.Add, '-' => Op.Subtract, '*' => Op.Multiply, '/' => Op.Divide, _ => Op.Remainder });
            }
        }

        private void Number()
        {
            int start = pos;
            while (pos < source.Length && (char.IsAsciiDigit(source[pos]) || source[pos] == '.')) pos++;
            if (pos < source.Length && source[pos] is 'e' or 'E')
            {
                pos++;
                if (pos < source.Length && source[pos] is '+' or '-') pos++;
                while (pos < source.Length && char.IsAsciiDigit(source[pos])) pos++;
            }
            if (!float.TryParse(source.AsSpan(start, pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                || !float.IsFinite(number) || number > MaxIntermediate)
                throw new FormatException("Use a finite number between -1000000 and 1000000.");
            Add(Op.Const, number);
        }

        private void Identifier(int depth)
        {
            int start = pos;
            while (pos < source.Length && char.IsAsciiLetter(source[pos])) pos++;
            if (pos == start) throw new FormatException("Expected a number, input, function or parenthesized expression.");
            string name = source[start..pos];
            if (name == "pi") { Add(Op.Const, MathF.PI); return; }
            var (code, count) = name switch
            {
                "r" => (Op.Red, 0), "g" => (Op.Green, 0), "b" => (Op.Blue, 0), "a" => (Op.Alpha, 0),
                "x" => (Op.X, 0), "y" => (Op.Y, 0), "p" => (Op.P, 0), "q" => (Op.Q, 0), "t" => (Op.T, 0),
                "luma" => (Op.Luma, 0),
                "sin" => (Op.Sin, 1), "cos" => (Op.Cos, 1), "abs" => (Op.Abs, 1), "floor" => (Op.Floor, 1),
                "fract" => (Op.Fract, 1), "clamp" => (Op.Clamp, 1), "min" => (Op.Min, 2), "max" => (Op.Max, 2),
                "pow" => (Op.Pow, 2), "mix" => (Op.Mix, 3),
                "sampleR" => (Op.SampleR, 2), "sampleG" => (Op.SampleG, 2), "sampleB" => (Op.SampleB, 2),
                "sampleA" => (Op.SampleA, 2),
                _ => throw new FormatException($"Unknown input or function '{name}'."),
            };
            if (count > 0)
            {
                Require('(');
                for (int i = 0; i < count; i++)
                {
                    if (i > 0) Require(',');
                    Expression(0, depth + 1);
                }
                Require(')');
            }
            Add(code);
        }

        private void Add(Op code, float parameter = 0)
        {
            if (instructions.Count >= MaxOpsPerOutput)
                throw new FormatException($"Use no more than {MaxOpsPerOutput} operations per output.");
            instructions.Add(new Instruction(code, parameter));
        }

        private void Skip()
        {
            while (pos < source.Length && char.IsWhiteSpace(source[pos])) pos++;
        }

        private bool Take(char c)
        {
            Skip();
            if (pos == source.Length || source[pos] != c) return false;
            pos++;
            return true;
        }

        private void Require(char c)
        {
            if (!Take(c)) throw new FormatException($"Expected '{c}'.");
        }
    }
}
