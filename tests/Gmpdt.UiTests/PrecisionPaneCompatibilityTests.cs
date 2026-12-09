// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionPaneCompatibilityTests
{
    [AvaloniaFact]
    public void EmbeddedPanePreservesActiveStrokeAndStoredPrecisionWhenDetached()
    {
        var owner = new Window { Width = 840, Height = 698 };
        using var pane = new HighDepthPngPane(owner);
        var holder = new ContentControl { Content = pane };
        owner.Content = holder;
        owner.Show();
        try
        {
            var source = new HighDepthProject(HighDepthPng.Blank(64, 64), "Base");
            pane.SetProject(source, "Precision.gmp16");
            int changes = 0;
            pane.StateChanged += (_, _) => changes++;
            Assert.False(pane.HasUnsavedChanges);

            Named<ComboBox>(pane, "16-bit PNG mode").SelectedItem = "Paint";
            Named<TextBox>(pane, "16-bit RGB hex color").Text = "1235ABCD6789";
            Named<NumericUpDown>(pane, "Paint diameter").Value = 1;
            Realize(owner);
            var preview = Named<Image>(pane, "PNG inspection preview");
            var point = preview.TranslatePoint(new Point(12.5, 17.5), owner);
            Assert.NotNull(point);
            owner.MouseDown(point.Value, MouseButton.Left, RawInputModifiers.None);
            Assert.True(pane.IsBusy);
            Assert.False(pane.ConfirmOwnerCloseAsync().GetAwaiter().GetResult());
            pane.FinishActiveStroke(); // Before a workspace tab deactivates this pane.
            owner.MouseUp(point.Value, MouseButton.Left, RawInputModifiers.None);
            var edited = Assert.IsType<HighDepthProject>(pane.CurrentProject);
            Assert.Equal(((ushort)0x1235, (ushort)0xABCD, (ushort)0x6789, ushort.MaxValue), edited[0].Image.Pixel(12, 17));

            holder.Content = new TextBlock { Text = "Another tab" };
            Realize(owner);
            Assert.Same(edited, pane.CurrentProject);
            Assert.True(pane.HasUnsavedChanges);
            Assert.False(pane.IsDisposed);
            holder.Content = pane;
            Realize(owner);
            pane.StepHistory(undoing: true);
            Assert.Same(source, pane.CurrentProject);
            Assert.False(pane.HasUnsavedChanges);
            pane.StepHistory(undoing: false);
            Assert.Same(edited, pane.CurrentProject);
            Assert.True(changes > 0);

            holder.Content = null;
            pane.Dispose();
            pane.Dispose();
            Assert.Null(preview.Source);
            Assert.Null(pane.CurrentProject);
            Assert.False(pane.NeedsOwnerCloseCheck);
            Assert.Throws<ObjectDisposedException>(() => pane.SetProject(source, "Closed"));
        }
        finally { owner.Close(); }
    }

    [AvaloniaFact]
    public async Task EmbeddedPaneConfirmsThroughItsHostAndCannotOpenTwoClosePrompts()
    {
        var owner = new Window { Width = 840, Height = 698 };
        using var pane = new HighDepthPngPane(owner);
        owner.Content = pane;
        owner.Show();
        try
        {
            pane.SetProject(new HighDepthProject(HighDepthPng.Blank(16, 16), "Base"), "Precision.gmp16");
            FindButton(pane, "New Layer").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(pane.NeedsOwnerCloseCheck);
            var cancel = pane.ConfirmOwnerCloseAsync();
            var dialog = Assert.Single(owner.OwnedWindows);
            Assert.Equal("Unsaved changes", dialog.Title);
            Assert.False(await pane.ConfirmOwnerCloseAsync());
            Assert.Same(dialog, Assert.Single(owner.OwnedWindows));
            FindButton(dialog, "Cancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(await cancel);
            Assert.True(pane.HasUnsavedChanges);

            var discard = pane.ConfirmOwnerCloseAsync();
            dialog = Assert.Single(owner.OwnedWindows);
            FindButton(dialog, "Discard").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(await discard);
            // The owner decides when to remove the pane; the decision itself doesn't mutate storage.
            Assert.True(pane.HasUnsavedChanges);
            Assert.Equal(2, pane.CurrentProject!.Count);
        }
        finally
        {
            foreach (var dialog in owner.OwnedWindows.ToArray()) dialog.Close();
            owner.Close();
        }
    }

    [AvaloniaFact]
    public void FloatingWrapperStillOwnsAndDisposesTheSamePane()
    {
        var floating = new HighDepthPngWindow();
        floating.Show();
        var pane = floating.Pane;
        try
        {
            Assert.Same(pane, floating.Content);
            floating.SetImage(HighDepthPng.Blank(16, 16), "16-bit PNG");
            floating.InspectPixel(0, 0);
            Assert.Equal("(0, 0)    R 0    G 0    B 0    A 0", floating.InspectedValues);
            Assert.Same(pane.CurrentProject, floating.CurrentProject);
            Assert.NotNull(Named<Image>(pane, "PNG inspection preview").Source);
        }
        finally { floating.Close(); }
        Assert.True(pane.IsDisposed);
        Assert.Null(pane.CurrentProject);
    }

    private static T Named<T>(Control control, string name) where T : Control =>
        Assert.Single(control.GetLogicalDescendants().OfType<T>(), item => AutomationProperties.GetName(item) == name);

    private static Button FindButton(Control control, string name) =>
        Assert.Single(control.GetLogicalDescendants().OfType<Button>(), button => Equals(button.Content, name));

    private static void Realize(Window owner)
    {
        Dispatcher.UIThread.RunJobs();
        using (owner.CaptureRenderedFrame()) { }
        Dispatcher.UIThread.RunJobs();
    }
}
