// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public class FileIntakeTests
{
    private sealed class Session : IDisposable
    {
        public MainWindow Window { get; }

        public Session()
        {
            Window = new MainWindow();
            Window.Show();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose()
        {
            foreach (var dialog in Window.OwnedWindows.ToArray()) dialog.Close();
            Dispatcher.UIThread.RunJobs();
            if (Window.IsVisible) Window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static JsonElement State(MainWindow window) =>
        JsonSerializer.SerializeToElement(window.ExecuteAutomation("get_state", JsonSerializer.SerializeToElement(new { })));

    [Fact]
    public void Startup_Parsing_Consumes_Switches_And_Keeps_Space_Bearing_Paths()
    {
        string[] parsed = MainWindow.ParseStartupFileArguments(new[]
        {
            "--enable-mcp",
            "--no-plugins",
            "--plugins-dir", "/tmp/plugin folder",
            "--enable-plugin", "com.example.plugin",
            "/tmp/first image.png",
            "/tmp/second image.ora",
        });

        Assert.Equal(new[] { "/tmp/first image.png", "/tmp/second image.ora" }, parsed);
    }

    [Fact]
    public void Startup_Parsing_Does_Not_Consume_A_Following_Switch_As_A_Value()
    {
        string[] parsed = MainWindow.ParseStartupFileArguments(new[]
        {
            "--plugins-dir",
            "--enable-mcp",
            "/tmp/image.png",
        });

        Assert.Equal(new[] { "/tmp/image.png" }, parsed);
    }

    [AvaloniaFact]
    public async Task Startup_Files_Open_Sequentially_And_Replace_The_Blank_Tab()
    {
        using var session = new Session();
        string root = Path.Combine(Path.GetTempPath(), "gmpdt intake " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string first = Path.Combine(root, "first image.png");
        string second = Path.Combine(root, "second image.png");
        try
        {
            using (var bitmap = Px.Make(16, 12)) DocumentIo.Export(bitmap, first);
            using (var bitmap = Px.Make(20, 10)) DocumentIo.Export(bitmap, second);

            await session.Window.IntakeStartupFilesAsync(new[] { first, second });

            var tabs = State(session.Window).GetProperty("tabs");
            Assert.Equal(2, tabs.GetArrayLength());
            Assert.Equal(Path.GetFileName(first), tabs[0].GetProperty("name").GetString());
            Assert.Equal(Path.GetFileName(second), tabs[1].GetProperty("name").GetString());
            Assert.Equal(first, tabs[0].GetProperty("path").GetString());
            Assert.True(tabs[1].GetProperty("active").GetBoolean());
            Assert.Equal(16, tabs[0].GetProperty("width").GetInt32());
            Assert.Equal(20, tabs[1].GetProperty("width").GetInt32());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Startup_Intake_Preserves_The_Blank_Tab_With_Selection_Or_Redo_History(bool undo)
    {
        using var session = new Session();
        string image = Path.Combine(Path.GetTempPath(), "gmpdt-startup-history-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            using (var bitmap = Px.Make(16, 12)) DocumentIo.Export(bitmap, image);

            session.Window.KeyPressQwerty(PhysicalKey.A, RawInputModifiers.Control);
            if (undo) session.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
            var initial = State(session.Window);
            Assert.Equal(undo ? 0 : 1, initial.GetProperty("historyIndex").GetInt32());
            Assert.Equal("Select All", initial.GetProperty("history")[1].GetString());
            Assert.False(initial.GetProperty("tabs")[0].GetProperty("dirty").GetBoolean());

            await session.Window.IntakeStartupFilesAsync(new[] { image });

            var tabs = State(session.Window).GetProperty("tabs");
            Assert.Equal(2, tabs.GetArrayLength());
            Assert.Equal("Untitled", tabs[0].GetProperty("name").GetString());
            Assert.Equal(image, tabs[1].GetProperty("path").GetString());

            session.Window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.Control);
            if (undo) session.Window.KeyPressQwerty(PhysicalKey.Y, RawInputModifiers.Control);
            var restored = State(session.Window);
            Assert.True(restored.GetProperty("tabs")[0].GetProperty("active").GetBoolean());
            Assert.Equal(1, restored.GetProperty("historyIndex").GetInt32());
            Assert.Equal("Select All", restored.GetProperty("history")[1].GetString());
        }
        finally
        {
            File.Delete(image);
        }
    }

    [AvaloniaFact]
    public async Task Startup_Intake_Reports_Failures_Without_Blocking_A_Valid_Image()
    {
        using var session = new Session();
        string root = Path.Combine(Path.GetTempPath(), "gmpdt-intake-report-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string missing = Path.Combine(root, "missing image.png");
        string corrupt = Path.Combine(root, "unreadable.png");
        string valid = Path.Combine(root, "good image.png");
        try
        {
            File.WriteAllText(corrupt, "not an image");
            using (var bitmap = Px.Make(16, 12)) DocumentIo.Export(bitmap, valid);

            await session.Window.IntakeStartupFilesAsync(new[] { missing, corrupt, valid });

            var tabs = State(session.Window).GetProperty("tabs");
            Assert.Equal(1, tabs.GetArrayLength());
            Assert.Equal(valid, tabs[0].GetProperty("path").GetString());
            string status = session.Window.FindControl<TextBlock>("StatusLeft").Text;
            Assert.Equal("Could not open at startup: missing image.png (file not found), plus 1 other file.", status);
            Assert.DoesNotContain(root, status);
            Assert.Empty(session.Window.OwnedWindows);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task Startup_Intake_Skips_Folders_And_Unsupported_Files_And_Keeps_Blank_Tab()
    {
        using var session = new Session();
        string root = Path.Combine(Path.GetTempPath(), "gmpdt-intake-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string unsupported = Path.Combine(root, "notes.txt");
        File.WriteAllText(unsupported, "not an image");
        try
        {
            await session.Window.IntakeStartupFilesAsync(new[] { root, unsupported });

            var tabs = State(session.Window).GetProperty("tabs");
            Assert.Equal(1, tabs.GetArrayLength());
            Assert.Equal("Untitled", tabs[0].GetProperty("name").GetString());
            Assert.Equal(JsonValueKind.Null, tabs[0].GetProperty("path").ValueKind);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
