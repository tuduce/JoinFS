# Installer, self-update and release pipeline: plan

Branch `installer-revamp`. Planned 2026-12-09 from an interview with the owner. The same staging rules as the other
plans: one stage, one commit `Stage N of installer-revamp`, claim the row in §6.1 before coding, and document every
deviation in the stage's row before committing.

## 1. Goals (owner)

1. **CONSOLE stays a zip** (x64 and ARM64). Every other variant (FS2024, FS2020, FSX, P3D, XPLANE) gets an installer.
2. **The installer asks the user to accept the JoinFS license** and is built so that a **data-collection agreement can be
   added later** without redesign.
3. **The user chooses "just me" or "everyone"**. "Everyone" may ask for elevation (UAC), like the current MSI.
4. **The installer recognises earlier JoinFS installs of its variant**, including those made by the old installers, and
   **removes them before installing**.
5. **Configuration survives an update** and is used by the new version.
6. **The installer looks like JoinFS.**
7. **Every variant except CONSOLE notices a new release on GitHub** (GitHub is the only source of truth), **downloads
   the new installer**, and offers to **restart JoinFS to install it**.
8. **The release is built by a GitHub Action on GitHub-hosted runners.** It is started by hand with a version number,
   and it creates the tag, builds, packages and publishes the release, as `build-test.yml` does today on the owner's
   self-hosted runner.

## 2. What exists today (2026-12-09)

- **The installer is WiX 6** (`JoinFS/Installer/`: `JoinFS.wixproj`, `Product.wxs`, `ShortcutsDlg.wxs`,
  `GenerateHarvestFile.ps1`, `License.rtf`). It is per-machine only and installs into
  `[ProgramFiles(64)]\JoinFS\JoinFS-<variant>`. Its WixUI_InstallDir dialogs are grey, and the version is hard-coded
  (`Version="26.8.0"`). For CONSOLE, the wixproj builds an MSI, zips the app folder and deletes the MSI.
- **Older installs exist in three generations.** Each variant has its own UpgradeCode:

  | Generation | Variant | UpgradeCode | Context |
  |---|---|---|---|
  | WiX 6 MSI (25.x–26.8) | FS2024 | `{E1F2A3B4-C5D6-47E8-9F0A-1B2C3D4E5F60}` | per-machine |
  | | FS2020 | `{E1F2A3B4-C5D6-47E8-9F0A-1B2C3D4E5F61}` | per-machine |
  | | FSX | `{E1F2A3B4-C5D6-47E8-9F0A-1B2C3D4E5F62}` | per-machine |
  | | P3D | `{E1F2A3B4-C5D6-47E8-9F0A-1B2C3D4E5F63}` | per-machine |
  | | XPLANE | `{E1F2A3B4-C5D6-47E8-9F0A-1B2C3D4E5F64}` | per-machine |
  | VS setup project (3.2.x) | FS2020 | `{9226B045-1141-430D-BA84-94EA7E1BCD14}` | "just me" by default |
  | | FS2024 | `{5E0660E2-5CE4-46C1-97C3-3AFBB78A144C}` | "just me" by default |
  | | P3D | `{43E7E556-003F-4D19-B4A9-6C7A4D363A16}` | "just me" by default |

  Original joinfs.net installs are out of scope (D3).
- **The release workflow is `.github/workflows/build-test.yml`.** It is a `workflow_dispatch` with a `VERSION` input and
  runs on `self-hosted`. The tests are commented out. The VERSION input only names the files: it never reaches the
  binaries. The `create-release` job tags `v<VERSION>` and reads release notes from `Readmes/Release-<VERSION>.md`.
  Existing tags look like `v26.8`.
- **The update check is `JoinFS/Live/LiveUpdateChecker.cs`.** It reads `JoinFS/util/version.txt` on `main`, and the
  Avalonia card `UpdateAvailableViewModel` (`JoinFS.UI/ViewModels/Overlays/InfoOverlays.cs`) only opens the releases
  page. There is no WinForms UI any more.
- **The app is framework-dependent** (`net8.0-windows`, and `net8.0` for CONSOLE). Nothing checks that the runtime is
  installed. .NET 8 support ended on 10 November 2026.
- **Where settings live:**
  - `Settings` is an `ApplicationSettingsBase`. Its `user.config` is in
    `%LOCALAPPDATA%\<company>\<exe>_Url_<hash of the exe's path>\<version>\user.config`.
  - `UpgradeSettingsIfRequired` (`Program.cs`) calls `Settings.Upgrade()`, which only looks for earlier versions in
    the same `_Url_<hash>` folder. **Moving the exe to another folder therefore starts with default settings.**
  - Every other file (address book, logs, node keys) is in `%LOCALAPPDATA%\JoinFS-<variant>\` and
    `Documents\JoinFS-<variant>\`, which don't depend on the exe's path.

## 3. Decisions

| # | Decision | By |
|---|---|---|
| D1 | **Inno Setup 6.6** builds the installer, styled to look like JoinFS (built-in light style, JoinFS colours and images; a custom VCL style is possible later). WiX is removed. | owner |
| D2 | **One installer per variant**: `JoinFS-<variant>-Setup-<version>.exe`. | owner |
| D3 | **Only installs with a known UpgradeCode are removed** (the 8 in §2). Original joinfs.net installs are left alone. | owner |
| D4 | **Retarget to .NET 10 (LTS, supported until November 2028)** before the installer work. The installer checks for the .NET 10 Desktop Runtime and installs Microsoft's runtime if it is missing. | owner |
| D5 | **Code signing uses Certum's cloud signing** ("Open Source Code Signing in the Cloud"), logged in on GitHub's runner from the phone app's seed (decided 2026-12-11; `docs/installer/code-signing.md`). Until the certificate came, the workflow had a placeholder. | owner |
| D6 | **Updates use the short update screen**: download in the background, ask "restart now?", then show only progress. The license page appears only if the license changed, and an agreement only if it is new. | owner |
| D7 | **The X-Plane plugin binaries stay committed** (`libs/XPLANE/*.xpl`). The workflow doesn't build `JoinFS-XP/`. | owner |
| D8 | **Only stable releases count as updates.** The check reads GitHub's `releases/latest`, which skips drafts and pre-releases. A beta channel can be added later. | owner |
| D9 | **Install folders.** "Everyone" uses `{commonpf64}\JoinFS\JoinFS-<variant>` (`{commonpf32}` for FSX and P3D), the same folder as the WiX and 3.2.x installs, so their settings hash stays the same. "Just me" uses `{localappdata}\Programs\JoinFS\JoinFS-<variant>`. | owner |
| D10 | **The app imports settings when its path changes** (stage 2), so a scope switch or a new folder keeps the configuration. This is safer than replacing the settings provider. | owner |
| D11 | **`version.txt` on `main` is still bumped by the release action**, because installed 26.8 and earlier only learn about new releases from it. | owner |
| D12 | **Debug builds and CONSOLE never check for updates.** | owner |

## 4. Design

### 4.1 Installer (Inno Setup)

- **One script for every variant.** `JoinFS/Installer/JoinFS.iss` is compiled with `ISCC /DVariant=FS2024
  /DAppVersion=26.9 /DSourceDir=... /DOutputDir=...` (Inno Setup 6.7 or later). `variants.iss` holds each variant's AppId,
  x86/x64 and old UpgradeCodes, one branch per variant. **The AppIds are new GUIDs, one per variant, fixed forever**: Inno upgrades in place by AppId.
- **Scope.** `PrivilegesRequired=lowest` and `PrivilegesRequiredOverridesAllowed=dialog commandline`:
  - Setup asks "Install for me only / for all users".
  - `{autopf}` then resolves to the per-user or per-machine folder (D9), and the uninstall entry goes to HKCU or HKLM
    to match.
  - On a later run, `UsePreviousPrivileges` reuses the scope it finds and doesn't ask, so a rerun can't switch scope by
    accident. Switching takes `/CURRENTUSER` or `/ALLUSERS` (or an uninstall first); the copy in the other scope is
    then removed.
  - `/CURRENTUSER` and `/ALLUSERS` pick the scope from the command line (used by the updater).
- **Pages.**
  - **Welcome.**
  - **License** (`License.rtf`).
  - **Agreements.** This is the extension point, empty for now; see below.
  - **Folder.**
  - **Shortcuts.** Desktop and Start-menu tasks, both checked, as today.
  - **Ready.**
  - **Progress.**
  - **Finish**, with "Start JoinFS", run as the original user.
- **Agreements extension point.**
  - Agreements are a list in `Installer/agreements.iss`: id, version, RTF file, and whether they are required or
    optional. Each one becomes a page with an accept checkbox.
  - Acceptance is recorded **per user** in `HKCU\Software\JoinFS\Agreements\<id> = <version>`. The license's own
    acceptance (D6) is recorded the same way.
  - The agreement files also ship to `{app}\agreements\` (the license as `license.rtf`). The app will read them, because
    on an "everyone" install only the installing user saw the pages: it must show any agreement a user has not accepted
    at that version. The list the app reads (`agreements.json`) comes with that reader, in the data-collection stage.
  - The license is recorded as the SHA-256 of its text (value `License`), so a changed text is noticed without a
    version to bump.
  - The data-collection stage (§6, later) adds one entry and the app's card. Whether that consent is optional and how it
    is revoked are decided in that stage.
- **Removing old installs** (`PrepareToInstall` in `[Code]`). First it waits for every running `JoinFS-<variant>.exe`
  (Retry/Cancel). Copies older than 26.9 don't hold the AppMutex, so it looks for the process itself (WMI). Each step
  is judged by the state it leaves (product gone, uninstall key gone, runtime present), because an elevated run gives
  no exit code back:
  1. **Old MSIs.** For each UpgradeCode of this variant (§2), call `MsiEnumRelatedProducts` (msi.dll, from Pascal
     Script). For each product found, run `msiexec /x {ProductCode} /passive`. `/passive` rather than `/qn` lets
     Windows Installer show its own UAC prompt when the old product is per-machine and Setup runs per-user.
  2. **This variant in the other scope.** If the Inno install of this variant exists in the other scope (HKLM vs HKCU
     uninstall key), run its `UninstallString /VERYSILENT`, elevated when it is per-machine.
  3. **What is listed first.** The ready page lists what will be removed.
  4. **What can't be removed.** A per-user MSI installed by another Windows user can't be removed (Windows Installer
     limit). Setup says so and continues.
- **Runtime.**
  - Check for `Microsoft.WindowsDesktop.App 10.*` in the right architecture: x86 for FSX/P3D, x64 otherwise.
  - If it is missing, download Microsoft's Desktop Runtime installer (Inno 6.6's download page) and run it with
    `/install /quiet /norestart`. This needs elevation, and Windows asks.
  - The download is Microsoft's evergreen link (`https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-<arch>.exe`),
    always the newest 10.0 patch, so there is no version to keep up to date. A silent Setup never sees the Ready page,
    so it downloads in `PrepareToInstall` instead.
- **Running JoinFS.** `CloseApplications=yes` (Restart Manager) closes every running instance of the variant (up to
  `MAX_INSTANCES`). Every instance holds two mutexes (`JoinFS/Install/RunningMarker.cs`, stage 2), so
  `AppMutex=JoinFS-<variant>.Running,Global\JoinFS-<variant>.Running`. Their descriptor lets every account open them
  with SYNCHRONIZE, so an elevated Setup running as another account sees them too. Setup checks `AppMutex` as it starts
  and shows "application is running". In update mode JoinFS starts Setup and then exits, so in `/UPDATE` mode Setup
  must first wait (`InitializeSetup`, up to about 30 s) for the mutexes to go.
- **Look.**
  - `WizardStyle=modern windows11`, which is light like the JoinFS content area.
  - `WizardImageFile` is the dark sidebar (`#11161D`) with the moth logo, and `WizardSmallImageFile` the app icon.
  - The accent colour is `#0091CE`. Images are generated at 100–250 % DPI from `JoinFS.UI/Resources`.
- **Uninstall.** It removes the app folder and the shortcuts. It asks whether to also delete settings and data
  (`%LOCALAPPDATA%\JoinFS-<variant>`, `Documents\JoinFS-<variant>`); the default is to keep them. A silent uninstall
  always keeps them.
- **Update mode.** The updater passes `/UPDATE`:
  - `InitializeSetup` first waits, up to 30 s, for JoinFS to close (its running mutexes to go).
  - `ShouldSkipPage` skips every page except License (when the SHA-256 of its text differs from the one this user
    accepted; unpacked and hashed once per run), Agreements this user hasn't answered at their version, and Progress.
    An Agreement page that was skipped keeps its earlier answer in the registry.
  - The wizard always stops on the Ready page as it starts, whatever `ShouldSkipPage` says (Inno's `ClickToStartPage`),
    so in update mode `CurPageChanged(wpReady)` presses Install itself (`BM_CLICK`). The Finished page is skipped.
  - At the end it starts JoinFS again with the arguments the updater passed in `/RESTARTARGS=<hex>`, using
    `runasoriginaluser`, so an elevated per-machine update doesn't start JoinFS elevated. The arguments are one Windows
    command line as four hex digits per UTF-16 unit, so no quote or space reaches Setup's own command line.
- **Files.** The build's output folder, except the native libraries Avalonia carries for Linux and macOS
  (`runtimes\linux*`, `runtimes\osx*`), which Windows never loads. That brings FSX's setup down to 20 MB.
- **Language.** English only, like the WiX installer. JoinFS's own languages are an open item.
- **CONSOLE.** A packaging script (`JoinFS/util/package.ps1`, shared with the workflow) builds a variant, stamping the
  version when given one, then zips CONSOLE as `JoinFS-CONSOLE-<arch>-<version>.zip` or runs ISCC for the others. The
  wixproj is gone.

### 4.2 Settings across folders (app)

The goal is that a new `_Url_<hash>` folder doesn't mean default settings. Before `Settings.Default` is first read:

- **When it applies.** The current `_Url_<hash>` folder holds no `user.config` at any version.
- **Where it looks.** It searches the sibling folders of the same exe name for the newest `user.config`: first by
  version folder, then by modified time. It also looks under the older company folder (`%LOCALAPPDATA%\JoinFS\`, as
  the 3.2.x P3D build shows).
- **What it does.** It copies that file into `<current folder>\<its version>\user.config`. The existing
  `UpgradeSettingsIfRequired` then upgrades it as usual.
- **Where the code goes.** `JoinFS/Install/SettingsCarryOver.cs`, called first thing in the `Main` constructor, before
  `UpgradeSettingsIfRequired`. It reads the real path from `ConfigurationManager.OpenExeConfiguration(PerUserRoamingAndLocal)`
  and logs "Settings carried over from …" after the "Starting" line. Its tests use real temporary folders, so no
  file-system interface was needed (stage 2).

### 4.3 In-app updater (app, every variant but CONSOLE)

- **`GitHubReleaseSource`** replaces the `version.txt` fetch in `LiveUpdateChecker`:
  - It calls `GET https://api.github.com/repos/tuduce/JoinFS/releases/latest` with a `User-Agent`.
  - It reads `tag_name` (`v26.9` → `26.9`) and finds the asset `JoinFS-<variant>-Setup-<version>.exe` and
    `SHA256SUMS.txt`.
  - It checks at start-up and every 24 h, well inside the 60 requests/hour unauthenticated limit. A failure is logged
    to Monitor, and the user isn't bothered.
  - `IsNewer` stays.
- **Download.** The installer is downloaded in the background to `%LOCALAPPDATA%\JoinFS-<variant>\Updates\` and checked
  against `SHA256SUMS.txt`. Once signing is on (D5), the app also checks that the Authenticode signature is valid and
  that the publisher matches. A file that fails either check is deleted and not offered.
- **Card.** `UpdateAvailableViewModel` gets "Install" (shown once the download has been verified; its text says JoinFS
  closes, installs and starts again) and "Not now". The card must fit the 180 px collapsed window in every language, so
  it has one row of two short actions; the release page stays the About card's link. `UpdateInfo` grows a ready flag (`CanInstall`); the file path stays in the app's
  `LiveUpdateChecker`. A copy that can't install (below) keeps today's card with the release page link. The card is
  announced once per release, so a release found by the 24 h check in a long run is announced too.
- **Install (restart and install):**
  1. Start the installer with `/UPDATE /SP- /<CURRENTUSER|ALLUSERS> /RESTARTARGS="<this instance's args>"`. The scope
     is read from where the app runs (its uninstall key in HKCU or HKLM).
  2. Then close JoinFS normally, so settings are saved.
  3. Other instances are closed by the installer's Restart Manager.
- **Which copies install.** Only a copy whose folder is the `InstallLocation` of an Inno uninstall entry of its variant
  (HKCU, or HKLM in either registry view) gets "Install"; the entry's hive gives the scope. Any other copy (a
  build run from its output folder, a zip, a copy) is pointed at the release page. A copy installed by the old MSIs runs
  no updater code: the first new installer is installed by hand (§5), and from then on it is an Inno install.
- **Testing on another repository.** The environment variable `JOINFS_UPDATE_REPO` (`owner/name`) replaces
  `tuduce/JoinFS`, so a build can be tested against a test repository's releases.
- **Signature.** `JoinFS/Install/Authenticode.cs` checks the downloaded installer with WinVerifyTrust (no revocation
  check) and the signer's CN against `Authenticode.ExpectedPublisher`, `Open Source Developer Cristian Tuduce` since
  stage 6 (null turns the check off).
- **Builds without the updater.** It isn't built for CONSOLE (`#if !CONSOLE`, and `Live/` is already left out of it),
  and Debug builds don't check (D12).

### 4.4 Release workflow (GitHub-hosted)

`release.yml` replaces `build-test.yml`. It has three `workflow_dispatch` inputs:

- `version`. A `check` job makes sure it matches `^\d+\.\d+(\.\d+)?$` and that tag `v<version>` doesn't exist yet. The
  input reaches the scripts only through the environment.
- `prerelease`. The release is marked as a pre-release, so `releases/latest`, and with it the updater, skips it (D8).
  `version.txt` and Docker are left alone.
- `dry_run`. Tests and builds only, with the packages kept as workflow artifacts for 7 days; no tag, no release.

The jobs (`test` and `build` run side by side):

1. **`test`** (`windows-latest`) runs the four test projects: JoinFS.Tests with `-c FS2024-Debug -p:Platform=x64`, as
   CI does.
2. **`build`** (`windows-latest`, matrix of 7: the five variants, plus CONSOLE x64 and CONSOLE ARM64):
   - It installs Inno Setup 6.7.3, checked against its pinned SHA-256 (the same as winget's manifest), and points
     `package.ps1` at it through `ISCC`.
   - `package.ps1 -Version` builds with the version stamped in (file, assembly, product), signs the app's own
     `JoinFS*.exe`/`.dll` (placeholder), and runs `ISCC`, which signs the setup and the uninstaller through the Sign Tool
     `joinfs`, or zips CONSOLE.
   - It verifies the architecture with the existing step.
   - It uploads the artifact.
3. **`release`** (`ubuntu-latest`, `contents: write`):
   - It downloads the artifacts and writes `SHA256SUMS.txt`.
   - It creates tag `v<VERSION>` **on the commit that was built** (`github.sha`) and publishes the release with the
     setups, zips and checksums, and the notes from `Readmes/Release-<VERSION>.md` (or the default text).
   - For a stable release it starts `docker-publish.yml`. A release made with `GITHUB_TOKEN` doesn't fire its tag
     trigger, but `GITHUB_TOKEN` may start a `workflow_dispatch`.
   - It commits `JoinFS/util/version.txt = <VERSION>` to the default branch (D11). `main`'s ruleset requires a pull
     request and only admins bypass it, so when the push is refused it opens a pull request with the change instead.

**Signing** (stage 6; setup and operation in `docs/installer/code-signing.md`).
- `JoinFS/util/sign.ps1 <files>` logs "Signing skipped" unless `CERTUM_CERT_SHA1` is set. Set, it signs with that
  certificate from `CurrentUser\My` (`signtool`, SHA-256, Certum's RFC 3161 timestamp) and verifies, failing the build on
  any error. Inno checks that a file it handed to the Sign Tool comes back signed.
- The seven builds run in parallel with `package.ps1 -BuildOnly`, unsigned. One `package` job (environment
  `code-signing`, which holds the secrets) logs SimplySign Desktop in once with `JoinFS/util/certum.ps1`: the one-time
  code is computed from the phone app's seed (owner's choice, 2026-12-11, over a self-hosted runner). It then signs and
  packages every build with `package.ps1 -From`, checks every signature and logs out. One job, because Certum allows
  one session at a time and each code once.

`docker-publish.yml` is untouched. `buildAll.ps1` becomes a local wrapper around the same `package.ps1`.

## 5. Risks

- **Mixed scopes.** An "everyone" install plus a per-user 3.2.x install made by another Windows user can't be fully
  cleaned (§4.1). This is rare, and it is reported.
- **Out-of-support runtime until stage 1 ships.** Until .NET 10 ships, users stay on an out-of-support runtime.
  Stage 1 comes first for that reason.
- **The first update is a hop.** Installed 26.8 and earlier can only announce through `version.txt` and the releases
  page, so the first new installer is always installed by hand. Self-update works from the release after that.
- **An unsigned installer that updates itself** relies only on the checksum from the same release until stage 6. That
  is accepted, and it is why the Authenticode check is built into stage 5 ready to switch on.
- **Inno's look is close, not identical**, to the Avalonia window (D1, accepted by the owner).
- **A declined UAC prompt during an "everyone" update leaves JoinFS closed.** The updater starts Setup unelevated, so
  that Setup's own elevation keeps an unelevated parent for `runasoriginaluser`. If the user declines the prompt, Setup
  ends and JoinFS has already closed; the user starts it again. Elevating from JoinFS instead would start JoinFS again
  elevated.

## 6. Stages

| # | Stage | Contents | Done when |
|---|---|---|---|
| 1 | .NET 10 | Retarget every project (`JoinFS`, `JoinFS.UI`, the standalone libraries, tests, `JoinFS.UI.Dev`, tools) to `net10.0`/`net10.0-windows`. Update `global.json` if any, the Dockerfile base images, and the `dotnet` setup in all workflows. Fix what breaks (Avalonia 11.3, SimConnect interop, `System.Configuration`). | All tests pass; FS2024 and XPLANE field-tested one evening; CONSOLE hub on minion runs the new image |
| 2 | Settings across folders | §4.2, with unit tests. Adds the per-variant `AppMutex` the installer will use. | Tests; manual: copy the exe to a new folder, it starts with the old settings |
| 3 | Inno installer | §4.1 except update mode: script, per-variant includes, scope dialog, pages, agreements framework (empty list), old-install removal, runtime check, images and style, uninstall. `package.ps1`; WiX project removed; `buildAll.ps1` and CLAUDE.md "Build" updated. | Manual on a clean VM: fresh "just me" and "everyone"; over a WiX 26.8 install (removed, settings kept); over a 3.2.x install; scope switch; uninstall keeps or removes data as asked; the XPLANE variant installed this way runs on .NET 10 (moved from stage 1) |
| 4 | Release workflow | §4.4 with the signing placeholder. `build-test.yml` removed. | A dry run on a fork or a `-rc` version creates tag, release, checksums and the `version.txt` commit; the assets install |
| 5 | In-app updater | §4.3 plus the installer's update mode (§4.1). The UI card in `JoinFS.UI` with its tests (fake services). | Release N installed, release N+1 published (test repo or pre-release override for testing), "Restart and install" updates in both scopes and restarts JoinFS with its arguments; license-changed path shows only the license |
| 6 | Certum signing | Fill `sign.ps1` and the Inno `SignTool`; switch on the Authenticode check in the updater. | Waiting for the certificate; signed release verified on a clean PC (no SmartScreen block, publisher shown) |
| later | Data-collection agreement | One entry in `agreements.iss`, the app's consent card and setting, and what is collected. The app's reader of `{app}\agreements\` and the `agreements.json` it reads (moved from stage 3). | Its own plan |

### 6.1 Status

| # | Status | Notes |
|---|---|---|
| 1 | done 2026-12-09 | It retargets 17 projects plus the wixproj to net10.0 and net10.0-windows. `System.Resources.Extensions` and `System.Configuration.ConfigurationManager` move to 10.0.16. Also updated: the Dockerfile (`sdk/runtime:10.0-alpine`), the commented `setup-dotnet` line in build-test.yml, the tester package's runtime check (`10.*`, the download link and the README), and the UI and XRay READMEs. Verified: all 3,187 tests pass (JoinFS 2293, UI 617, XRay 208, Format 69). All 7 release configurations build with the CI architectures, with no new warnings. The FS2024 WiX MSI builds from `net10.0-windows`. UI.Dev, Recording.Tool, XRay, jfs2bench and the benchmarks (`-c CONSOLE`) build. Not a regression: `dotnet build JoinFS.sln -c FS2024-Debug` fails with NETSDK1005 on .NET 8 too, so it isn't used. **Field-tested by the owner on 2026-12-09:** FS2024 (log of 14:18) and the CONSOLE hub on minion both run on .NET 10. **Deviation:** XPLANE was not field-tested on .NET 10 (its newest log is from 2026-11-27). The owner chose to commit, because the variants get tested regularly; the XPLANE run moves to stage 3's "Done when". **Still open:** (a) the Docker image isn't built locally (no Docker here), so the next `docker-publish` run checks it; (b) the self-hosted runner of build-test.yml needs the .NET 10 SDK until stage 4 replaces it. The next release notes must say ".NET 10 Desktop Runtime", and Linux CONSOLE users need the .NET 10 runtime. |
| 2 | done 2026-12-09 | `JoinFS/Install/SettingsCarryOver.cs` and `RunningMarker.cs` (not CONSOLE), wired into the `Main` constructor, plus 12 tests in `JoinFS.Tests/Install/`. All 2,305 tests pass. FS2024, FSX x86, XPLANE and both CONSOLE builds compile with no new warnings. A throwaway check confirmed that on .NET 10 `Settings.Upgrade()` takes a `user.config` from a lower-version folder next to the current one. **Deviation:** the file system isn't behind an interface; the tests use real temporary folders (§4.2). The Setup-side items (the `AppMutex` names and the wait in `/UPDATE` mode) are written into §4.1 for stage 3. **Manual test by the owner, 2026-12-09:** an FS2024 build copied to a new folder started with the old settings. Its log says "Settings carried over from …\JoinFS-FS2024_Url_lgvp…\26.8.0.0\user.config", with no running-marker errors. |
| 3 | done 2026-12-09 | `JoinFS/Installer/JoinFS.iss`, `variants.iss`, `agreements.iss`, `images/` (and `make-images.ps1`), `JoinFS/util/package.ps1`; `buildAll.ps1`, `JoinFS.sln`, CLAUDE.md "Build" updated; the WiX files removed. **Checked here:** every variant compiles, FSX also with `/DAgreementsDemo`. `package.ps1` built FSX with version 26.9 stamped in (file 26.9, assembly 26.9.0.0) and the CONSOLE x64 zip. A silent "just me" FSX install went into a scratch folder: 100 files, the HKCU uninstall entry, the license hash, the runtime found. The silent uninstall removed it and kept `%LOCALAPPDATA%\JoinFS-FSX`. A throwaway probe ran the old-MSI detection on this PC and found the 26.8 FS2024/FS2020 and 26.6 XPLANE WiX installs (per-machine) and the 3.2.28 P3D (per-user), exactly as Windows Installer lists them. Nothing was installed over them. **Deviations:** (a) Inno Setup 6.7.3 (current on winget), not 6.6. (b) One `variants.iss` with a branch per variant, not a file each. (c) `agreements.json` moved to the data-collection row; the agreement files do ship. (d) A rerun keeps the installed scope (`UsePreviousPrivileges`); switching scope takes `/ALLUSERS` or `/CURRENTUSER`, so the manual "scope switch" test uses the command line. (e) Added: waiting for running copies (WMI, since old versions hold no mutex); success judged by the state left behind; Microsoft's evergreen runtime link instead of a version define; Linux and macOS natives excluded; English only. (f) Pulled forward from stage 4: `build-test.yml` packages through `package.ps1` (the wixproj is gone), and now stamps the VERSION input. Its self-hosted runner needs Inno Setup 6.7+. The `Installer\bin` outputs are `JoinFS-<variant>-Setup-<version>.exe`, uploaded as `*.exe`. **Manual test:** the owner reported the clean-VM test of row 3 all good on 2026-12-09. That covers the fresh installs in both scopes, installs over WiX 26.8 and 3.2.x, the scope switch, uninstall with and without the data, XPLANE on .NET 10 (from stage 1), and the wizard's look. |
| 4 | done (2026-12-09) | The code: `.github/workflows/release.yml` and `JoinFS/util/sign.ps1`; `package.ps1` signs and prefers `$env:ISCC`; `JoinFS.iss` takes the Sign Tool when defined; `build-test.yml` removed. Its mentions were updated in `docker-publish.yml` and the Benchmarks csproj (the network decision record keeps its dated finding). **Checked here:** the workflow parses, with 4 jobs, a matrix of 7, and every expression on a known context. `actionlint` couldn't be run (permission denied for a downloaded binary). With signing off, `package.ps1` says "Signing skipped" for the 8 JoinFS files and writes the setup. With `CERTUM_CERT_SHA1` set, it stops with the stage-6 message. Inno called the Sign Tool with the uninstaller's path, quoted correctly, then refused it as unsigned (its signcheck). The Inno 6.7.3 hash matches winget's manifest. **Deviations:** (a) Added the `prerelease` and `dry_run` inputs. The plan's "-rc version" test becomes a `prerelease` run with a throwaway number, because a version must stay numeric (assembly versions). (b) Added: the Docker build is started for stable releases. (c) Added: `version.txt` falls back to a pull request, since `main`'s ruleset refuses the bot's push; to push directly, add GitHub Actions to the ruleset's bypass list. (d) The secret is named `CERTUM_CERT_SHA1`, not `CERTUM_*`. **Runs in the throwaway repository `tuduce/JoinFS-release-test` (public, this branch as its `main`), 2026-12-09.** (1) `dry_run` with 0.0.1: check, the tests and the 7 builds green, `release` skipped, 7 artifacts (about 19.5 MB per setup, 2.3 MB per zip). (2) Stable 0.0.1: tag `v0.0.1` on the built commit, the release marked latest with 5 setups, 2 zips and `SHA256SUMS.txt` (a downloaded setup verifies against it), `version.txt` pushed by the bot, and Docker Publish started on `refs/tags/v0.0.1` (it failed only at the Docker Hub login, which has no secrets there). (3) Stable 0.0.2 with `tuduce/JoinFS`'s ruleset and Actions settings copied: the push was refused (GH013), and pull request #1 "version.txt: 0.0.2" was opened by github-actions. The owner installed `JoinFS-FS2024-Setup-0.0.1.exe` from the test release on a clean VM, and it works. The test repository is deleted by the owner afterwards. **For the real repository:** `main`'s ruleset refuses the bot, so each release opens a `version.txt` pull request to merge, unless GitHub Actions is added to the ruleset's bypass list. |
| 5 | done (2026-12-09) | The code: `JoinFS/Install/UpdateRelease.cs` (release JSON, checksums, scope, installer arguments) and `Authenticode.cs`; `JoinFS/Live/LiveUpdateChecker.cs` rewritten (GitHub's latest release, download to `Updates\`, SHA-256 and signature check, `StartInstall`); `UpdateInfo.CanInstall`, `IUpdateChecker.StartInstall`, the card's "Restart and install", "Not now" and "Release notes", `MainViewModel.ExitRequested` closing the window, four new texts in all nine languages; `JoinFS.iss` update mode. Tests: 15 new in `JoinFS.Tests/Install/` (2,320 + 3 pass), 3 new in `JoinFS.UI.Tests` (620 pass). FS2024, FS2020, XPLANE, FSX and CONSOLE build with no new warnings. Update mode tested here on a per-user FSX install in a scratch folder: with JoinFS-FSX running, `/UPDATE /CURRENTUSER /RESTARTARGS=…` waited about 4 s for it to close, showed only progress, installed and started it again with `-port 6199` (7 s in all); with this user's license hash made stale, it stopped on the License page only. Deviations: the Authenticode check is in (§5 asked for it built and off); "Later" is "Not now", a text the UI already has; the Ready page needs `BM_CLICK` (§4.1); `JOINFS_UPDATE_REPO` added for testing; after the owner's VM test showed "Restart and install" overflowing the 280 p**Owner test (2026-12-09):** 0.0.3 updated to 0.0.4 from `tuduce/JoinFS-release-test` on the VM in both scopes and JoinFS restarted; the fixed card checked in the fake launcher (`JoinFS.UI.Dev -- --update-ready`, a switch added for it). | card, the card's actions are "Not now" and "Install" in one row and the release notes link is dropped (the About card links the release page), with a render test that keeps the card inside the card and the 180 px collapsed window in all 9 languages. **Owner test (2026-12-09):** 0.0.3 updated to 0.0.4 from `tuduce/JoinFS-release-test` on the VM in both scopes and JoinFS restarted; the fixed card checked in the fake launcher (`JoinFS.UI.Dev -- --update-ready`, a switch added for it). |
| 6 | done (2026-12-11, branch `code-signing`) | **Done here:** `sign.ps1` filled in; `certum.ps1` (SimplySign Desktop 9.4.4.92 pinned by SHA-256 and Certum's signature, silent install, `/autologin` with a TOTP from the `otpauth://` seed, logout); `package.ps1 -BuildOnly`/`-From`; `release.yml` split into the build matrix and one `package` job in the `code-signing` environment; `docs/installer/code-signing.md`; `Authenticode.ExpectedPublisher` = `Open Source Developer Cristian Tuduce` (the certificate's CN, from the owner 2026-12-11), with a test that the updater refuses files not signed by it. The owner set up the `code-signing` environment on 2026-12-11. **Checked here:** the TOTP matches every RFC 6238 test vector (SHA-1, SHA-256, SHA-512); `-BuildOnly` then `-From` built and packaged XPLANE unsigned (25 files picked: the exes and DLLs, 18 culture satellites, `win.xpl`); `sign.ps1` under Windows PowerShell 5.1 signed a DLL, a satellite and `win.xpl` with a throwaway certificate, Certum's timestamp included, and failed as it should on its untrusted root. **Deviations:** (a) also signs the culture satellites and `win.xpl` (§4.4 said `JoinFS*.exe`/`.dll` at the top level). (b) Signing moved out of the build matrix into one job (one Certum session). (c) The CONSOLE zips are not signed (no Authenticode for zips); their DLLs are. **First dry run (0.0.90, 2026-12-11):** the SimplySign login on the runner and the signing of the app's files worked; Inno's Sign Tool failed, because Windows PowerShell started from pwsh inherits pwsh's PSModulePath and has no `Cert:` drive. Fixed: the Sign Tool runs in the PowerShell that runs `package.ps1`, and `sign.ps1` reads the store through .NET. **Second dry run (0.0.91, 2026-12-11):** green, everything signed, setups and uninstallers included (owner). **Owner test (2026-12-11):** the clean-PC check passed with the 0.0.91 setups. SmartScreen may still warn on the first signed releases (reputation), so this row's "no SmartScreen block" is judged on the publisher shown. **Before releasing from `main`:** the `code-signing` environment must allow `main` (and no longer needs `code-signing`). |

### 6.2 Rules

As in the other plans:

- **Claim the row before coding.**
- **One commit per stage**, named `Stage N of installer-revamp`.
- **A session that ends before its stage is done** commits nothing and leaves a resume note in §6.1.
- **Every deviation** (deferred, pulled forward, added or dropped) goes into the row of the stage that now takes it
  before committing.
