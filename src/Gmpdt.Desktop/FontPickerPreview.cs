// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using SkiaSharp;
using SD = System.Drawing;

namespace PaintClone
{
    internal sealed class FontPickerPreview : Control
    {
        // The Windows picker puts this sample next to its plain font label.
        private const string Sample = "Aa Bb 123";
        // Geometries belong to the dispatcher that created them, not to the process.
        private static readonly ConditionalWeakTable<Dispatcher, Dictionary<string, Geometry>> Outlines = new();

        static FontPickerPreview() => AffectsRender<FontPickerPreview>(TextElement.ForegroundProperty);

        internal FontPickerPreview(string family)
        {
            ClipToBounds = true;
            MinHeight = 24;
            VerticalAlignment = VerticalAlignment.Stretch;
            // The virtualized presenter can clear its data during recycling.
            if (!string.IsNullOrWhiteSpace(family))
            {
                var cache = Outlines.GetValue(Dispatcher, static _ => new(StringComparer.OrdinalIgnoreCase));
                if (!cache.TryGetValue(family, out var outline))
                    cache.Add(family, outline = BuildOutline(family));
                Outline = outline;
            }
        }

        internal Geometry Outline { get; }

        private static Geometry BuildOutline(string family)
        {
            // Draw with the same Skia typeface resolver as the editor canvas.
            // Setting the Avalonia UI font name alone can silently use its default face.
            using var font = new SD.Font(family, 11);
            using var paint = new SKPaint { Typeface = font.GetTypeface(), TextSize = font.PixelSize };
            using var path = paint.GetTextPath(Sample, 0, 0);
            return path == null || path.IsEmpty ? new StreamGeometry() : Geometry.Parse(path.ToSvgPathData());
        }

        public override void Render(DrawingContext context)
        {
            if (Outline is not { } outline || TextElement.GetForeground(this) is not { } ink) return;
            var glyphs = outline.Bounds;
            using (context.PushTransform(Matrix.CreateTranslation(-glyphs.X, (Bounds.Height - glyphs.Height) / 2 - glyphs.Y)))
                context.DrawGeometry(ink, null, outline);
        }
    }
}
