using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JoinFS.UI.Localization;
using JoinFS.UI.Models;
using JoinFS.UI.Services;
using JoinFS.UI.ViewModels.Overlays;
using JoinFS.UI.ViewModels.Tabs;

namespace JoinFS.UI.ViewModels;

/// <summary>
/// The app shell: collapsed or expanded, the active tab, the overlay on top, and the three connectors.
/// Tabs reach it only through <see cref="IShell"/>.
/// </summary>
public sealed partial class MainViewModel : ObservableObject, IShell
{
    private readonly AppServices _services;
    private readonly TimeProvider _time;

    // The next Network connect, set by whoever asks for it (Join, hub row, Create mesh).
    private Func<CancellationToken, Task> _networkAction = _ => Task.CompletedTask;

    /// <param name="time">The clock for how long an attempt may be slow before the strip says so; the system's unless a test gives its own.</param>
    public MainViewModel(AppServices services, TimeProvider? time = null)
    {
        _services = services;
        _time = time ?? TimeProvider.System;

        Hints = new ShortcutHints();
        Profile = new ProfileViewModel(services.Settings);
        AddressBook = new AddressBookViewModel(services.AddressBook);

        Simulator = new ConnectionViewModel(ConnectionLabels.Simulator, services.Simulator.ConnectAsync, services.Simulator.DisconnectAsync,
            observed: services.Simulator.ReportsState, time: time);
        Network = new ConnectionViewModel(ConnectionLabels.Network, ct => _networkAction(ct), services.Network.DisconnectAsync,
            requestConnect: JoinSelectedAsync, observed: services.Network.ReportsState,
            // a session that asks for a password is left and joined again: that end is part of the conversation
            failureIsExpected: () => services.Network.PasswordRequestedBy is not null || Overlay is PasswordPromptViewModel, time: time);
        Simulator.PropertyChanged += OnConnectionChanged;
        Network.PropertyChanged += OnConnectionChanged;

        Home = new HomeViewModel(this, services.Session, services.Traffic, services.Platform, services.MapTiles);
        Hubs = new HubsViewModel(services.Hubs, services.Network, new TabShell(this, TabId.Network));
        Session = new SessionViewModel(services.Session, Hints);
        Aircraft = new AircraftViewModel(services.Traffic, services.Models, services.Variables, services.Platform, Profile,
            new TabShell(this, TabId.Aircraft), Hints);
        Objects = new ObjectsViewModel(services.Traffic, services.Models, Profile, this);
        ModelMatching = new ModelMatchingViewModel(services.Models, this);
        FlightPlan = new FlightPlanViewModel(services.FlightPlan, services.SimBrief, Profile, this);
        Recorder = new RecorderViewModel(services.Recorder, services.Traffic, services.Platform, this, Hints);
        Chat = new ChatViewModel(services.Chat);
        Monitor = new MonitorViewModel(services.Monitor, services.Platform);
        Settings = new SettingsViewModel(Profile, AddressBook, services.Preferences, services.Variables, services.Models, services.XPlanePlugin, services.XPlaneScan, services.ModelScan, this, services.Platform, () => Simulator.IsConnected, services.App.IsXPlaneBuild,
            services.Shortcuts, ApplyShortcuts, services.Atc);
        ApplyShortcuts(services.Shortcuts.Load());

        // the map follows the choice in Settings → User Interface
        Home.MapStyle = Settings.UserInterface.MapStyle;
        Settings.UserInterface.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UserInterfaceSettingsViewModel.MapStyle))
                Home.MapStyle = Settings.UserInterface.MapStyle;
            else if (e.PropertyName == nameof(UserInterfaceSettingsViewModel.AlwaysOnTop))
                foreach (TabWindowViewModel window in TabWindows)
                    window.RaiseAlwaysOnTopChanged();
        };

        // The strip's flight-plan button fetches from SimBrief. If a username is still needed the prompt comes first and
        // the import finishes after it, so this attempt ends "not loaded" and the import itself reports back through Imported.
        // That also covers an import started from the Flight Plan tab. The button makes what it fetches the user's plan at once, as the
        // old SimBrief button did; the tab's own link only shows it. Clicking "Loaded" forgets the fetch, the plan stays.
        FlightPlanLoad = new ConnectionViewModel(ConnectionLabels.FlightPlan, async _ =>
            {
                if (!await FlightPlan.TryImportFromSimbriefAsync(commit: true))
                    throw new OperationCanceledException();
            },
            disconnect: () =>
            {
                services.SimBrief.Reset();
                return Task.CompletedTask;
            },
            observed: services.SimBrief.ReportsState);
        FlightPlan.Imported += (_, _) => FlightPlanLoad.SetState(ConnectionState.Connected);
        // A plan saved from the tab is loaded too, whatever it came from; a cleared one is not.
        FlightPlan.Saved += (_, filled) => FlightPlanLoad.SetState(filled ? ConnectionState.Connected : ConnectionState.Disconnected);

        // Save in the Session tab changes the address book; the strip's hub picker has to show it.
        Session.AddressBookChanged += (_, _) => AddressBook.Reload();
        Hubs.AddressBookChanged += (_, _) => AddressBook.Reload();

        NavItems =
        [
            new(this, TabId.Home, Loc.T("Home"), "IconHome"),
            new(this, TabId.Network, Loc.T("Network Hubs"), "IconHubs"),
            new(this, TabId.Session, Loc.T("Session"), "IconSession"),
            new(this, TabId.Aircraft, Loc.T("Aircraft"), "IconAircraft"),
            new(this, TabId.Objects, Loc.T("Objects"), "IconObjects"),
            new(this, TabId.Models, Loc.T("Model Matching"), "IconModels"),
            new(this, TabId.FlightPlan, Loc.T("Flight Plan"), "IconFlightPlan"),
            new(this, TabId.Recorder, Loc.T("Recorder"), "IconRecorder"),
            new(this, TabId.Chat, Loc.T("Chat"), "IconChat"),
            new(this, TabId.Monitor, Loc.T("Monitor"), "IconMonitor"),
            new(this, TabId.Settings, Loc.T("Settings"), "IconSettings"),
        ];

        _hasNewChat = services.Chat.HasUnread;
        _chatArrivals = services.Chat.Arrivals;
        RefreshNav();

        // A new user is welcomed over the full view, which has room for the card. It compacts the window when it is done.
        if (!Profile.Onboarded)
        {
            IsExpanded = true;
            ShowOverlay(new OnboardingViewModel(Profile, services.ModelScan, services.XPlaneScan, services.Hubs, services.App.IsXPlaneBuild,
                () => Simulator.IsConnected, services.Platform, OnOnboarded));
        }
    }

    public ProfileViewModel Profile { get; }
    public AddressBookViewModel AddressBook { get; }

    /// <summary>The keys of the shortcuts, which the buttons name in their tooltips.</summary>
    public ShortcutHints Hints { get; }


    public ConnectionViewModel Simulator { get; }
    public ConnectionViewModel Network { get; }
    public ConnectionViewModel FlightPlanLoad { get; }

    /// <summary>
    /// What the Simulator and Network buttons have to say besides their state (why an attempt failed, that a connection was lost, that a
    /// join gets no answer), one line each, or null. Shown under the strip, so it is seen whatever tab is open.
    /// </summary>
    public string? Notice
    {
        get
        {
            string?[] lines = [Simulator.Detail, ScanNotice, _status, Network.Detail];
            string text = string.Join(Environment.NewLine, lines.Where(l => l is not null));
            return text.Length == 0 ? null : text;
        }
    }

    public bool HasNotice => Notice is not null;

    /// <summary>True when the notice is about something that went wrong, false when it only says an attempt is slow or work is going on.</summary>
    public bool NoticeIsProblem => Simulator.DetailIsProblem || Network.DetailIsProblem;

    // A scan of the models takes many seconds, and the automatic join waits for it, so the notice tells what is going on.
    // It goes by itself when the scan ends; the dismiss button hides it until then.
    private bool _scanning;
    private bool _scanDismissed;

    // What the app said that needs no answer (a scan found 120 models): shown in the strip, and gone after StatusSeconds.
    private const int StatusSeconds = 5;
    private string? _status;
    private DateTimeOffset _statusUntil;

    private void FollowStatus()
    {
        if (_services.Messages.TakeStatus() is { Length: > 0 } status)
        {
            _status = status;
            _statusUntil = _time.GetUtcNow().AddSeconds(StatusSeconds);
            RaiseNoticeChanged();
        }
        else if (_status is not null && _time.GetUtcNow() >= _statusUntil)
        {
            _status = null;
            RaiseNoticeChanged();
        }
    }

    private string? ScanNotice => _scanning && !_scanDismissed ? Loc.T("Scanning for models...") : null;

    private void FollowScan()
    {
        bool scanning = _services.Models.IsScanning;
        if (scanning == _scanning)
            return;

        _scanning = scanning;
        _scanDismissed = false;
        RaiseNoticeChanged();
    }

    private void OnConnectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ConnectionViewModel.Detail))
            RaiseNoticeChanged();
        else if (sender == Network && e.PropertyName is nameof(ConnectionViewModel.IsDisconnected))
            OnPropertyChanged(nameof(HubPickerTip));
    }

    /// <summary>Why the hub picker is inactive: the network joined the hub that was picked, so another can only be picked after leaving it.</summary>
    public string? HubPickerTip => Network.IsDisconnected ? null : Loc.T("To change the hub, disconnect the network first.");

    private void RaiseNoticeChanged()
    {
        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(HasNotice));
        OnPropertyChanged(nameof(NoticeIsProblem));
    }

    [RelayCommand]
    private void DismissNotice()
    {
        Simulator.DismissDetail();
        Network.DismissDetail();
        _scanDismissed = true;
        _status = null;
        RaiseNoticeChanged();
    }

    public HomeViewModel Home { get; }
    public HubsViewModel Hubs { get; }
    public SessionViewModel Session { get; }
    public AircraftViewModel Aircraft { get; }
    public ObjectsViewModel Objects { get; }
    public ModelMatchingViewModel ModelMatching { get; }
    public FlightPlanViewModel FlightPlan { get; }
    public RecorderViewModel Recorder { get; }
    public ChatViewModel Chat { get; }
    public MonitorViewModel Monitor { get; }
    public SettingsViewModel Settings { get; }

    public IReadOnlyList<NavItemViewModel> NavItems { get; }

    public string SessionLabel => _services.App.SessionLabel;
    public string Version => _services.App.Version;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCollapsed), nameof(ShowChatBadge), nameof(ShowUpdateBadge))]
    private bool _isExpanded;

    public bool IsCollapsed => !IsExpanded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentTab))]
    private TabId _selectedTab = TabId.Home;

    /// <summary>
    /// The view model of the active tab, or what says that the tab is open in a window of its own. The view picks its screen from
    /// the type.
    /// </summary>
    public object CurrentTab => WindowOf(SelectedTab)?.Placeholder ?? TabContent(SelectedTab);

    private object TabContent(TabId tab) => tab switch
    {
        TabId.Home => Home,
        TabId.Network => Hubs,
        TabId.Session => Session,
        TabId.Aircraft => Aircraft,
        TabId.Objects => Objects,
        TabId.Models => ModelMatching,
        TabId.FlightPlan => FlightPlan,
        TabId.Recorder => Recorder,
        TabId.Chat => Chat,
        TabId.Monitor => Monitor,
        _ => Settings,
    };

    /// <summary>Unread chat. Shows the dot in the sidebar, and in the title bar while the window is collapsed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChatBadge))]
    private bool _hasNewChat;

    public bool ShowChatBadge => IsCollapsed && HasNewChat;

    /// <summary>
    /// A newer release exists and the startup card about it was closed. Shows the reminder in the title bar while the window is
    /// collapsed, and by the version in the sidebar while it is expanded. It stays until the app is restarted on the new version.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowUpdateBadge))]
    private bool _hasUpdateReminder;

    public bool ShowUpdateBadge => IsCollapsed && HasUpdateReminder;

    // The release check runs in the background, so it is asked at each poll until it has an answer. The card is shown once per run.
    // the release the update card was shown for; a newer one found later in the same run is announced again
    private string? _announcedUpdate;

    /// <summary>The app should close: an update's installer was started and waits for it. The window closes, and with it JoinFS.</summary>
    public event EventHandler? ExitRequested;

    /// <summary>The one card open, over the main window or over the window of the tab that opened it (<see cref="OverlayTab"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverlayOpen), nameof(MainOverlay), nameof(IsMainOverlayOpen))]
    private OverlayViewModel? _overlay;

    public bool IsOverlayOpen => Overlay is not null;

    /// <summary>The undocked tab whose window shows <see cref="Overlay"/>, or null when the main window shows it.</summary>
    public TabId? OverlayTab { get; private set; }

    /// <summary>The card drawn over the main window: <see cref="Overlay"/> unless a tab window shows it.</summary>
    public OverlayViewModel? MainOverlay => OverlayTab is null ? Overlay : null;

    public bool IsMainOverlayOpen => MainOverlay is not null;

    partial void OnOverlayChanged(OverlayViewModel? value)
    {
        if (value is null)
            OverlayTab = null;
        foreach (TabWindowViewModel window in TabWindows)
            window.RaiseOverlayChanged();
    }

    // ---- Tabs in windows of their own

    /// <summary>The tabs open in windows of their own, in the order they were undocked. The main window opens and closes the windows.</summary>
    public ObservableCollection<TabWindowViewModel> TabWindows { get; } = [];

    /// <summary>The tabs that can be shown in a window of their own: the lists a pilot may want to keep an eye on beside the simulator.</summary>
    public static bool CanUndock(TabId tab) => tab is TabId.Network or TabId.Session or TabId.Aircraft or TabId.Monitor;

    public bool IsUndocked(TabId tab) => WindowOf(tab) is not null;

    private TabWindowViewModel? WindowOf(TabId tab) => TabWindows.FirstOrDefault(w => w.Tab == tab);

    /// <summary>Opens <paramref name="tab"/> in a window of its own, or brings that window to the front when it has one already.</summary>
    [RelayCommand]
    public void Undock(TabId tab)
    {
        if (!CanUndock(tab))
            return;
        if (WindowOf(tab) is { } open)
        {
            open.ActivateCommand.Execute(null);
            return;
        }

        string label = NavItems.Single(n => n.Tab == tab).Label;
        TabWindows.Add(new TabWindowViewModel(this, tab, label, TabContent(tab)));
        SaveUndockedTabs();
        if (SelectedTab == tab)
            OnPropertyChanged(nameof(CurrentTab));
        RefreshTab(tab); // the window opens on what is true now
    }

    /// <summary>Undocks the tabs that were in windows of their own when the app last closed. Call it once, when the main window has opened.</summary>
    public void RestoreUndockedTabs()
    {
        foreach (TabId tab in Profile.UndockedTabs.ToList())
            Undock(tab);
    }

    // True once the app is closing: its tab windows close with it, and that must not count as putting them back.
    private bool _shuttingDown;

    /// <summary>
    /// The main window is closing, and the tab windows with it. The tabs that are undocked now stay so for the next run, rather than being
    /// saved as put back by their windows closing.
    /// </summary>
    public void OnShutdown() => _shuttingDown = true;

    private void SaveUndockedTabs()
    {
        if (!_shuttingDown)
            Profile.SaveUndockedTabs(TabWindows.Select(w => w.Tab));
    }

    /// <summary>
    /// Puts <paramref name="tab"/> back in the main window. With <paramref name="show"/> the main window opens it; otherwise (its window
    /// was closed) the main window stays as it is. A card the tab had open is closed with its window.
    /// </summary>
    public void Dock(TabId tab, bool show)
    {
        if (WindowOf(tab) is not { } window)
            return;

        if (OverlayTab == tab)
            Overlay?.Close();
        TabWindows.Remove(window);
        SaveUndockedTabs();
        if (SelectedTab == tab)
            OnPropertyChanged(nameof(CurrentTab));
        if (show)
            GoTo(tab);
    }

    private PasswordPromptViewModel? _passwordPrompt;

    // How long the label of a joined hub may outlive a network that never started, in polls (about three seconds).
    private const int LabelGracePolls = 12;
    private bool _labelSawNetwork;
    private int _labelIdlePolls;

    private void ShowJoinedHubLabel(string name)
    {
        _labelSawNetwork = false;
        _labelIdlePolls = 0;
        AddressBook.ShowTransient(name);
    }

    private void ClearJoinedHubLabel() => AddressBook.ClearTransient();

    /// <summary>
    /// The label belongs to the hub that was joined, so it goes when the network has left it. A join takes a moment to show
    /// as connecting, so the network must have been seen on its way, or the grace has run out, before "disconnected" counts.
    /// </summary>
    private void FollowJoinedHubLabel()
    {
        if (AddressBook.TransientLabel is null)
            return;

        if (!Network.IsDisconnected)
        {
            _labelSawNetwork = true;
            _labelIdlePolls = 0;
        }
        else if (_labelSawNetwork || ++_labelIdlePolls > LabelGracePolls)
        {
            ClearJoinedHubLabel();
        }
    }
    private int _polls;

    // ---- after the first-run card

    // The hub the new user picked, to join once the simulator is connected and the models are scanned, as the automatic join of a
    // later launch does. Null when none is waiting.
    private AddressBookEntry? _firstHub;
    private int _firstHubPolls;

    // About two seconds: a scan that was just asked for has begun by then, so "not scanning" means it is done.
    private const int FirstHubSettlePolls = 8;

    /// <summary>
    /// The card is done: the window compacts (in the XPLANE build after the plugin question, when there is one), the SimBrief plan is fetched when there is a username, and the hub picked is remembered as the
    /// one the strip joins and the next launch joins by itself. The simulator connects and the models scan by themselves (the scan was asked
    /// for as the card closed), so the hub is joined later, from <see cref="Poll"/>.
    /// </summary>
    private void OnOnboarded(HubInfo? hub)
    {
        // The XPLANE build asks for its plugin first when it could not install it by itself (at the first run, or for the scan the card
        // just started), over the full view, which has room for the card; the window compacts once it is answered.
        if (_services.App.IsXPlaneBuild && _services.XPlanePlugin.TakeInstallRequest())
        {
            var offer = new InstallXPlanePluginViewModel(_services.XPlanePlugin, _services.Platform);
            offer.CloseRequested += (_, _) => IsExpanded = false;
            ShowOverlay(offer);
        }
        else
        {
            IsExpanded = false;
        }

        if (Profile.HasSimbriefUsername)
            _ = FlightPlanLoad.ConnectAsync();

        if (hub is null)
            return;

        // In the address book and picked, so it is what the Network button joins and what a later launch joins on its own.
        _services.Hubs.SetSaved(hub.Id, true);
        AddressBook.Reload();
        if (!AddressBook.Select(hub.Name))
            return;

        // With the simulator not connected yet the app's own join takes the hub when it connects; only a simulator that is already
        // connected has passed that moment.
        if (_services.App.IsXPlaneBuild || Simulator.IsConnected)
        {
            _firstHub = new AddressBookEntry(hub.Name, hub.Address, RequiresPassword: hub.Status == HubStatus.Password);
            _firstHubPolls = 0;
        }
    }

    private void JoinFirstHubWhenReady()
    {
        if (_firstHub is null || ++_firstHubPolls < FirstHubSettlePolls)
            return;
        if (!_services.App.IsXPlaneBuild && !Simulator.IsConnected)
            return;
        if (_services.Models.IsScanning)
            return;

        AddressBookEntry hub = _firstHub;
        _firstHub = null;
        // the app's own join may have been quicker
        if (Network.IsDisconnected)
            _ = JoinAsync(hub);
    }

    // The live lists are re-read once a second (every fourth poll) and only while they are on screen.
    private const int LiveListEvery = 4;

    /// <summary>
    /// Brings what the live app does by itself onto the screen: the state of the Simulator and Network buttons, and a hub asking for its
    /// password. Call it regularly from the UI thread (every quarter of a second is plenty). Does nothing new on the fakes.
    /// </summary>
    public void Poll()
    {
        _services.Simulator.Poll();
        _services.Network.Poll();
        _services.SimBrief.Poll();
        Simulator.Sync(_services.Simulator.State);
        Network.Sync(_services.Network.State);
        FlightPlanLoad.Sync(_services.SimBrief.State);
        // the strip shows the plan's airports from the tab in either view, so the tab follows the live plan even when it
        // is not on screen - after an aircraft change the strip would otherwise go on showing the previous route
        if (!(IsExpanded && SelectedTab == TabId.FlightPlan))
            FlightPlan.Refresh();
        FollowScan();
        FollowStatus();
        ShowPasswordRequest();
        ShowAppMessage();
        OfferPluginInstall();
        AnnounceUpdate();
        FollowJoinedHubLabel();
        JoinFirstHubWhenReady();
        Hubs.SyncJoined();
        FollowChat();

        // the playhead moves as the take plays, so the transport is read every time while it is shown
        if (IsExpanded && SelectedTab == TabId.Recorder)
            Recorder.Refresh();

        if (++_polls % LiveListEvery == 0)
        {
            RefreshVisibleTab();
            (Overlay as OnboardingViewModel)?.Refresh();
        }
    }

    /// <summary>
    /// The chat is read often while it is on screen (what is said should appear as it is said), and it is all read there. Elsewhere only
    /// whether something came that has not been seen is asked, for the dot.
    /// </summary>
    private void FollowChat()
    {
        // Whatever the window shows, a message that comes in live is announced by a chime.
        int arrivals = _services.Chat.Arrivals;
        if (arrivals != _chatArrivals)
        {
            _chatArrivals = arrivals;
            _services.Platform.PlayChime();
        }

        if (IsExpanded && SelectedTab == TabId.Chat)
        {
            ChatSeen();
            Chat.Refresh();
        }
        else
        {
            if (_chatOpen)
            {
                _chatOpen = false;
                Chat.Close();
            }
            HasNewChat = _services.Chat.HasUnread;
        }
    }

    // The chat is on screen: what is in it counts as read. When it was just opened, the chat first marks where the unseen lines start.
    private bool _chatOpen;
    private int _chatArrivals;

    private void ChatSeen()
    {
        if (!_chatOpen)
        {
            _chatOpen = true;
            Chat.Open(_services.Chat.ReadUpTo);
        }
        _services.Chat.MarkRead();
        HasNewChat = false;
    }

    /// <summary>
    /// Reads the live data of the tabs that are on screen: the one the main window shows and those in windows of their own. Nothing is
    /// read for a tab nobody is looking at.
    /// </summary>
    private void RefreshVisibleTab()
    {
        foreach (TabWindowViewModel window in TabWindows)
            RefreshTab(window.Tab);
        if (IsExpanded && !IsUndocked(SelectedTab))
            RefreshTab(SelectedTab);
    }

    private void RefreshTab(TabId tab)
    {
        switch (tab)
        {
            case TabId.Home:
                Home.Refresh();
                break;
            case TabId.Network:
                Hubs.Refresh();
                break;
            case TabId.Session:
                Session.Refresh();
                break;
            case TabId.Aircraft:
                Aircraft.Refresh();
                break;
            case TabId.Models:
                ModelMatching.Refresh();
                break;
            case TabId.Monitor:
                Monitor.Refresh();
                break;
            case TabId.Recorder:
                Recorder.Refresh();
                break;
            case TabId.FlightPlan:
                FlightPlan.Refresh();
                break;
            case TabId.Settings:
                // The files are asked of the simulator, so only while the card that lists them is open.
                if (Settings.Variables.IsOpen)
                    Settings.Variables.Refresh();
                if (Settings.Atc.IsOpen)
                    Settings.Atc.Refresh();
                break;
            case TabId.Objects:
                Objects.Refresh();
                break;
        }
    }

    // ---- the keyboard shortcuts

    private void ApplyShortcuts(IEnumerable<ShortcutBinding> bindings)
    {
        Hints.Update(bindings);
        Simulator.ShortcutHint = Hints.Simulator;
        Network.ShortcutHint = Hints.Network;
    }

    /// <summary>
    /// Does what the shortcuts that were pressed since the last call ask for. Call it about ten times a second from the UI thread: the
    /// keys are asked of the system, so a key tapped between two calls would be missed (the poll above is too slow for that).
    /// </summary>
    /// <returns>Done when what the shortcuts started is done. The caller need not wait: a connect can take a while.</returns>
    public Task PollShortcuts()
    {
        List<Task> started = [];
        foreach (ShortcutAction action in _services.Shortcuts.TakePressed())
        {
            // while the keys of a shortcut are being chosen, pressing them must not run it
            if (Overlay is ShortcutCaptureViewModel)
                continue;
            started.Add(RunShortcutAsync(action));
        }
        return Task.WhenAll(started);
    }

    private async Task RunShortcutAsync(ShortcutAction action)
    {
        switch (action)
        {
            case ShortcutAction.Network:
                await Network.ToggleAsync();
                break;
            case ShortcutAction.Simulator:
                await Simulator.ToggleAsync();
                break;
            case ShortcutAction.AllowShared:
                Session.ToggleCockpitEntryOfOpenRow();
                break;
            case ShortcutAction.HandOver:
                Session.ToggleHandOverOfOpenRow();
                break;
            case ShortcutAction.EnterCockpit:
                Aircraft.EnterCockpitOfOpenRow();
                break;
            case ShortcutAction.Follow:
                Aircraft.FollowOpenRow();
                break;
            case ShortcutAction.Record:
                Recorder.HotkeyRecord();
                break;
            case ShortcutAction.Overdub:
                Recorder.HotkeyOverdub();
                break;
            case ShortcutAction.Stop:
                Recorder.HotkeyStop();
                break;
            case ShortcutAction.Replay:
                Recorder.HotkeyReplay();
                break;
        }
    }

    private void ShowPasswordRequest()
    {
        string? hub = _services.Network.PasswordRequestedBy;
        if (hub is null)
            return;

        // Asked already and still showing; or the user is in the middle of something else, so ask again at the next poll.
        if (_passwordPrompt is not null && ReferenceEquals(Overlay, _passwordPrompt))
            return;
        if (Overlay is not null)
            return;

        _passwordPrompt = new PasswordPromptViewModel(
            hub,
            password =>
            {
                _services.Network.SubmitPassword(password);
                return Task.CompletedTask;
            },
            onCancel: _services.Network.CancelPasswordRequest);
        ShowOverlay(_passwordPrompt);
    }

    /// <summary>
    /// What the old forms showed in a message box. It waits while another card is open, so as not to cover what the user is doing, and
    /// stays in the app until then.
    /// </summary>
    private void ShowAppMessage()
    {
        if (Overlay is not null)
            return;

        if (_services.Messages.TakeMessage() is { Length: > 0 } message)
            ShowOverlay(new MessageViewModel(null, message));
    }

    /// <summary>
    /// The XPLANE build asks for the plugin when it needs one (none or an outdated one is found, a first run, a scan of an X-Plane folder
    /// without it) and could not install it by itself. Like a message, it waits while another card is open.
    /// </summary>
    private void OfferPluginInstall()
    {
        if (Overlay is not null || !_services.App.IsXPlaneBuild)
            return;

        if (_services.XPlanePlugin.TakeInstallRequest())
            ShowOverlay(new InstallXPlanePluginViewModel(_services.XPlanePlugin, _services.Platform));
    }

    /// <summary>
    /// Tells the user once per release that a newer one exists. Like a message, it waits while another card is open (the first-run card
    /// included), so as not to cover what the user is doing.
    /// </summary>
    private void AnnounceUpdate()
    {
        if (Overlay is not null)
            return;

        if (_services.Updates.CheckForUpdate() is not { } update || update.Version == _announcedUpdate)
            return;

        _announcedUpdate = update.Version;
        ShowOverlay(new UpdateAvailableViewModel(update, _services.Platform, InstallUpdate, () => HasUpdateReminder = true));
    }

    /// <summary>The card's "Install": the installer starts and waits for JoinFS to close, so the app closes.</summary>
    private bool InstallUpdate(UpdateInfo update)
    {
        if (!_services.Updates.StartInstall(update))
            return false;
        ExitRequested?.Invoke(this, EventArgs.Empty);
        return true;
    }

    partial void OnIsExpandedChanged(bool value) => RefreshVisibleTab();

    partial void OnSelectedTabChanged(TabId value)
    {
        RefreshNav();
        RefreshVisibleTab(); // a tab opens on what is true now, not on what it saw last
    }
    partial void OnHasNewChatChanged(bool value) => RefreshNav();

    [RelayCommand]
    private void ToggleExpand() => IsExpanded = !IsExpanded;

    [RelayCommand]
    private void OpenChat() => GoTo(TabId.Chat);

    /// <summary>What a click on the strip's Flight Plan bubble does: open the full view on the Flight Plan tab.</summary>
    [RelayCommand]
    private void OpenFlightPlan() => GoTo(TabId.FlightPlan);

    [RelayCommand]
    private void OpenAbout() =>
        ShowOverlay(new AboutViewModel(_services.App, _services.Updates.CheckForUpdate(), _services.Platform));

    /// <summary>What the strip's Network button does while disconnected: join what the picker says, a pick or text typed in it.</summary>
    private Task JoinSelectedAsync() =>
        AddressBook.JoinTarget is { } target ? JoinAsync(target) : Task.CompletedTask;

    // --- IShell ---

    /// <summary>Opens <paramref name="tab"/>. A tab in a window of its own stays there, and that window comes to the front.</summary>
    public void GoTo(TabId tab)
    {
        IsExpanded = true; // first, so the tab that opens sees a window that is showing it
        SelectedTab = tab;
        if (tab == TabId.Chat)
            ChatSeen();
        WindowOf(tab)?.ActivateCommand.Execute(null);
    }

    public void ShowOverlay(OverlayViewModel overlay) => ShowOverlay(overlay, from: null);

    /// <summary>Shows <paramref name="overlay"/> over the window that shows tab <paramref name="from"/>: its own window while it is undocked, the main window otherwise.</summary>
    internal void ShowOverlay(OverlayViewModel overlay, TabId? from)
    {
        overlay.CloseRequested += OnOverlayCloseRequested;
        // set before the overlay, so the windows know where it goes when they hear of it
        OverlayTab = from is { } tab && IsUndocked(tab) ? tab : null;
        Overlay = overlay;
    }

    public Task JoinAsync(AddressBookEntry hub) => JoinAsync(hub, from: null);

    /// <param name="from">The tab that asked: the password prompt goes over the window that shows it.</param>
    internal async Task JoinAsync(AddressBookEntry hub, TabId? from)
    {
        if (Network.IsConnecting)
            return;

        if (hub.RequiresPassword)
        {
            ShowOverlay(new PasswordPromptViewModel(hub.Name, password => ConnectToAsync(hub, password)), from);
            return;
        }
        await ConnectToAsync(hub, password: null);
    }

    // True from the moment a mesh of our own was asked for until a hub is joined again: the picker's hub is not what is connected then.
    private bool _onOwnMesh;

    public bool OnOwnMesh => Network.IsConnected && _onOwnMesh;

    public string? JoinedHubName =>
        Network.IsConnected && !_onOwnMesh ? AddressBook.TransientLabel ?? AddressBook.Selected?.Name : null;

    public async Task LeaveAsync()
    {
        if (Network.IsConnected)
            await Network.DisconnectAsync();
        Hubs.SyncJoined();
    }

    public async Task<string?> CreateMeshAsync()
    {
        if (Network.IsConnecting)
            return null;

        _onOwnMesh = true;
        // A mesh of your own is not a hub of the directory: the picker says so, in place of a hub's name, until the network leaves it.
        ShowJoinedHubLabel(Loc.T("Own mesh"));

        string? code = null;
        _networkAction = async ct => code = await _services.Network.CreateMeshAsync(ct);
        if (Network.IsConnected)
            await Network.DisconnectAsync();
        await Network.ConnectAsync();
        return code;
    }

    private async Task ConnectToAsync(AddressBookEntry hub, string? password)
    {
        _onOwnMesh = false;

        // The picker shows the hub that was joined: its entry when the address book has it, otherwise just its name as the current text.
        if (AddressBook.Select(hub.Name))
            ClearJoinedHubLabel();
        else
            ShowJoinedHubLabel(hub.Name);
        _networkAction = ct => _services.Network.JoinAsync(hub, password, ct);

        if (Network.IsConnected)
            await Network.DisconnectAsync();
        await Network.ConnectAsync();
        Hubs.SyncJoined();
    }

    private void OnOverlayCloseRequested(object? sender, EventArgs e)
    {
        if (sender is not OverlayViewModel overlay)
            return;
        overlay.CloseRequested -= OnOverlayCloseRequested;
        // Another overlay may already have replaced this one (a prompt that opens the next step).
        if (ReferenceEquals(Overlay, overlay))
            Overlay = null;
    }

    private void RefreshNav()
    {
        foreach (NavItemViewModel item in NavItems)
        {
            item.IsActive = item.Tab == SelectedTab;
            item.ShowBadge = item.Tab == TabId.Chat && HasNewChat;
        }
    }
}
