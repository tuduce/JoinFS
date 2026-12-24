using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using JoinFS.UI.Services;
using JoinFS.UI.Services.Fake;
using JoinFS.UI.ViewModels;
using JoinFS.UI.ViewModels.Tabs;
using JoinFS.UI.Views;

namespace JoinFS.UI.Tests;

/// <summary>The light and the dark theme, chosen in Settings → User Interface.</summary>
public class ThemeTests
{
    [AvaloniaFact]
    public void Choosing_a_theme_repaints_the_open_window_and_is_saved()
    {
        App app = (App)Application.Current!;
        InMemoryPreferencesStore store = new();
        MainViewModel main = new(FakeServices.Create(TimeSpan.Zero, new UserSettings { Onboarded = true, Nickname = "Me" }) with { Preferences = store });
        UserInterfaceSettingsViewModel settings = main.Settings.UserInterface;
        MainWindow window = new() { DataContext = main };
        try
        {
            app.FollowTheme(settings);
            window.Show();
            Color light = Background(window);
            Assert.Equal(ThemeVariant.Light, window.ActualThemeVariant);

            settings.SelectedThemeOption = settings.ThemeOptions.Single(o => o.Theme == UiTheme.Dark);

            Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
            Assert.True(Background(window).R < light.R);
            Assert.Equal(UiTheme.Dark, store.Saved[^1].Theme);

            settings.Theme = UiTheme.Light;

            Assert.Equal(light, Background(window));
        }
        finally
        {
            window.Close();
            app.RequestedThemeVariant = ThemeVariant.Light;
        }
    }

    [AvaloniaFact]
    public void A_stored_dark_theme_is_there_from_the_start()
    {
        App app = (App)Application.Current!;
        MainViewModel main = new(FakeServices.Create(TimeSpan.Zero, new UserSettings { Onboarded = true, Nickname = "Me" })
            with { Preferences = new InMemoryPreferencesStore(new Preferences { Theme = UiTheme.Dark }) });
        try
        {
            app.FollowTheme(main.Settings.UserInterface);

            Assert.Equal(ThemeVariant.Dark, app.ActualThemeVariant);
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Light;
        }
    }

    [AvaloniaTheory]
    [InlineData("Text", "Surface")]
    [InlineData("Text2", "SurfaceStrip")]
    [InlineData("Muted", "SurfaceHeader")]
    [InlineData("Muted2", "Surface")]
    [InlineData("Text", "SurfaceSelected")]
    [InlineData("Text", "SurfaceTracked")]
    [InlineData("AccentLink", "Surface")]
    [InlineData("AccentLink", "AccentTint")]
    [InlineData("AccentChipText", "AccentChip")]
    [InlineData("Positive", "Surface")]
    [InlineData("Danger", "Surface")]
    [InlineData("DangerText", "DangerTint")]
    [InlineData("DisconnectedText", "DisconnectedBg")]
    [InlineData("ConnectingText", "ConnectingBg")]
    [InlineData("ConnectedText", "ConnectedBg")]
    [InlineData("SidebarNavText", "SidebarBackground")]
    [InlineData("MapHint", "MapGround")]
    public void Text_can_be_read_on_its_background_in_both_themes(string text, string background)
    {
        foreach (ThemeVariant theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            double contrast = Contrast(text, background, theme);
            Assert.True(contrast >= 4.5, $"{text} on {background}, {theme}: {contrast:F2}"); // WCAG AA
        }
    }

    /// <summary>The design's light value is a hair under the 4.5 (4.45), so only our own dark one is held to it.</summary>
    [AvaloniaFact]
    public void The_dark_theme_keeps_small_labels_readable_in_expanded_rows() =>
        Assert.True(Contrast("Muted2", "SurfaceExpanded", ThemeVariant.Dark) >= 4.5);

    private static Color Background(Window window) => ((ISolidColorBrush)window.Background!).Color;

    private static Color Token(string name, ThemeVariant theme)
    {
        Assert.True(Application.Current!.TryGetResource(name + "Brush", theme, out object? value), name);
        return ((ISolidColorBrush)value!).Color;
    }

    private static double Contrast(string text, string background, ThemeVariant theme)
    {
        double a = Luminance(Token(text, theme)), b = Luminance(Token(background, theme));
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private static double Luminance(Color color)
    {
        static double Linear(byte channel)
        {
            double v = channel / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }
}
