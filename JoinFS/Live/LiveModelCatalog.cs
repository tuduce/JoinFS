using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using JoinFS.UI.Localization;
using JoinFS.UI.Models;
using JoinFS.UI.Services;

namespace JoinFS.Live
{
    /// <summary>
    /// The models of the simulator and how one stands in for another, from <c>main.substitution</c>: its match table is the Model
    /// Matching tab, its model list is what the Substitute picker chooses from. Changes go through the same operations the old dialogs
    /// used, so the files are saved and the aircraft that use the model are replaced as before.
    /// </summary>
    class LiveModelCatalog : IModelCatalog
    {
        const string SEPARATOR = " [+] ";

        readonly Main main;

        public LiveModelCatalog(Main main)
        {
            this.main = main;
        }

        public bool HasModels => main.substitution != null && main.substitution.models.Count > 0;

        public bool IsScanning => main.substitution?.ScanRunning ?? false;

        public string ScanStatus
        {
            get
            {
                Substitution substitution = main.substitution;
                if (substitution == null)
                {
                    return "";
                }
                if (substitution.ScanRunning)
                {
                    return Loc.T("Scanning for models...");
                }
                int count = substitution.models.Count;
                return count == 0
                    ? Loc.T("No models are known yet. Scan for models from Settings, Simulator.")
                    : Loc.F(count == 1 ? "{0} model known." : "{0} models known.", count.ToString("N0", System.Globalization.CultureInfo.CurrentCulture));
            }
        }

        /// <summary>
        /// The model as the old list showed its substitute: the title, and in FS2024 the livery after it
        /// </summary>
        static string Describe(Substitution.Model model)
        {
#if FS2024
            return model.variation.Length > 0 ? model.title + SEPARATOR + model.variation : model.title;
#else
            return model.title;
#endif
        }

        public IReadOnlyList<ModelRule> GetRules()
        {
            Substitution substitution = main.substitution;
            if (substitution == null)
            {
                return [];
            }

            List<ModelRule> rules = [];
            lock (main.conch)
            {
                // every aircraft class first, with its default (the user's, else the automatic choice), then the matches by name
                Dictionary<string, Substitution.Model> matches = substitution.matches;
                foreach (Matching.DefaultClassInfo info in Matching.DefaultClass.All)
                {
                    // a class without a model of its own shows what it falls back to, and through which class
                    Substitution.Model model = substitution.EffectiveDefault(info.Key, out bool userSet, out string viaClass);
                    rules.Add(new ModelRule(Matching.DefaultClass.KeyPrefix + info.Key, model == null ? "" : Describe(model), IsDefault: true,
                        Label: info.Name, IsAutomatic: viaClass.Length > 0 || !userSet, Via: viaClass.Length > 0 ? Matching.DefaultClass.NameOf(viaClass) : ""));
                }

                List<string> others = [];
                foreach (string original in matches.Keys)
                {
                    if (!original.StartsWith(Matching.DefaultClass.KeyPrefix, StringComparison.Ordinal))
                    {
                        others.Add(original);
                    }
                }
                others.Sort();
                foreach (string original in others)
                {
                    rules.Add(new ModelRule(original, Describe(matches[original]), IsDefault: false));
                }
            }
            return rules;
        }

        public IReadOnlyList<string> GetTypes(string filter) =>
            main.substitution?.TypesMatching(filter) ?? [];

        public IReadOnlyList<string> GetVariations(string type) =>
            main.substitution?.VariationsOf(type) ?? [];

        public string GetReplacement(string type, string variation)
        {
            Substitution.Model model = main.substitution?.FindModel(type, variation);
            return model == null ? "" : Describe(model);
        }

        public string GetTitle(string type, string variation) =>
            main.substitution?.FindModel(type, variation)?.title ?? "";

        public ModelChoice FindChoice(string title)
        {
            Substitution.Model model = main.substitution?.GetModel(title);
            return model == null ? null : new ModelChoice(model.type, model.variation);
        }

        public async Task<ModelChoice> GetCurrentAsync(ModelTarget target)
        {
            Substitution substitution = main.substitution;
            if (substitution == null)
            {
                return null;
            }

            // a default rule: the picker starts on the class' current default
            if (target.Model.StartsWith(Matching.DefaultClass.KeyPrefix, StringComparison.Ordinal))
            {
                Substitution.Model chosen;
                lock (main.conch)
                {
                    chosen = substitution.DefaultModel(target.Model[Matching.DefaultClass.KeyPrefix.Length..], out _);
                }
                return chosen == null ? null : new ModelChoice(chosen.type, chosen.variation);
            }

            // as the old dialog did: run the matching for the model, so the picker starts on what would stand in for it now
            int typerole = target.TypeRole != 0 ? target.TypeRole : substitution.GetTypeRole(target.Model);
#if FS2024
            string livery = target.Livery;
            if (livery.Length == 0 && substitution.matches.TryGetValue(target.Model, out Substitution.Model current))
            {
                livery = current.variation;
            }
            (Substitution.Model model, _, _) = await substitution.Match(target.Model, livery, "", "", "", "", false, typerole);
#else
            (Substitution.Model model, _, _) = await substitution.Match(target.Model, "", "", "", "", false, typerole);
#endif
            return model == null ? null : new ModelChoice(model.type, model.variation);
        }

        public void SetSubstitute(ModelTarget target, string type, string variation)
        {
            Substitution substitution = main.substitution;
            Substitution.Model model = substitution?.FindModel(type, variation);
            if (model == null)
            {
                return;
            }

            if (target.IsMasquerade)
            {
                substitution.SetMasquerade(target.Model, model);
            }
            else
            {
                substitution.SetMatch(target.Model, model);
            }
        }

        public void ClearSubstitute(ModelTarget target)
        {
            Substitution substitution = main.substitution;
            if (substitution == null)
            {
                return;
            }

            if (target.IsMasquerade)
            {
                substitution.ClearMasquerade(target.Model);
            }
            else
            {
                substitution.ClearMatch(target.Model);
            }
        }

        public string KnownModelsFile()
        {
            string filename = main.substitution?.MakeModelsFilename();
            return !string.IsNullOrEmpty(filename) && System.IO.File.Exists(filename) ? filename : null;
        }

        public void WriteDebugBundle(string zipPath, string report) => LiveMatchExplanation.WriteBundle(main, zipPath, report);
    }
}
