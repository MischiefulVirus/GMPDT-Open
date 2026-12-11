// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

[CollectionDefinition("Independent Avalonia dispatchers", DisableParallelization = true)]
public sealed class IndependentAvaloniaDispatchers;

[Collection("Independent Avalonia dispatchers")]
public sealed class WorkspaceIconThreadTests
{
    [Fact]
    public async Task Workspace_Vector_Icons_Can_Be_Measured_On_Independent_Dispatchers()
    {
        await using var first = HeadlessUnitTestSession.StartNew(typeof(TestApp));
        await using var second = HeadlessUnitTestSession.StartNew(typeof(TestApp));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        static (int Thread, Size[] Sizes) MeasureToolIcons()
        {
            var window = new MainWindow();
            try
            {
                var tools = window.FindControl<ListBox>("ToolBox")!;
                var sizes = new[] { "Lasso Select", "Magic Wand", "Zoom", "Pan" }.Select(name =>
                {
                    var item = Assert.Single(tools.Items.OfType<ListBoxItem>(),
                        i => AutomationProperties.GetName(i) == name);
                    return Assert.IsType<DrawingImage>(Assert.IsType<Image>(item.Content).Source).Size;
                }).ToArray();
                return (Environment.CurrentManagedThreadId, sizes);
            }
            finally { window.Close(); }
        }

        var initial = await first.Dispatch(MeasureToolIcons, timeout.Token);
        var another = await second.Dispatch(MeasureToolIcons, timeout.Token);
        Assert.NotEqual(initial.Thread, another.Thread);
        Assert.All(initial.Sizes, size => Assert.True(size.Width > 0 && size.Height > 0));
        Assert.Equal(initial.Sizes, another.Sizes);
    }
}
