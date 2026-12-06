using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Threading.Tasks;

namespace PaintClone
{
    internal static class LargeRasterPreview
    {
        internal static bool IsLarge(Image image) => (long)image.Width * image.Height >= 16_000_000;

        internal static unsafe bool TrySample(Bitmap source, Bitmap output, Rectangle imageBounds, Point viewportOrigin)
        {
            BitmapData input;
            try
            {
                input = source.LockBits(new Rectangle(Point.Empty, source.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            }
            catch (InvalidOperationException) { return false; }
            try
            {
                var target = output.LockBits(new Rectangle(Point.Empty, output.Size), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    double scaleX = input.Width / (double)imageBounds.Width, scaleY = input.Height / (double)imageBounds.Height;
                    int[] left = new int[target.Width], right = new int[target.Width];
                    bool filter = scaleX > 1 || scaleY > 1;
                    int Map(double position, double scale, int limit) => Math.Clamp((int)(position * scale), 0, limit - 1);
                    for (int x = 0; x < left.Length; x++)
                    {
                        int local = viewportOrigin.X - imageBounds.X + x;
                        left[x] = Map(local + (filter ? .25 : .5), scaleX, input.Width);
                        right[x] = Map(local + .75, scaleX, input.Width);
                    }
                    void Scan(int y)
                    {
                        int local = viewportOrigin.Y - imageBounds.Y + y;
                        int first = Map(local + (filter ? .25 : .5), scaleY, input.Height);
                        int second = Map(local + .75, scaleY, input.Height);
                        var a = (uint*)((byte*)input.Scan0 + (long)first * input.Stride);
                        var b = (uint*)((byte*)input.Scan0 + (long)second * input.Stride);
                        var row = (uint*)((byte*)target.Scan0 + (long)y * target.Stride);
                        if (!filter)
                            for (int x = 0; x < left.Length; x++) row[x] = a[left[x]];
                        else
                            for (int x = 0; x < left.Length; x++)
                                row[x] = Average(a[left[x]], a[right[x]], b[left[x]], b[right[x]]);
                    }
                    if ((long)target.Width * target.Height >= 128_000) Parallel.For(0, target.Height, Scan);
                    else for (int y = 0; y < target.Height; y++) Scan(y);
                }
                finally { output.UnlockBits(target); }
            }
            finally { source.UnlockBits(input); }
            return true;
        }

        private static uint Average(uint a, uint b, uint c, uint d)
        {
            if (a == b && a == c && a == d) return a;
            uint aa = a >> 24, ab = b >> 24, ac = c >> 24, ad = d >> 24;
            uint sum = aa + ab + ac + ad;
            if (sum < 2) return 0;
            uint Channel(int shift) => (((a >> shift) & 255) * aa + ((b >> shift) & 255) * ab +
                ((c >> shift) & 255) * ac + ((d >> shift) & 255) * ad + sum / 2) / sum;
            return ((sum + 2) / 4 << 24) | (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
        }

        internal static bool DrawScaled(Graphics graphics, Image source, Rectangle destination)
        {
            if (source is Bitmap bitmap && IsLarge(bitmap) &&
                destination.Width <= bitmap.Width && destination.Height <= bitmap.Height)
            {
                using var scaled = Px.Make(destination.Width, destination.Height);
                if (!TrySample(bitmap, scaled, new Rectangle(Point.Empty, scaled.Size), Point.Empty)) return false;
                graphics.DrawImageUnscaled(scaled, destination.Location);
            }
            else graphics.DrawImage(source, destination);
            return true;
        }
    }
}
