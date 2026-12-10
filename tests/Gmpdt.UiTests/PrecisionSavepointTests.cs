// SPDX-License-Identifier: GPL-3.0-or-later
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class PrecisionSavepointTests
{
    [AvaloniaFact]
    public async Task UndoRedoFindsTheWrittenRevisionButRepaintingIdenticalPixelsDoesNot()
    {
        using var ui = new Fixture();
        var pane = ui.Pane;
        var initial = pane.CurrentProject!;
        ui.Paint(0x1235);
        var saved = pane.CurrentProject!;
        Assert.True(await ui.Save("saved", WriteFile));
        Assert.False(pane.HasUnsavedChanges);
        Assert.Equal((ushort)0x1235, HighDepthPngPane.ReadProjectPath(ui.PathFor("saved.gmp16"))[0].Image.Pixel(1, 1).R);
        ui.Paint(0x1236);
        Assert.True(pane.HasUnsavedChanges);
        pane.StepHistory(true);
        Assert.Same(saved, pane.CurrentProject);
        Assert.False(pane.HasUnsavedChanges);
        pane.StepHistory(true);
        Assert.Same(initial, pane.CurrentProject);
        Assert.True(pane.HasUnsavedChanges); // The file now contains the next revision, not the original.
        pane.StepHistory(false);
        Assert.False(pane.HasUnsavedChanges);
        pane.StepHistory(true);
        ui.Paint(0x1235);
        Assert.Equal(saved[0].Image.Pixel(1, 1), pane.CurrentProject![0].Image.Pixel(1, 1));
        Assert.NotSame(saved.Revision, pane.CurrentProject.Revision);
        Assert.True(pane.HasUnsavedChanges);
        Assert.False(pane.CanRedo);
    }

    [AvaloniaFact]
    public async Task DelayedWriteMarksTheSnapshotItWroteNotANewerRevision()
    {
        using var ui = new Fixture();
        var pane = ui.Pane;
        ui.Paint(0x2310);
        var written = pane.CurrentProject!;
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var save = ui.Save("in-flight.gmp16", async (snapshot, path) =>
        {
            Assert.Same(written, snapshot);
            await resume.Task;
            await WriteFile(snapshot, path);
        });
        Assert.True(pane.IsBusy);
        // Normal controls are disabled while saving; inject a late edit through the same
        // revision-commit path to test that it cannot be blessed or discarded on close.
        ui.Paint(0x2311);
        resume.SetResult();
        Assert.False(await save);
        Assert.False(pane.IsBusy);
        Assert.True(pane.HasUnsavedChanges);
        Assert.Equal("in-flight.gmp16", pane.DisplayName);
        Assert.True(ui.HasMessage("Newer edits are still unsaved"));
        Assert.Equal((ushort)0x2310, HighDepthPngPane.ReadProjectPath(ui.PathFor("in-flight.gmp16"))[0].Image.Pixel(1, 1).R);
        pane.StepHistory(true);
        Assert.Same(written, pane.CurrentProject);
        Assert.False(pane.HasUnsavedChanges);
        pane.StepHistory(false);
        Assert.True(pane.HasUnsavedChanges);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OldSaveCannotRenameOrUnblockAReplacementEvenWhenItReusesTheSameProject(bool fail)
    {
        using var ui = new Fixture();
        var pane = ui.Pane;
        ui.Paint(0x3211);
        var exactSameProject = pane.CurrentProject!;
        var oldGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var old = ui.Save("obsolete.gmp16", (_, _) => oldGate.Task);
        pane.SetProject(exactSameProject, "replacement.png");
        ui.Paint(0x3212);
        var newGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recent = ui.Save("new.gmp16", (_, _) => newGate.Task);
        if (fail) oldGate.SetException(new IOException("obsolete write failed"));
        else oldGate.SetResult();
        Assert.False(await old);
        Assert.Equal("replacement.png", pane.DisplayName);
        Assert.True(pane.IsBusy); // The new save still owns this state.
        Assert.True(pane.HasUnsavedChanges);
        Assert.False(ui.HasMessage("obsolete"));
        newGate.SetResult();
        Assert.True(await recent);
        Assert.False(pane.IsBusy);
        Assert.False(pane.HasUnsavedChanges);
        Assert.Equal("new.gmp16", pane.DisplayName);
    }

    [AvaloniaFact]
    public async Task ReplacementDuringTheFilePickerDoesNotStartTheOldWrite()
    {
        using var ui = new Fixture();
        var pane = ui.Pane;
        var choose = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = pane.SaveProjectAsync(() => choose.Task,
            (_, _) => throw new InvalidOperationException("A stale picker must never start writing."));
        pane.SetProject(pane.CurrentProject!, "replacement.png");
        choose.SetResult(ui.PathFor("ignore.gmp16"));
        Assert.False(await pending);
        Assert.False(pane.HasUnsavedChanges);
        Assert.Equal("replacement.png", pane.DisplayName);
        Assert.False(pane.IsBusy);
    }

    [AvaloniaFact]
    public async Task FailedOrCanceledSaveDoesNotChangeThePreviousMarkOrName()
    {
        using var ui = new Fixture();
        var pane = ui.Pane;
        ui.Paint(0x4111);
        Assert.False(await pane.SaveProjectAsync(() => Task.FromResult<string?>(null),
            (_, _) => throw new InvalidOperationException("Canceled picker must not write.")));
        Assert.False(await ui.Save("failed.gmp16", (_, _) => Task.FromException(new IOException("disk full"))));
        Assert.True(ui.HasMessage("disk full"));
        Assert.Equal("input.png", pane.DisplayName);
        Assert.True(pane.HasUnsavedChanges);
        Assert.False(pane.IsBusy);
        pane.StepHistory(true);
        Assert.False(pane.HasUnsavedChanges);
    }

    [AvaloniaFact]
    public void EvictedSavepointNoLongerKeepsTheProjectOrItsImageAlive()
    {
        using var ui = new Fixture();
        var (oldProject, oldImage) = SaveThenEvict(ui);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(oldProject.TryGetTarget(out _));
        Assert.False(oldImage.TryGetTarget(out _));
        Assert.True(ui.Pane.HasUnsavedChanges);
        int undo = 0;
        while (ui.Pane.CanUndo) { ui.Pane.StepHistory(true); undo++; }
        Assert.Equal(32, undo);
        Assert.True(ui.Pane.HasUnsavedChanges);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference<HighDepthProject>, WeakReference<HighDepthPng>) SaveThenEvict(Fixture ui)
    {
        ui.Paint(0x5000);
        var initial = ui.Pane.CurrentProject!;
        ui.Pane.SetProject(initial, "saved.gmp16");
        var project = new WeakReference<HighDepthProject>(initial);
        var image = new WeakReference<HighDepthPng>(initial[0].Image);
        // A one-tile canvas repainted on the same pixel: the old pixel payload is not
        // shared by any retained revision after 33 distinct changes.
        for (int i = 1; i <= 33; i++) ui.Paint((ushort)(0x5000 + i));
        return (project, image);
    }

    private static Task WriteFile(HighDepthProject revision, string path) => Task.Run(() => revision.SaveNewFile(path));

    private sealed class Fixture : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("gmpdt-savepoint-");
        private readonly Window owner = new();
        internal HighDepthPngPane Pane { get; }

        internal Fixture()
        {
            owner.Content = Pane = new HighDepthPngPane(owner);
            Pane.SetImage(HighDepthPng.Blank(4, 4), "input.png");
        }

        internal string PathFor(string name) => Path.Combine(directory.FullName, name);

        internal Task<bool> Save(string file, Func<HighDepthProject, string, Task> write) =>
            Pane.SaveProjectAsync(() => Task.FromResult<string?>(PathFor(file)), write);

        internal bool HasMessage(string message) => Pane.GetLogicalDescendants().OfType<TextBlock>()
            .Any(text => text.Text?.Contains(message, StringComparison.Ordinal) == true);

        internal void Paint(ushort value)
        {
            var project = Pane.CurrentProject!;
            var stroke = new HighDepthPng.PaintStroke(project[0].Image, (value, 0x6501, 0x7412), ushort.MaxValue, 1, erase: false);
            stroke.DrawSegment(1.5, 1.5, 1.5, 1.5);
            Assert.True(stroke.Changed);
            Pane.CommitEdit(project.ReplaceImage(0, stroke.Image), 0, "Painted one pixel.");
        }

        public void Dispose()
        {
            Pane.Dispose();
            owner.Close();
            directory.Delete(recursive: true);
        }
    }
}
