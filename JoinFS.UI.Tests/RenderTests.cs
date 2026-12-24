using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Logging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using JoinFS.UI.Models;
using JoinFS.UI.ViewModels;
using JoinFS.UI.ViewModels.Overlays;
using JoinFS.UI.Views;
using JoinFS.UI.Views.Controls;

namespace JoinFS.UI.Tests;

/// <summary>
/// Draws every screen in a headless window. This is where a wrong binding path, a missing resource or a template
/// that does not resolve shows up: Avalonia only logs those at run time, so the tests listen for them.
/// Set JOINFS_UI_SCREENSHOTS to a folder to also keep a PNG of each screen, and JOINFS_UI_THEME=dark to draw them in the dark theme.
/// </summary>
public class RenderTests
{
    private static readonly string? ScreenshotFolder = Environment.GetEnvironmentVariable("JOINFS_UI_SCREENSHOTS");

    private sealed class Problems : ILogSink
    {
        public List<string> Messages { get; } = [];

        public bool IsEnabled(LogEventLevel level, string area) =>
            level >= LogEventLevel.Warning && area is LogArea.Binding or LogArea.Property or LogArea.Control or LogArea.Layout or LogArea.Visual;

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) => Messages.Add($"{area}: {messageTemplate}");

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate, params object?[] propertyValues) =>
            Messages.Add($"{area}: {Format(messageTemplate, propertyValues)}");

        private static string Format(string template, object?[] values)
        {
            foreach (object? value in values)
            {
                int open = template.IndexOf('{');
                int close = template.IndexOf('}');
                if (open < 0 || close < open)
                    break;
                template = template[..open] + value + template[(close + 1)..];
            }
            return template;
        }
    }

    private static (MainWindow Window, MainViewModel Main, Rig Rig) Open(bool expanded, bool onboarded = true, bool xplaneBuild = false)
    {
        Rig rig = new(onboarded, xplaneBuild: xplaneBuild);
        MainWindow window = new() { DataContext = rig.Main };
        // a first run starts expanded, whatever the test asks for
        if (expanded || rig.Main.IsExpanded)
        {
            rig.Main.IsExpanded = true;
            window.Width = 1200;
            window.Height = 760;
        }
        window.Show();
        Settle();
        return (window, rig.Main, rig);
    }

    /// <summary>Lets the animated resize run until the window has the width exactly, as the last step sets it: a width still on its way would size the layout a pixel off.</summary>
    private static async Task WaitForWidth(Window window, double width)
    {
        // awaiting hands the thread back to the UI's loop, which runs the timer of the resize
        for (int tries = 0; Math.Abs(window.Width - width) > 1e-6 && tries < 200; tries++)
        {
            Settle();
            await Task.Delay(10);
        }
        Settle();
        Assert.Equal(width, window.Width, 1);
    }

    private static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Lets the UI thread run until the task is done. A test that awaits would run on xunit's context, not the UI's.</summary>
    private static void WaitFor(Task task)
    {
        for (int tries = 0; !task.IsCompleted && tries < 200; tries++)
        {
            Settle();
            Thread.Sleep(5);
        }
        Assert.True(task.IsCompleted);
        Settle();
    }

    private static void Snapshot(MainWindow window, string name)
    {
        Settle();
        if (ScreenshotFolder is null)
            return;
        Directory.CreateDirectory(ScreenshotFolder);
        window.CaptureRenderedFrame()?.Save(Path.Combine(ScreenshotFolder, name + ".png"));
    }

    private static T Find<T>(MainWindow window) where T : Visual =>
        window.GetVisualDescendants().OfType<T>().FirstOrDefault()
        ?? throw new Xunit.Sdk.XunitException($"{typeof(T).Name} is not on screen");

    [AvaloniaFact]
    public void The_collapsed_window_shows_the_strip_and_the_link_to_open_the_full_view()
    {
        Problems problems = new();
        Logger.Sink = problems;
        var (window, _, _) = Open(expanded: false);

        Find<CollapsedView>(window);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<ExpandedView>(), v => v.IsEffectivelyVisible);
        Snapshot(window, "collapsed");

        Assert.Empty(problems.Messages);
        window.Close();
    }

    [AvaloniaFact]
    public async Task The_collapsed_window_shows_a_loaded_flight_plan_with_its_airports_and_widens_for_it_so_the_hub_picker_keeps_its_size()
    {
        Problems problems = new();
        Logger.Sink = problems;
        var (window, main, _) = Open(expanded: false);
        CollapsedView view = Find<CollapsedView>(window);
        AutoCompleteBox combo = view.GetVisualDescendants().OfType<AutoCompleteBox>().First();
        double closed = combo.Bounds.Width;
        double narrowWindow = window.Width;

        main.FlightPlan.From = "LSZH";
        main.FlightPlan.To = "LSGG";
        main.FlightPlanLoad.SetState(ConnectionState.Connected);
        await WaitForWidth(window, narrowWindow + 88); // the window grows by the node, animated
        Snapshot(window, "collapsed-flight-plan");

        ConnectorNode plan = view.GetVisualDescendants().OfType<ConnectorNode>().Last();
        Assert.True(plan.IsEffectivelyVisible);
        Assert.Contains(plan.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "LSZH-LSGG");
        Assert.Equal(closed, combo.Bounds.Width, 1);

        // opening the list changes nothing, and a cleared plan gives the window back
        combo.IsDropDownOpen = true;
        Settle();
        Assert.Equal(closed, combo.Bounds.Width, 1);
        combo.IsDropDownOpen = false;
        Settle();

        main.FlightPlanLoad.SetState(ConnectionState.Disconnected);
        await WaitForWidth(window, narrowWindow);
        Assert.Equal(closed, combo.Bounds.Width, 1);

        // expanding and collapsing again, with the list open and the plan loaded
        combo.IsDropDownOpen = true;
        Settle();
        main.IsExpanded = true;
        Settle();
        main.IsExpanded = false;
        Settle();

        Assert.Empty(problems.Messages);
        window.Close();
    }

    [AvaloniaFact]
    public void The_collapsed_window_has_the_same_margin_below_its_last_row_as_at_its_sides()
    {
        var (window, _, _) = Open(expanded: false);

        CollapsedView view = Find<CollapsedView>(window);
        Button link = view.GetVisualDescendants().OfType<Button>().Last(b => b.Classes.Contains("link"));
        Rect bounds = new Rect(link.Bounds.Size).TransformToAABB(link.TransformToVisual(window)!.Value);
        ConnectorNode node = view.GetVisualDescendants().OfType<ConnectorNode>().First();
        double left = new Rect(node.Bounds.Size).TransformToAABB(node.TransformToVisual(window)!.Value).Left;

        Assert.Equal(16, window.Bounds.Height - bounds.Bottom, 0.5);
        Assert.True(left >= 16, $"the Simulator node starts at {left}");
        window.Close();
    }

    [AvaloniaFact]
    public void A_click_on_the_flight_plan_bubble_opens_the_full_view_on_the_Flight_Plan_tab_from_both_windows()
    {
        var (window, main, _) = Open(expanded: false);
        main.FlightPlanLoad.SetState(ConnectionState.Connected);
        Settle();

        // the compact window: its Flight Plan node is the last one
        ConnectorNode plan = Find<CollapsedView>(window).GetVisualDescendants().OfType<ConnectorNode>().Last();
        plan.GetVisualDescendants().OfType<Button>().First().Command!.Execute(null);
        Assert.True(main.IsExpanded);
        Assert.Equal(TabId.FlightPlan, main.SelectedTab);

        // the full window, from another tab
        main.GoTo(TabId.Home);
        Settle();
        ConnectorNode full = Find<ExpandedView>(window).GetVisualDescendants().OfType<ConnectorNode>().Last();
        full.GetVisualDescendants().OfType<Button>().First().Command!.Execute(null);
        Assert.Equal(TabId.FlightPlan, main.SelectedTab);
        window.Close();
    }

    [AvaloniaFact]
    public void The_onboarding_card_floats_in_the_middle_of_the_expanded_window_on_every_step()
    {
        var (window, main, _) = Open(expanded: false, onboarded: false);

        // not over the compact view: the window is the full one, with the view behind the scrim
        Assert.True(main.IsExpanded);
        Assert.True(window.Bounds.Width >= 900 && window.Bounds.Height >= 560, $"the window is {window.Bounds.Size}");
        Assert.Contains(window.GetVisualDescendants().OfType<ExpandedView>(), v => v.IsEffectivelyVisible);

        OnboardingViewModel onboarding = (OnboardingViewModel)main.Overlay!;
        onboarding.Nickname = "Maverick";
        onboarding.UsesSimbrief = true; // the longest first screen
        foreach (OnboardingStep step in Enum.GetValues<OnboardingStep>())
        {
            onboarding.Step = step;
            Settle();

            Border card = Find<JoinFS.UI.Views.Controls.ModalCard>(window).GetVisualDescendants().OfType<Border>().First();
            Rect bounds = new Rect(card.Bounds.Size).TransformToAABB(card.TransformToVisual(window)!.Value);
            Rect screen = new(window.Bounds.Size);
            Assert.True(screen.Contains(bounds.TopLeft) && screen.Contains(bounds.BottomRight), $"{step}: the card {bounds} runs out of the window {screen}");
            Assert.InRange(Math.Abs(screen.Center.X - bounds.Center.X), 0, 1);
            Assert.InRange(Math.Abs(screen.Center.Y - bounds.Center.Y), 0, 40); // the title bar sits above the middle of the window
            Snapshot(window, $"onboarding-{step}");
        }
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_labels_under_a_connector_are_centred_on_its_button_and_not_cut_short(bool expanded)
    {
        var (window, _, _) = Open(expanded);
        List<ConnectorNode> nodes = [.. window.GetVisualDescendants().OfType<ConnectorNode>().Where(n => n.IsEffectivelyVisible)];
        Assert.NotEmpty(nodes);

        foreach (ConnectorNode node in nodes)
        {
            Button button = node.GetVisualDescendants().OfType<Button>().First();
            double centre = button.TranslatePoint(new Point(button.Bounds.Width / 2, 0), window)!.Value.X;

            foreach (TextBlock label in node.GetVisualDescendants().OfType<TextBlock>().Where(t => !string.IsNullOrEmpty(t.Text)))
            {
                // a label that is given less room than its text overflows to one side, which is what looked off-centre
                Assert.True(label.Bounds.Width >= label.DesiredSize.Width - 0.5, $"'{label.Text}' is cut short ({label.Bounds.Width} < {label.DesiredSize.Width})");
                double labelCentre = label.TranslatePoint(new Point(label.Bounds.Width / 2, 0), window)!.Value.X;
                Assert.True(Math.Abs(labelCentre - centre) < 1.0, $"'{label.Text}' is centred at {labelCentre}, its button at {centre}");
            }
        }
        window.Close();
    }

    [AvaloniaFact]
    public void The_connector_buttons_keep_their_own_tooltip_and_add_the_shortcut_keys_when_it_is_on()
    {
        var (window, main, _) = Open(expanded: false);
        Button Network() => window.GetVisualDescendants().OfType<ConnectorNode>().Single(n => ReferenceEquals(n.DataContext, main.Network))
            .GetVisualDescendants().OfType<Button>().First();

        Assert.Equal("Connect to hub", ToolTip.GetTip(Network()));

        main.Settings.Shortcuts.Rows[(int)ShortcutAction.Network].Enabled = true;
        Settle();

        Assert.Equal("Connect to hub" + Environment.NewLine + "Shortcut: Ctrl+N", ToolTip.GetTip(Network()));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(TabId.Home)]
    [InlineData(TabId.Network)]
    [InlineData(TabId.Session)]
    [InlineData(TabId.Aircraft)]
    [InlineData(TabId.Objects)]
    [InlineData(TabId.Models)]
    [InlineData(TabId.FlightPlan)]
    [InlineData(TabId.Recorder)]
    [InlineData(TabId.Chat)]
    [InlineData(TabId.Monitor)]
    [InlineData(TabId.Settings)]
    public async Task Every_tab_renders_its_own_view_without_binding_errors(TabId tab)
    {
        Problems problems = new();
        Logger.Sink = problems;
        var (window, main, _) = Open(expanded: true);
        main.Hubs.Refresh();

        main.GoTo(tab);
        Settle();

        ContentControl content = window.GetVisualDescendants().OfType<ContentControl>().First(c => ReferenceEquals(c.Content, main.CurrentTab));
        Assert.NotNull(content.GetVisualDescendants().OfType<UserControl>().FirstOrDefault());
        Snapshot(window, $"tab-{tab}");

        Assert.Empty(problems.Messages);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(TabId.Network)]
    [InlineData(TabId.Session)]
    [InlineData(TabId.Aircraft)]
    [InlineData(TabId.Objects)]
    public void A_row_is_one_button_with_a_name_and_holds_no_other_control(TabId tab)
    {
        var (window, main, _) = Open(expanded: true);
        main.Hubs.Refresh();
        main.GoTo(tab);
        Settle();

        List<Button> rows = [.. window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("rowButton") && b.IsEffectivelyVisible)];
        Assert.NotEmpty(rows);
        foreach (Button row in rows)
        {
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(row)), "a row without a name is read as one blob");
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetHelpText(row)));
            Assert.Empty(row.GetVisualDescendants().OfType<Button>());
            Assert.Empty(row.GetVisualDescendants().OfType<CheckBox>());
        }
        window.Close();
    }

    [AvaloniaFact]
    public void A_settings_card_that_opens_below_the_fold_is_scrolled_into_view()
    {
        var (window, main, _) = Open(expanded: true);
        main.GoTo(TabId.Settings);
        Settle();
        ScrollViewer page = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Page");
        Assert.True(page.Extent.Height > page.Viewport.Height, "the test needs a page that scrolls");
        Assert.Equal(0, page.Offset.Y);

        main.Settings.HubMode.ToggleCommand.Execute(null); // the last of the everyday cards' successors: below the first screen
        Settle();

        Assert.True(page.Offset.Y > 0, "the opened card is out of sight");
        window.Close();
    }

    [AvaloniaFact]
    public void The_boxes_of_an_object_row_say_which_object_they_are_for()
    {
        var (window, main, _) = Open(expanded: true);
        main.GoTo(TabId.Objects);
        Settle();

        List<CheckBox> boxes = [.. window.GetVisualDescendants().OfType<CheckBox>()
            .Where(b => b.IsEffectivelyVisible && b.DataContext is JoinFS.UI.ViewModels.Tabs.ObjectRowViewModel)];
        Assert.Equal(main.Objects.Rows.Count * 3, boxes.Count);
        foreach (CheckBox box in boxes)
        {
            var row = (JoinFS.UI.ViewModels.Tabs.ObjectRowViewModel)box.DataContext!;
            string? name = AutomationProperties.GetName(box);
            Assert.Contains(row.Model, name!);
            Assert.Contains(row.Owner, name!);
        }
        window.Close();
    }

    [AvaloniaFact]
    public async Task Expanded_rows_and_every_settings_card_render_without_binding_errors()
    {
        Problems problems = new();
        Logger.Sink = problems;
        var (window, main, _) = Open(expanded: true);
        main.Hubs.Refresh();

        main.GoTo(TabId.Network);
        main.Hubs.Rows[0].ToggleExpandedCommand.Execute(null);
        Snapshot(window, "hubs-expanded");

        main.GoTo(TabId.Session);
        main.Session.Rows[1].ToggleExpandedCommand.Execute(null);
        main.Session.Rows[1].CockpitEntry = true;
        Snapshot(window, "session-expanded");

        main.GoTo(TabId.Aircraft);
        main.Aircraft.Rows[1].ToggleExpandedCommand.Execute(null);
        Snapshot(window, "aircraft-expanded");

        main.GoTo(TabId.Objects);
        main.Objects.ListIgnoredObjects = true;
        main.Objects.Rows[0].SelectCommand.Execute(null);
        main.Objects.Rows[0].Actions[1].Command.Execute(null);
        Snapshot(window, "objects-expanded");

        main.GoTo(TabId.Settings);
        foreach (var section in main.Settings.Sections)
        {
            section.ToggleCommand.Execute(null);
            Snapshot(window, $"settings-{section.Title.Split(' ')[0]}");
        }

        Assert.Empty(problems.Messages);
        window.Close();
    }

    [AvaloniaFact]
    public void Every_overlay_renders_on_top_of_the_window_without_binding_errors()
    {
        Problems problems = new();
        Logger.Sink = problems;
        var (window, main, rig) = Open(expanded: true);
        main.GoTo(TabId.Aircraft);

        (string Name, OverlayViewModel Overlay)[] overlays =
        [
            ("onboarding", new OnboardingViewModel(main.Profile, rig.Services.ModelScan, rig.Services.XPlaneScan, rig.Services.Hubs, false, () => false, rig.Platform, _ => { })),
            ("password", new PasswordPromptViewModel("Aidan's Hub", _ => Task.CompletedTask)),
            ("simbrief", new SimbriefPromptViewModel(_ => Task.CompletedTask)),
            ("substitute", new SubstituteViewModel(new JoinFS.UI.Models.ModelTarget("GC1a Swift (Factory)"), new JoinFS.UI.Models.ModelChoice("GC1a Swift - factory", "Factory"), rig.Services.Models)),
            ("height", new AdjustHeightViewModel(new JoinFS.UI.Models.HeightAdjustment("GC1a Swift (Factory)", 15), _ => { })),
            ("explain", new ExplainMatchViewModel(new JoinFS.UI.Models.MatchExplanation("A320", "Result: Default - matched 'GC1a Swift'", "The ICAO type was guessed from the title.", [new JoinFS.UI.Models.ExplainRow("Category", "SingleProp", "SingleProp (+60)", true), new JoinFS.UI.Models.ExplainRow("Livery", "Default", "Closest available")], ["1. Exact title match - not found.", "2. Category fallback - matched."], "Models come from the simulator.", "# Match Report - A320"), rig.Services.Models, rig.Platform)),
            ("variables", new VariablesOverlayViewModel("PMDG 777-200ER GE PMDG House", rig.Services.Variables, rig.Services.Models, rig.Platform)),
            ("scan", new ScanModelsViewModel(rig.Services.ModelScan, false, rig.Platform)),
            ("message", new MessageViewModel(null, "Invalid address. Use a name or an IP address with an optional port.")),
            ("about", new AboutViewModel(rig.Services.App, rig.Services.Updates.CheckForUpdate(), rig.Platform)),
            ("xplane-plugin", new InstallXPlanePluginViewModel(rig.Services.XPlanePlugin, rig.Platform)),
        ];

        foreach ((string name, OverlayViewModel overlay) in overlays)
        {
            main.ShowOverlay(overlay);
            Settle();
            Assert.True(main.IsOverlayOpen, name);
            Snapshot(window, $"overlay-{name}");
        }

        Assert.Empty(problems.Messages);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_update_card_keeps_its_buttons_inside_the_card_in_every_language(bool canInstall)
    {
        System.Globalization.CultureInfo before = JoinFS.UI.Localization.Loc.Culture;
        var (window, main, rig) = Open(expanded: false);
        try
        {
            foreach (string language in new[] { "", "de", "es", "fr", "it", "ko", "nl", "pt", "ru" })
            {
                // the card's texts are looked up when it is built, so the language is set first
                JoinFS.UI.Localization.Loc.Culture = language == "" ? System.Globalization.CultureInfo.InvariantCulture : System.Globalization.CultureInfo.GetCultureInfo(language);
                UpdateAvailableViewModel overlay = new(new UpdateInfo("0.0.4", "https://example.org/release", canInstall), rig.Platform, _ => true, () => { });
                main.ShowOverlay(overlay);
                Settle();

                Border card = Find<JoinFS.UI.Views.Overlays.UpdateAvailableView>(window).GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("dialog"));
                Rect inside = new Rect(card.Bounds.Size).Deflate(card.Padding);
                List<Button> buttons = [.. card.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible)];
                Assert.Equal(2, buttons.Count);
                // the collapsed window is 180 px high, and a card taller than it is cut off at the bottom
                Rect cardInWindow = new(card.TranslatePoint(new Point(0, 0), window)!.Value, card.Bounds.Size);
                Assert.True(cardInWindow.Top >= 0 && cardInWindow.Bottom <= window.Bounds.Height, $"the card spans {cardInWindow.Top}-{cardInWindow.Bottom} ({(language == "" ? "en" : language)}), the window 0-{window.Bounds.Height}");
                foreach (Button button in buttons)
                {
                    Rect bounds = new(button.TranslatePoint(new Point(0, 0), card)!.Value, button.Bounds.Size);
                    string what = $"'{button.Content}' ({(language == "" ? "en" : language)})";
                    Assert.True(button.Bounds.Width >= button.DesiredSize.Width - 0.5, $"{what} is cut short");
                    Assert.True(bounds.Left >= inside.Left - 0.5 && bounds.Right <= inside.Right + 0.5, $"{what} spans {bounds.Left}-{bounds.Right}, the card {inside.Left}-{inside.Right}");
                }
                Snapshot(window, $"update-{(canInstall ? "install" : "link")}-{(language == "" ? "en" : language)}");
                overlay.CloseCommand.Execute(null);
                Settle();
                Assert.False(main.IsOverlayOpen);
            }
        }
        finally
        {
            JoinFS.UI.Localization.Loc.Culture = before;
            window.Close();
        }
    }

    [AvaloniaFact]
    public void The_xplane_build_shows_its_settings_card_and_label_options()
    {
        Problems problems = new();
        Logger.Sink = problems;
        var (window, main, _) = Open(expanded: true, xplaneBuild: true);

        main.GoTo(TabId.Settings);
        main.Settings.XPlane.ToggleCommand.Execute(null);
        Snapshot(window, "settings-xplane-build");
        main.Settings.Simulator.ToggleCommand.Execute(null);
        Snapshot(window, "settings-xplane-build-simulator");

        main.Settings.Models.OpenModelScanningCommand.Execute(null);
        ((ScanXPlaneModelsViewModel)main.Overlay!).GenerateCsl = true;
        Snapshot(window, "overlay-scan-xplane");

        Assert.Empty(problems.Messages);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_joined_hub_that_is_not_in_the_book_shows_as_the_pickers_text()
    {
        Problems problems = new();
        Logger.Sink = problems;
        var (window, main, _) = Open(expanded: true);

        await main.Hubs.Rows.Single(r => r.Name == "Flight Unlimited Network").JoinCommand.ExecuteAsync(null);
        Settle();
        Snapshot(window, "picker-joined-hub");

        AutoCompleteBox picker = window.GetVisualDescendants().OfType<AutoCompleteBox>().First(c => c.IsEffectivelyVisible);
        Assert.Equal("Flight Unlimited Network", picker.Text);
        Assert.DoesNotContain(picker.ItemsSource!.Cast<object>(), i => i is JoinFS.UI.ViewModels.AddressBookRow { Name: "Flight Unlimited Network" });

        main.IsExpanded = false;
        Settle();
        Snapshot(window, "picker-joined-hub-collapsed");

        Assert.Empty(problems.Messages);
        window.Close();
    }

    [AvaloniaFact]
    public void The_first_run_card_shows_over_the_expanded_window_and_the_window_compacts_when_it_is_done()
    {
        Problems problems = new();
        Logger.Sink = problems;
        var (window, main, _) = Open(expanded: false, onboarded: false);

        Assert.IsType<OnboardingViewModel>(main.Overlay);
        Snapshot(window, "onboarding-expanded");

        OnboardingViewModel onboarding = (OnboardingViewModel)main.Overlay!;
        onboarding.Nickname = "Maverick";
        onboarding.NextCommand.Execute(null);
        onboarding.SkipCommand.Execute(null);
        Settle();

        Assert.False(main.IsOverlayOpen);
        Assert.False(main.IsExpanded);
        Assert.Contains(window.GetVisualDescendants().OfType<CollapsedView>(), v => v.IsEffectivelyVisible);
        Snapshot(window, "onboarding-done-collapsed");

        Assert.Empty(problems.Messages);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_failed_connection_shows_its_notice_under_the_strip(bool expanded)
    {
        Problems problems = new();
        Logger.Sink = problems;
        ScriptedLink sim = new(), net = new();
        ManualTime time = new();
        JoinFS.UI.Services.AppServices fakes = JoinFS.UI.Services.Fake.FakeServices.Create(TimeSpan.Zero, new JoinFS.UI.Services.UserSettings { Onboarded = true, Nickname = "HB-TDX" });
        MainViewModel main = new(fakes with { Simulator = sim, Network = net, Updates = new CurrentBuild() }, time);
        MainWindow window = new() { DataContext = main };
        if (expanded)
        {
            main.IsExpanded = true;
            window.Width = 1200;
            window.Height = 760;
        }
        window.Show();

        sim.State = ConnectionState.Connecting;
        main.Poll();
        sim.State = ConnectionState.Disconnected;
        main.Poll();
        time.Advance(TimeSpan.FromSeconds(2));
        main.Poll();
        Settle();

        Border notice = window.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("notice") && b.IsEffectivelyVisible);
        Assert.Contains("problem", notice.Classes);
        Snapshot(window, expanded ? "notice-expanded" : "notice-collapsed");

        // a slow join is amber, and its button says what a click does
        main.DismissNoticeCommand.Execute(null);
        net.State = ConnectionState.Connecting;
        main.Poll();
        time.Advance(TimeSpan.FromSeconds(16));
        main.Poll();
        Settle();
        Snapshot(window, expanded ? "notice-slow-expanded" : "notice-slow-collapsed");

        Assert.Empty(problems.Messages);
        window.Close();
    }
    [AvaloniaFact]
    public void Unticking_a_loaded_aircraft_shows_the_question_and_the_box_goes_back_if_it_is_cancelled()
    {
        UntickingAskedFirst();
    }

    private static void UntickingAskedFirst()
    {
        Problems problems = new();
        Logger.Sink = problems;
        var (window, main, _) = Open(expanded: true);
        main.SelectedTab = TabId.Recorder;
        Settle();

        CheckBox box = window.GetVisualDescendants().OfType<CheckBox>()
            .First(b => b.IsEffectivelyVisible && b.DataContext is JoinFS.UI.ViewModels.Tabs.LoadedAircraftViewModel && b.IsChecked == true);
        JoinFS.UI.ViewModels.Tabs.LoadedAircraftViewModel aircraft = (JoinFS.UI.ViewModels.Tabs.LoadedAircraftViewModel)box.DataContext!;

        box.IsChecked = false; // the user's click
        Settle();

        ConfirmViewModel ask = Assert.IsType<ConfirmViewModel>(main.Overlay);
        Assert.False(box.IsChecked, "the box shows what the user did while the question is open");
        Snapshot(window, "overlay-leave-out");

        ask.CloseCommand.Execute(null);
        WaitFor(aircraft.Answered);

        Assert.True(box.IsChecked);
        Assert.True(box.IsEnabled);

        box.IsChecked = false;
        Settle();
        ((ConfirmViewModel)main.Overlay!).YesCommand.Execute(null);
        WaitFor(aircraft.Answered);

        Assert.False(box.IsChecked);
        Assert.False(box.IsEnabled);
        Snapshot(window, "recorder-left-out");

        Assert.Empty(problems.Messages);
        window.Close();
    }
}
