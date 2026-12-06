using System;
using System.Drawing.Drawing2D;

namespace PaintClone
{
    internal static class ImageResampling
    {
        internal static readonly string[] Names = { "Bicubic", "Bilinear", "Nearest neighbor" };
        internal static InterpolationMode At(int index) => index switch
        {
            0 => InterpolationMode.HighQualityBicubic,
            1 => InterpolationMode.HighQualityBilinear,
            2 => InterpolationMode.NearestNeighbor,
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };
        internal static int IndexOf(string name)
        {
            int index = Array.FindIndex(Names, item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase));
            if (index < 0) throw new ArgumentException("Choose Bicubic, Bilinear, or Nearest neighbor.");
            return index;
        }
    }
}
