// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.IO;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using SD = System.Drawing;

namespace PaintClone
{
    public sealed partial class MainWindow
    {
        private static readonly Dictionary<SD.Bitmap, Bitmap> MenuIconImages = new();

        private static Image OriginalMenuIcon(SD.Bitmap original)
        {
            if (!MenuIconImages.TryGetValue(original, out var image))
            {
                using var encoded = new MemoryStream();
                original.Save(encoded, System.Drawing.Imaging.ImageFormat.Png);
                encoded.Position = 0;
                image = MenuIconImages[original] = new Bitmap(encoded);
            }
            return new Image { Source = image, Width = 20, Height = 20, IsHitTestVisible = false };
        }
    }
}
