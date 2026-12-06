using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PaintClone
{
    internal static class WindowsImageClipboard
    {
        internal static Bitmap Read() => Read(Clipboard.GetDataObject());

        internal static Bitmap Read(IDataObject clipboard)
        {
            if (clipboard == null) return null;
            foreach (string format in new[] { "PNG", "image/png" })
            {
                try
                {
                    if (!clipboard.GetDataPresent(format, false)) continue;
                    using Stream stream = clipboard.GetData(format, false) switch
                    {
                        byte[] bytes => new MemoryStream(bytes, false),
                        Stream value => value,
                        _ => null
                    };
                    if (stream == null) continue;
                    if (stream.CanSeek) stream.Position = 0;
                    using var image = Image.FromStream(stream);
                    return CopyPixels(image);
                }
                catch (ArgumentException) { }
                catch (IOException) { }
                catch (ExternalException) { }
            }
            if (clipboard.GetData(DataFormats.Bitmap, true) is Image bitmap)
            {
                using (bitmap) return CopyPixels(bitmap);
            }
            if (clipboard.GetData(DataFormats.FileDrop) is string[] files)
            {
                foreach (string path in files)
                {
                    try
                    {
                        return ImageCodecs.Load(path);
                    }
                    catch (ArgumentException) { }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (OutOfMemoryException) { } // GDI+ also reports unsupported image formats this way.
#if MAGICK_CODECS
                    catch (ImageMagick.MagickException) { }
#endif
                }
            }
            return null;
        }

        static Bitmap CopyPixels(Image image)
        {
            var result = Px.Make(image.Width, image.Height);
            try
            {
                using var graphics = Graphics.FromImage(result);
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.DrawImage(image, new Rectangle(0, 0, image.Width, image.Height),
                    0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
                return result;
            }
            catch { result.Dispose(); throw; }
        }
    }
}
