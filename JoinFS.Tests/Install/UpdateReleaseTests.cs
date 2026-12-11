using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using JoinFS.Install;
using Xunit;

namespace JoinFS.Tests.Install
{
    /// <summary>
    /// UpdateRelease: the plain parts of the in-app updater (docs/installer/installer-plan.md §4.3).
    /// </summary>
    public sealed class UpdateReleaseTests
    {
        const string Hash = "9c73c3bae7ed48d44112a0f48e66742c00090bdb5bef71d9d3c056c66e97b732";

        [Fact]
        public void A_release_reply_gives_its_version_page_and_files()
        {
            const string json = """
                {
                  "tag_name": "v26.9",
                  "html_url": "https://github.com/tuduce/JoinFS/releases/tag/v26.9",
                  "prerelease": false,
                  "assets": [
                    { "name": "JoinFS-FS2024-Setup-26.9.exe", "browser_download_url": "https://example/fs2024.exe", "size": 1 },
                    { "name": "SHA256SUMS.txt", "browser_download_url": "https://example/sums" }
                  ]
                }
                """;

            Release release = UpdateRelease.Parse(json);

            Assert.Equal("26.9", release.Version);
            Assert.Equal("https://github.com/tuduce/JoinFS/releases/tag/v26.9", release.PageUrl);
            Assert.Equal("https://example/fs2024.exe", release.Asset(UpdateRelease.SetupName("JoinFS-FS2024", "26.9")).Url);
            Assert.Equal("https://example/sums", release.Asset("SHA256SUMS.txt").Url);
            Assert.Null(release.Asset(UpdateRelease.SetupName("JoinFS-XPLANE", "26.9")));
        }

        [Theory]
        [InlineData("")]
        [InlineData("<html>rate limited</html>")]
        [InlineData("""{ "message": "Not Found" }""")]
        [InlineData("[]")]
        public void Anything_but_a_release_is_no_release(string reply)
        {
            Assert.Null(UpdateRelease.Parse(reply));
        }

        [Fact]
        public void The_checksum_is_found_by_file_name_in_text_or_binary_mode()
        {
            string sums = Hash.ToUpperInvariant() + "  JoinFS-CONSOLE-x64-26.9.zip\n"
                + Hash + " *JoinFS-FS2024-Setup-26.9.exe\r\n"
                + "not a line\n";

            Assert.Equal(Hash, UpdateRelease.ChecksumOf(sums, "JoinFS-FS2024-Setup-26.9.exe"));
            Assert.Equal(Hash, UpdateRelease.ChecksumOf(sums, "JoinFS-CONSOLE-x64-26.9.zip"));
            Assert.Null(UpdateRelease.ChecksumOf(sums, "JoinFS-FSX-Setup-26.9.exe"));
            Assert.Null(UpdateRelease.ChecksumOf("short  JoinFS-FS2024-Setup-26.9.exe", "JoinFS-FS2024-Setup-26.9.exe"));
        }

        [Fact]
        public void The_scope_is_that_of_the_install_whose_folder_this_is()
        {
            List<(InstallScope, string)> installs =
            [
                (InstallScope.CurrentUser, @"C:\Users\pilot\AppData\Local\Programs\JoinFS\JoinFS-FS2024\"),
                (InstallScope.AllUsers, @"C:\Program Files\JoinFS\JoinFS-FS2024\"),
            ];

            Assert.Equal(InstallScope.AllUsers, UpdateRelease.ScopeOf(@"C:\Program Files\JoinFS\JoinFS-FS2024\", installs));
            Assert.Equal(InstallScope.CurrentUser, UpdateRelease.ScopeOf(@"c:\users\pilot\appdata\local\programs\joinfs\joinfs-fs2024", installs));
            Assert.Null(UpdateRelease.ScopeOf(@"C:\src\JoinFS\bin\FS2024\net10.0-windows\", installs));
            Assert.Null(UpdateRelease.ScopeOf(@"C:\Program Files\JoinFS\JoinFS-FS2024\", []));
        }

        [Fact]
        public void The_installer_gets_update_mode_the_scope_and_the_arguments_to_restart_with()
        {
            Assert.Equal("/UPDATE /SP- /CURRENTUSER", UpdateRelease.InstallerArguments(InstallScope.CurrentUser, []));

            string line = UpdateRelease.InstallerArguments(InstallScope.AllUsers, ["-port", "6112"]);
            Assert.StartsWith("/UPDATE /SP- /ALLUSERS /RESTARTARGS=", line);
            string hex = line["/UPDATE /SP- /ALLUSERS /RESTARTARGS=".Length..];
            Assert.Matches("^[0-9A-F]+$", hex);
            Assert.Equal("-port 6112", UpdateRelease.DecodeHex(hex));
        }

        [Theory]
        [InlineData("plain")]
        [InlineData("")]
        [InlineData(@"C:\Program Files\X-Plane 12\")]
        [InlineData("say \"hi\"")]
        [InlineData(@"ends\\")]
        [InlineData(@"a\""b")]
        [InlineData("Ünïcödé ✈")]
        public void Each_argument_comes_back_whole_from_the_encoded_line(string arg)
        {
            string line = UpdateRelease.DecodeHex(UpdateRelease.EncodeArgs(["-first", arg, "last"]));

            Assert.Equal(["-first", arg, "last"], Split(line));
        }

        /// <summary>Windows' own splitting, as the restarted JoinFS sees its command line.</summary>
        static string[] Split(string line)
        {
            IntPtr argv = CommandLineToArgvW("JoinFS.exe " + line, out int count);
            try
            {
                string[] args = new string[count - 1];
                for (int i = 1; i < count; i++)
                    args[i - 1] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size));
                return args;
            }
            finally
            {
                LocalFree(argv);
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CommandLineToArgvW(string lpCmdLine, out int pNumArgs);

        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr hMem);
    }
}

namespace JoinFS.Tests.Install
{
    /// <summary>Authenticode: the publisher check a downloaded installer must pass once releases are signed.</summary>
    public sealed class AuthenticodeTests
    {
        // signed by Microsoft, with the signature in the file; on every machine that runs these tests
        static string DotnetHost => System.Environment.ProcessPath is { } host && host.EndsWith("dotnet.exe", System.StringComparison.OrdinalIgnoreCase)
            ? host
            : System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");

        [Fact]
        public void Without_a_publisher_to_expect_every_file_passes()
        {
            Assert.True(Authenticode.IsSignedBy(typeof(AuthenticodeTests).Assembly.Location, null));
        }

        [Fact]
        public void A_signed_file_passes_only_for_its_own_publisher()
        {
#pragma warning disable SYSLIB0057
            using var signer = new System.Security.Cryptography.X509Certificates.X509Certificate2(
                System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(DotnetHost));
#pragma warning restore SYSLIB0057
            string publisher = signer.GetNameInfo(System.Security.Cryptography.X509Certificates.X509NameType.SimpleName, false);

            Assert.True(Authenticode.IsSignedBy(DotnetHost, publisher));
            Assert.False(Authenticode.IsSignedBy(DotnetHost, "JoinFS Contributors"));
        }

        [Fact]
        public void An_unsigned_file_fails()
        {
            Assert.False(Authenticode.IsSignedBy(typeof(AuthenticodeTests).Assembly.Location, "JoinFS Contributors"));
        }

        [Fact]
        public void The_updater_refuses_files_not_signed_by_the_release_certificate()
        {
            Assert.False(string.IsNullOrEmpty(Authenticode.ExpectedPublisher));
            Assert.False(Authenticode.IsSignedBy(typeof(AuthenticodeTests).Assembly.Location, Authenticode.ExpectedPublisher));
            Assert.False(Authenticode.IsSignedBy(DotnetHost, Authenticode.ExpectedPublisher));
        }
    }
}
