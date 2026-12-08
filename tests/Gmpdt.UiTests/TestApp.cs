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
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
