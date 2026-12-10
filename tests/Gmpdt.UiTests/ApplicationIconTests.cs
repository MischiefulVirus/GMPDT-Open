// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class ApplicationIconTests
{
    [AvaloniaFact]
    public void MainWindowLoadsTheBundledApplicationIcon()
    {
        var uri = new Uri("avares://GMPDT.Linux/Assets/GMPDT.ico");
        using var resource = AssetLoader.Open(uri);
        using var header = new BinaryReader(resource);
        Assert.Equal((ushort)0, header.ReadUInt16());
        Assert.Equal((ushort)1, header.ReadUInt16());
        Assert.True(header.ReadUInt16() > 0);

        var window = new MainWindow();
        try { Assert.NotNull(window.Icon); }
        finally { window.Close(); }
    }
}
