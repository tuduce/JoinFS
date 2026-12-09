using System;
using System.IO;
using JoinFS.Install;
using Xunit;

namespace JoinFS.Tests.Install
{
    /// <summary>
    /// SettingsCarryOver: a new install folder (new "_Url_" hash) starts from the newest settings of the same program
    /// (docs/installer/installer-plan.md §4.2).
    /// </summary>
    public sealed class SettingsCarryOverTests : IDisposable
    {
        readonly string root = Path.Combine(Path.GetTempPath(), "JoinFS-carryover-" + Guid.NewGuid().ToString("N"));
        readonly string company;
        readonly string oldCompany;

        public SettingsCarryOverTests()
        {
            company = Path.Combine(root, "JoinFS-FS2024");
            oldCompany = Path.Combine(root, "JoinFS");
            Directory.CreateDirectory(company);
        }

        public void Dispose()
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }

        /// <summary>Where this run's user.config goes: the new install's folder, at 26.9.</summary>
        string Current => Path.Combine(company, "JoinFS-FS2024_Url_newhash", "26.9.0.0", "user.config");

        string Run() => SettingsCarryOver.Run(Current, [oldCompany]);

        static string Config(string folder, string pathFolder, string version, string content, DateTime? written = null)
        {
            string file = Path.Combine(folder, pathFolder, version, "user.config");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, content);
            if (written is { } time) File.SetLastWriteTimeUtc(file, time);
            return file;
        }

        string Copied(string version) => File.ReadAllText(Path.Combine(company, "JoinFS-FS2024_Url_newhash", version, "user.config"));

        [Fact]
        public void A_new_folder_gets_the_settings_of_the_old_one_at_their_version_for_Upgrade_to_find()
        {
            string old = Config(company, "JoinFS-FS2024_Url_oldhash", "26.8.0.0", "old");

            Assert.Equal(old, Run());
            Assert.Equal("old", Copied("26.8.0.0"));
            Assert.False(File.Exists(Current)); // Upgrade makes this version's file from it
        }

        [Fact]
        public void A_folder_that_has_run_before_keeps_its_own_settings()
        {
            Config(company, "JoinFS-FS2024_Url_newhash", "26.8.0.0", "mine");
            Config(company, "JoinFS-FS2024_Url_oldhash", "26.8.5.0", "other");

            Assert.Null(Run());
            Assert.False(Directory.Exists(Path.Combine(company, "JoinFS-FS2024_Url_newhash", "26.8.5.0")));
        }

        [Fact]
        public void The_highest_version_wins_over_a_more_recent_write()
        {
            Config(company, "JoinFS-FS2024_Url_a", "26.7.0.0", "older version", DateTime.UtcNow);
            string best = Config(company, "JoinFS-FS2024_Url_b", "26.8.0.0", "newer version", DateTime.UtcNow.AddDays(-30));

            Assert.Equal(best, Run());
            Assert.Equal("newer version", Copied("26.8.0.0"));
        }

        [Fact]
        public void At_the_same_version_the_most_recently_written_wins()
        {
            Config(company, "JoinFS-FS2024_Url_a", "26.8.0.0", "stale", DateTime.UtcNow.AddDays(-30));
            string recent = Config(company, "JoinFS-FS2024_Url_b", "26.8.0.0", "recent", DateTime.UtcNow);

            Assert.Equal(recent, Run());
            Assert.Equal("recent", Copied("26.8.0.0"));
        }

        [Fact]
        public void A_newer_version_than_this_run_becomes_this_versions_file()
        {
            // going back a version: Upgrade only looks below 26.9, so the file must be 26.9's own
            Config(company, "JoinFS-FS2024_Url_oldhash", "27.1.0.0", "from the future");

            Run();
            Assert.Equal("from the future", File.ReadAllText(Current));
        }

        [Fact]
        public void The_old_company_folder_of_the_Framework_builds_is_searched()
        {
            string current = Path.Combine(root, "JoinFS-P3D", "JoinFS-P3D_Url_newhash", "26.9.0.0", "user.config");
            string old = Config(oldCompany, "JoinFS-P3D.exe_Url_i345t0bltwo43qo5g1yadm431bkfbds1", "3.2.29.0", "framework");

            Assert.Equal(old, SettingsCarryOver.Run(current, [oldCompany]));
            Assert.Equal("framework", File.ReadAllText(Path.Combine(root, "JoinFS-P3D", "JoinFS-P3D_Url_newhash", "3.2.29.0", "user.config")));
        }

        [Fact]
        public void Another_program_is_never_taken()
        {
            Config(company, "JoinFS-FS2024-Debug_Url_debughash", "26.8.0.0", "debug build");
            Config(oldCompany, "JoinFS-FS2020.exe_Url_hash", "3.2.29.0", "other variant");

            Assert.Null(Run());
        }

        [Fact]
        public void Nothing_to_carry_over_leaves_the_defaults()
        {
            Assert.Null(Run());
            Assert.False(Directory.Exists(Path.Combine(company, "JoinFS-FS2024_Url_newhash")));
        }

        [Fact]
        public void A_config_path_of_another_shape_is_left_alone()
        {
            Config(company, "JoinFS-FS2024_Url_oldhash", "26.8.0.0", "old");

            Assert.Null(SettingsCarryOver.Run(Path.Combine(company, "portable", "user.config"), [oldCompany]));
        }
    }
}
