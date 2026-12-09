#if !CONSOLE
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace JoinFS.Install
{
    /// <summary>One file of a GitHub release.</summary>
    record ReleaseAsset(string Name, string Url);

    /// <summary>A published GitHub release: its version (the tag without the "v"), its page and its files.</summary>
    record Release(string Version, string PageUrl, IReadOnlyList<ReleaseAsset> Assets)
    {
        public ReleaseAsset Asset(string name) => Assets.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Where this copy of JoinFS is installed: by the installer for this user only, or for every user.</summary>
    enum InstallScope { CurrentUser, AllUsers }

    /// <summary>
    /// The plain parts of the in-app updater (docs/installer/installer-plan.md §4.3): reading a release, its checksums, how
    /// this copy was installed, and the installer's command line. No I/O, so the tests can reach all of it.
    /// </summary>
    static class UpdateRelease
    {
        public const string ChecksumsName = "SHA256SUMS.txt";

        /// <summary>The installer of <paramref name="app"/> ("JoinFS-FS2024") at <paramref name="version"/>, as release.yml names it.</summary>
        public static string SetupName(string app, string version) => app + "-Setup-" + version + ".exe";

        /// <summary>
        /// The release in a reply of GitHub's "latest release" API, or null when the reply is no release.
        /// </summary>
        public static Release Parse(string json)
        {
            try
            {
                using JsonDocument doc = JsonDocument.Parse(json);
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("tag_name", out JsonElement tag) || tag.ValueKind != JsonValueKind.String)
                    return null;

                string version = tag.GetString().Trim();
                if (version.StartsWith('v') || version.StartsWith('V'))
                    version = version[1..];
                string page = root.TryGetProperty("html_url", out JsonElement html) && html.ValueKind == JsonValueKind.String ? html.GetString() : "";

                List<ReleaseAsset> assets = [];
                if (root.TryGetProperty("assets", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement asset in list.EnumerateArray())
                    {
                        if (asset.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String
                            && asset.TryGetProperty("browser_download_url", out JsonElement url) && url.ValueKind == JsonValueKind.String)
                            assets.Add(new ReleaseAsset(name.GetString(), url.GetString()));
                    }
                }
                return new Release(version, page, assets);
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>
        /// The SHA-256 (lower case hex) of <paramref name="fileName"/> in a <c>sha256sum</c> listing, or null when it isn't listed.
        /// </summary>
        public static string ChecksumOf(string sums, string fileName)
        {
            foreach (string line in sums.Split('\n'))
            {
                string[] parts = line.Trim().Split((char[])null, 2, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2 || parts[0].Length != 64 || !parts[0].All(Uri.IsHexDigit))
                    continue;
                // "*name" is sha256sum's binary mode
                string name = parts[1].TrimStart('*');
                if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase))
                    return parts[0].ToLowerInvariant();
            }
            return null;
        }

        /// <summary>
        /// How the installer put JoinFS in <paramref name="appFolder"/>: the scope of the uninstall entry whose folder it is, or
        /// null when no install of this variant is there (a build run from its output folder, a zip, a copy).
        /// </summary>
        public static InstallScope? ScopeOf(string appFolder, IEnumerable<(InstallScope Scope, string Folder)> installs)
        {
            string folder = Normalize(appFolder);
            foreach ((InstallScope scope, string installed) in installs)
            {
                if (!string.IsNullOrEmpty(installed) && string.Equals(Normalize(installed), folder, StringComparison.OrdinalIgnoreCase))
                    return scope;
            }
            return null;
        }

        static string Normalize(string folder) => folder.Trim().Trim('"').TrimEnd('\\', '/');

        /// <summary>
        /// The installer's command line for an update: its update mode, the scope it found, and the arguments to start JoinFS
        /// with again (the installer's §4.1 "Update mode").
        /// </summary>
        public static string InstallerArguments(InstallScope scope, IEnumerable<string> restartArgs)
        {
            string line = "/UPDATE /SP- " + (scope == InstallScope.AllUsers ? "/ALLUSERS" : "/CURRENTUSER");
            string args = EncodeArgs(restartArgs);
            return args.Length > 0 ? line + " /RESTARTARGS=" + args : line;
        }

        /// <summary>
        /// <paramref name="args"/> as one command line, quoted the way Windows splits it again, then as hex of its UTF-16 code
        /// units: four digits each, so no quote or space reaches Setup's own command line. JoinFS.iss's RestartArgs decodes it.
        /// </summary>
        public static string EncodeArgs(IEnumerable<string> args)
        {
            string line = string.Join(" ", args.Select(Quote));
            StringBuilder hex = new(line.Length * 4);
            foreach (char c in line)
                hex.Append(((int)c).ToString("X4"));
            return hex.ToString();
        }

        /// <summary>The inverse of <see cref="EncodeArgs"/>'s hex step, for the tests.</summary>
        public static string DecodeHex(string hex)
        {
            StringBuilder line = new(hex.Length / 4);
            for (int i = 0; i + 4 <= hex.Length; i += 4)
                line.Append((char)Convert.ToInt32(hex.Substring(i, 4), 16));
            return line.ToString();
        }

        /// <summary>One argument, quoted so that CommandLineToArgvW gives it back unchanged.</summary>
        public static string Quote(string arg)
        {
            if (arg.Length > 0 && arg.IndexOfAny([' ', '\t', '"']) < 0)
                return arg;

            StringBuilder quoted = new("\"");
            int backslashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }
                // backslashes before a quote are doubled, and the quote escaped
                quoted.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes);
                backslashes = 0;
                quoted.Append(c);
            }
            // and before the closing quote
            quoted.Append('\\', backslashes * 2);
            return quoted.Append('"').ToString();
        }
    }
}
#endif
