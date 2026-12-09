using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace JoinFS.Install
{
    /// <summary>
    /// Brings the settings along when JoinFS runs from a folder it never ran from (docs/installer/installer-plan.md §4.2).
    /// .NET keeps user.config in "&lt;exe&gt;_Url_&lt;hash of the exe's path&gt;\&lt;version&gt;\", and Settings.Upgrade only
    /// looks inside that one folder, so a new install folder (a "just me" install, a scope switch) would start from the
    /// defaults. Before anything reads the settings, this copies the newest user.config of the same program into the new
    /// folder: at its own version when that is older than this run's, where Upgrade then finds it, else at this run's.
    /// </summary>
    static class SettingsCarryOver
    {
        const string FILE = "user.config";

        /// <summary>"JoinFS-FS2024_Url_&lt;hash&gt;", or "JoinFS-P3D.exe_Url_&lt;hash&gt;" as the .NET Framework builds named it.</summary>
        static readonly Regex PathFolder = new(@"^(?<exe>.+?)(\.exe)?_(Url|StrongName|Path)_[a-z0-9]+$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Copies if this folder has no settings yet. <paramref name="currentConfig"/> is this run's user.config path;
        /// <paramref name="otherRoots"/> are folders to search besides its own company folder. Returns the file copied, or null.
        /// </summary>
        public static string Run(string currentConfig, IEnumerable<string> otherRoots)
        {
            string versionDir = Path.GetDirectoryName(currentConfig);
            string pathDir = Path.GetDirectoryName(versionDir);
            string companyDir = Path.GetDirectoryName(pathDir);
            if (versionDir == null || pathDir == null || companyDir == null
                || !Version.TryParse(Path.GetFileName(versionDir), out Version current)
                || ExeOf(pathDir) is not { } exe)
            {
                return null;
            }

            // this folder has run before: its own settings stand
            if (HasSettings(pathDir)) return null;

            var newest = otherRoots.Prepend(companyDir)
                .Where(Directory.Exists)
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .SelectMany(Directory.EnumerateDirectories)
                .Where(dir => string.Equals(ExeOf(dir), exe, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(Path.GetFullPath(dir), Path.GetFullPath(pathDir), StringComparison.OrdinalIgnoreCase))
                .SelectMany(Directory.EnumerateDirectories)
                .Select(dir => (dir, file: Path.Combine(dir, FILE), version: ParseVersion(Path.GetFileName(dir))))
                .Where(c => c.version != null && File.Exists(c.file))
                .OrderByDescending(c => c.version)
                .ThenByDescending(c => File.GetLastWriteTimeUtc(c.file))
                .FirstOrDefault();
            if (newest.file == null) return null;

            // Upgrade takes the highest version below this one; a newer one (going back a version) becomes this version's file
            string folder = newest.version < current ? Path.GetFileName(newest.dir) : Path.GetFileName(versionDir);
            string target = Path.Combine(pathDir, folder, FILE);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            try
            {
                File.Copy(newest.file, target, overwrite: false);
            }
            catch (IOException) when (File.Exists(target))
            {
                // another instance starting at the same moment copied it first
            }
            return newest.file;
        }

        static string ExeOf(string pathDir) =>
            PathFolder.Match(Path.GetFileName(pathDir)) is { Success: true } m ? m.Groups["exe"].Value : null;

        static Version ParseVersion(string text) => Version.TryParse(text, out Version v) ? v : null;

        static bool HasSettings(string pathDir) =>
            Directory.Exists(pathDir) && Directory.EnumerateDirectories(pathDir).Any(dir => File.Exists(Path.Combine(dir, FILE)));
    }
}
