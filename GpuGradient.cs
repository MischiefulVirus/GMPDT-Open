using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace PaintClone
{
    internal sealed partial class GpuEffects
    {
        private readonly ID3D11ComputeShader gradient;

        internal static GradientSurface CreateGradientSurface(Bitmap bitmap, byte[] mask)
        {
            // Limit temporary GPU and staging memory for a full-resolution commit.
            if (bitmap.Width > 16384 || bitmap.Height > 16384 ||
                (long)bitmap.Width * bitmap.Height > 16_000_000)
                return null;

            lock (Gate)
            {
                var gpu = Hardware.Value;
                if (gpu == null || gpu.failed) return null;
                try
                {
                    return new GradientSurface(gpu, bitmap, mask);
                }
                catch (Exception ex) when (Unavailable(ex))
                {
                    Trace.WriteLine(ex);
                    return null;
                }
            }
        }

        internal sealed class GradientSurface : IDisposable
        {
            private readonly GpuEffects gpu;
            private readonly ID3D11Texture2D source, selection, output, readback;
            private readonly ID3D11ShaderResourceView sourceView, selectionView;
            private readonly ID3D11UnorderedAccessView outputView;
            private readonly ID3D11Buffer constants;

            internal unsafe GradientSurface(GpuEffects gpu, Bitmap bitmap, byte[] mask)
            {
                this.gpu = gpu;
                int w = bitmap.Width, h = bitmap.Height;
                try
                {
                    source = gpu.device.CreateTexture2D(new Texture2DDescription(Format.R32_UInt, w, h, 1, 1, BindFlags.ShaderResource));
                    sourceView = gpu.device.CreateShaderResourceView(source);
                    var input = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        if (input.Stride >= 0)
                            gpu.context.UpdateSubresource(source, 0, null, input.Scan0, input.Stride, 0);
                        else
                        {
                            var pixels = new int[w * h];
                            for (int y = 0; y < h; y++)
                                System.Runtime.InteropServices.Marshal.Copy(input.Scan0 + y * input.Stride, pixels, y * w, w);
                            fixed (int* ptr = pixels)
                                gpu.context.UpdateSubresource(source, 0, null, (IntPtr)ptr, w * sizeof(int), 0);
                        }
                    }
                    finally { bitmap.UnlockBits(input); }

                    if (mask != null)
                    {
                        selection = gpu.device.CreateTexture2D(new Texture2DDescription(Format.R8_UInt, w, h, 1, 1, BindFlags.ShaderResource));
                        selectionView = gpu.device.CreateShaderResourceView(selection);
                        fixed (byte* ptr = mask)
                            gpu.context.UpdateSubresource(selection, 0, null, (IntPtr)ptr, w, 0);
                    }

                    output = gpu.device.CreateTexture2D(new Texture2DDescription(Format.R32_UInt, w, h, 1, 1, BindFlags.UnorderedAccess));
                    outputView = gpu.device.CreateUnorderedAccessView(output);
                    readback = gpu.device.CreateTexture2D(new Texture2DDescription(Format.R32_UInt, w, h, 1, 1,
                        BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
                    constants = gpu.device.CreateBuffer(new BufferDescription(sizeof(GradientParameters), BindFlags.ConstantBuffer,
                        ResourceUsage.Dynamic, CpuAccessFlags.Write));
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            internal unsafe bool TryRender(GradientParameters settings, Bitmap bitmap)
            {
                lock (Gate)
                {
                    if (gpu.failed) return false;
                    var context = gpu.context;
                    try
                    {
                        var parameters = context.Map(constants, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
                        *(GradientParameters*)parameters.DataPointer = settings;
                        context.Unmap(constants, 0);
                        context.CSSetShader(gpu.gradient);
                        context.CSSetConstantBuffer(1, constants);
                        context.CSSetShaderResource(0, sourceView);
                        context.CSSetShaderResource(1, selectionView);
                        context.CSSetUnorderedAccessView(0, outputView);
                        try { context.Dispatch((settings.Width + 15) / 16, (settings.Height + 7) / 8, 1); }
                        finally
                        {
                            context.CSSetUnorderedAccessView(0, null);
                            context.CSSetShaderResource(1, null);
                            context.CSSetShaderResource(0, null);
                            context.CSSetConstantBuffer(1, null);
                        }
                        context.CopyResource(readback, output);
                        var mapped = context.Map(readback, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
                        try
                        {
                            var data = bitmap.LockBits(new Rectangle(0, 0, settings.Width, settings.Height),
                                ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                            try
                            {
                                int size = settings.Width * sizeof(int);
                                if (mapped.RowPitch == size && data.Stride == size)
                                {
                                    long bytes = (long)size * settings.Height;
                                    Buffer.MemoryCopy((void*)mapped.DataPointer, (void*)data.Scan0, bytes, bytes);
                                }
                                else
                                    for (int y = 0; y < settings.Height; y++)
                                        Buffer.MemoryCopy((void*)(mapped.DataPointer + y * mapped.RowPitch),
                                            (void*)(data.Scan0 + y * data.Stride), size, size);
                            }
                            finally { bitmap.UnlockBits(data); }
                        }
                        finally { context.Unmap(readback, 0); }
                        return true;
                    }
                    catch (Exception ex) when (Unavailable(ex))
                    {
                        Trace.WriteLine(ex);
                        return false;
                    }
                }
            }

            public void Dispose()
            {
                constants?.Dispose();
                readback?.Dispose();
                outputView?.Dispose();
                output?.Dispose();
                selectionView?.Dispose();
                selection?.Dispose();
                sourceView?.Dispose();
                source?.Dispose();
            }
        }
    }
}
