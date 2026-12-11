# Code signing

JoinFS releases are signed with a Certum "Open Source Code Signing in the Cloud" certificate (installer plan D5, stage 6).
The key stays in Certum's cloud. SimplySign Desktop, logged in with the account's email and a one-time code from the
SimplySign phone app, puts the certificate into the Windows store (`CurrentUser\My`), and `signtool` signs with it.
One login signs any number of files until logout.

## What is signed

- **The app's own files.** `package.ps1` signs, in every variant: `JoinFS-<variant>.exe` and `.dll`, the `JoinFS.*.dll`
  libraries, their culture satellites (`<culture>\*.resources.dll`) and the X-Plane plugin `win.xpl`.
- **The setup and its uninstaller.** Inno Setup signs them through the Sign Tool `joinfs` (`JoinFS.iss`).
- **Not signed:** libraries we don't build (SimConnect, Avalonia, SkiaSharp and the rest; they come signed by their
  publishers, or not at all), and `lin.xpl` (not a Windows file). The CONSOLE zips carry the signed DLLs but are
  themselves not signed (a zip has no Authenticode signature).
- **How.** Each file gets a SHA-256 signature and an RFC 3161 timestamp from `http://time.certum.pl`, so signatures
  stay valid after the certificate expires. Then `signtool verify /pa` checks each one, and any failure stops the build.

## How the release workflow signs

`release.yml` builds the seven variants in parallel, unsigned (`package.ps1 -BuildOnly`). One `package` job then does
the rest:

1. It installs Inno Setup and SimplySign Desktop. The SimplySign version is pinned in `JoinFS/util/certum.ps1` and
   checked by SHA-256 and by Certum's signature.
2. It logs SimplySign in (`certum.ps1 -Login`). The one-time code is computed from the phone app's seed, so no phone is
   needed.
3. It signs and packages every build (`package.ps1 -From`).
4. It checks every signature.
5. It logs out, even after a failure.

One job, because Certum allows one session at a time and each code only once.

Signing is on when the `code-signing` environment has the secret `CERTUM_CERT_SHA1`. Without it the release is built
unsigned, as before.

## Setting it up (once)

1. **The seed.**
   - The SimplySign phone app was activated by scanning a QR code. That QR code holds a line
     `otpauth://totp/...?secret=...&algorithm=...`, which is the seed of the codes.
   - Decode the QR code with any QR reader (not the SimplySign app) and keep the whole line.
   - If the app was activated without keeping it, have Certum issue a new activation QR code. Scan the new code with
     the phone app too, so the phone and the workflow share one seed.
   - The seed plus the email lets anyone sign as you: keep it only in the password manager and the GitHub secret.
2. **Check the seed.** On your PC, in PowerShell:

   ```powershell
   $env:CERTUM_OTPAUTH = '<the otpauth line>'; JoinFS\util\certum.ps1 -Code; Remove-Item Env:CERTUM_OTPAUTH
   ```

   It must print the same six digits the phone app shows at that moment.
3. **The thumbprint and the publisher name.**
   - Log in with SimplySign Desktop on your PC, then run:

     ```powershell
     Get-ChildItem Cert:\CurrentUser\My | ? Issuer -match Certum | fl Subject, Thumbprint, NotAfter
     ```

   - The thumbprint is `CERTUM_CERT_SHA1`.
   - The CN in the subject is the publisher Windows shows, now `Open Source Developer Cristian Tuduce`. It is
     `Authenticode.ExpectedPublisher` (`JoinFS/Install/Authenticode.cs`): the in-app updater refuses installers not
     signed by it. So once a release carries it, every later release must be signed.
   - Log out again: a session open on your PC may clash with the workflow's.
4. **The environment.**
   - On GitHub, open Settings → Environments → New environment and create `code-signing`.
   - Deployment branches and tags: "Selected branches and tags", with `main`. While testing, also add the test branch,
     and remove it afterwards.
   - Required reviewers (optional): yourself. Every release then waits for your approval before the secrets are used.
   - Environment secrets:
     - `CERTUM_EMAIL`: the SimplySign account's email.
     - `CERTUM_OTPAUTH`: the whole `otpauth://` line.
     - `CERTUM_CERT_SHA1`: the thumbprint.
   - Put them on the environment, not on the repository. If an older repository secret `CERTUM_CERT_SHA1` exists,
     delete it.
5. **A dry run.**
   - Start Actions → Release from the test branch, with a version that has no tag and "Dry run" ticked.
   - The `package` job must log "Logged in", sign every file and print "N files signed by CN=…".
   - Download the `packages` artifact. Check a setup's Properties → Digital Signatures, then install it on a clean PC:
     UAC and SmartScreen should name the publisher.

## Signing on your PC

With SimplySign Desktop logged in and `$env:CERTUM_CERT_SHA1` set to the thumbprint, `package.ps1` and `buildAll.ps1`
sign as the workflow does. `signtool` comes from the Windows SDK, or from the path in `$env:SIGNTOOL`. Without
`CERTUM_CERT_SHA1` they build unsigned.

## Things to know

- **SmartScreen.** A signature shows the publisher, but SmartScreen also weighs reputation, which a new certificate
  doesn't have yet. The first signed releases may still show "Windows protected your PC" until enough people have
  downloaded them.
- **Renewal.** The certificate lasts a year. A renewed one has a new thumbprint: update `CERTUM_CERT_SHA1`. The publisher
  name stays as long as the name on the certificate does. If it changes, installed copies will refuse installers with
  the new name. So first publish a release that still carries the old certificate's signature and already has the new
  `ExpectedPublisher`.
- **A leaked seed.** Have Certum issue a new activation QR code. That invalidates the old seed. Then update
  `CERTUM_OTPAUTH`.
- **When the login fails** (the log shows "No certificate after 45 s"), it says which SimplySign windows were open. The
  login uses SimplySign Desktop's `/autologin <email> <code>`. Community tools that drive SimplySign on GitHub runners
  fall back to typing into its login dialog; that is the next thing to add if `/autologin` stops working.
