using Avalonia;
using Avalonia.Headless;
using Avalonia.Styling;
using JoinFS.UI;
using JoinFS.UI.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace JoinFS.UI.Tests;

public static class TestAppBuilder
{
    // Skia with real drawing, so the screenshots (see RenderTests) show what the app renders.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .AfterSetup(builder =>
            {
                // for the screenshots of the render tests; ThemeTests expect to start light
                if (Environment.GetEnvironmentVariable("JOINFS_UI_THEME") == "dark")
                    builder.Instance!.RequestedThemeVariant = ThemeVariant.Dark;
            });
}
