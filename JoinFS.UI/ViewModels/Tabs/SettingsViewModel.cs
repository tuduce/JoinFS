using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JoinFS.UI.Localization;
using JoinFS.UI.Models;
using JoinFS.UI.Services;
using JoinFS.UI.ViewModels.Overlays;

namespace JoinFS.UI.ViewModels.Tabs;

/// <summary>One accordion card. The parent keeps at most one open.</summary>
public abstract partial class SettingsSectionViewModel : ObservableObject
{
    private readonly Action<SettingsSectionViewModel> _toggle;

    protected SettingsSectionViewModel(string title, Action<SettingsSectionViewModel> toggle)
    {
        Title = title;
        _toggle = toggle;
    }

    public string Title { get; }

    [ObservableProperty]
    private bool _isOpen;

    [RelayCommand]
    private void Toggle() => _toggle(this);
}

/// <summary>
/// The Preferences being edited, shared by the cards, and the store they are saved to. A card saves as soon as one of its
/// settings changes, so nothing is lost by closing the window.
/// </summary>
internal sealed class PreferencesSession(IPreferencesStore store)
{
    public Preferences Current { get; } = store.Load();

    public void Commit() => store.Save(Current.Clone());
}

/// <summary>A card whose settings are Preferences: any change of one of them is written to the shared session and saved.</summary>
public abstract class PersistedSettingsSectionViewModel : SettingsSectionViewModel
{
    private readonly PreferencesSession _preferences;

    private protected PersistedSettingsSectionViewModel(string title, Action<SettingsSectionViewModel> toggle, PreferencesSession preferences)
        : base(title, toggle) => _preferences = preferences;

    /// <summary>The Preferences as they are now. Cards read their starting values from it.</summary>
    private protected Preferences Prefs => _preferences.Current;

    /// <summary>True for a property that is one of the card's settings, not for a label or a flag that only drives the view.</summary>
    private protected abstract bool Persists(string? property);

    /// <summary>Copies the card's settings to <paramref name="into"/>. False when they cannot be saved as they are, so nothing is saved.</summary>
    private protected abstract bool Write(Preferences into);

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (Persists(e.PropertyName) && Write(_preferences.Current))
            _preferences.Commit();
    }
}

/// <summary>The settings about the pilot, not the simulator: the nickname and the SimBrief account.</summary>
public sealed partial class ProfileSettingsViewModel : PersistedSettingsSectionViewModel
{
    internal ProfileSettingsViewModel(Action<SettingsSectionViewModel> toggle, PreferencesSession preferences, ProfileViewModel profile)
        : base(Loc.T("Profile"), toggle, preferences)
    {
        Profile = profile;
        _autoImportSimbrief = Prefs.AutoImportSimbrief;
    }

    /// <summary>Nickname and SimBrief username live in the profile, so Onboarding, Flight Plan and this card share them.</summary>
    public ProfileViewModel Profile { get; }

    [ObservableProperty] private bool _autoImportSimbrief;

    private protected override bool Persists(string? property) => property is nameof(AutoImportSimbrief);

    private protected override bool Write(Preferences p)
    {
        p.AutoImportSimbrief = AutoImportSimbrief;
        return true;
    }
}

public sealed partial class SimulatorSettingsViewModel : PersistedSettingsSectionViewModel
{
    // Same bounds as the WinForms track bars.
    public const int CircleMinNm = 2, CircleMaxNm = 600;
    public const int FollowMinM = 20, FollowMaxM = 1000;

    internal SimulatorSettingsViewModel(Action<SettingsSectionViewModel> toggle, PreferencesSession preferences, bool isXPlaneBuild)
        : base(Loc.T("Simulator"), toggle, preferences)
    {
        IsXPlaneBuild = isXPlaneBuild;

        Preferences p = Prefs;
        _connectOnLaunch = p.ConnectOnLaunch;
        _elevationCorrection = p.ElevationCorrection;
        _circleOfActivityNm = Math.Clamp(p.CircleOfActivityNm, CircleMinNm, CircleMaxNm);
        _followDistanceM = Math.Clamp(p.FollowDistanceM, FollowMinM, FollowMaxM);
        _showNickname = p.ShowNickname;
        _showCallsign = p.ShowCallsign;
        _showDistance = p.ShowDistance;
        _showAltitude = p.ShowAltitude;
        _showSpeed = p.ShowSpeed;
        _labelColor = p.LabelColor;
    }

    private protected override bool Persists(string? property) =>
        property is nameof(ConnectOnLaunch) or nameof(ElevationCorrection) or nameof(CircleOfActivityNm) or nameof(FollowDistanceM)
            or nameof(ShowNickname) or nameof(ShowCallsign) or nameof(ShowDistance) or nameof(ShowAltitude) or nameof(ShowSpeed)
            or nameof(LabelColor);

    private protected override bool Write(Preferences p)
    {
        p.ConnectOnLaunch = ConnectOnLaunch;
        p.ElevationCorrection = ElevationCorrection;
        p.CircleOfActivityNm = CircleOfActivityNm;
        p.FollowDistanceM = FollowDistanceM;
        p.ShowNickname = ShowNickname;
        p.ShowCallsign = ShowCallsign;
        p.ShowDistance = ShowDistance;
        p.ShowAltitude = ShowAltitude;
        p.ShowSpeed = ShowSpeed;

        // A colour typed by hand is saved once it is a whole #RRGGBB.
        if (IsColor(LabelColor))
            p.LabelColor = LabelColor.ToUpperInvariant();
        return true;
    }

    private static bool IsColor(string text) =>
        text is { Length: 7 } && text[0] == '#' && text.Skip(1).All(Uri.IsHexDigit);

    /// <summary>The floating-label options are for X-Plane only, so only the XPLANE build shows them.</summary>
    public bool IsXPlaneBuild { get; }

    [ObservableProperty] private bool _connectOnLaunch;
    [ObservableProperty] private bool _elevationCorrection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CircleLabel))]
    private int _circleOfActivityNm;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FollowLabel))]
    private int _followDistanceM;

    public string CircleLabel => Loc.F("Circle of activity: {0} nm", CircleOfActivityNm);
    public string FollowLabel => Loc.F("Follow distance: {0} m", FollowDistanceM);

    // The floating label JoinFS draws above other aircraft. X-Plane only.
    [ObservableProperty] private bool _showNickname;
    [ObservableProperty] private bool _showCallsign;
    [ObservableProperty] private bool _showDistance;
    [ObservableProperty] private bool _showAltitude;
    [ObservableProperty] private bool _showSpeed;

    /// <summary>"#RRGGBB" so the view model needs no UI types. The design's default is a warm yellow.</summary>
    [ObservableProperty] private string _labelColor;

    /// <summary>Swatches offered by "Choose…". Any other colour can be typed as hex.</summary>
    public IReadOnlyList<string> LabelColorPresets { get; } =
        ["#F2C400", "#FFFFFF", "#FF5A4D", "#FF9F1C", "#7ED957", "#2EC4B6", "#3AA0FF", "#B388FF", "#FF7AB6", "#9AA4AF", "#222831"];

    [ObservableProperty]
    private bool _isLabelColorPickerOpen;

    [RelayCommand]
    private void ToggleLabelColorPicker() => IsLabelColorPickerOpen = !IsLabelColorPickerOpen;

    [RelayCommand]
    private void ChooseLabelColor(string color) => LabelColor = color;

}

/// <summary>The aircraft models: scanning for them and matching them. Its two ticks are the profile's, saved by it, so the card persists nothing itself.</summary>
public sealed partial class ModelsSettingsViewModel : SettingsSectionViewModel
{
    private readonly IShell _shell;
    private readonly Func<bool> _isSimulatorConnected;
    private readonly IPlatform _platform;
    private readonly IXPlaneScanSource _xplaneScan;
    private readonly IModelScanSource _modelScan;

    internal ModelsSettingsViewModel(Action<SettingsSectionViewModel> toggle, ProfileViewModel profile, IShell shell, Func<bool> isSimulatorConnected, IPlatform platform, IXPlaneScanSource xplaneScan, IModelScanSource modelScan, bool isXPlaneBuild)
        : base(Loc.T("Models"), toggle)
    {
        Profile = profile;
        _shell = shell;
        _isSimulatorConnected = isSimulatorConnected;
        _platform = platform;
        _xplaneScan = xplaneScan;
        _modelScan = modelScan;
        IsXPlaneBuild = isXPlaneBuild;
    }

    public ProfileViewModel Profile { get; }

    public bool IsXPlaneBuild { get; }

    [RelayCommand]
    private void OpenModelScanning() =>
        _shell.ShowOverlay(IsXPlaneBuild
            ? new ScanXPlaneModelsViewModel(Profile, _xplaneScan, _platform)
            : new ScanModelsViewModel(_modelScan, _isSimulatorConnected(), _platform));

    [RelayCommand]
    private void OpenModelMatching() => _shell.GoTo(TabId.Models);
}

public sealed partial class UserInterfaceSettingsViewModel : PersistedSettingsSectionViewModel
{
    internal UserInterfaceSettingsViewModel(Action<SettingsSectionViewModel> toggle, PreferencesSession preferences)
        : base(Loc.T("User Interface"), toggle, preferences)
    {
        _alwaysOnTop = Prefs.AlwaysOnTop;
        _theme = Prefs.Theme;
        _mapStyle = Prefs.MapStyle;
        ThemeOptions =
        [
            new(UiTheme.Light, Loc.T("Light")),
            new(UiTheme.Dark, Loc.T("Dark")),
        ];
        MapStyleOptions =
        [
            new(MapStyle.Standard, Loc.T("OpenStreetMap")),
            new(MapStyle.Watercolor, Loc.T("Watercolor")),
        ];
    }

    [ObservableProperty] private bool _alwaysOnTop;

    /// <summary>Light or dark. The app follows it at once (<c>App.FollowTheme</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedThemeOption))]
    private UiTheme _theme;

    public IReadOnlyList<ThemeOption> ThemeOptions { get; }

    /// <summary>What the theme drop-down shows; choosing one sets <see cref="Theme"/>.</summary>
    public ThemeOption SelectedThemeOption
    {
        get => ThemeOptions.First(o => o.Theme == Theme);
        set
        {
            if (value is not null)
                Theme = value.Theme;
        }
    }

    /// <summary>The pictures of the map on the Home tab.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedMapStyleOption))]
    private MapStyle _mapStyle;

    public IReadOnlyList<MapStyleOption> MapStyleOptions { get; }

    /// <summary>What the map style drop-down shows; choosing one sets <see cref="MapStyle"/>.</summary>
    public MapStyleOption SelectedMapStyleOption
    {
        get => MapStyleOptions.First(o => o.Style == MapStyle);
        set
        {
            if (value is not null)
                MapStyle = value.Style;
        }
    }

    private protected override bool Persists(string? property) =>
        property is nameof(AlwaysOnTop) or nameof(Theme) or nameof(MapStyle);

    private protected override bool Write(Preferences p)
    {
        p.AlwaysOnTop = AlwaysOnTop;
        p.Theme = Theme;
        p.MapStyle = MapStyle;
        return true;
    }
}

/// <summary>One theme the user can choose, with the name it goes by in the drop-down.</summary>
public sealed record ThemeOption(UiTheme Theme, string Name);

/// <summary>One map the user can choose, with the name it goes by in the drop-down.</summary>
public sealed record MapStyleOption(MapStyle Style, string Name);

public sealed partial class NetworkSettingsViewModel : PersistedSettingsSectionViewModel
{
    internal NetworkSettingsViewModel(Action<SettingsSectionViewModel> toggle, PreferencesSession preferences)
        : base(Loc.T("Network"), toggle, preferences)
    {
        Preferences p = Prefs;
        _chooseOwnPort = p.ChooseOwnPort;
        _localPort = p.LocalPort.ToString();
        _joinGlobalAtLaunch = p.JoinGlobalAtLaunch;
        _lowBandwidth = p.LowBandwidth;
        _generateWhazzup = p.GenerateWhazzup;
        _whazzupIncludeGlobalUsers = p.WhazzupIncludeGlobalUsers;
        _whazzupIncludeAi = p.WhazzupIncludeAi;
        _password = p.Password;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PortEnabled), nameof(PortError))]
    private bool _chooseOwnPort;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PortError))]
    private string _localPort;

    [ObservableProperty] private bool _joinGlobalAtLaunch;
    [ObservableProperty] private bool _lowBandwidth;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WhazzupOptionsEnabled))]
    private bool _generateWhazzup;

    [ObservableProperty] private bool _whazzupIncludeGlobalUsers;
    [ObservableProperty] private bool _whazzupIncludeAi;

    /// <summary>The two "include" boxes only matter while WhazzUp is generated; they look disabled otherwise.</summary>
    public bool WhazzupOptionsEnabled => GenerateWhazzup;

    public bool PortEnabled => ChooseOwnPort;

    /// <summary>The port to use as typed, or null when it is not a port.</summary>
    private int? ParsedPort =>
        int.TryParse(LocalPort.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int port) && port is >= 1 and <= 65535 ? port : null;

    /// <summary>Shown while the port is chosen and what is typed is not a port; the port in use stays as it was.</summary>
    public string? PortError => ChooseOwnPort && ParsedPort is null ? Loc.T("Enter a port from 1 to 65535.") : null;

    [ObservableProperty] private string _password;

    private protected override bool Persists(string? property) =>
        property is nameof(ChooseOwnPort) or nameof(LocalPort) or nameof(JoinGlobalAtLaunch) or nameof(LowBandwidth) or nameof(GenerateWhazzup)
            or nameof(WhazzupIncludeGlobalUsers) or nameof(WhazzupIncludeAi) or nameof(Password);

    private protected override bool Write(Preferences p)
    {
        p.JoinGlobalAtLaunch = JoinGlobalAtLaunch;
        p.LowBandwidth = LowBandwidth;
        p.GenerateWhazzup = GenerateWhazzup;
        p.WhazzupIncludeGlobalUsers = WhazzupIncludeGlobalUsers;
        p.WhazzupIncludeAi = WhazzupIncludeAi;
        p.Password = Password.Trim();

        // Opening a port is not undone by typing on: only a whole, valid number replaces the port in use.
        p.ChooseOwnPort = ChooseOwnPort;
        if (ParsedPort is int port)
            p.LocalPort = port;
        return true;
    }
}

/// <summary>
/// The connection of an ATC client (EuroScope) on this PC: the switch, the port, and what is true now. The listener starts and stops when
/// the switch changes; the status is read from <see cref="IAtcStatusSource"/> by <see cref="Refresh"/>.
/// </summary>
public sealed partial class AtcSettingsViewModel : PersistedSettingsSectionViewModel
{
    private readonly IAtcStatusSource _status;

    internal AtcSettingsViewModel(Action<SettingsSectionViewModel> toggle, PreferencesSession preferences, IAtcStatusSource status)
        : base(Loc.T("ATC"), toggle, preferences)
    {
        _status = status;
        _enabled = Prefs.AtcFsd;
        _port = Prefs.AtcFsdPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Refresh();

        // opening the card shows what is true now, not what was true when the window started
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsOpen) && IsOpen)
                Refresh();
        };
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PortError))]
    private bool _enabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PortError))]
    private string _port;

    /// <summary>The state of the connection, for the colour of the status line.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFailed), nameof(IsNotFailed))]
    private AtcClientState _state = AtcClientState.Off;

    public bool IsFailed => State == AtcClientState.Failed;
    public bool IsNotFailed => State != AtcClientState.Failed;

    /// <summary>One line: off, listening on a port, connected as a station, or why it cannot listen.</summary>
    [ObservableProperty]
    private string _statusText = "";

    /// <summary>The port as typed, or null when it is not a port.</summary>
    private int? ParsedPort =>
        int.TryParse(Port.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int port) && port is >= 1 and <= 65535 ? port : null;

    /// <summary>Shown while the connection is on and what is typed is not a port; the port in use stays as it was.</summary>
    public string? PortError => Enabled && ParsedPort is null ? Loc.T("Enter a port from 1 to 65535.") : null;

    /// <summary>Reads what the connection is doing now. Called when the tab is on screen.</summary>
    public void Refresh()
    {
        AtcClientStatus status = _status.Read();
        State = status.State;
        StatusText = status.State switch
        {
            AtcClientState.Listening => Loc.F("Listening on port {0}", status.Port),
            AtcClientState.Connected when status.Frequency.Length > 0 => Loc.F("Connected as {0} {1}", status.Callsign, status.Frequency),
            AtcClientState.Connected => Loc.F("Connected as {0}", status.Callsign),
            AtcClientState.Failed => Loc.F("Cannot listen on port {0}. Another program may be using it.", status.Port),
            _ => Loc.T("Off"),
        };
    }

    private protected override bool Persists(string? property) => property is nameof(Enabled) or nameof(Port);

    private protected override bool Write(Preferences p)
    {
        p.AtcFsd = Enabled;

        // The port is opened when it is saved: only a whole, valid number replaces the port in use.
        if (ParsedPort is int port)
            p.AtcFsdPort = port;
        return true;
    }
}

/// <summary>One of the five fields a user fills in to publish their own hub. <paramref name="changed"/> is told when the value changes.</summary>
public sealed partial class HubFieldViewModel(string label, string placeholder, Action? changed = null) : ObservableObject
{
    public string Label { get; } = label;
    public string Placeholder { get; } = placeholder;

    [ObservableProperty]
    private string _value = "";

    partial void OnValueChanged(string value) => changed?.Invoke();
}

public sealed partial class HubModeSettingsViewModel : PersistedSettingsSectionViewModel
{
    /// <summary>A public hub needs a name of at least this many characters, as in the WinForms dialog.</summary>
    public const int MinNameLength = 3;

    private readonly HubFieldViewModel _domain, _name, _about, _voice, _nextEvent;
    private bool _loading = true;

    internal HubModeSettingsViewModel(Action<SettingsSectionViewModel> toggle, PreferencesSession preferences)
        : base(Loc.T("Hub Mode (Public)"), toggle, preferences)
    {
        // Typing in a field is a change of the card, so the fields call back into it.
        _domain = new(Loc.T("Domain"), Loc.T("e.g. joinfs.example.com"), FieldChanged);
        _name = new(Loc.T("Name"), Loc.T("Public hub name"), FieldChanged);
        _about = new(Loc.T("About"), Loc.T("Short description"), FieldChanged);
        _voice = new(Loc.T("Voice server"), Loc.T("Voice server address"), FieldChanged);
        _nextEvent = new(Loc.T("Next event"), Loc.T("Next scheduled event"), FieldChanged);
        Fields = [_domain, _name, _about, _voice, _nextEvent];

        Preferences p = Prefs;
        _enabled = p.HubMode;
        _domain.Value = p.HubDomain;
        _name.Value = p.HubName;
        _about.Value = p.HubAbout;
        _voice.Value = p.HubVoice;
        _nextEvent.Value = p.HubEvent;
        _loading = false;
    }

    [ObservableProperty]
    private bool _enabled;

    public IReadOnlyList<HubFieldViewModel> Fields { get; }

    /// <summary>Shown while hub mode is on and the name is too short. Nothing of the card is saved until the name is fixed.</summary>
    [ObservableProperty]
    private string? _nameError;

    private void FieldChanged()
    {
        if (!_loading)
            OnPropertyChanged(nameof(Fields));
    }

    private protected override bool Persists(string? property) =>
        property is nameof(Enabled) or nameof(Fields);

    private protected override bool Write(Preferences p)
    {
        if (Enabled && _name.Value.Trim().Length < MinNameLength)
        {
            NameError = Loc.F("The hub name must be at least {0} characters long.", MinNameLength);
            return false;
        }

        NameError = null;
        p.HubMode = Enabled;
        p.HubDomain = _domain.Value.Trim();
        p.HubName = _name.Value.Trim();
        p.HubAbout = _about.Value.Trim();
        p.HubVoice = _voice.Value.Trim();
        p.HubEvent = _nextEvent.Value.Trim();
        return true;
    }
}

public sealed class AddressBookSettingsViewModel(Action<SettingsSectionViewModel> toggle, AddressBookViewModel book) : SettingsSectionViewModel(Loc.T("Address Book"), toggle)
{
    public AddressBookViewModel Book { get; } = book;
}

public sealed partial class XPlaneSettingsViewModel : PersistedSettingsSectionViewModel
{
    /// <summary>What "Install C++…" opens: Microsoft's redistributable, which the X-Plane plugin needs.</summary>
    public const string CppRedistributableUrl = "https://aka.ms/vs/17/release/VC_redist.x64.exe";

    private readonly IShell _shell;
    private readonly IXPlanePluginInstaller _installer;
    private readonly IPlatform _platform;

    internal XPlaneSettingsViewModel(Action<SettingsSectionViewModel> toggle, PreferencesSession preferences, IShell shell, IXPlanePluginInstaller installer, IPlatform platform)
        : base(Loc.T("X-Plane"), toggle, preferences)
    {
        _shell = shell;
        _installer = installer;
        _platform = platform;
        _ipAddress = Prefs.XPlaneAddress;
        _tcas = Prefs.Tcas;
    }

    [ObservableProperty] private string _ipAddress;
    [ObservableProperty] private bool _tcas;

    private protected override bool Persists(string? property) => property is nameof(IpAddress) or nameof(Tcas);

    private protected override bool Write(Preferences p)
    {
        p.XPlaneAddress = IpAddress.Trim();
        p.Tcas = Tcas;
        return true;
    }

    [RelayCommand]
    private void InstallPlugin() => _shell.ShowOverlay(new InstallXPlanePluginViewModel(_installer, _platform));

    [RelayCommand]
    private void InstallCpp() => _platform.OpenUrl(CppRedistributableUrl);
}

public sealed partial class VariablesSettingsViewModel : SettingsSectionViewModel
{
    private readonly IVariablesCatalog _catalog;
    private readonly IModelCatalog _models;
    private readonly IShell _shell;
    private readonly IPlatform _platform;
    private readonly Dictionary<string, VariableAssignmentViewModel> _rowsByModel = [];

    internal VariablesSettingsViewModel(Action<SettingsSectionViewModel> toggle, IVariablesCatalog catalog, IModelCatalog models, IShell shell, IPlatform platform)
        : base(Loc.T("Variables"), toggle)
    {
        _catalog = catalog;
        _models = models;
        _shell = shell;
        _platform = platform;
        Refresh();

        // Opening the card reads the lists again, so it opens on what is true now.
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsOpen) && IsOpen)
                Refresh();
        };
    }

    public ObservableCollection<VariableAssignmentViewModel> Assignments { get; } = [];

    /// <summary>Reads the models that have variable files of their own. Rows still there are updated in place.</summary>
    public void Refresh()
    {
        List<VariableAssignmentViewModel> wanted = [];
        HashSet<string> seen = [];
        foreach (VariableAssignment assignment in _catalog.GetAssignments())
        {
            if (!seen.Add(assignment.Model))
                continue;
            if (_rowsByModel.TryGetValue(assignment.Model, out VariableAssignmentViewModel? row))
                row.Files = assignment.Files;
            else
                _rowsByModel[assignment.Model] = row = new VariableAssignmentViewModel(assignment, Edit);
            wanted.Add(row);
        }

        foreach (string gone in _rowsByModel.Keys.Except(seen).ToList())
            _rowsByModel.Remove(gone);

        CollectionSync.Reconcile(Assignments, wanted);
    }

    private void Edit(VariableAssignmentViewModel row)
    {
        VariablesOverlayViewModel overlay = new(row.Model, _catalog, _models, _platform);
        // What the overlay changed shows in the list as soon as it is closed.
        overlay.CloseRequested += (_, _) => Refresh();
        _shell.ShowOverlay(overlay);
    }
}

public sealed partial class VariableAssignmentViewModel : ObservableObject
{
    private readonly Action<VariableAssignmentViewModel> _edit;

    internal VariableAssignmentViewModel(VariableAssignment assignment, Action<VariableAssignmentViewModel> edit)
    {
        Model = assignment.Model;
        _files = assignment.Files;
        _edit = edit;
    }

    public string Model { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilesText))]
    private IReadOnlyList<string> _files;

    public string FilesText => string.Join(", ", Files);

    [RelayCommand]
    private void Edit() => _edit(this);
}

/// <summary>Settings tab: an accordion of ten cards (eleven in the XPLANE build), all collapsed at first, at most one open.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    /// <param name="isXPlaneBuild">Only the XPLANE build has the X-Plane card.</param>
    public SettingsViewModel(ProfileViewModel profile, AddressBookViewModel addressBook, IPreferencesStore preferences, IVariablesCatalog variables, IModelCatalog models, IXPlanePluginInstaller xplaneInstaller, IXPlaneScanSource xplaneScan, IModelScanSource modelScan,
        IShell shell, IPlatform platform, Func<bool> isSimulatorConnected, bool isXPlaneBuild, IShortcutSource shortcuts, Action<IEnumerable<ShortcutBinding>> shortcutsChanged, IAtcStatusSource atcStatus)
    {
        PreferencesSession session = new(preferences);
        Profile = new ProfileSettingsViewModel(Toggle, session, profile);
        Simulator = new SimulatorSettingsViewModel(Toggle, session, isXPlaneBuild);
        Models = new ModelsSettingsViewModel(Toggle, profile, shell, isSimulatorConnected, platform, xplaneScan, modelScan, isXPlaneBuild);
        UserInterface = new UserInterfaceSettingsViewModel(Toggle, session);
        Network = new NetworkSettingsViewModel(Toggle, session);
        HubMode = new HubModeSettingsViewModel(Toggle, session);
        Atc = new AtcSettingsViewModel(Toggle, session, atcStatus);
        AddressBook = new AddressBookSettingsViewModel(Toggle, addressBook);
        XPlane = new XPlaneSettingsViewModel(Toggle, session, shell, xplaneInstaller, platform);
        IsXPlaneBuild = isXPlaneBuild;
        Variables = new VariablesSettingsViewModel(Toggle, variables, models, shell, platform);
        Shortcuts = new ShortcutsSettingsViewModel(Toggle, shortcuts, shell, shortcutsChanged);

        // Everyday settings first, then the lists, then what few pilots need (the view puts the "Advanced" caption above the last ones).
        Sections = isXPlaneBuild
            ? [Profile, Simulator, Network, UserInterface, Models, Shortcuts, Variables, AddressBook, Atc, HubMode, XPlane]
            : [Profile, Simulator, Network, UserInterface, Models, Shortcuts, Variables, AddressBook, Atc, HubMode];
    }

    public AtcSettingsViewModel Atc { get; }

    public ProfileSettingsViewModel Profile { get; }
    public SimulatorSettingsViewModel Simulator { get; }
    public ModelsSettingsViewModel Models { get; }
    public UserInterfaceSettingsViewModel UserInterface { get; }
    public NetworkSettingsViewModel Network { get; }
    public HubModeSettingsViewModel HubMode { get; }
    public AddressBookSettingsViewModel AddressBook { get; }
    public XPlaneSettingsViewModel XPlane { get; }
    public VariablesSettingsViewModel Variables { get; }
    public ShortcutsSettingsViewModel Shortcuts { get; }

    public bool IsXPlaneBuild { get; }

    /// <summary>The cards shown. The X-Plane card is only there in the XPLANE build.</summary>
    public IReadOnlyList<SettingsSectionViewModel> Sections { get; }

    /// <summary>The open section, or null. Clicking the open card's header closes it; clicking another opens that one.</summary>
    public SettingsSectionViewModel? OpenSection => Sections.FirstOrDefault(s => s.IsOpen);

    private void Toggle(SettingsSectionViewModel section)
    {
        bool open = !section.IsOpen;
        foreach (SettingsSectionViewModel other in Sections)
            other.IsOpen = false;
        section.IsOpen = open;
        OnPropertyChanged(nameof(OpenSection));
    }
}
