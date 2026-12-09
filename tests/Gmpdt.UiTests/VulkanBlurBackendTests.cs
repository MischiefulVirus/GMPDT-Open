// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;
using System.Threading.Tasks;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class VulkanBlurBackendTests
{
    [Fact]
    public void UnsupportedInputsNeverNeedTheNativeDriverAndPreCancellationWins()
    {
        using var backend = new VulkanBlurBackend();
        var testToken = TestContext.Current.CancellationToken;
        Assert.Null(backend.TryBlur([5], 1, 1, 1, 1, BlurKernel.Gaussian, out var unsupported, cancellationToken: testToken));
        Assert.Equal(VulkanBlurRoute.Skipped, unsupported.Route);
        Assert.Null(backend.TryBlur([5], 2, 1, 1, 1, BlurKernel.Box, out var geometry, cancellationToken: testToken));
        Assert.Equal(VulkanBlurRoute.Skipped, geometry.Route);
        Assert.Null(backend.TryBlur([5], 1, 1, 1, 1, BlurKernel.Motion, out var offsets, offsets: [0,0,int.MaxValue,1], cancellationToken: testToken));
        Assert.Equal(VulkanBlurRoute.Skipped, offsets.Route);
        Assert.Null(backend.TryBlur(new int[8192 * 1024], 8192, 1024, 8192, 1, BlurKernel.Box, out var tooLarge, cancellationToken: testToken));
        Assert.Equal(VulkanBlurRoute.Skipped, tooLarge.Route);
        Assert.Throws<OperationCanceledException>(() =>
            backend.TryBlur([5], 1, 1, 1, 1, BlurKernel.Box, out _, cancellationToken: new CancellationToken(true)));
    }

    [Fact]
    public void PackedKernelsMatchIndependentStraightArgbReferenceWhenVulkanIsAvailable()
    {
        using var backend = new VulkanBlurBackend(allowSoftware: true);
        var testToken = TestContext.Current.CancellationToken;
        var smoke = backend.TryBlur([5], 1, 1, 1, 1, BlurKernel.Box, out var route, cancellationToken: testToken);
        if (smoke == null)
        {
            Assert.Equal(VulkanBlurRoute.Unavailable, route.Route);
            Assert.NotEmpty(route.Detail);
            // Optional GPU on runner. Explicit hardware/software jobs require an actual dispatch.
            Assert.True(Environment.GetEnvironmentVariable("GMPDT_EXPECT_VULKAN") is null or "Unavailable");
            return;
        }
        string expectedDevice = Environment.GetEnvironmentVariable("GMPDT_EXPECT_VULKAN");
        Assert.True(route.Route is VulkanBlurRoute.Hardware or VulkanBlurRoute.SoftwareVulkan);
        if (!string.IsNullOrEmpty(expectedDevice))
            Assert.Equal(expectedDevice, route.Route.ToString());
        if (expectedDevice == "SoftwareVulkan")
        {
            using var production = new VulkanBlurBackend();
            Assert.Null(production.TryBlur([5], 1, 1, 1, 1, BlurKernel.Box, out var fallback, cancellationToken: testToken));
            Assert.Equal(VulkanBlurRoute.Unavailable, fallback.Route);
        }
        Assert.NotEmpty(route.Detail);
        Assert.Equal(new[] {5}, smoke);
        int[] signedOffsets = [-7,1, -3,-2, -3,-2, 0,0, 3,2, 7,-1];
        foreach (var (width, height, stride, radius) in new[] { (1,13,4,5), (13,1,16,5), (17,19,23,5), (35,25,35,5), (531,503,533,5) })
        {
            var source = Input(width, height, stride);
            var original = (int[])source.Clone();
            foreach (BlurKernel kernel in new[] { BlurKernel.Box, BlurKernel.Surface, BlurKernel.Motion })
            {
                foreach (int threshold in kernel == BlurKernel.Surface ? new[] {0, 6, 255} : new[] {6})
                {
                    var expected = Reference(source, width, height, stride, radius, kernel, threshold, signedOffsets);
                    var actual = backend.TryBlur(source, width, height, stride, radius, kernel, out var result, threshold, signedOffsets, cancellationToken: testToken);
                    Assert.Equal(route, result);
                    Assert.Equal(expected, actual);
                    Assert.Equal(original, source);
                }
            }
        }
    }

    [Fact]
    public async Task CancellationDuringAcceptedComputeDoesNotPublishAndNextComputeStillSucceeds()
    {
        using var backend = new VulkanBlurBackend(allowSoftware: true);
        var testToken = TestContext.Current.CancellationToken;
        if (backend.TryBlur([5], 1, 1, 1, 1, BlurKernel.Box, out var route, cancellationToken: testToken) == null)
        {
            Assert.Equal(VulkanBlurRoute.Unavailable, route.Route);
            Assert.True(Environment.GetEnvironmentVariable("GMPDT_EXPECT_VULKAN") is null or "Unavailable");
            return;
        }

        Assert.NotEqual("Unavailable", Environment.GetEnvironmentVariable("GMPDT_EXPECT_VULKAN"));

        // Use an input with many bounded chunks and observe a native submission accepted
        // after the warmup. Cancel from a different thread without relying on a timer.
        const int size = 649;
        var pixels = Input(size, size, size);
        var original = (int[])pixels.Clone();
        using var token = CancellationTokenSource.CreateLinkedTokenSource(testToken);
        long oldSubmissions = backend.SubmittedCommandCount;
        Task<int[]> image = Task.Factory.StartNew(() => backend.TryBlur(pixels, size, size, size, 30,
            BlurKernel.Surface, out _, 14, cancellationToken: token.Token), testToken,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        bool observed = SpinWait.SpinUntil(() => backend.SubmittedCommandCount > oldSubmissions || image.IsCompleted,
            TimeSpan.FromSeconds(10));
        token.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await image);
        Assert.True(observed && backend.SubmittedCommandCount > oldSubmissions);
        Assert.Equal(original, pixels);
        Assert.Equal(new[] {5}, backend.TryBlur([5], 1, 1, 1, 1, BlurKernel.Box, out _, cancellationToken: testToken));
    }

    internal static int[] Input(int width, int height, int stride)
    {
        var source = new int[stride * height + 3];
        uint state = 0x4372f8da;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                state = unchecked(state * 1664525u + 1013904223u);
                source[y * stride + x] = unchecked((int)(((x + y) % 7 == 0) ? state & 0x00ffffff : state ^ 0x80000000));
            }
            for (int x = width; x < stride; x++) source[y * stride + x] = -(x + y * 10000);
        }
        source[^3] = 987; source[^2] = -20492; source[^1] = unchecked((int)0xffbd34fa);
        return source;

    }

    internal static int[] Reference(int[] source, int width, int height, int stride, int radius,
        BlurKernel kernel, int threshold, int[] offsets)
    {
        var output = (int[])source.Clone();
        var middle = kernel == BlurKernel.Box ? (int[])source.Clone() : null;
        if (kernel == BlurKernel.Box)
        {
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            {
                long a = 0, r = 0, g = 0, b = 0;
                for (int k = -radius; k <= radius; k++)
                    Add(source[y * stride + Math.Clamp(x + k, 0, width - 1)], ref a, ref r, ref g, ref b);
                middle[y * stride + x] = Pack(a,r,g,b,radius*2+1);
            }
        }
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
        {
            long a = 0, r = 0, g = 0, b = 0;
            int count;
            if (kernel == BlurKernel.Box)
            {
                for (int k = -radius; k <= radius; k++)
                    Add(middle[Math.Clamp(y + k, 0, height - 1) * stride + x], ref a, ref r, ref g, ref b);
                count = radius * 2 + 1;
            }
            else if (kernel == BlurKernel.Motion)
            {
                for (int k = 0; k <= radius; k++)
                    Add(source[Math.Clamp(y + offsets[k*2+1], 0, height-1) * stride +
                        Math.Clamp(x + offsets[k*2],0,width-1)], ref a, ref r, ref g, ref b);
                count = radius + 1;
            }
            else
            {
                count = 0;
                int center = Luma(source[y * stride + x]);
                for (int j = -radius; j <= radius; j++) for (int i = -radius; i <= radius; i++)
                {
                    int c = source[Math.Clamp(y+j,0,height-1)*stride + Math.Clamp(x+i,0,width-1)];
                    if (Math.Abs(Luma(c)-center) > threshold * 1000) continue;
                    Add(c, ref a, ref r, ref g, ref b);
                    count++;
                }
            }
            output[y * stride + x] = Pack(a,r,g,b,count);
        }
        return output;
    }

    private static int Luma(int color) => ((color >> 16) & 255)*299 + ((color >> 8) & 255)*587 + (color & 255)*114;
    private static void Add(int c, ref long a, ref long r, ref long g, ref long b)
    { a += (uint)c >> 24; r += (c>>16)&255; g += (c>>8)&255; b += c&255; }
    private static int Pack(long a, long r, long g, long b, int n) => (int)((a/n)<<24|(r/n)<<16|(g/n)<<8|b/n);
}
