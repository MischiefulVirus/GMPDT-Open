// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace PaintClone
{
    /// <summary>A fixed-budget numeric evaluator, not a general-purpose script engine.
    /// Text compiles to allowlisted operations with no host access, loops or mutable state.</summary>
    internal sealed class BrushProceduralProgram
    {
        internal const int MaxCharacters = 2048;
        private const int MaxOperations = 64, MaxDepth = 16;
        private const float MaxIntermediate = 1_000_000;

        private enum Op
        {
            Constant, Pressure, Speed, Distance, Add, Subtract, Multiply, Divide, Remainder, Negate,
            Sin, Cos, Abs, Floor, Fract, Clamp, Min, Max, Pow, Mix, Noise
        }

        private readonly record struct Instruction(Op Operation, float Argument = 0);
        internal readonly record struct Outputs(float Size, float Opacity, float Spacing, float Angle, float Hue)
        {
            internal static readonly Outputs Identity = new(1, 1, 1, 0, 0);
        }

        private static readonly ConditionalWeakTable<BrushPreset, BrushProceduralProgram> PresetPrograms = new();
        private readonly Instruction[][] formulas;

        private BrushProceduralProgram(Instruction[][] formulas) => this.formulas = formulas;

        internal static BrushProceduralProgram For(BrushPreset preset)
        {
            if (string.IsNullOrWhiteSpace(preset.ProceduralScript)) return null;
            // Invalid values created programmatically (rather than imported via the library)
            // fall back to ordinary brush behavior.
            return PresetPrograms.GetValue(preset, static key =>
            {
                TryCompile(key.ProceduralScript, out var program, out _);
                return program;
            });
        }

        internal static bool TryCompile(string text, out BrushProceduralProgram program, out string error)
        {
            program = null;
            error = null;
            if (text == null) return true;
            if (text.Length > MaxCharacters)
            {
                error = $"Brush scripts are limited to {MaxCharacters} characters.";
                return false;
            }

            var formulas = new Instruction[5][];
            bool hasFormula = false;
            int lineNumber = 0;
            foreach (var raw in text.Split('\n'))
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
                        "size" => 0, "opacity" => 1, "spacing" => 2, "angle" => 3, "hue" => 4, _ => -1,
                    };
                    if (output < 0) throw new FormatException("Use size, opacity, spacing, angle or hue = an expression.");
                    if (formulas[output] != null) throw new FormatException("An output may be assigned only once.");
                    formulas[output] = new Parser(line[(equals + 1)..]).Parse();
                    hasFormula = true;
                }
                catch (FormatException ex)
                {
                    error = $"Line {lineNumber}: {ex.Message}";
                    return false;
                }
            }

            if (hasFormula) program = new(formulas);
            return true;
        }

        internal Outputs Evaluate(float pressure, float speed, float distance, int seed)
        {
            pressure = Math.Clamp(float.IsFinite(pressure) ? pressure : 1, 0, 1);
            speed = Math.Clamp(float.IsFinite(speed) ? speed : 0, 0, 1);
            distance = Math.Clamp(float.IsFinite(distance) ? distance : 0, 0, MaxIntermediate);
            float Read(int output, float fallback, float min, float max)
            {
                var code = formulas[output];
                return code == null ? fallback : Math.Clamp(Eval(code, pressure, speed, distance, seed), min, max);
            }
            return new Outputs(Read(0, 1, .05f, 2), Read(1, 1, 0, 1), Read(2, 1, .25f, 4),
                Read(3, 0, -360, 360), Read(4, 0, -180, 180));
        }

        private static float Eval(Instruction[] code, float pressure, float speed, float distance, int seed)
        {
            Span<float> stack = stackalloc float[MaxOperations];
            int top = 0;
            foreach (var i in code)
            {
                float a, b, c, result;
                switch (i.Operation)
                {
                    case Op.Constant: stack[top++] = i.Argument; continue;
                    case Op.Pressure: stack[top++] = pressure; continue;
                    case Op.Speed: stack[top++] = speed; continue;
                    case Op.Distance: stack[top++] = distance; continue;
                    case Op.Negate: result = -stack[--top]; break;
                    case Op.Sin: result = MathF.Sin(stack[--top]); break;
                    case Op.Cos: result = MathF.Cos(stack[--top]); break;
                    case Op.Abs: result = MathF.Abs(stack[--top]); break;
                    case Op.Floor: result = MathF.Floor(stack[--top]); break;
                    case Op.Fract: a = stack[--top]; result = a - MathF.Floor(a); break;
                    case Op.Clamp: result = Math.Clamp(stack[--top], 0, 1); break;
                    case Op.Noise: result = Noise(stack[--top], seed); break;
                    case Op.Mix:
                        c = Math.Clamp(stack[--top], 0, 1); b = stack[--top]; a = stack[--top];
                        result = a + (b - a) * c;
                        break;
                    default:
                        b = stack[--top]; a = stack[--top];
                        result = i.Operation switch
                        {
                            Op.Add => a + b, Op.Subtract => a - b, Op.Multiply => a * b,
                            Op.Divide => b == 0 ? 0 : a / b, Op.Remainder => b == 0 ? 0 : a % b,
                            Op.Min => Math.Min(a, b), Op.Max => Math.Max(a, b),
                            Op.Pow => MathF.Pow(a, b), _ => 0,
                        };
                        break;
                }
                stack[top++] = float.IsNaN(result) ? 0 : Math.Clamp(result, -MaxIntermediate, MaxIntermediate);
            }
            return stack[0];
        }

        private static float Noise(float value, int seed)
        {
            // Fixed integer mixer with no shared PRNG state: replay and preview sample
            // the same value for the same brush seed and script input.
            unchecked
            {
                uint h = (uint)(seed ^ (value == 0 ? 0 : BitConverter.SingleToInt32Bits(value)));
                h ^= h >> 16; h *= 0x7feb352d; h ^= h >> 15; h *= 0x846ca68b; h ^= h >> 16;
                return (h >> 8) * (1f / 16777216f);
            }
        }

        private sealed class Parser(string source)
        {
            private readonly List<Instruction> code = new();
            private int pos;

            internal Instruction[] Parse()
            {
                Expression(0, 0);
                SkipSpace();
                if (pos != source.Length) throw new FormatException("Unexpected text after the expression.");
                return code.ToArray();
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
                    SkipSpace();
                    char symbol = pos < source.Length ? source[pos] : '\0';
                    int rank = symbol is '+' or '-' ? 1 : symbol is '*' or '/' or '%' ? 2 : 0;
                    if (rank == 0 || rank <= precedence) return;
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
                Add(Op.Constant, number);
            }

            private void Identifier(int depth)
            {
                int start = pos;
                while (pos < source.Length && char.IsAsciiLetter(source[pos])) pos++;
                if (pos == start) throw new FormatException("Expected a number, input, function or parenthesized expression.");
                string ident = source[start..pos];
                switch (ident)
                {
                    case "pressure": Add(Op.Pressure); return;
                    case "speed": Add(Op.Speed); return;
                    case "distance": Add(Op.Distance); return;
                    case "pi": Add(Op.Constant, MathF.PI); return;
                }
                var (operation, arguments) = ident switch
                {
                    "sin" => (Op.Sin, 1), "cos" => (Op.Cos, 1), "abs" => (Op.Abs, 1),
                    "floor" => (Op.Floor, 1), "fract" => (Op.Fract, 1), "clamp" => (Op.Clamp, 1),
                    "noise" => (Op.Noise, 1), "min" => (Op.Min, 2), "max" => (Op.Max, 2), "pow" => (Op.Pow, 2),
                    "mix" => (Op.Mix, 3), _ => throw new FormatException($"Unknown input or function '{ident}'.")
                };
                Require('(');
                for (int i = 0; i < arguments; i++)
                {
                    if (i > 0) Require(',');
                    Expression(0, depth + 1);
                }
                Require(')');
                Add(operation);
            }

            private void Add(Op operation, float argument = 0)
            {
                if (code.Count >= MaxOperations) throw new FormatException($"Use at most {MaxOperations} operations per output.");
                code.Add(new Instruction(operation, argument));
            }

            private void SkipSpace()
            {
                while (pos < source.Length && char.IsWhiteSpace(source[pos])) pos++;
            }

            private bool Take(char c)
            {
                SkipSpace();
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
}
