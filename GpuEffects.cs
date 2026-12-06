using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using SharpGen.Runtime;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace PaintClone
{
    internal enum BlurKernel { Gaussian, Box, Surface, Motion }

    internal sealed partial class GpuEffects : IDisposable
    {
        private static readonly object Gate = new object();
        private static readonly Lazy<GpuEffects> Hardware = new Lazy<GpuEffects>(Create);
        private bool failed;

        private readonly ID3D11Device device;
        private readonly ID3D11DeviceContext context;
        private readonly ID3D11Buffer parameters;
        private readonly ID3D11ComputeShader box, premultiply, gaussian, unpremultiply, surface, motion;
        private readonly ID3D11ComputeShader resize;

        internal string AdapterName { get; }

        private GpuEffects(ID3D11Device device, ID3D11DeviceContext context)
        {
            this.device = device;
            this.context = context;
            try
            {
                using var dxgi = device.QueryInterface<IDXGIDevice>();
                using var adapter = dxgi.GetAdapter();
                AdapterName = adapter.Description.Description.TrimEnd('\0');
                using var stream = typeof(GpuEffects).Assembly.GetManifestResourceStream("PaintClone.EffectShaders.hlsl");
                using var reader = new StreamReader(stream);
                string source = reader.ReadToEnd();
                box = Compile(source, "Box");
                premultiply = Compile(source, "Premultiply");
                gaussian = Compile(source, "GaussianPass");
                unpremultiply = Compile(source, "Unpremultiply");
                surface = Compile(source, "Surface");
                motion = Compile(source, "Motion");
                gradient = Compile(source, "Gradient");
                resize = Compile(source, "ResizePremultiplied");
                parameters = device.CreateBuffer(new BufferDescription(32 + 101 * 16, BindFlags.ConstantBuffer,
                    ResourceUsage.Dynamic, CpuAccessFlags.Write));
                context.CSSetConstantBuffer(0, parameters);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private ID3D11ComputeShader Compile(string source, string entry)
        {
            return device.CreateComputeShader(Compiler.Compile(source, entry, "EffectShaders.hlsl", "cs_5_0").Span);
        }

        private static GpuEffects Create()
        {
            try
            {
                FeatureLevel[] levels = { FeatureLevel.Level_11_0 };
                // Prefer the high-performance adapter on hybrid graphics systems.
                if (DXGI.CreateDXGIFactory1(out IDXGIFactory6 factory).Success)
                {
                    using (factory)
                    {
                        for (int index = 0; factory.EnumAdapterByGpuPreference(index,
                            GpuPreference.HighPerformance, out IDXGIAdapter1 adapter).Success; index++)
                        {
                            using (adapter)
                            {
                                if ((adapter.Description1.Flags & AdapterFlags.Software) != 0) continue;
                                if (D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.None,
                                    levels, out var selected, out _, out var selectedContext).Success)
                                    return new GpuEffects(selected, selectedContext);
                            }
                        }
                    }
                }
                if (D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.None, levels,
                    out var device, out _, out var context).Success)
                    return new GpuEffects(device, context);
            }
            catch (Exception ex) when (Unavailable(ex))
            {
                Trace.WriteLine(ex);
            }
            return null;
        }

        private static bool Unavailable(Exception ex) =>
            ex is SharpGenException or DllNotFoundException or EntryPointNotFoundException
                or InvalidOperationException or ExternalException;

        internal static int[] TryBlur(int[] pixels, int width, int height, int radius, BlurKernel kernel,
            float threshold = 0, int repetitions = 1, int[] offsets = null)
        {
            // Small images and images above the D3D11 texture limit use the existing CPU routines.
            if (width > 16384 || height > 16384 || pixels.Length < 65536 ||
                (kernel == BlurKernel.Gaussian && radius > 60) ||
                (kernel == BlurKernel.Motion && radius > 100))
                return null;

            lock (Gate)
            {
                Fx.CheckRenderCancellation();
                var gpu = Hardware.Value;
                if (gpu == null || gpu.failed)
                    return null;
                try
                {
                    return gpu.Render(pixels, width, height, radius, kernel, threshold, repetitions, offsets);
                }
                catch (Exception ex) when (Unavailable(ex))
                {
                    Trace.WriteLine(ex);
                    gpu.failed = true;
                    gpu.Dispose();
                    return null;
                }
            }
        }

        private unsafe int[] Render(int[] pixels, int width, int height, int radius, BlurKernel kernel,
            float threshold, int repetitions, int[] offsets)
        {
            var packed = new Texture2DDescription(Format.R32_UInt, width, height, 1, 1,
                BindFlags.ShaderResource | BindFlags.UnorderedAccess);
            using var source = device.CreateTexture2D(packed);
            using var result = device.CreateTexture2D(packed);
            var staging = new Texture2DDescription(Format.R32_UInt, width, height, 1, 1,
                BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read);
            using var readback = device.CreateTexture2D(staging);
            fixed (int* pointer = pixels)
                context.UpdateSubresource(source, 0, null, (IntPtr)pointer, width * sizeof(int), 0);

            int gx = (width + 15) / 16;
            int gy = (height + 7) / 8;
            if (kernel == BlurKernel.Box)
            {
                using var intermediate = device.CreateTexture2D(packed);
                Dispatch(box, source, intermediate, gx, gy, width, height, radius);
                Dispatch(box, intermediate, result, gx, gy, width, height, radius, vertical: 1);
            }
            else if (kernel == BlurKernel.Motion)
            {
                Dispatch(motion, source, result, gx, gy, width, height, radius, offsets: offsets);
            }
            else if (kernel == BlurKernel.Surface)
            {
                // Bound the work in each dispatch so extreme radii do not monopolize the adapter.
                int diameter = 2 * radius + 1;
                int rows = Math.Clamp(100_000_000 / (width * diameter * diameter), 1, 128);
                for (int y = 0; y < height; y += rows)
                {
                    int end = Math.Min(y + rows, height);
                    Dispatch(surface, source, result, gx, (end - y + 7) / 8, width, height, radius,
                        threshold: threshold, startY: y, endY: end);
                }
            }
            else
            {
                var intermediate = new Texture2DDescription(Format.R32G32B32A32_Float, width, height, 1, 1,
                    BindFlags.ShaderResource | BindFlags.UnorderedAccess);
                using var horizontal = device.CreateTexture2D(intermediate);
                using var vertical = device.CreateTexture2D(intermediate);
                for (int repeat = 0; repeat < repetitions; repeat++)
                {
                    Dispatch(premultiply, repeat == 0 ? source : result, vertical, gx, gy, width, height, radius);
                    for (int pass = 0; pass < 3; pass++)
                    {
                        Dispatch(gaussian, vertical, horizontal, (width + 127) / 128, height, width, height, radius);
                        Dispatch(gaussian, horizontal, vertical, (height + 127) / 128, width, width, height, radius, vertical: 1);
                    }
                    Dispatch(unpremultiply, vertical, result, gx, gy, width, height, radius);
                }
            }

            return ReadPixels(result, readback, width, height);
        }

        internal static int[] TryResizePremultiplied(int[] pixels, int sw, int sh, int dw, int dh)
        {
            if ((long)dw * dh < 262144 || Math.Max(Math.Max(sw, sh), Math.Max(dw, dh)) > 16384)
                return null;
            lock (Gate)
            {
                Fx.CheckRenderCancellation();
                var gpu = Hardware.Value;
                if (gpu == null || gpu.failed) return null;
                try { return gpu.ResizePixels(pixels, sw, sh, dw, dh); }
                catch (Exception ex) when (Unavailable(ex))
                {
                    Trace.WriteLine(ex);
                    return null;
                }
            }
        }

        private unsafe int[] ResizePixels(int[] pixels, int sw, int sh, int dw, int dh)
        {
            using var input = device.CreateTexture2D(new Texture2DDescription(Format.R32_UInt, sw, sh, 1, 1,
                BindFlags.ShaderResource));
            using var result = device.CreateTexture2D(new Texture2DDescription(Format.R32_UInt, dw, dh, 1, 1,
                BindFlags.UnorderedAccess));
            using var readback = device.CreateTexture2D(new Texture2DDescription(Format.R32_UInt, dw, dh, 1, 1,
                BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
            fixed (int* pointer = pixels)
                context.UpdateSubresource(input, 0, null, (IntPtr)pointer, sw * sizeof(int), 0);
            Dispatch(resize, input, result, (dw + 15) / 16, (dh + 7) / 8, dw, dh, sw, vertical: sh);
            return ReadPixels(result, readback, dw, dh);
        }

        private int[] ReadPixels(ID3D11Texture2D result, ID3D11Texture2D readback, int width, int height)
        {
            context.CopyResource(readback, result);
            var mapped = context.Map(readback, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                Fx.CheckRenderCancellation();
                var output = new int[checked(width * height)];
                for (int y = 0; y < height; y++)
                    Marshal.Copy(IntPtr.Add(mapped.DataPointer, y * mapped.RowPitch), output, y * width, width);
                return output;
            }
            finally
            {
                context.Unmap(readback, 0);
            }
        }

        private unsafe void Dispatch(ID3D11ComputeShader shader, ID3D11Texture2D input, ID3D11Texture2D output,
            int groupsX, int groupsY, int width, int height, int radius, int vertical = 0,
            float threshold = 0, int startY = 0, int endY = 0, int[] offsets = null)
        {
            Fx.CheckRenderCancellation();
            var mapped = context.Map(parameters, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
            var data = (int*)mapped.DataPointer;
            data[0] = width;
            data[1] = height;
            data[2] = radius;
            data[3] = vertical;
            ((float*)data)[4] = threshold;
            data[5] = startY;
            data[6] = endY;
            data[7] = 0;
            if (offsets != null)
            {
                for (int i = 0; i < offsets.Length / 2; i++)
                {
                    int slot = 8 + i * 4;
                    data[slot] = offsets[i * 2];
                    data[slot + 1] = offsets[i * 2 + 1];
                }
            }
            context.Unmap(parameters, 0);

            using var srv = device.CreateShaderResourceView(input);
            using var uav = device.CreateUnorderedAccessView(output);
            context.CSSetShader(shader);
            context.CSSetShaderResource(0, srv);
            context.CSSetUnorderedAccessView(0, uav);
            context.Dispatch(groupsX, groupsY, 1);
            context.CSSetUnorderedAccessView(0, null);
            context.CSSetShaderResource(0, null);
        }

        public void Dispose()
        {
            context.ClearState();
            parameters?.Dispose();
            resize?.Dispose();
            gradient?.Dispose();
            motion?.Dispose();
            surface?.Dispose();
            unpremultiply?.Dispose();
            gaussian?.Dispose();
            premultiply?.Dispose();
            box?.Dispose();
            context.Dispose();
            device.Dispose();
        }
    }
}


