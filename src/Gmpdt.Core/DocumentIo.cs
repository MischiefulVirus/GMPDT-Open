// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.IO;

namespace PaintClone
{
    /// <summary>Public document loading/saving surface for the Linux desktop front end.</summary>
    public static class DocumentIo
    {
#if PORTABLE_AVALONIA_CODECS
        public const string OpenPatterns = "*.ora;*.png;*.apng;*.jpg;*.jpeg;*.jfif;*.bmp;*.gif;*.webp";
        public const string SavePatterns = "*.ora;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp";
#else
        public const string OpenPatterns =
            "*.ora;*.png;*.apng;*.jpg;*.jpeg;*.jfif;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.ico;*.cur;*.avif;*.heic;*.heif;*.jxl;*.jp2;*.qoi;*.dds;*.tga;*.psd;*.exr;*.hdr;*.pbm;*.pgm;*.ppm;*.pnm;*.pcx";

        public const string SavePatterns =
            "*.ora;*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.ico;*.avif;*.jxl;*.qoi;*.tga;*.jp2;*.dds";
#endif

        public static bool CanOpen(string path) =>
            path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase) || ImageCodecs.CanOpen(path);

        public static bool CanSave(string extension) =>
            extension.Equals(".ora", StringComparison.OrdinalIgnoreCase) || ImageCodecs.CanSave(extension);

        public static Document Open(string path)
        {
            if (path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase))
            {
                var layered = Ora.Load(path);
                layered.FilePath = path;
                layered.Name = Path.GetFileName(path);
                return layered;
            }
            using var image = ImageCodecs.Load(path);
            var document = new Document(image.Width, image.Height);
            document.Layers.Add(new Layer(Px.Clone(image), Path.GetFileName(path)));
            document.Cur = 0;
            document.Commit("Open Image");
            document.FilePath = path;
            document.Name = Path.GetFileName(path);
            document.MarkSaved();
            return document;
        }

        public static void Save(Document document, string path)
        {
            if (path.EndsWith(".ora", StringComparison.OrdinalIgnoreCase))
            {
                Ora.Save(document, path);
            }
            else
            {
                using var flat = document.Composite();
                ImageCodecs.Save(flat, path, Path.GetExtension(path));
            }
            document.FilePath = path;
            document.Name = Path.GetFileName(path);
            document.MarkSaved();
        }

        public static void Export(Bitmap image, string path) =>
            ImageCodecs.Save(image, path, Path.GetExtension(path));
    }
}
