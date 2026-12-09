// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Runtime.InteropServices;

namespace PaintClone;

// Deliberately limited to the Vulkan 1.0 64-bit ABI and compute-only entry points.
// All pointer parameters owned by the caller are synchronous Vulkan inputs/outputs.
internal static unsafe class VulkanBlurNative
{
    // Use per-OS native search, never the working directory or executable-supplied paths.
    private const string Win = "vulkan-1.dll", Linux = "libvulkan.so.1";
    private const DllImportSearchPath SafeWinSearch = DllImportSearchPath.System32;
    private const DllImportSearchPath SafeLinuxSearch = DllImportSearchPath.SafeDirectories;
    private static bool Windows => OperatingSystem.IsWindows();

    internal enum Structure : uint
    {
        Application=0, Instance=1, DeviceQueue=2, Device=3, Submit=4, Memory=5, Fence=8, Buffer=12,
        Shader=16, ShaderStage=18, Compute=29, PipelineLayout=30, DescriptorLayout=32,
        DescriptorPool=33, DescriptorAllocate=34, DescriptorWrite=35, CommandPool=39,
        CommandAllocate=40, CommandBegin=42, BufferBarrier=44
    }

    [StructLayout(LayoutKind.Sequential)] internal struct Application { public Structure Type; public nint Next, Name; public uint AppVersion; public nint Engine; public uint EngineVersion, ApiVersion; }
    [StructLayout(LayoutKind.Sequential)] internal struct Instance { public Structure Type; public nint Next; public uint Flags; public Application* Application; public uint LayerCount; public nint Layers; public uint ExtensionCount; public nint Extensions; }
    [StructLayout(LayoutKind.Sequential)] internal struct DeviceQueue { public Structure Type; public nint Next; public uint Flags, Family, Count; public float* Priorities; }
    [StructLayout(LayoutKind.Sequential)] internal struct Device { public Structure Type; public nint Next; public uint Flags, QueueCount; public DeviceQueue* Queues; public uint LayerCount; public nint Layers; public uint ExtensionCount; public nint Extensions, Features; }
    [StructLayout(LayoutKind.Sequential)] internal struct QueueFamily { public uint Flags, Count, TimestampBits, Width, Height, Depth; }
    [StructLayout(LayoutKind.Sequential)] internal struct Buffer { public Structure Type; public nint Next; public uint Flags; public ulong Size; public uint Usage, SharingMode, FamilyCount; public nint Families; }
    [StructLayout(LayoutKind.Sequential)] internal struct MemoryRequirements { public ulong Size, Alignment; public uint TypeBits; }
    [StructLayout(LayoutKind.Sequential)] internal struct Memory { public Structure Type; public nint Next; public ulong Size; public uint MemoryType; }
    [StructLayout(LayoutKind.Sequential)] internal struct Shader { public Structure Type; public nint Next; public uint Flags; public nuint Size; public byte* Code; }
    [StructLayout(LayoutKind.Sequential)] internal struct ShaderStage { public Structure Type; public nint Next; public uint Flags, Stage; public nint Module; public byte* Name; public nint Specialization; }
    [StructLayout(LayoutKind.Sequential)] internal struct Compute { public Structure Type; public nint Next; public uint Flags; public ShaderStage Stage; public nint Layout, BasePipeline; public int BaseIndex; }
    [StructLayout(LayoutKind.Sequential)] internal struct PushRange { public uint Stage, Offset, Size; }
    [StructLayout(LayoutKind.Sequential)] internal struct PipelineLayout { public Structure Type; public nint Next; public uint Flags, SetCount; public nint* Sets; public uint RangeCount; public PushRange* Ranges; }
    [StructLayout(LayoutKind.Sequential)] internal struct DescriptorBinding { public uint Binding, Type, Count, Stage; public nint Samplers; }
    [StructLayout(LayoutKind.Sequential)] internal struct DescriptorLayout { public Structure Type; public nint Next; public uint Flags, BindingCount; public DescriptorBinding* Bindings; }
    [StructLayout(LayoutKind.Sequential)] internal struct DescriptorPoolSize { public uint Type, Count; }
    [StructLayout(LayoutKind.Sequential)] internal struct DescriptorPool { public Structure Type; public nint Next; public uint Flags, MaxSets, SizeCount; public DescriptorPoolSize* Sizes; }
    [StructLayout(LayoutKind.Sequential)] internal struct DescriptorAllocate { public Structure Type; public nint Next, Pool; public uint Count; public nint* Layouts; }
    [StructLayout(LayoutKind.Sequential)] internal struct DescriptorBuffer { public nint Buffer; public ulong Offset, Range; }
    [StructLayout(LayoutKind.Sequential)] internal struct DescriptorWrite { public Structure Type; public nint Next, Set; public uint Binding, Element, Count, DescriptorType; public nint Image; public DescriptorBuffer* Buffer; public nint View; }
    [StructLayout(LayoutKind.Sequential)] internal struct CommandPool { public Structure Type; public nint Next; public uint Flags, Family; }
    [StructLayout(LayoutKind.Sequential)] internal struct CommandAllocate { public Structure Type; public nint Next, Pool; public uint Level, Count; }
    [StructLayout(LayoutKind.Sequential)] internal struct CommandBegin { public Structure Type; public nint Next; public uint Flags; public nint Inheritance; }
    [StructLayout(LayoutKind.Sequential)] internal struct BufferBarrier { public Structure Type; public nint Next; public uint SrcAccess, DstAccess, SrcFamily, DstFamily; public nint Buffer; public ulong Offset, Size; }
    [StructLayout(LayoutKind.Sequential)] internal struct Fence { public Structure Type; public nint Next; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] internal struct BufferCopy { public ulong Source, Destination, Size; }
    [StructLayout(LayoutKind.Sequential)] internal struct Submit { public Structure Type; public nint Next; public uint WaitCount; public nint WaitSemaphores, WaitStages; public uint CommandCount; public nint* Commands; public uint SignalCount; public nint Signals; }

    internal static int vkCreateInstance(Instance* create, nint allocator, nint* instance) => Windows ? vkCreateInstanceWin(create, allocator, instance) : vkCreateInstanceLinux(create, allocator, instance);
    [DllImport(Win, EntryPoint = "vkCreateInstance", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkCreateInstanceWin(Instance* create, nint allocator, nint* instance);
    [DllImport(Linux, EntryPoint = "vkCreateInstance", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkCreateInstanceLinux(Instance* create, nint allocator, nint* instance);

    internal static void vkDestroyInstance(nint instance, nint allocator) { if (Windows) vkDestroyInstanceWin(instance, allocator); else vkDestroyInstanceLinux(instance, allocator); }
    [DllImport(Win, EntryPoint = "vkDestroyInstance", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkDestroyInstanceWin(nint instance, nint allocator);
    [DllImport(Linux, EntryPoint = "vkDestroyInstance", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkDestroyInstanceLinux(nint instance, nint allocator);

    internal static int vkEnumeratePhysicalDevices(nint instance, uint* count, nint* devices) => Windows ? vkEnumeratePhysicalDevicesWin(instance, count, devices) : vkEnumeratePhysicalDevicesLinux(instance, count, devices);
    [DllImport(Win, EntryPoint = "vkEnumeratePhysicalDevices", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkEnumeratePhysicalDevicesWin(nint instance, uint* count, nint* devices);
    [DllImport(Linux, EntryPoint = "vkEnumeratePhysicalDevices", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkEnumeratePhysicalDevicesLinux(nint instance, uint* count, nint* devices);

    internal static void vkGetPhysicalDeviceProperties(nint physical, void* properties) { if (Windows) vkGetPhysicalDevicePropertiesWin(physical, properties); else vkGetPhysicalDevicePropertiesLinux(physical, properties); }
    [DllImport(Win, EntryPoint = "vkGetPhysicalDeviceProperties", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkGetPhysicalDevicePropertiesWin(nint physical, void* properties);
    [DllImport(Linux, EntryPoint = "vkGetPhysicalDeviceProperties", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkGetPhysicalDevicePropertiesLinux(nint physical, void* properties);

    internal static void vkGetPhysicalDeviceQueueFamilyProperties(nint physical, uint* count, QueueFamily* families) { if (Windows) vkGetPhysicalDeviceQueueFamilyPropertiesWin(physical, count, families); else vkGetPhysicalDeviceQueueFamilyPropertiesLinux(physical, count, families); }
    [DllImport(Win, EntryPoint = "vkGetPhysicalDeviceQueueFamilyProperties", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkGetPhysicalDeviceQueueFamilyPropertiesWin(nint physical, uint* count, QueueFamily* families);
    [DllImport(Linux, EntryPoint = "vkGetPhysicalDeviceQueueFamilyProperties", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkGetPhysicalDeviceQueueFamilyPropertiesLinux(nint physical, uint* count, QueueFamily* families);

    internal static void vkGetPhysicalDeviceMemoryProperties(nint physical, void* properties) { if (Windows) vkGetPhysicalDeviceMemoryPropertiesWin(physical, properties); else vkGetPhysicalDeviceMemoryPropertiesLinux(physical, properties); }
    [DllImport(Win, EntryPoint = "vkGetPhysicalDeviceMemoryProperties", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkGetPhysicalDeviceMemoryPropertiesWin(nint physical, void* properties);
    [DllImport(Linux, EntryPoint = "vkGetPhysicalDeviceMemoryProperties", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkGetPhysicalDeviceMemoryPropertiesLinux(nint physical, void* properties);

    internal static int vkCreateDevice(nint physical, Device* create, nint allocator, nint* device) => Windows ? vkCreateDeviceWin(physical, create, allocator, device) : vkCreateDeviceLinux(physical, create, allocator, device);
    [DllImport(Win, EntryPoint = "vkCreateDevice", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkCreateDeviceWin(nint physical, Device* create, nint allocator, nint* device);
    [DllImport(Linux, EntryPoint = "vkCreateDevice", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkCreateDeviceLinux(nint physical, Device* create, nint allocator, nint* device);

    internal static void vkDestroyDevice(nint device, nint allocator) { if (Windows) vkDestroyDeviceWin(device, allocator); else vkDestroyDeviceLinux(device, allocator); }
    [DllImport(Win, EntryPoint = "vkDestroyDevice", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkDestroyDeviceWin(nint device, nint allocator);
    [DllImport(Linux, EntryPoint = "vkDestroyDevice", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkDestroyDeviceLinux(nint device, nint allocator);

    internal static void vkGetDeviceQueue(nint device, uint family, uint index, nint* queue) { if (Windows) vkGetDeviceQueueWin(device, family, index, queue); else vkGetDeviceQueueLinux(device, family, index, queue); }
    [DllImport(Win, EntryPoint = "vkGetDeviceQueue", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkGetDeviceQueueWin(nint device, uint family, uint index, nint* queue);
    [DllImport(Linux, EntryPoint = "vkGetDeviceQueue", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkGetDeviceQueueLinux(nint device, uint family, uint index, nint* queue);

    internal static int vkCreateBuffer(nint device, Buffer* create, nint allocator, nint* buffer) => Windows ? vkCreateBufferWin(device, create, allocator, buffer) : vkCreateBufferLinux(device, create, allocator, buffer);
    [DllImport(Win, EntryPoint = "vkCreateBuffer", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkCreateBufferWin(nint device, Buffer* create, nint allocator, nint* buffer);
    [DllImport(Linux, EntryPoint = "vkCreateBuffer", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkCreateBufferLinux(nint device, Buffer* create, nint allocator, nint* buffer);

    internal static void vkDestroyBuffer(nint device, nint buffer, nint allocator) { if (Windows) vkDestroyBufferWin(device, buffer, allocator); else vkDestroyBufferLinux(device, buffer, allocator); }
    [DllImport(Win, EntryPoint = "vkDestroyBuffer", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkDestroyBufferWin(nint device, nint buffer, nint allocator);
    [DllImport(Linux, EntryPoint = "vkDestroyBuffer", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkDestroyBufferLinux(nint device, nint buffer, nint allocator);

    internal static void vkGetBufferMemoryRequirements(nint device, nint buffer, MemoryRequirements* requirements) { if (Windows) vkGetBufferMemoryRequirementsWin(device, buffer, requirements); else vkGetBufferMemoryRequirementsLinux(device, buffer, requirements); }
    [DllImport(Win, EntryPoint = "vkGetBufferMemoryRequirements", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkGetBufferMemoryRequirementsWin(nint device, nint buffer, MemoryRequirements* requirements);
    [DllImport(Linux, EntryPoint = "vkGetBufferMemoryRequirements", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkGetBufferMemoryRequirementsLinux(nint device, nint buffer, MemoryRequirements* requirements);

    internal static int vkAllocateMemory(nint device, Memory* create, nint allocator, nint* memory) => Windows ? vkAllocateMemoryWin(device, create, allocator, memory) : vkAllocateMemoryLinux(device, create, allocator, memory);
    [DllImport(Win, EntryPoint = "vkAllocateMemory", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkAllocateMemoryWin(nint device, Memory* create, nint allocator, nint* memory);
    [DllImport(Linux, EntryPoint = "vkAllocateMemory", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkAllocateMemoryLinux(nint device, Memory* create, nint allocator, nint* memory);

    internal static void vkFreeMemory(nint device, nint memory, nint allocator) { if (Windows) vkFreeMemoryWin(device, memory, allocator); else vkFreeMemoryLinux(device, memory, allocator); }
    [DllImport(Win, EntryPoint = "vkFreeMemory", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkFreeMemoryWin(nint device, nint memory, nint allocator);
    [DllImport(Linux, EntryPoint = "vkFreeMemory", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkFreeMemoryLinux(nint device, nint memory, nint allocator);

    internal static int vkBindBufferMemory(nint device, nint buffer, nint memory, ulong offset) => Windows ? vkBindBufferMemoryWin(device, buffer, memory, offset) : vkBindBufferMemoryLinux(device, buffer, memory, offset);
    [DllImport(Win, EntryPoint = "vkBindBufferMemory", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkBindBufferMemoryWin(nint device, nint buffer, nint memory, ulong offset);
    [DllImport(Linux, EntryPoint = "vkBindBufferMemory", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkBindBufferMemoryLinux(nint device, nint buffer, nint memory, ulong offset);

    internal static int vkMapMemory(nint device, nint memory, ulong offset, ulong size, uint flags, void** mapped) => Windows ? vkMapMemoryWin(device, memory, offset, size, flags, mapped) : vkMapMemoryLinux(device, memory, offset, size, flags, mapped);
    [DllImport(Win, EntryPoint = "vkMapMemory", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkMapMemoryWin(nint device, nint memory, ulong offset, ulong size, uint flags, void** mapped);
    [DllImport(Linux, EntryPoint = "vkMapMemory", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkMapMemoryLinux(nint device, nint memory, ulong offset, ulong size, uint flags, void** mapped);

    internal static void vkUnmapMemory(nint device, nint memory) { if (Windows) vkUnmapMemoryWin(device, memory); else vkUnmapMemoryLinux(device, memory); }
    [DllImport(Win, EntryPoint = "vkUnmapMemory", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkUnmapMemoryWin(nint device, nint memory);
    [DllImport(Linux, EntryPoint = "vkUnmapMemory", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkUnmapMemoryLinux(nint device, nint memory);

    internal static int vkCreateShaderModule(nint device, Shader* create, nint allocator, nint* module) => Windows ? vkCreateShaderModuleWin(device, create, allocator, module) : vkCreateShaderModuleLinux(device, create, allocator, module);
    [DllImport(Win, EntryPoint = "vkCreateShaderModule", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkCreateShaderModuleWin(nint device, Shader* create, nint allocator, nint* module);
    [DllImport(Linux, EntryPoint = "vkCreateShaderModule", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkCreateShaderModuleLinux(nint device, Shader* create, nint allocator, nint* module);

    internal static void vkDestroyShaderModule(nint device, nint module, nint allocator) { if (Windows) vkDestroyShaderModuleWin(device, module, allocator); else vkDestroyShaderModuleLinux(device, module, allocator); }
    [DllImport(Win, EntryPoint = "vkDestroyShaderModule", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkDestroyShaderModuleWin(nint device, nint module, nint allocator);
    [DllImport(Linux, EntryPoint = "vkDestroyShaderModule", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkDestroyShaderModuleLinux(nint device, nint module, nint allocator);

    internal static int vkCreateDescriptorSetLayout(nint device, DescriptorLayout* create, nint allocator, nint* layout) => Windows ? vkCreateDescriptorSetLayoutWin(device, create, allocator, layout) : vkCreateDescriptorSetLayoutLinux(device, create, allocator, layout);
    [DllImport(Win, EntryPoint = "vkCreateDescriptorSetLayout", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkCreateDescriptorSetLayoutWin(nint device, DescriptorLayout* create, nint allocator, nint* layout);
    [DllImport(Linux, EntryPoint = "vkCreateDescriptorSetLayout", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkCreateDescriptorSetLayoutLinux(nint device, DescriptorLayout* create, nint allocator, nint* layout);

    internal static void vkDestroyDescriptorSetLayout(nint device, nint layout, nint allocator) { if (Windows) vkDestroyDescriptorSetLayoutWin(device, layout, allocator); else vkDestroyDescriptorSetLayoutLinux(device, layout, allocator); }
    [DllImport(Win, EntryPoint = "vkDestroyDescriptorSetLayout", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkDestroyDescriptorSetLayoutWin(nint device, nint layout, nint allocator);
    [DllImport(Linux, EntryPoint = "vkDestroyDescriptorSetLayout", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkDestroyDescriptorSetLayoutLinux(nint device, nint layout, nint allocator);

    internal static int vkCreatePipelineLayout(nint device, PipelineLayout* create, nint allocator, nint* layout) => Windows ? vkCreatePipelineLayoutWin(device, create, allocator, layout) : vkCreatePipelineLayoutLinux(device, create, allocator, layout);
    [DllImport(Win, EntryPoint = "vkCreatePipelineLayout", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkCreatePipelineLayoutWin(nint device, PipelineLayout* create, nint allocator, nint* layout);
    [DllImport(Linux, EntryPoint = "vkCreatePipelineLayout", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkCreatePipelineLayoutLinux(nint device, PipelineLayout* create, nint allocator, nint* layout);

    internal static void vkDestroyPipelineLayout(nint device, nint layout, nint allocator) { if (Windows) vkDestroyPipelineLayoutWin(device, layout, allocator); else vkDestroyPipelineLayoutLinux(device, layout, allocator); }
    [DllImport(Win, EntryPoint = "vkDestroyPipelineLayout", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkDestroyPipelineLayoutWin(nint device, nint layout, nint allocator);
    [DllImport(Linux, EntryPoint = "vkDestroyPipelineLayout", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkDestroyPipelineLayoutLinux(nint device, nint layout, nint allocator);

    internal static int vkCreateComputePipelines(nint device, nint cache, uint count, Compute* create, nint allocator, nint* pipelines) => Windows ? vkCreateComputePipelinesWin(device, cache, count, create, allocator, pipelines) : vkCreateComputePipelinesLinux(device, cache, count, create, allocator, pipelines);
    [DllImport(Win, EntryPoint = "vkCreateComputePipelines", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkCreateComputePipelinesWin(nint device, nint cache, uint count, Compute* create, nint allocator, nint* pipelines);
    [DllImport(Linux, EntryPoint = "vkCreateComputePipelines", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkCreateComputePipelinesLinux(nint device, nint cache, uint count, Compute* create, nint allocator, nint* pipelines);

    internal static void vkDestroyPipeline(nint device, nint pipeline, nint allocator) { if (Windows) vkDestroyPipelineWin(device, pipeline, allocator); else vkDestroyPipelineLinux(device, pipeline, allocator); }
    [DllImport(Win, EntryPoint = "vkDestroyPipeline", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkDestroyPipelineWin(nint device, nint pipeline, nint allocator);
    [DllImport(Linux, EntryPoint = "vkDestroyPipeline", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkDestroyPipelineLinux(nint device, nint pipeline, nint allocator);

    internal static int vkCreateDescriptorPool(nint device, DescriptorPool* create, nint allocator, nint* pool) => Windows ? vkCreateDescriptorPoolWin(device, create, allocator, pool) : vkCreateDescriptorPoolLinux(device, create, allocator, pool);
    [DllImport(Win, EntryPoint = "vkCreateDescriptorPool", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkCreateDescriptorPoolWin(nint device, DescriptorPool* create, nint allocator, nint* pool);
    [DllImport(Linux, EntryPoint = "vkCreateDescriptorPool", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkCreateDescriptorPoolLinux(nint device, DescriptorPool* create, nint allocator, nint* pool);

    internal static void vkDestroyDescriptorPool(nint device, nint pool, nint allocator) { if (Windows) vkDestroyDescriptorPoolWin(device, pool, allocator); else vkDestroyDescriptorPoolLinux(device, pool, allocator); }
    [DllImport(Win, EntryPoint = "vkDestroyDescriptorPool", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkDestroyDescriptorPoolWin(nint device, nint pool, nint allocator);
    [DllImport(Linux, EntryPoint = "vkDestroyDescriptorPool", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkDestroyDescriptorPoolLinux(nint device, nint pool, nint allocator);

    internal static int vkAllocateDescriptorSets(nint device, DescriptorAllocate* allocate, nint* sets) => Windows ? vkAllocateDescriptorSetsWin(device, allocate, sets) : vkAllocateDescriptorSetsLinux(device, allocate, sets);
    [DllImport(Win, EntryPoint = "vkAllocateDescriptorSets", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkAllocateDescriptorSetsWin(nint device, DescriptorAllocate* allocate, nint* sets);
    [DllImport(Linux, EntryPoint = "vkAllocateDescriptorSets", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkAllocateDescriptorSetsLinux(nint device, DescriptorAllocate* allocate, nint* sets);

    internal static void vkUpdateDescriptorSets(nint device, uint count, DescriptorWrite* writes, uint copyCount, nint copies) { if (Windows) vkUpdateDescriptorSetsWin(device, count, writes, copyCount, copies); else vkUpdateDescriptorSetsLinux(device, count, writes, copyCount, copies); }
    [DllImport(Win, EntryPoint = "vkUpdateDescriptorSets", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkUpdateDescriptorSetsWin(nint device, uint count, DescriptorWrite* writes, uint copyCount, nint copies);
    [DllImport(Linux, EntryPoint = "vkUpdateDescriptorSets", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkUpdateDescriptorSetsLinux(nint device, uint count, DescriptorWrite* writes, uint copyCount, nint copies);

    internal static int vkCreateCommandPool(nint device, CommandPool* create, nint allocator, nint* pool) => Windows ? vkCreateCommandPoolWin(device, create, allocator, pool) : vkCreateCommandPoolLinux(device, create, allocator, pool);
    [DllImport(Win, EntryPoint = "vkCreateCommandPool", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkCreateCommandPoolWin(nint device, CommandPool* create, nint allocator, nint* pool);
    [DllImport(Linux, EntryPoint = "vkCreateCommandPool", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkCreateCommandPoolLinux(nint device, CommandPool* create, nint allocator, nint* pool);

    internal static void vkDestroyCommandPool(nint device, nint pool, nint allocator) { if (Windows) vkDestroyCommandPoolWin(device, pool, allocator); else vkDestroyCommandPoolLinux(device, pool, allocator); }
    [DllImport(Win, EntryPoint = "vkDestroyCommandPool", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkDestroyCommandPoolWin(nint device, nint pool, nint allocator);
    [DllImport(Linux, EntryPoint = "vkDestroyCommandPool", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkDestroyCommandPoolLinux(nint device, nint pool, nint allocator);

    internal static int vkResetCommandPool(nint device, nint pool, uint flags) => Windows ? vkResetCommandPoolWin(device, pool, flags) : vkResetCommandPoolLinux(device, pool, flags);
    [DllImport(Win, EntryPoint = "vkResetCommandPool", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkResetCommandPoolWin(nint device, nint pool, uint flags);
    [DllImport(Linux, EntryPoint = "vkResetCommandPool", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkResetCommandPoolLinux(nint device, nint pool, uint flags);

    internal static int vkAllocateCommandBuffers(nint device, CommandAllocate* allocate, nint* commands) => Windows ? vkAllocateCommandBuffersWin(device, allocate, commands) : vkAllocateCommandBuffersLinux(device, allocate, commands);
    [DllImport(Win, EntryPoint = "vkAllocateCommandBuffers", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkAllocateCommandBuffersWin(nint device, CommandAllocate* allocate, nint* commands);
    [DllImport(Linux, EntryPoint = "vkAllocateCommandBuffers", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkAllocateCommandBuffersLinux(nint device, CommandAllocate* allocate, nint* commands);

    internal static int vkBeginCommandBuffer(nint commands, CommandBegin* begin) => Windows ? vkBeginCommandBufferWin(commands, begin) : vkBeginCommandBufferLinux(commands, begin);
    [DllImport(Win, EntryPoint = "vkBeginCommandBuffer", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkBeginCommandBufferWin(nint commands, CommandBegin* begin);
    [DllImport(Linux, EntryPoint = "vkBeginCommandBuffer", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkBeginCommandBufferLinux(nint commands, CommandBegin* begin);

    internal static int vkEndCommandBuffer(nint commands) => Windows ? vkEndCommandBufferWin(commands) : vkEndCommandBufferLinux(commands);
    [DllImport(Win, EntryPoint = "vkEndCommandBuffer", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkEndCommandBufferWin(nint commands);
    [DllImport(Linux, EntryPoint = "vkEndCommandBuffer", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkEndCommandBufferLinux(nint commands);

    internal static void vkCmdBindPipeline(nint commands, uint point, nint pipeline) { if (Windows) vkCmdBindPipelineWin(commands, point, pipeline); else vkCmdBindPipelineLinux(commands, point, pipeline); }
    [DllImport(Win, EntryPoint = "vkCmdBindPipeline", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkCmdBindPipelineWin(nint commands, uint point, nint pipeline);
    [DllImport(Linux, EntryPoint = "vkCmdBindPipeline", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkCmdBindPipelineLinux(nint commands, uint point, nint pipeline);

    internal static void vkCmdBindDescriptorSets(nint commands, uint point, nint layout, uint first, uint count, nint* sets, uint offsetCount, nint offsets) { if (Windows) vkCmdBindDescriptorSetsWin(commands, point, layout, first, count, sets, offsetCount, offsets); else vkCmdBindDescriptorSetsLinux(commands, point, layout, first, count, sets, offsetCount, offsets); }
    [DllImport(Win, EntryPoint = "vkCmdBindDescriptorSets", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkCmdBindDescriptorSetsWin(nint commands, uint point, nint layout, uint first, uint count, nint* sets, uint offsetCount, nint offsets);
    [DllImport(Linux, EntryPoint = "vkCmdBindDescriptorSets", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkCmdBindDescriptorSetsLinux(nint commands, uint point, nint layout, uint first, uint count, nint* sets, uint offsetCount, nint offsets);

    internal static void vkCmdPushConstants(nint commands, nint layout, uint stage, uint offset, uint size, void* data) { if (Windows) vkCmdPushConstantsWin(commands, layout, stage, offset, size, data); else vkCmdPushConstantsLinux(commands, layout, stage, offset, size, data); }
    [DllImport(Win, EntryPoint = "vkCmdPushConstants", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkCmdPushConstantsWin(nint commands, nint layout, uint stage, uint offset, uint size, void* data);
    [DllImport(Linux, EntryPoint = "vkCmdPushConstants", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkCmdPushConstantsLinux(nint commands, nint layout, uint stage, uint offset, uint size, void* data);

    internal static void vkCmdDispatch(nint commands, uint x, uint y, uint z) { if (Windows) vkCmdDispatchWin(commands, x, y, z); else vkCmdDispatchLinux(commands, x, y, z); }
    [DllImport(Win, EntryPoint = "vkCmdDispatch", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkCmdDispatchWin(nint commands, uint x, uint y, uint z);
    [DllImport(Linux, EntryPoint = "vkCmdDispatch", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkCmdDispatchLinux(nint commands, uint x, uint y, uint z);

    internal static void vkCmdPipelineBarrier(nint commands, uint srcStage, uint dstStage, uint flags, uint genericCount, nint generic, uint bufferCount, BufferBarrier* buffers, uint imageCount, nint images) { if (Windows) vkCmdPipelineBarrierWin(commands, srcStage, dstStage, flags, genericCount, generic, bufferCount, buffers, imageCount, images); else vkCmdPipelineBarrierLinux(commands, srcStage, dstStage, flags, genericCount, generic, bufferCount, buffers, imageCount, images); }
    [DllImport(Win, EntryPoint = "vkCmdPipelineBarrier", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkCmdPipelineBarrierWin(nint commands, uint srcStage, uint dstStage, uint flags, uint genericCount, nint generic, uint bufferCount, BufferBarrier* buffers, uint imageCount, nint images);
    [DllImport(Linux, EntryPoint = "vkCmdPipelineBarrier", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkCmdPipelineBarrierLinux(nint commands, uint srcStage, uint dstStage, uint flags, uint genericCount, nint generic, uint bufferCount, BufferBarrier* buffers, uint imageCount, nint images);

    internal static int vkQueueSubmit(nint queue, uint count, Submit* submit, nint fence) => Windows ? vkQueueSubmitWin(queue, count, submit, fence) : vkQueueSubmitLinux(queue, count, submit, fence);
    [DllImport(Win, EntryPoint = "vkQueueSubmit", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkQueueSubmitWin(nint queue, uint count, Submit* submit, nint fence);
    [DllImport(Linux, EntryPoint = "vkQueueSubmit", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkQueueSubmitLinux(nint queue, uint count, Submit* submit, nint fence);

    internal static int vkQueueWaitIdle(nint queue) => Windows ? vkQueueWaitIdleWin(queue) : vkQueueWaitIdleLinux(queue);
    [DllImport(Win, EntryPoint = "vkQueueWaitIdle", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkQueueWaitIdleWin(nint queue);
    [DllImport(Linux, EntryPoint = "vkQueueWaitIdle", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkQueueWaitIdleLinux(nint queue);

    internal static void vkCmdCopyBuffer(nint commands, nint source, nint destination, uint count, BufferCopy* copies) { if (Windows) vkCmdCopyBufferWin(commands, source, destination, count, copies); else vkCmdCopyBufferLinux(commands, source, destination, count, copies); }
    [DllImport(Win, EntryPoint = "vkCmdCopyBuffer", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkCmdCopyBufferWin(nint commands, nint source, nint destination, uint count, BufferCopy* copies);
    [DllImport(Linux, EntryPoint = "vkCmdCopyBuffer", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkCmdCopyBufferLinux(nint commands, nint source, nint destination, uint count, BufferCopy* copies);

    internal static int vkCreateFence(nint device, Fence* create, nint allocator, nint* fence) => Windows ? vkCreateFenceWin(device, create, allocator, fence) : vkCreateFenceLinux(device, create, allocator, fence);
    [DllImport(Win, EntryPoint = "vkCreateFence", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkCreateFenceWin(nint device, Fence* create, nint allocator, nint* fence);
    [DllImport(Linux, EntryPoint = "vkCreateFence", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkCreateFenceLinux(nint device, Fence* create, nint allocator, nint* fence);

    internal static void vkDestroyFence(nint device, nint fence, nint allocator) { if (Windows) vkDestroyFenceWin(device, fence, allocator); else vkDestroyFenceLinux(device, fence, allocator); }
    [DllImport(Win, EntryPoint = "vkDestroyFence", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern void vkDestroyFenceWin(nint device, nint fence, nint allocator);
    [DllImport(Linux, EntryPoint = "vkDestroyFence", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern void vkDestroyFenceLinux(nint device, nint fence, nint allocator);

    internal static int vkResetFences(nint device, uint count, nint* fences) => Windows ? vkResetFencesWin(device, count, fences) : vkResetFencesLinux(device, count, fences);
    [DllImport(Win, EntryPoint = "vkResetFences", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkResetFencesWin(nint device, uint count, nint* fences);
    [DllImport(Linux, EntryPoint = "vkResetFences", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkResetFencesLinux(nint device, uint count, nint* fences);

    internal static int vkWaitForFences(nint device, uint count, nint* fences, uint waitAll, ulong timeout) => Windows ? vkWaitForFencesWin(device, count, fences, waitAll, timeout) : vkWaitForFencesLinux(device, count, fences, waitAll, timeout);
    [DllImport(Win, EntryPoint = "vkWaitForFences", ExactSpelling = true), DefaultDllImportSearchPaths(SafeWinSearch)]
    private static extern int vkWaitForFencesWin(nint device, uint count, nint* fences, uint waitAll, ulong timeout);
    [DllImport(Linux, EntryPoint = "vkWaitForFences", ExactSpelling = true), DefaultDllImportSearchPaths(SafeLinuxSearch)]
    private static extern int vkWaitForFencesLinux(nint device, uint count, nint* fences, uint waitAll, ulong timeout);
}
