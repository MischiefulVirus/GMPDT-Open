using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace PaintClone
{
    internal static class CmykTiff
    {
        internal static unsafe void Save(string path, Bitmap source)
        {
            using var output = new BinaryWriter(File.Create(path));
            const ushort tags = 15;
            const int bits = 8 + 2 + tags * 12 + 4, xres = bits + 8, yres = xres + 8, firstPixel = yres + 8;
            int length = checked(source.Width * source.Height * 4);
            output.Write(new byte[] { 0x49,0x49,42,0 });
            output.Write(8u);
            output.Write(tags);
            Tag(256,4,1,source.Width); Tag(257,4,1,source.Height); Tag(258,3,4,bits);
            Tag(259,3,1,1); Tag(262,3,1,5); Tag(273,4,1,firstPixel);
            Tag(277,3,1,4); Tag(278,4,1,source.Height); Tag(279,4,1,length);
            Tag(282,5,1,xres); Tag(283,5,1,yres); Tag(284,3,1,1);
            Tag(296,3,1,2); Tag(332,3,1,1); Tag(334,3,1,4);
            output.Write(0u);
            for(int i=0;i<4;i++)output.Write((ushort)8);
            output.Write((int)Math.Round(source.HorizontalResolution));output.Write(1);
            output.Write((int)Math.Round(source.VerticalResolution));output.Write(1);
            var pixels = source.LockBits(new Rectangle(0,0,source.Width,source.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[source.Width*4];
                for(int y=0;y<source.Height;y++)
                {
                    var data=(int*)(pixels.Scan0+y*pixels.Stride);
                    for(int x=0;x<source.Width;x++)
                    {
                        int p=data[x], a=p>>>24, i=4*x;
                        int r=((p>>16)&255)*a/255+255-a,g=((p>>8)&255)*a/255+255-a,b=(p&255)*a/255+255-a;
                        int high=Math.Max(r,Math.Max(g,b));
                        row[i]=(byte)(high==0?0:((high-r)*255+high/2)/high);
                        row[i+1]=(byte)(high==0?0:((high-g)*255+high/2)/high);
                        row[i+2]=(byte)(high==0?0:((high-b)*255+high/2)/high);
                        row[i+3]=(byte)(255-high);
                    }
                    output.Write(row);
                }
            }
            finally { source.UnlockBits(pixels); }

            void Tag(ushort tag,ushort type,int count,int value)
            {
                output.Write(tag);output.Write(type);output.Write(count);output.Write(value);
            }
        }
    }

    partial class MainForm
    {
        private void ExportCmyk()
        {
            if(Doc==null)return;
            FinishPendingOperation();
            using var picker=new SaveFileDialog { InitialDirectory = PlatformPaths.Pictures, Filter="CMYK TIFF|*.tif",FileName=SafeFileName(Path.GetFileNameWithoutExtension(Doc.Name)) };
            if(picker.ShowDialog(this)!=DialogResult.OK)return;
            string temp=Path.Combine(Path.GetDirectoryName(picker.FileName),".paintclone-"+Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                CmykTiff.Save(temp,Doc.Composite());
                File.Move(temp,picker.FileName,true);
            }
            catch(Exception ex){ShowInfo("Could not export CMYK TIFF",ex.Message);}
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
    }
}
