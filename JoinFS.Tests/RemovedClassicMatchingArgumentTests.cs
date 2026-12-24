namespace JoinFS.Tests
{
    /// <summary>
    /// --classicmatching selected the classic matching engine, which is gone. Old shortcuts and scripts still pass it, so it is accepted,
    /// ignored and logged once at startup (like -atc), never silently swallowed as an unknown argument.
    /// </summary>
    public class RemovedClassicMatchingArgumentTests
    {
        // the argument loop sits in the one big startup method, so the test reads the source like the other repository-file tests
        static string ProgramSource()
        {
            string? dir = AppContext.BaseDirectory;
            while (dir != null && !File.Exists(Path.Combine(dir, "JoinFS", "Program.cs"))) dir = Path.GetDirectoryName(dir);
            return File.ReadAllText(Path.Combine(dir ?? "", "JoinFS", "Program.cs"));
        }

        [Fact]
        public void The_argument_is_accepted_and_flags_a_log_line()
        {
            string source = ProgramSource();
            int accepted = source.IndexOf("case \"-classicmatching\":", StringComparison.Ordinal);
            Assert.True(accepted > 0, "Program.cs has no case for -classicmatching");
            Assert.Contains("oldClassicMatchingArgument = true;", source[accepted..(accepted + 250)]);
            Assert.Contains("MonitorEvent(\"The command-line option --classicmatching no longer does anything", source);
        }

        [Fact]
        public void The_help_does_not_advertise_the_removed_parameter()
        {
            Assert.DoesNotContain("Tip_ClassicMatching", ProgramSource());
        }
    }
}
