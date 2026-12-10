using Avalonia;
using Avalonia.Headless;
using PaintClone;

[assembly: AvaloniaTestApplication(typeof(Gmpdt.UiTests.TestApp))]

namespace Gmpdt.UiTests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .WithInterFont() // Same bundled default font as the real desktop application.
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
