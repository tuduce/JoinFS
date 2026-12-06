using Xunit.Abstractions;
using JoinFS.Matching;
using Sub = JoinFS.Substitution;

namespace JoinFS.Tests
{
    /// <summary>
    /// Opt-in check against a real installation: point the environment variable JOINFS_MODELS_FILE at a "models - &lt;sim&gt;.txt" and the test
    /// resolves a set of typical remote aircraft with both engines and prints the choices side by side. Without the variable it does nothing,
    /// so it never depends on someone's private data. It asserts only that the new engine never picks something implausible.
    /// </summary>
    public class RealModelsListComparisonTests(ITestOutputHelper output)
    {
        static List<Sub.Model> Load(string path)
        {
            // the class code / WTC / typerole JoinFS derives from the ICAO type when it loads a models file
            Dictionary<string, (string classCode, string wtc)> doc8643 = new(StringComparer.OrdinalIgnoreCase);
            foreach (var row in JoinFS.Matching.MatchingData.Doc8643.Rows) doc8643.TryAdd(row.IcaoType, (row.ClassCode, row.Wtc));

            List<Sub.Model> models = [];
            string[] separator = ["[+]"];
            foreach (var line in File.ReadLines(path))
            {
                if (line.StartsWith('#') || line.Trim().Length == 0) continue;
                string[] p = line.Split(separator, StringSplitOptions.None);
                if (p.Length < 13) continue;
                var model = new Sub.Model(p[0], p[1], p[2], p[3], 0, p[5], p[6], p[7], p[8], p[9], p[10], p[11], bool.TryParse(p[12], out bool confirmed) && confirmed);
                model.RefreshIcaoDerived(doc8643);
                models.Add(model);
            }

            // the measured data JoinFS stores next to the models file ("models - X.txt" -> "specs - X.txt"), attached as JoinFS does
            string specsPath = Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileName(path).Replace("models - ", "specs - "));
            if (File.Exists(specsPath))
            {
                var cached = JoinFS.Matching.SpecCacheFile.Read(File.ReadLines(specsPath));
                foreach (var model in models)
                {
                    if (cached.TryGetValue((model.title, model.variation), out var specs)) model.specs = specs;
                }
            }
            return models;
        }

        static readonly (string icao, string title, int role)[] Requests =
        [
            ("B748", "Boeing 747-8 Intercontinental", Sub.TypeRole_Airliner), ("A388", "Airbus A380-800", Sub.TypeRole_Airliner),
            ("500E", "MD 500E", Sub.TypeRole_Rotorcraft), ("R44", "Robinson R44", Sub.TypeRole_Rotorcraft), ("C206", "Cessna 206 Stationair", Sub.TypeRole_SingleProp),
            ("A20N", "Airbus A320neo", Sub.TypeRole_Airliner), ("DH8D", "Dash 8 Q400", Sub.TypeRole_TwinProp), ("PC12", "Pilatus PC-12", Sub.TypeRole_SingleProp),
            ("B06", "Bell 206 JetRanger", Sub.TypeRole_Rotorcraft), ("DC3", "Douglas DC-3", Sub.TypeRole_TwinProp)
        ];

        [Fact]
        public void The_engine_and_the_automatic_defaults_on_a_real_models_list()
        {
            string? path = Environment.GetEnvironmentVariable("JOINFS_MODELS_FILE");
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

            var models = Load(path);
            var combined = new Sub(null!);
            combined.LoadDoc8643Index();
            combined.models = [.. models];
            combined.RebuildTitleIndex();
            combined.InvalidateDefaults();

            output.WriteLine($"{models.Count} models loaded from {path}");
            output.WriteLine("");
            output.WriteLine("Automatic defaults:");
            foreach (DefaultClassInfo info in DefaultClass.All)
            {
                Sub.Model? chosen = combined.EffectiveDefault(info.Key, out _, out string via);
                string shown = chosen == null ? "(none installed)" : $"{chosen.title} / {chosen.variation} [{chosen.icaoType}]" + (via.Length > 0 ? $"  (via {DefaultClass.NameOf(via)})" : "");
                output.WriteLine($"  {info.Key,-6} {info.Name,-40} {shown}");
                // a default always has a recognised designator of its class: never a prop or scenery object
                if (chosen != null) Assert.Equal(via.Length > 0 ? via : info.Key, DefaultClass.ForModel(chosen, MatchingData.Doc8643, combined.Reference));
            }

            output.WriteLine("");
            foreach (var (icao, title, role) in Requests)
            {
                var request = new MatchRequest(title, "", icao, "", "", "", false, role, "") { LiveryAware = true };
                var (newModel, newType, newTrace) = combined.Resolve(request);
                output.WriteLine($"{icao,-5} {Describe(newModel, newType)}");
                Assert.DoesNotContain(newTrace.steps, step => step.Contains("Exception"));
            }
        }

        static string Describe(Sub.Model? model, Sub.Type type) => model == null ? $"(none) [{type}]" : $"{model.title} / {model.variation} [{type}]";
    }
}
