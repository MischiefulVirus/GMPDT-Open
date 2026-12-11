// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

[Collection("Independent Avalonia dispatchers")]
public sealed class FontPreviewThreadTests
{
    [Fact]
    public async Task Font_Preview_Uses_Separate_Outline_Per_Dispatcher()
    {
        await using var first = HeadlessUnitTestSession.StartNew(typeof(TestApp));
        await using var second = HeadlessUnitTestSession.StartNew(typeof(TestApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        static (Geometry Outline, Rect Bounds) Inspect()
        {
            var a = new FontPickerPreview("DejaVu Sans").Outline;
            var b = new FontPickerPreview("dejavu sans").Outline;
            Assert.Same(a, b);
            Assert.Null(a.Transform);
            return (a, a.Bounds);
        }

        var initial = await first.Dispatch(Inspect, timeout.Token);
        var another = await second.Dispatch(Inspect, timeout.Token);
        Assert.NotSame(initial.Outline, another.Outline);
        Assert.True(initial.Bounds.Width > 0);
        Assert.Equal(initial.Bounds, another.Bounds);
    }
}
