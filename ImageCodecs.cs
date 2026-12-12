using System;
#if MAGICK_CODECS
using System.Collections.Generic;
#endif
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
#if MAGICK_CODECS
using ImageMagick;
#endif

namespace PaintClone
{
    internal static class ImageCodecs
    {
#if PORTABLE_AVALONIA_CODECS
        const string RasterPatterns = "*.png;*.apng;*.jpg;*.jpeg;*.jfif;*.bmp;*.gif" + ExtraPatterns;
        const string TiffFilter = "";
#else
        const string RasterPatterns = "*.png;*.apng;*.jpg;*.jpeg;*.jfif;*.bmp;*.gif;*.tif;*.tiff" + ExtraPatterns;
        const string TiffFilter = "|TIFF image|*.tif";
#endif
        internal const string ImportFilter = "Images|" + RasterPatterns + "|All files|*.*";
        internal const string OpenFilter = "Images|" + RasterPatterns + ";*.ora|All files|*.*";
        internal const string SaveFilter = "Layered image (OpenRaster)|*.ora|PNG image|*.png|JPEG image|*.jpg|BMP image|*.bmp|GIF image|*.gif" + TiffFilter + ExtraSaveFilter;

#if MAGICK_CODECS
        const string ExtraPatterns = ";*.dib;*.webp;*.ico;*.cur;*.avif;*.heic;*.heif;*.jxl;*.jp2;*.j2k;*.qoi;*.dds;*.tga;*.psd;*.psb;*.exr;*.hdr;*.pbm;*.pgm;*.ppm;*.pam;*.pnm;*.pcx;*.xbm;*.xpm";
        const string ExtraSaveFilter = "|WebP image|*.webp|Windows icon|*.ico|AVIF image|*.avif|JPEG XL|*.jxl|QOI image|*.qoi|Targa image|*.tga|JPEG 2000|*.jp2|DirectDraw Surface|*.dds";

        static readonly Dictionary<string, string> readFormats = new(StringComparer.OrdinalIgnoreCase)
        {
            [".apng"]="PNG", [".dib"]="Dib", [".webp"]="WebP", [".ico"]="Ico", [".cur"]="Cur", [".avif"]="Avif",
            [".heic"]="Heic", [".heif"]="Heic", [".jxl"]="Jxl", [".jp2"]="Jp2", [".j2k"]="J2k",
            [".qoi"]="Qoi", [".dds"]="Dds", [".tga"]="Tga", [".psd"]="Psd", [".psb"]="Psb",
            [".exr"]="Exr", [".hdr"]="Hdr", [".pbm"]="Pbm", [".pgm"]="Pgm", [".ppm"]="Ppm",
            [".pam"]="Pam", [".pnm"]="Pnm", [".pcx"]="Pcx", [".xbm"]="Xbm", [".xpm"]="Xpm"
        };
#elif PORTABLE_AVALONIA_CODECS
        const string ExtraPatterns = ";*.webp";
        const string ExtraSaveFilter = "|WebP image|*.webp";
#else
        const string ExtraPatterns = "";
        const string ExtraSaveFilter = "";
#endif

        internal static bool CanSave(string extension) => extension.ToLowerInvariant() is
            ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif"
#if PORTABLE_AVALONIA_CODECS
            or ".webp"
#else
            or ".tif" or ".tiff"
#endif
#if MAGICK_CODECS
            or ".webp" or ".ico" or ".avif" or ".jxl" or ".qoi" or ".tga" or ".jp2" or ".dds"
#endif
            ;

        internal static bool CanOpen(string path)
        {
            string extension = Path.GetExtension(path);
#if MAGICK_CODECS
            if (readFormats.ContainsKey(extension) || extension.Equals(".dib", StringComparison.OrdinalIgnoreCase))
                return true;
#endif
            return CanSave(extension) || extension.ToLowerInvariant() is ".apng" or ".jfif";
        }

        internal static Bitmap Load(string path)
        {
            using var file = File.OpenRead(path);
#if MAGICK_CODECS
            if (!readFormats.TryGetValue(Path.GetExtension(path), out string format))
                return LoadDrawing(file);
            var settings = new MagickReadSettings { Format = Format(format), FrameCount = 1 };
            var info = new MagickImageInfo(file, settings);
            ValidateDimensions(info.Width, info.Height);
            file.Position = 0;
            using var image = new MagickImage(file, settings);
            image.AutoOrient();
            image.ColorSpace = ColorSpace.sRGB;
            using var decoded = new MemoryStream(image.ToByteArray(MagickFormat.Png32));
            return LoadDrawing(decoded);
#else
            return LoadDrawing(file);
#endif
        }

#if MAGICK_CODECS
        static MagickFormat Format(string name) => Enum.TryParse<MagickFormat>(name, true, out var format)
            ? format : throw new NotSupportedException("The installed codec does not support " + name + ".");
#endif

        static void ValidateDimensions(uint width, uint height)
        {
            if (width == 0 || height == 0 || width > 20000 || height > 20000 || (ulong)width * height > 100_000_000)
                throw new InvalidDataException("Image exceeds the supported dimensions.");
        }

        static Bitmap LoadDrawing(Stream source)
        {
            using var image = Image.FromStream(source);
            ValidateDimensions((uint)image.Width, (uint)image.Height);
            var bitmap = Px.Make(image.Width, image.Height);
            try
            {
                using var g = Graphics.FromImage(bitmap);
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(image, new Rectangle(0, 0, bitmap.Width, bitmap.Height), 0, 0,
                    image.Width, image.Height, GraphicsUnit.Pixel);
                return bitmap;
            }
            catch { bitmap.Dispose(); throw; }
        }

        internal const int DefaultJpegQuality = 90;

        internal static void Save(Bitmap image, string path, string extension, int jpegQuality = DefaultJpegQuality)
        {
            extension = extension.ToLowerInvariant();
            if (!CanSave(extension)) throw new ArgumentException("Choose a supported export format.");
            if (extension is ".jpg" or ".jpeg" or ".bmp")
            {
                using var flat = Px.Make(image.Width, image.Height);
                using (var g = Graphics.FromImage(flat)) { g.Clear(Color.White); g.DrawImageUnscaled(image, 0, 0); }
                if (extension == ".bmp") flat.Save(path, ImageFormat.Bmp);
                else
                {
                    var encoder = ImageCodecInfo.GetImageEncoders().First(codec => codec.FormatID == ImageFormat.Jpeg.Guid);
                    using var options = new EncoderParameters(1);
                    options.Param[0] = new EncoderParameter(Encoder.Quality, (long)jpegQuality);
                    using var jpegStream = File.Create(path);
                    flat.Save(jpegStream, encoder, options);
                }
                return;
            }
            if (extension is ".png" or ".gif" or ".tif" or ".tiff")
            {
                image.Save(path, extension == ".png" ? ImageFormat.Png : extension == ".gif" ? ImageFormat.Gif : ImageFormat.Tiff);
                return;
            }
#if PORTABLE_AVALONIA_CODECS
            if (extension == ".webp") image.SaveWebP(path);
#endif
#if MAGICK_CODECS
            using var png = new MemoryStream();
            image.Save(png, ImageFormat.Png);
            png.Position = 0;
            using var converted = new MagickImage(png);
            if (extension == ".ico" && Math.Max(image.Width, image.Height) > 256)
                converted.Resize(new MagickGeometry(256, 256));
            if (extension == ".webp") converted.Quality = 100;
            using var output = File.Create(path);
            converted.Write(output, Format(readFormats[extension]));
#endif
        }
    }
}
