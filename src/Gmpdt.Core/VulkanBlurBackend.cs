// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using static PaintClone.VulkanBlurNative;

namespace PaintClone;

internal enum VulkanBlurRoute { Skipped, Unavailable, Failed, Hardware, SoftwareVulkan }
internal readonly record struct VulkanBlurReport(VulkanBlurRoute Route, string Detail);

/// <summary>
/// Optional renderer-independent Vulkan compute. Each success owns a fresh result; null
/// allows the existing CPU effect to run. Cancellation never returns a partial frame.
/// </summary>
internal sealed unsafe class VulkanBlurBackend : IDisposable
{
    internal static VulkanBlurBackend Shared { get; } = new VulkanBlurBackend();
    private const uint ComputeStage = 0x20, StorageBuffer = 7;
    private const uint TransferSource = 1, TransferDestination = 2, StorageUsage = 0x20;
    private const uint ShaderReadAccess = 0x20, ShaderWriteAccess = 0x40,
        TransferReadAccess = 0x800, TransferWriteAccess = 0x1000, HostReadAccess = 0x2000;
    private const uint ComputePipeline = 0x800, TransferPipeline = 0x1000, HostPipeline = 0x4000;
    private const int MaxWords = 16 * 1024 * 1024; // cap combined staging and working buffers, including pass scratch
    private const int MaxRadius = 100, MaxImagesDimension = 16384;
    // A submission is bounded by approximate taps and the Vulkan 1.0 minimum group count.
    private const int MaxWorkSamples = 12_000_000, DispatchLanes = 64, MaxDispatchPixels = 262144;
    private readonly bool allowSoftware;
    private readonly object gate = new object();
    private bool attempted, disposed;
    private string unavailable = string.Empty, adapter = string.Empty;
    private bool software;
    private nint instance, device, queue, descriptorLayout, pipelineLayout, pipeline;
    private uint queueFamily, memoryTypeCount;
    private long submittedCommandCount;
    internal long SubmittedCommandCount => Interlocked.Read(ref submittedCommandCount);
    private readonly uint[] memoryFlags = new uint[32];

    internal VulkanBlurBackend(bool allowSoftware = false) => this.allowSoftware = allowSoftware;

    internal int[] TryBlur(int[] pixels, int width, int height, int stride, int radius, BlurKernel kernel,
        out VulkanBlurReport report, int threshold = 0, int[] offsets = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        report = new VulkanBlurReport(VulkanBlurRoute.Skipped, "Unsupported kernel or raster geometry.");
        if (pixels == null || width < 1 || width > MaxImagesDimension || height < 1 ||
            height > MaxImagesDimension || stride < width || (long)stride * height > pixels.Length ||
            radius is < 1 or > MaxRadius || (kernel != BlurKernel.Box && kernel != BlurKernel.Surface && kernel != BlurKernel.Motion) ||
            (kernel == BlurKernel.Surface && (threshold is < 0 or > 255)))
            return null;

        int copies = kernel == BlurKernel.Box ? 3 : 2;
        int offsetWords = kernel == BlurKernel.Motion ? 2 * (radius + 1) : 0;
        if ((long)(copies + 1) * stride * height + 2 * offsetWords > MaxWords)
        {
            report = new VulkanBlurReport(VulkanBlurRoute.Skipped, "Raster exceeds the bounded Vulkan working set.");
            return null;
        }
        if (offsetWords > 0)
        {
            if (offsets == null || offsets.Length != offsetWords) return null;
            // Native arguments are a stable snapshot; signed addition in the shader cannot overflow.
            offsets = (int[])offsets.Clone();
            foreach (int offset in offsets)
                if (offset < -MaxImagesDimension || offset > MaxImagesDimension) return null;
        }

        while (!Monitor.TryEnter(gate, 20))
            cancellationToken.ThrowIfCancellationRequested();
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (disposed) return null;
            if (!attempted)
            {
                attempted = true;
                try { Initialize(); }
                catch (Exception ex) when (OptionalFailure(ex))
                {
                    unavailable = FailureDetail(ex);
                    ReleaseNative();
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (pipeline == 0)
            {
                report = new VulkanBlurReport(VulkanBlurRoute.Unavailable, unavailable);
                return null;
            }
            try
            {
                var rendered = Run(pixels, width, height, stride, radius, kernel, threshold, offsets, cancellationToken);
                report = new VulkanBlurReport(software ? VulkanBlurRoute.SoftwareVulkan : VulkanBlurRoute.Hardware, adapter);
                return rendered;
            }
            catch (Exception ex) when (OptionalFailure(ex))
            {
                report = new VulkanBlurReport(VulkanBlurRoute.Failed, FailureDetail(ex));
                // Out-of-memory can be specific to this canvas. Only retire a lost logical device.
                if (ex is VulkanFailure { Result: -4 })
                {
                    unavailable = report.Detail;
                    ReleaseNative();
                }
                cancellationToken.ThrowIfCancellationRequested();
                return null;
            }
        }
        finally { Monitor.Exit(gate); }
    }

    private static bool OptionalFailure(Exception ex) =>
        ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or VulkanFailure;
    private static string FailureDetail(Exception ex) => ex is VulkanFailure ? ex.Message : "Vulkan 1.0 loader unavailable.";

    private sealed class VulkanFailure : Exception
    {
        internal int Result { get; }
        internal VulkanFailure(string operation, int result) : base(result == 0 ? operation : operation + " (Vulkan status " + result + ").") => Result = result;
    }
    private static void Check(int result, string operation)
    {
        if (result != 0) throw new VulkanFailure(operation, result);
    }

    private sealed record Candidate(nint Physical, uint Family, string Name, uint Kind, int Rank);
    private void Initialize()
    {
        if (!Environment.Is64BitProcess || (!OperatingSystem.IsLinux() && !OperatingSystem.IsWindows()))
            throw new VulkanFailure("Vulkan compute is optional on 64-bit Windows and Linux only.", 0);
        var application = new Application { Type = Structure.Application, ApiVersion = 1u << 22 };
        var create = new Instance { Type = Structure.Instance, Application = &application };
        nint created = 0;
        Check(vkCreateInstance(&create, 0, &created), "Create compute instance");
        instance = created;
        uint count = 0;
        Check(vkEnumeratePhysicalDevices(instance, &count, null), "Count compute adapters");
        if (count is 0 or > 128) throw new VulkanFailure("No supported Vulkan adapter enumeration.", 0);
        nint* adapters = stackalloc nint[(int)count];
        Check(vkEnumeratePhysicalDevices(instance, &count, adapters), "Enumerate compute adapters");

        var candidates = new List<Candidate>();
        // Exact, invariant Vulkan 1.0 leading fields: deviceType and fixed 256-byte deviceName.
        // Aligned room for the complete VkPhysicalDeviceProperties (824 bytes on this ABI).
        ulong* properties = stackalloc ulong[128];
        for (int i = 0; i < count; i++)
        {
            vkGetPhysicalDeviceProperties(adapters[i], properties);
            uint kind = ((uint*)properties)[4];
            // A virtual adapter is not proof of physical GPU execution.
            int rank = kind switch { 2 => 0, 1 => 1, 4 when allowSoftware => 2, _ => -1 };
            if (rank < 0) continue;
            if (TryComputeQueue(adapters[i], out uint family))
            {
                var name = Marshal.PtrToStringUTF8((nint)((byte*)properties + 20)) ?? "Vulkan adapter";
                candidates.Add(new Candidate(adapters[i], family, name, kind, rank));
            }
        }
        candidates.Sort((a, b) => a.Rank.CompareTo(b.Rank));
        if (candidates.Count == 0) throw new VulkanFailure("No eligible Vulkan compute device.", 0);
        VulkanFailure last = null;
        foreach (Candidate candidate in candidates)
        {
            try { SetupDevice(candidate); return; }
            catch (VulkanFailure ex) { last = ex; ReleaseDevice(); }
        }
        throw last;
    }

    private static bool TryComputeQueue(nint physical, out uint family)
    {
        family = 0;
        uint count = 0;
        vkGetPhysicalDeviceQueueFamilyProperties(physical, &count, null);
        if (count is 0 or > 256) return false;
        QueueFamily* families = stackalloc QueueFamily[(int)count];
        vkGetPhysicalDeviceQueueFamilyProperties(physical, &count, families);
        int selected = -1;
        for (int i = 0; i < count; i++)
        {
            // Prefer dedicated compute; otherwise graphics+compute works too.
            if (families[i].Count == 0 || (families[i].Flags & 2) == 0) continue;
            if ((families[i].Flags & 1) == 0) { family = (uint)i; return true; }
            if (selected == -1) selected = i;
        }
        if (selected >= 0) family = (uint)selected;
        return selected >= 0;
    }

    private void SetupDevice(Candidate candidate)
    {
        // Memory type records are (propertyFlags, heapIndex); no need to interpret heap tails.
        // 1024 bytes covers the complete Vulkan 1.0 memory-properties struct (520 on this ABI).
        ulong* properties = stackalloc ulong[128];
        vkGetPhysicalDeviceMemoryProperties(candidate.Physical, properties);
        uint* words = (uint*)properties;
        memoryTypeCount = words[0];
        if (memoryTypeCount is 0 or > 32) throw new VulkanFailure("Invalid Vulkan memory type enumeration.", 0);
        bool coherent = false;
        for (int i = 0; i < memoryTypeCount; i++)
        {
            memoryFlags[i] = words[1 + i * 2];
            coherent |= IsHostCoherent(memoryFlags[i]);
        }
        if (!coherent) throw new VulkanFailure("Adapter has no coherent host-visible buffers.", 0);
        float priority = 1;
        queueFamily = candidate.Family;
        var queues = new DeviceQueue { Type = Structure.DeviceQueue, Family = queueFamily, Count = 1, Priorities = &priority };
        var settings = new Device { Type = Structure.Device, QueueCount = 1, Queues = &queues };
        nint created;
        Check(vkCreateDevice(candidate.Physical, &settings, 0, &created), "Create compute device");
        device = created;
        vkGetDeviceQueue(device, queueFamily, 0, &created);
        queue = created;

        var binding = new DescriptorBinding { Type = StorageBuffer, Count = 1, Stage = ComputeStage };
        var descriptor = new DescriptorLayout { Type = Structure.DescriptorLayout, BindingCount = 1, Bindings = &binding };
        Check(vkCreateDescriptorSetLayout(device, &descriptor, 0, &created), "Create compute descriptor layout");
        descriptorLayout = created;
        var push = new PushRange { Stage = ComputeStage, Size = (uint)sizeof(Parameters) };
        var layout = new PipelineLayout { Type = Structure.PipelineLayout, SetCount = 1, Sets = &created, RangeCount = 1, Ranges = &push };
        nint newLayout;
        Check(vkCreatePipelineLayout(device, &layout, 0, &newLayout), "Create compute pipeline layout");
        pipelineLayout = newLayout;
        var spirv = PackedBlurSpirv.Decode();
        nint module;
        fixed (byte* code = spirv)
        {
            var shader = new Shader { Type = Structure.Shader, Size = (nuint)spirv.Length, Code = code };
            Check(vkCreateShaderModule(device, &shader, 0, &module), "Create packed blur shader");
        }
        try
        {
            byte* entry = stackalloc byte[] { (byte)'m', (byte)'a', (byte)'i', (byte)'n', 0 };
            var compute = new Compute
            {
                Type = Structure.Compute, Layout = pipelineLayout, BaseIndex = -1,
                Stage = new ShaderStage { Type = Structure.ShaderStage, Stage = ComputeStage, Module = module, Name = entry }
            };
            created = 0;
            int result = vkCreateComputePipelines(device, 0, 1, &compute, 0, &created);
            pipeline = created;
            Check(result, "Create packed blur pipeline");
        }
        finally { vkDestroyShaderModule(device, module, 0); }
        adapter = candidate.Name;
        software = candidate.Kind == 4;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Parameters
    {
        public int Width, Height, Stride, Radius, Mode, Limit, Source, Destination, Offset, First, Count;
    }

    private static bool IsHostCoherent(uint flags) => (flags & 6) == 6;

    private nint Allocate(MemoryRequirements requiresMemory, bool host)
    {
        int last = -2;
        // Device work lives in VRAM on a dedicated adapter. Staging prefers cached host
        // memory for readback. Both choices also support unified-memory adapters.
        uint preferred = host ? 8u : 1u;
        for (int preference = 1; preference >= 0; preference--)
        {
            for (int i = 0; i < memoryTypeCount; i++)
            {
                uint flags = memoryFlags[i];
                if ((host && !IsHostCoherent(flags)) || ((flags & preferred) != 0) != (preference != 0) ||
                    (requiresMemory.TypeBits & (1u << i)) == 0) continue;
                var allocate = new Memory { Type = Structure.Memory, Size = requiresMemory.Size, MemoryType = (uint)i };
                nint memory;
                last = vkAllocateMemory(device, &allocate, 0, &memory);
                if (last == 0) return memory;
                if (last == -4) break;
            }
            if (last == -4) break;
        }
        throw new VulkanFailure(host ? "Allocate coherent staging storage" : "Allocate packed blur working storage", last);
    }

    private int[] Run(int[] pixels, int width, int height, int stride, int radius, BlurKernel kernel, int threshold,
        int[] offsets, CancellationToken cancellation)
    {
        int rows = stride * height, output = kernel == BlurKernel.Box ? 2 * rows : rows, extra = offsets?.Length ?? 0;
        int stagingWords = rows + extra;
        ulong bytes = Bytes(output + rows + extra), stagingBytes = Bytes(stagingWords);
        nint buffer = 0, memory = 0, staging = 0, stagingMemory = 0, descriptorPool = 0, commandPool = 0, fence = 0;
        void* mapped = null;
        try
        {
            CreateBuffer(bytes, StorageUsage | TransferSource | TransferDestination, false, &buffer, &memory);
            CreateBuffer(stagingBytes, TransferSource | TransferDestination, true, &staging, &stagingMemory);
            Check(vkMapMemory(device, stagingMemory, 0, stagingBytes, 0, &mapped), "Map packed blur staging storage");

            var storage = new Span<int>(mapped, stagingWords);
            pixels.AsSpan(0, rows).CopyTo(storage);
            if (extra != 0) offsets.AsSpan().CopyTo(storage.Slice(rows));

            var size = new DescriptorPoolSize { Type = StorageBuffer, Count = 1 };
            var descriptorInfo = new DescriptorPool { Type = Structure.DescriptorPool, MaxSets = 1, SizeCount = 1, Sizes = &size };
            Check(vkCreateDescriptorPool(device, &descriptorInfo, 0, &descriptorPool), "Create packed blur descriptor pool");
            nint layout = descriptorLayout, set;
            var allocateSet = new DescriptorAllocate { Type = Structure.DescriptorAllocate, Pool = descriptorPool, Count = 1, Layouts = &layout };
            Check(vkAllocateDescriptorSets(device, &allocateSet, &set), "Allocate packed blur descriptor");
            var descriptorBuffer = new DescriptorBuffer { Buffer = buffer, Range = bytes };
            var writeSet = new DescriptorWrite { Type = Structure.DescriptorWrite, Set = set, Count = 1, DescriptorType = StorageBuffer, Buffer = &descriptorBuffer };
            vkUpdateDescriptorSets(device, 1, &writeSet, 0, 0);

            var poolInfo = new CommandPool { Type = Structure.CommandPool, Family = queueFamily, Flags = 1 };
            Check(vkCreateCommandPool(device, &poolInfo, 0, &commandPool), "Create packed blur command pool");
            nint commands;
            var allocate = new CommandAllocate { Type = Structure.CommandAllocate, Pool = commandPool, Count = 1 };
            Check(vkAllocateCommandBuffers(device, &allocate, &commands), "Allocate packed blur command buffer");

            var fenceInfo = new Fence { Type = Structure.Fence };
            Check(vkCreateFence(device, &fenceInfo, 0, &fence), "Create packed blur fence");
            Begin(commands, commandPool, cancellation);
            BufferCopy* upload = stackalloc BufferCopy[2];
            upload[0] = new BufferCopy { Size = Bytes(rows) };
            if (extra != 0) upload[1] = new BufferCopy { Source = Bytes(rows), Destination = Bytes(output + rows), Size = Bytes(extra) };
            vkCmdCopyBuffer(commands, staging, buffer, extra == 0 ? 1u : 2u, upload);
            if (width != stride)
            {
                // For padded rasters initialize the destination's untouched words too.
                // No uninitialized device memory is ever copied back to the host.
                var padding = new BufferCopy { Destination = Bytes(output), Size = Bytes(rows) };
                vkCmdCopyBuffer(commands, staging, buffer, 1, &padding);
            }
            Barrier(commands, buffer, TransferPipeline, TransferWriteAccess, ComputePipeline, ShaderReadAccess);
            SubmitAndDrain(commands, fence, cancellation, compute: false);

            var p = new Parameters { Width = width, Height = height, Stride = stride, Radius = radius,
                Limit = threshold * 1000, Destination = rows };
            if (kernel == BlurKernel.Box)
            {
                Pass(p, commands, commandPool, set, buffer, fence, 2 * radius + 1, cancellation);
                p.Mode = 1;
                p.Source = rows;
                p.Destination = output;
                Pass(p, commands, commandPool, set, buffer, fence, 2 * radius + 1, cancellation);
            }
            else
            {
                p.Mode = kernel == BlurKernel.Surface ? 2 : 3;
                p.Offset = output + rows;
                int diameter = 2 * radius + 1;
                Pass(p, commands, commandPool, set, buffer, fence, kernel == BlurKernel.Surface ? diameter * diameter : radius + 1, cancellation);
            }
            Begin(commands, commandPool, cancellation);
            var download = new BufferCopy { Source = Bytes(output), Size = Bytes(rows) };
            vkCmdCopyBuffer(commands, buffer, staging, 1, &download);
            Barrier(commands, staging, TransferPipeline, TransferWriteAccess, HostPipeline, HostReadAccess);
            SubmitAndDrain(commands, fence, cancellation, compute: false);
            // The returned buffer retains the caller's padding and trailing words; shader never touches them.
            var result = new int[pixels.Length];
            if (width == stride)
            {
                storage.Slice(0, rows).CopyTo(result);
                pixels.AsSpan(rows).CopyTo(result.AsSpan(rows));
            }
            else
            {
                pixels.AsSpan().CopyTo(result);
                for (int y = 0; y < height; y++)
                    storage.Slice(y * stride, width).CopyTo(result.AsSpan(y * stride, width));
            }
            cancellation.ThrowIfCancellationRequested();
            return result;
        }
        finally
        {
            if (commandPool != 0) vkDestroyCommandPool(device, commandPool, 0);
            if (descriptorPool != 0) vkDestroyDescriptorPool(device, descriptorPool, 0);
            if (fence != 0) vkDestroyFence(device, fence, 0);
            if (mapped != null) vkUnmapMemory(device, stagingMemory);
            if (staging != 0) vkDestroyBuffer(device, staging, 0);
            if (stagingMemory != 0) vkFreeMemory(device, stagingMemory, 0);
            if (buffer != 0) vkDestroyBuffer(device, buffer, 0);
            if (memory != 0) vkFreeMemory(device, memory, 0);
        }
    }

    private static ulong Bytes(int words) => (ulong)words * sizeof(int);

    private void CreateBuffer(ulong bytes, uint usage, bool host, nint* buffer, nint* memory)
    {
        var info = new VulkanBlurNative.Buffer { Type = Structure.Buffer, Size = bytes, Usage = usage };
        Check(vkCreateBuffer(device, &info, 0, buffer), "Create packed blur buffer");
        MemoryRequirements requires;
        vkGetBufferMemoryRequirements(device, *buffer, &requires);
        *memory = Allocate(requires, host);
        Check(vkBindBufferMemory(device, *buffer, *memory, 0), "Bind packed blur buffer");
    }

    private void Pass(Parameters p, nint commands, nint pool, nint set, nint buffer, nint fence, int taps, CancellationToken cancellation)
    {
        int size = p.Width * p.Height, block = Math.Min(MaxDispatchPixels, MaxWorkSamples / taps);
        for (int first = 0; first < size; first += block)
        {
            Begin(commands, pool, cancellation);
            p.First = first;
            p.Count = Math.Min(block, size - first);
            vkCmdBindPipeline(commands, 1, pipeline);
            vkCmdBindDescriptorSets(commands, 1, pipelineLayout, 0, 1, &set, 0, 0);
            vkCmdPushConstants(commands, pipelineLayout, ComputeStage, 0, (uint)sizeof(Parameters), &p);
            vkCmdDispatch(commands, (uint)((p.Count + DispatchLanes - 1) / DispatchLanes), 1, 1);
            // The later vertical pass and final readback see this chunk's shader writes.
            Barrier(commands, buffer, ComputePipeline, ShaderWriteAccess,
                ComputePipeline | TransferPipeline, ShaderReadAccess | TransferReadAccess);
            SubmitAndDrain(commands, fence, cancellation, compute: true);
        }
    }

    private void Begin(nint commands, nint pool, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        Check(vkResetCommandPool(device, pool, 0), "Reset packed blur commands");
        var begin = new CommandBegin { Type = Structure.CommandBegin, Flags = 1 };
        Check(vkBeginCommandBuffer(commands, &begin), "Begin packed blur commands");
    }

    private static void Barrier(nint commands, nint buffer, uint srcStage, uint srcAccess, uint dstStage, uint dstAccess)
    {
        var barrier = new BufferBarrier { Type = Structure.BufferBarrier, SrcAccess = srcAccess,
            DstAccess = dstAccess, SrcFamily = uint.MaxValue, DstFamily = uint.MaxValue,
            Buffer = buffer, Size = ulong.MaxValue };
        vkCmdPipelineBarrier(commands, srcStage, dstStage, 0, 0, 0, 1, &barrier, 0, 0);
    }

    private void SubmitAndDrain(nint commands, nint fence, CancellationToken cancellation, bool compute)
    {
        Check(vkEndCommandBuffer(commands), "Finish packed blur commands");
        cancellation.ThrowIfCancellationRequested();
        Check(vkResetFences(device, 1, &fence), "Reset packed blur fence");
        var submit = new Submit { Type = Structure.Submit, CommandCount = 1, Commands = &commands };
        Check(vkQueueSubmit(queue, 1, &submit, fence), "Submit packed blur commands");
        if (compute) Interlocked.Increment(ref submittedCommandCount);
        // Observe cancellation between short driver waits; always drain an already-accepted
        // native submission before unmapping/freeing its resources. A hung driver may still
        // delay cancellation until GPU reset; there is no unsafe in-flight resource free.
        bool canceled = cancellation.IsCancellationRequested;
        int status;
        while ((status = vkWaitForFences(device, 1, &fence, 1, 5_000_000)) == 2) // VK_TIMEOUT (5 ms)
            canceled |= cancellation.IsCancellationRequested;
        // If a driver fails for any reason other than device lost, drain before cleanup.
        if (status != 0 && status != -4)
        {
            int drain;
            while ((drain = vkQueueWaitIdle(queue)) != 0 && drain != -4)
                Thread.Sleep(5);
            if (drain == -4) status = drain;
        }
        Check(status, "Complete packed blur commands");
        if (canceled) throw new OperationCanceledException(cancellation);
        cancellation.ThrowIfCancellationRequested();
    }

    private void ReleaseDevice()
    {
        if (device == 0) return;
        if (pipeline != 0) vkDestroyPipeline(device, pipeline, 0);
        if (pipelineLayout != 0) vkDestroyPipelineLayout(device, pipelineLayout, 0);
        if (descriptorLayout != 0) vkDestroyDescriptorSetLayout(device, descriptorLayout, 0);
        vkDestroyDevice(device, 0);
        device = queue = pipeline = pipelineLayout = descriptorLayout = 0;
    }
    private void ReleaseNative()
    {
        ReleaseDevice();
        if (instance != 0) vkDestroyInstance(instance, 0);
        instance = 0;
    }
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            ReleaseNative();
        }
    }
}
