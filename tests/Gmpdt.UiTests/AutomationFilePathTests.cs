// SPDX-License-Identifier: GPL-3.0-or-later
using PaintClone;
using Xunit;

namespace Gmpdt.UiTests;

public sealed class AutomationFilePathTests
{
    [Theory]
    [InlineData(@"C:\Art\page 01.png", true)]
    [InlineData("d:/Sketchbook/v2.1/COMIC.ora", true)]
    [InlineData(@"C:\Art\..\Art\sample.png", true)]
    [InlineData("art.png", false)]
    [InlineData(@"C:relative.png", false)]
    [InlineData("//example.invalid/art/page.png", false)]
    [InlineData(@"\\?\C:\Art\page.png", false)]
    [InlineData(@"C:\Art\page.png:note", false)]
    [InlineData(@"C:\Art\NUL.png", false)]
    [InlineData("C:/Art/AUX/page.png", false)]
    [InlineData(@"C:\Art\COM1.png", false)]
    public void WindowsPathShapeUsesOnlyOrdinaryDrivePaths(string input, bool accepted) =>
        Assert.Equal(accepted, AutomationFilePath.IsWindowsDrivePath(input));

    [Theory]
    [InlineData(DriveType.Fixed, true)]
    [InlineData(DriveType.Removable, true)]
    [InlineData(DriveType.Ram, true)]
    [InlineData(DriveType.CDRom, true)]
    [InlineData(DriveType.Network, false)]
    [InlineData(DriveType.Unknown, false)]
    [InlineData(DriveType.NoRootDirectory, false)]
    public void WindowsDrivePolicyRejectsUnverifiedDriveTypes(DriveType type, bool accepted) =>
        Assert.Equal(accepted, AutomationFilePath.IsLocalDriveType(type));

    [Fact]
    public void NativeLocalTempPathIsAcceptedWithoutOpeningAFile()
    {
        var name = OperatingSystem.IsWindows() ? "ordinary page.png" : "ordinary:page.png";
        var path = Path.Combine(Path.GetTempPath(), name);
        Assert.Equal(Path.GetFullPath(path), AutomationFilePath.Normalize(path));
        Assert.Throws<ArgumentException>(() => AutomationFilePath.Normalize("relative.png"));
    }
}
