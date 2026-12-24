using System;
using System.Collections.Generic;
using System.Linq;
using Model = JoinFS.Substitution.Model;

namespace JoinFS.Matching
{
    /// <summary>
    /// Chooses the default model of every <see cref="DefaultClass"/> from the installed models. Only models with a recognised ICAO designator take
    /// part, so props and scenery objects never become a default. Within a class, in this order:
    /// <list type="number">
    /// <item>models whose ICAO tag comes from their own cfg before models whose tag JoinFS guessed from the title;</item>
    /// <item>models whose title, type, livery or manufacturer names their aircraft (the designator, a title hint or alias of its reference row, its
    /// manufacturer) before models that only carry the tag - add-ons like a jetway helper tagged "B772" name nothing;</item>
    /// <item>the typical types (C172 before a VL3, A320 before an E195);</item>
    /// <item>the types physically closest to the most typical one;</item>
    /// <item>title, then variation - so the choice is the same on every start.</item>
    /// </list>
    /// A class without a fitting model has no default - there is no "first model in the list" fallback.
    /// </summary>
    public static class DefaultModelPicker
    {
        /// <summary>class key -> chosen model, for every class that has at least one fitting model</summary>
        /// <param name="tagsMayBeGuessed">
        /// The build guesses ICAO tags from titles (FS2024). The models file does not keep which tags were guessed, so there only a tag whose class
        /// code is confirmed counts as read. The other builds only have tags that were read (aircraft.cfg, CSL package, live).
        /// </param>
        public static Dictionary<string, Model> Pick(IEnumerable<Model> models, Doc8643 doc8643, ReferenceSpecs reference, SimilarityScorer scorer = null, bool tagsMayBeGuessed = true)
        {
            scorer ??= new SimilarityScorer();
            Dictionary<string, (Model model, Rank rank)> best = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<(string key, string designator), TypeRank> rankByType = [];
            Dictionary<string, Names> namesByDesignator = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, AircraftSpecs> specsByDesignator = new(StringComparer.OrdinalIgnoreCase);

            foreach (Model model in models)
            {
                string key = DefaultClass.ForModel(model, doc8643, reference, out string designator);
                if (key.Length == 0) continue;
                designator = designator.ToUpperInvariant();
                if (!FitsItsDesignator(model, designator, reference, scorer, specsByDesignator)) continue;
                if (!rankByType.TryGetValue((key, designator), out TypeRank typeRank))
                {
                    typeRank = RankOf(DefaultClass.Get(key), designator, reference, scorer);
                    rankByType[(key, designator)] = typeRank;
                }
                if (!namesByDesignator.TryGetValue(designator, out Names names))
                {
                    names = NamesOf(designator, doc8643, reference);
                    namesByDesignator[designator] = names;
                }

                bool confirmed = HasReadTag(model, tagsMayBeGuessed);
                // a guessed tag counts only when the title names that type: a word that happens to be a designator ("Reno Baby Boomer" -> BABY,
                // "CGS Hawk" -> HAWK) or a common model name ("Kodiak Commuter" -> the Beech "Commuter", BE20) is no evidence
                bool named = names.AreIn(model);
                if (!confirmed && !named) continue;

                Rank rank = new(confirmed, named, typeRank);
                if (!best.TryGetValue(key, out var current) || Better(model, rank, current.model, current.rank))
                {
                    best[key] = (model, rank);
                }
            }

            Dictionary<string, Model> chosen = new(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in best) chosen[pair.Key] = pair.Value.model;
            return chosen;
        }

        /// <summary>The model's ICAO tag was read, not guessed from its title; a model without a tag was placed by its title, which is a guess too.</summary>
        static bool HasReadTag(Model model, bool tagsMayBeGuessed) =>
            model.icaoType.Length > 0 && !model.icaoGuessed && (model.classCodeConfirmed || !tagsMayBeGuessed);

        /// <summary>Position in the class' list of typical types (lower is better, int.MaxValue when not listed) and similarity to the most typical type</summary>
        readonly record struct TypeRank(int Preferred, double Similarity);

        readonly record struct Rank(bool Confirmed, bool Named, TypeRank Type);

        static TypeRank RankOf(DefaultClassInfo info, string designator, ReferenceSpecs reference, SimilarityScorer scorer)
        {
            int preferred = info == null ? -1 : Array.FindIndex(info.Preferred, t => t.Equals(designator, StringComparison.OrdinalIgnoreCase));
            if (preferred >= 0) return new TypeRank(preferred, 1);

            // not a listed type: how close it is to the class' most typical type, by the public reference data
            double similarity = 0;
            if (info != null && info.Preferred.Length > 0 && reference.Find(info.Preferred[0]) is AircraftSpecs typical && reference.Find(designator) is AircraftSpecs specs)
            {
                SimilarityResult result = scorer.Compare(typical, specs);
                similarity = result.Gated ? -1 : result.Score * result.Confidence;
            }
            return new TypeRank(int.MaxValue, similarity);
        }

        /// <summary>
        /// False for a model whose own measured data (its cfg files) contradicts its designator: a rotorcraft tag on a fixed-wing model, a weight far
        /// from the type's (a CGS Hawk ultralight tagged as the BAe Hawk jet), or another engine kind (the piston Hughes H-4 tagged as a C-130).
        /// A model without measured data, or a type without reference data, is taken at its tag.
        /// </summary>
        static bool FitsItsDesignator(Model model, string designator, ReferenceSpecs reference, SimilarityScorer scorer, Dictionary<string, AircraftSpecs> cache)
        {
            if (model.specs == null || model.specs.KnownFeatureCount == 0) return true;
            if (!cache.TryGetValue(designator, out AircraftSpecs typeSpecs))
            {
                typeSpecs = reference.Find(designator);
                cache[designator] = typeSpecs;
            }
            if (typeSpecs == null) return true;

            if (scorer.Compare(typeSpecs, model.specs).Gated) return false;
            EngineKind measured = model.specs.Engine, expected = typeSpecs.Engine;
            if (measured == EngineKind.Unknown || expected == EngineKind.Unknown || measured == expected) return true;
            // turboprop and turboshaft are the same engine family (helicopter vs aeroplane naming)
            return measured is EngineKind.Turboprop or EngineKind.Turboshaft && expected is EngineKind.Turboprop or EngineKind.Turboshaft;
        }

        static bool Better(Model model, Rank rank, Model current, Rank currentRank)
        {
            if (rank.Confirmed != currentRank.Confirmed) return rank.Confirmed;
            if (rank.Named != currentRank.Named) return rank.Named;
            if (rank.Type.Preferred != currentRank.Type.Preferred) return rank.Type.Preferred < currentRank.Type.Preferred;
            if (rank.Type.Similarity != currentRank.Type.Similarity) return rank.Type.Similarity > currentRank.Type.Similarity;
            int byTitle = string.CompareOrdinal(model.title, current.title);
            return byTitle != 0 ? byTitle < 0 : string.CompareOrdinal(model.variation, current.variation) < 0;
        }

        /// <summary>The words that name an aircraft of a designator: the designator, its reference rows' names, title hints and aliases, and its manufacturer.</summary>
        sealed class Names(string designatorWord, List<string> words, string manufacturer)
        {
            /// <summary>The model's text names its aircraft: by the designator (when it is no ordinary word), the reference data or the manufacturer.</summary>
            public bool AreIn(Model model) => (designatorWord.Length > 0 && Contains(Text(model), designatorWord)) || NameTheType(model);

            /// <summary>The model's text names its aircraft without counting the designator itself: a reference name, title hint or alias, or the manufacturer.</summary>
            public bool NameTheType(Model model)
            {
                string text = Text(model);
                if (words.Any(w => Contains(text, w))) return true;
                return manufacturer.Length > 0 && (ManufacturerKey.From(model.manufacturer) == manufacturer
                    || model.title.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => ManufacturerKey.From(w) == manufacturer));
            }

            static string Text(Model model) => model.title + " " + model.type + " " + model.variation + " " + model.manufacturer;

            static bool Contains(string text, string word) => TextTokens.ContainsToken(text, word) || TextTokens.ContainsToken(text.Replace("-", ""), word.Replace("-", ""));
        }

        static Names NamesOf(string designator, Doc8643 doc8643, ReferenceSpecs reference)
        {
            List<string> words = [];
            // a designator that is an ordinary word (BABY, HAWK, GLID) says nothing when it shows up in a title ("Reno Baby Boomer")
            string designatorWord = designator.Length >= 3 && designator.Any(char.IsDigit) ? designator : "";
            foreach (var entry in reference.Entries.Where(e => e.Icao.Equals(designator, StringComparison.OrdinalIgnoreCase)))
            {
                if (entry.Name.Length > 0) words.Add(entry.Name);
                words.AddRange(entry.TitleHints.Where(h => h.Length >= 3));
                words.AddRange(entry.Aliases.Where(a => a.Length >= 3));
            }
            string manufacturer = ManufacturerKey.From(reference.ManufacturerOf(designator));
            if (manufacturer.Length == 0) manufacturer = ManufacturerKey.From(doc8643.MajorityManufacturer(designator));
            // a hint that is only the designator again ("Hawk" for HAWK) is no evidence beyond the tag itself
            words.RemoveAll(w => w.Equals(designator, StringComparison.OrdinalIgnoreCase));
            return new Names(designatorWord, words.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), manufacturer);
        }
    }
}
