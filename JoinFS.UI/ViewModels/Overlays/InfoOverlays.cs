using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using JoinFS.UI.Localization;
using JoinFS.UI.Models;
using JoinFS.UI.Services;

namespace JoinFS.UI.ViewModels.Overlays;

/// <summary>
/// Shown once at startup when a newer release exists. However it is closed, <paramref name="onClosed"/> is called so the shell can keep
/// a reminder on screen.
/// </summary>
/// <param name="install">Starts the installer and asks the app to close; false when the installer could not be started.</param>
public sealed partial class UpdateAvailableViewModel(UpdateInfo update, IPlatform platform, Func<UpdateInfo, bool> install, Action onClosed)
    : OverlayViewModel
{
    public override string Title => Loc.T("New version available");

    /// <summary>True when the installer is downloaded and verified: the card offers "Install" (restart and install) rather than the download.</summary>
    public bool CanInstall => update.CanInstall;

    public string Message => CanInstall
        ? Loc.F("Version {0} is downloaded and ready. JoinFS closes, installs it and starts again.", update.Version)
        : Loc.T("A newer version of JoinFS is available.");
    public string DownloadText => Loc.F("Download v{0} →", update.Version);

    /// <summary>Why "Install" did nothing, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorText = "";

    public bool HasError => ErrorText.Length > 0;

    protected override void OnClosing() => onClosed();

    [RelayCommand]
    private void Download()
    {
        platform.OpenUrl(update.Url);
        Close();
    }

    [RelayCommand]
    private void RestartAndInstall()
    {
        if (install(update))
            Close();
        else
            ErrorText = Loc.T("The installer could not be started. The log says why.");
    }
}

/// <summary>"About JoinFS": opened from the version in the sidebar. The download link only appears when an update exists.</summary>
public sealed partial class AboutViewModel : OverlayViewModel
{
    private readonly IAppInfo _app;
    private readonly IPlatform _platform;

    public AboutViewModel(IAppInfo app, UpdateInfo? update, IPlatform platform)
    {
        _app = app;
        _platform = platform;
        Update = update;
    }

    public override string Title => Loc.T("About JoinFS");

    public UpdateInfo? Update { get; }

    public string VersionText => Loc.F("Version {0}", _app.Version);
    public bool NewVersionAvailable => Update is not null;
    public string DownloadText => Update is null ? "" : Loc.F("Download v{0} →", Update.Version);
    public string License => Loc.T("Licensed under the MIT License.");
    public string Copyright => _app.Copyright;

    [RelayCommand]
    private void OpenDocumentation() => _platform.OpenUrl(_app.DocumentationUrl);

    [RelayCommand]
    private void OpenDownload()
    {
        if (Update is not null)
            _platform.OpenUrl(Update.Url);
    }
}
