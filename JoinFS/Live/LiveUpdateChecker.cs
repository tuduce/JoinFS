using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using JoinFS.Install;
using JoinFS.UI.Models;
using JoinFS.UI.Services;
using Microsoft.Win32;

namespace JoinFS.Live
{
    /// <summary>
    /// Is there a newer release, and can this copy install it (docs/installer/installer-plan.md §4.3)? GitHub's latest release is
    /// the source of truth. For a copy the installer put here, the new installer is downloaded in the background and checked
    /// against the release's SHA256SUMS.txt before the update is announced; any other copy (a build run from its output folder,
    /// a zip) is only pointed at the release page. Checks at start-up and every 24 hours. Debug builds never check (D12).
    /// </summary>
    class LiveUpdateChecker : IUpdateChecker
    {
        /// <summary>The repository whose releases count. JOINFS_UPDATE_REPO overrides it, to test the updater on another one.</summary>
        static string Repository =>
            Environment.GetEnvironmentVariable("JOINFS_UPDATE_REPO") is { Length: > 0 } repo ? repo.Trim() : "tuduce/JoinFS";

        static readonly TimeSpan Interval = TimeSpan.FromHours(24);
        const string UNINSTALL_KEY = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

        readonly Main main;
        // what the card shows; null while there is nothing to announce, or while the installer is still downloading
        volatile UpdateInfo update;
        volatile string setupPath;
        InstallScope scope;

        public LiveUpdateChecker(Main main)
        {
            this.main = main;
#if !DEBUG
            _ = Task.Run(RunAsync);
#endif
        }

        public UpdateInfo CheckForUpdate() => update;

        public bool StartInstall(UpdateInfo info)
        {
            string path = setupPath;
            if (!info.CanInstall || path == null || !File.Exists(path))
                return false;

            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string arguments = UpdateRelease.InstallerArguments(scope, args.Length > 1 ? args[1..] : []);
                // not elevated here: Setup asks for it itself when the scope is everyone's, which lets it start JoinFS again
                // as this user rather than elevated
                Process.Start(new ProcessStartInfo(path, arguments) { UseShellExecute = true });
                main.MonitorEvent("Update: started " + Path.GetFileName(path) + " " + arguments);
                return true;
            }
            catch (Exception ex)
            {
                main.MonitorEvent("Update: could not start the installer: " + ex.Message);
                return false;
            }
        }

        async Task RunAsync()
        {
            using HttpClient client = new() { Timeout = TimeSpan.FromMinutes(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("JoinFS/" + Main.Version + " (+https://github.com/tuduce/JoinFS)");

            while (true)
            {
                try
                {
                    await CheckAsync(client);
                }
                catch (Exception ex)
                {
                    main.MonitorEvent("Update check failed: " + ex.Message);
                }
                await Task.Delay(Interval);
            }
        }

        async Task CheckAsync(HttpClient client)
        {
            string url = "https://api.github.com/repos/" + Repository + "/releases/latest";
            using HttpRequestMessage request = new(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using HttpResponseMessage response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            Release release = UpdateRelease.Parse(await response.Content.ReadAsStringAsync());
            if (release == null || !IsNewer(Main.Version, release.Version))
                return;
            // a download that failed is tried again at the next check
            if (update is { CanInstall: true } ready && ready.Version == release.Version)
                return;

            string pageUrl = release.PageUrl.Length > 0 ? release.PageUrl : "https://github.com/" + Repository + "/releases";
            UpdateInfo linkOnly = new(release.Version, pageUrl);

            InstallScope? installed = UpdateRelease.ScopeOf(AppContext.BaseDirectory, InstalledFolders(Main.Name));
            ReleaseAsset setup = release.Asset(UpdateRelease.SetupName(Main.Name, release.Version));
            ReleaseAsset sums = release.Asset(UpdateRelease.ChecksumsName);
            if (installed == null || setup == null || sums == null)
            {
                update = linkOnly;
                return;
            }

            string path = await DownloadAsync(client, setup, sums);
            if (path == null)
            {
                update = linkOnly;
                return;
            }

            scope = installed.Value;
            setupPath = path;
            update = linkOnly with { CanInstall = true };
            main.MonitorEvent("Update: " + Path.GetFileName(path) + " downloaded and verified");
        }

        /// <summary>
        /// The installer, downloaded into the Updates folder and checked against the release's checksums; null when either
        /// fails, and then no file is left. Earlier downloads are removed.
        /// </summary>
        async Task<string> DownloadAsync(HttpClient client, ReleaseAsset setup, ReleaseAsset sums)
        {
            string expected = UpdateRelease.ChecksumOf(await client.GetStringAsync(sums.Url), setup.Name);
            if (expected == null)
            {
                main.MonitorEvent("Update: " + setup.Name + " is not in " + sums.Name);
                return null;
            }

            string folder = Path.Combine(main.storagePath, "Updates");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, setup.Name);
            foreach (string old in Directory.GetFiles(folder))
            {
                if (!string.Equals(old, path, StringComparison.OrdinalIgnoreCase))
                    TryDelete(old);
            }

            if (File.Exists(path) && Sha256(path) == expected && Authenticode.IsSignedBy(path, Authenticode.ExpectedPublisher))
                return path;

            string partial = path + ".part";
            using (Stream source = await client.GetStreamAsync(setup.Url))
            using (FileStream target = File.Create(partial))
            {
                await source.CopyToAsync(target);
            }

            if (Sha256(partial) != expected)
            {
                main.MonitorEvent("Update: " + setup.Name + " does not match its checksum; deleted");
                TryDelete(partial);
                return null;
            }
            // once releases are signed (stage 6 sets the publisher), the signature must be valid and the publisher ours
            if (!Authenticode.IsSignedBy(partial, Authenticode.ExpectedPublisher))
            {
                main.MonitorEvent("Update: " + setup.Name + " is not signed by " + Authenticode.ExpectedPublisher + "; deleted");
                TryDelete(partial);
                return null;
            }
            File.Move(partial, path, overwrite: true);
            return path;
        }

        static string Sha256(string path)
        {
            using FileStream stream = File.OpenRead(path);
            return Convert.ToHexStringLower(SHA256.HashData(stream));
        }

        void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex)
            {
                main.MonitorEvent("Update: could not delete " + path + ": " + ex.Message);
            }
        }

        /// <summary>The folders the installer put <paramref name="app"/> in, from its uninstall entries, with their scopes.</summary>
        static IEnumerable<(InstallScope, string)> InstalledFolders(string app)
        {
            List<(InstallScope, string)> found = [];
            Collect(found, InstallScope.CurrentUser, RegistryHive.CurrentUser, RegistryView.Default, app);
            Collect(found, InstallScope.AllUsers, RegistryHive.LocalMachine, RegistryView.Registry64, app);
            Collect(found, InstallScope.AllUsers, RegistryHive.LocalMachine, RegistryView.Registry32, app);
            return found;
        }

        static void Collect(List<(InstallScope, string)> found, InstallScope scope, RegistryHive hive, RegistryView view, string app)
        {
            try
            {
                using RegistryKey root = RegistryKey.OpenBaseKey(hive, view);
                using RegistryKey uninstall = root.OpenSubKey(UNINSTALL_KEY);
                if (uninstall == null)
                    return;
                foreach (string name in uninstall.GetSubKeyNames())
                {
                    // Inno Setup's entries are "<AppId>_is1", and DisplayName is "<AppName> version <version>"
                    if (!name.EndsWith("_is1", StringComparison.OrdinalIgnoreCase))
                        continue;
                    using RegistryKey entry = uninstall.OpenSubKey(name);
                    if (entry?.GetValue("DisplayName") is string display
                        && (display.Equals(app, StringComparison.OrdinalIgnoreCase) || display.StartsWith(app + " ", StringComparison.OrdinalIgnoreCase))
                        && entry.GetValue("InstallLocation") is string location)
                        found.Add((scope, location));
                }
            }
            catch (Exception)
            {
                // an unreadable key is no install
            }
        }

        /// <summary>
        /// True when <paramref name="latest"/> is a version above <paramref name="current"/>. Anything unreadable is not newer.
        /// </summary>
        public static bool IsNewer(string current, string latest) =>
            Version.TryParse(current?.Trim(), out Version c) && Version.TryParse(latest?.Trim(), out Version l) && c < l;
    }
}
