using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Model = JoinFS.Substitution.Model;
using MatchAttribute = JoinFS.Substitution.MatchAttribute;
using MatchType = JoinFS.Substitution.Type;
using MatchTrace = JoinFS.Substitution.MatchTrace;

namespace JoinFS.Matching
{
    /// <summary>One installed model as the combined engine ranked it - the data behind the "Why this model" report.</summary>
    public sealed class RankedCandidate
    {
        public Model Model;
        public int BaselineScore;
        public List<string> BaselineContributions = [];
        public Dictionary<MatchAttribute, int> AttributeScores = [];
        public SimilarityResult Similarity = new();
        public int SimilarityPoints;
        /// <summary>Points for aircraft that are almost the same (see <see cref="CombinedMatcher.NearIdenticalBonus"/>)</summary>
        public int NearIdenticalPoints;
        /// <summary>An airliner of the requested, verified airline that is at least 80 % alike: ranks above every model without that airline, the exact type included</summary>
        public bool LiveryFirst;
        /// <summary>Points for "same manufacturer, same category, similar size" (0 when the rule does not apply)</summary>
        public int FamilyBonus;
        public string FamilyReason = "";
        public int CombinedScore;
        public ResolvedSpecs CandidateSpecs = new();
        /// <summary>A model of a folded designator that names nothing (the generic glider) while the remote aircraft does: used only when nothing better is installed</summary>
        public bool GenericFallback;
    }

    /// <summary>Models of one title that were excluded as physically implausible, with the reason (rotor vs fixed wing, absurd weight ratio).</summary>
    public sealed class ExcludedGroup
    {
        public string Title = "";
        public string Reason = "";
        public int Count;
    }

    /// <summary>Everything the report needs beyond the MatchTrace: remote data, full ranking, why nothing was plausible.</summary>
    public sealed class MatchExplanation
    {
        public MatchRequest EffectiveRequest;
        public ResolvedSpecs RemoteSpecs = new();
        /// <summary>The eligible candidates, best first. Implausible models are not ranked: see <see cref="ExcludedCount"/> and <see cref="ExcludedGroups"/>.</summary>
        public List<RankedCandidate> Ranking = [];
        public int ExcludedCount;
        /// <summary>The first excluded titles (at most <see cref="MaxExcludedGroups"/>) with their reason and number of liveries</summary>
        public List<ExcludedGroup> ExcludedGroups = [];
        public const int MaxExcludedGroups = 50;
        public bool NoPlausibleMatch;
        /// <summary>Notes about the request itself (alias correction ...)</summary>
        public List<string> RequestNotes = [];
        public int ModelCount;
    }

    public sealed class CombinedResult
    {
        /// <summary>The chosen model; null when nothing plausible is installed</summary>
        public Model Model;
        public MatchType Type;
        public MatchTrace Trace = new();
        public MatchExplanation Explanation = new();
    }

    /// <summary>
    /// The proposed next-generation matcher: JoinFS' tiers and baseline signals (user substitution, exact title, ICAO type,
    /// airline, class, WTC, typerole) plus a physical-similarity score, a plausibility gate, wrong-tag correction through the
    /// alias table and a deterministic ordering. Same inputs always give the same answer, and every step is explained.
    /// </summary>
    public sealed class CombinedMatcher
    {
        /// <summary>Points the similarity adds at most (similarity x confidence x this) - between an airline match (100) and ICAO type (200).</summary>
        public const int SimilarityPointsMax = 100;

        /// <summary>A candidate must be at least this alike (when the comparison has data) unless its ICAO type is exact.</summary>
        public const double MinSimilarity = 0.5;

        /// <summary>Points for a candidate of the same manufacturer, same category and a similar size - enough to beat another make that merely looks closer.</summary>
        public const int SameManufacturerBonus = 40;

        /// <summary>For a designator several aircraft share (GLID ...): a model of another kind of aircraft - between an airline match (100) and the exact type (200)</summary>
        public const int OtherKindOfAircraftPoints = 120;

        /// <summary>Aircraft whose physical similarity is above this are "almost the same" (A320 and A20N, B744 and B748) and earn up to <see cref="NearIdenticalMax"/> points; there is no list of aircraft families</summary>
        public const double NearIdenticalFrom = 0.8;
        public const int NearIdenticalMax = 60;
        /// <summary>Two aircraft are only called identical when at least this much of the weighted comparison is known</summary>
        public const double NearIdenticalMinConfidence = 0.75;

        /// <summary>The light wake category: general aviation, never an airliner. Only when Doc8643 has no wake category the weight decides (<see cref="AirlinerMinMtowKg"/>).</summary>
        const string LightWake = "L";
        const double AirlinerMinMtowKg = 7000;

        /// <summary>A callsign of an airline: the three-letter ICAO code followed by the flight number (UAE123, DLH4AB). A registration (N748UA, D-EABC) is not.</summary>
        static readonly Regex CallsignWithAirline = new(@"^([A-Z]{3})\d{1,4}[A-Z]{0,2}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>A model without any ICAO tag whose title names the requested type (a curated title hint) earns the type/class/WTC points at this share</summary>
        public const double TitleInferredTypeFactor = 0.75;

        /// <summary>
        /// For a designator several aircraft share (GLID), points per word the candidate's title has in common with the remote title, at most
        /// <see cref="TitleTokenBonusMax"/>: a tie-breaker that stays inside the gap between another kind of aircraft (120) and the exact type (200).
        /// </summary>
        public const int TitleTokenPoints = 10;
        public const int TitleTokenBonusMax = 30;

        /// <summary>For a folded designator, a model whose title names the same aircraft (the same title hint) as the remote aircraft: above the exact tag, whatever the tag is.</summary>
        public const int SameHintPoints = 250;

        /// <summary>The bonus for this many title words in common.</summary>
        public static int TitleTokenBonus(int sharedTokens) => Math.Min(TitleTokenBonusMax, sharedTokens * TitleTokenPoints);

        /// <summary>"Similar size" for the same-make rule: weights within this ratio (or spans within <see cref="FamilyMaxSpanRatio"/> when weight is unknown)</summary>
        public const double FamilyMaxMtowRatio = 2.5;
        public const double FamilyMaxSpanRatio = 1.6;

        readonly IMatchCatalog catalog;
        readonly ReferenceSpecs reference;
        readonly SpecResolver specResolver;
        readonly SimilarityScorer scorer;
        readonly AirlineResolver airlines;
        readonly ModelSpecCache specCache;

        public CombinedMatcher(IMatchCatalog catalog, ReferenceSpecs reference, SimilarityScorer scorer = null, AirlineResolver airlines = null)
        {
            this.airlines = airlines ?? AirlineResolver.Empty;
            this.catalog = catalog;
            this.reference = reference;
            this.scorer = scorer ?? new SimilarityScorer();
            specResolver = new SpecResolver(reference, catalog.Doc8643);
            specCache = new ModelSpecCache(specResolver);
        }

        /// <summary>
        /// The request's attribute table always shows what was asked for (e.g. "MD11F", "FEDEX"), never the corrected value the
        /// matcher worked with; the corrections are listed in the steps and in the "Why" section.
        /// </summary>
        public CombinedResult Match(MatchRequest original)
        {
            CombinedResult result = MatchCorrected(original);
            foreach (var attribute in result.Trace.attributes)
            {
                if (attribute.attribute == MatchAttribute.IcaoType) attribute.requested = original.IcaoType;
                else if (attribute.attribute == MatchAttribute.IcaoAirline) attribute.requested = original.IcaoAirline;
                else if (attribute.attribute == MatchAttribute.Typerole)
                {
                    // the typerole actually used (class code overrules a stated one) with the stated one for reference - the score is for the former
                    string stated = RoleName(original.Typerole), used = RoleName(result.Explanation.EffectiveRequest?.Typerole ?? original.Typerole);
                    attribute.requested = stated == used ? used : $"{used} (stated: {stated})";
                }
            }
            return result;
        }

        string RoleName(int role) => catalog.RoleName(role);

        CombinedResult MatchCorrected(MatchRequest original)
        {
            CombinedResult result = new();
            MatchExplanation explanation = result.Explanation;
            explanation.ModelCount = catalog.Models.Count;

            // Substitute and Original come first and see the request exactly as it was sent - an explicit user choice or an exact
            // installed title is never second-guessed by the corrections below
            (string originalClass, string originalWtc) = IdentityScorer.ResolveRemoteClass(original, catalog.Doc8643);
            if (TryExplicitTiers(original, result, originalClass, originalWtc))
            {
                explanation.EffectiveRequest = original;
                explanation.RemoteSpecs = specResolver.ForRemote(original);
                return result;
            }

            // only now the request is corrected (type alias, airline, typerole) for the scoring tiers
            MatchRequest request = CorrectTyperole(CorrectAirline(CorrectIcaoTag(original, explanation), explanation), explanation);
            explanation.EffectiveRequest = request;
            explanation.RemoteSpecs = specResolver.ForRemote(request);
            AddAirlineAvailabilityNote(request, explanation);
            result.Trace.steps.AddRange(explanation.RequestNotes);

            (string remoteClass, string remoteWtc) = IdentityScorer.ResolveRemoteClass(request, catalog.Doc8643);
            explanation.Ranking = Rank(request, remoteClass, remoteWtc, explanation.RemoteSpecs.Specs, explanation);

            // the generic model of a folded designator is a last resort: any acceptable model that names something comes first
            RankedCandidate winner = explanation.Ranking.FirstOrDefault(c => IsAcceptable(c) && !c.GenericFallback) ?? explanation.Ranking.FirstOrDefault(IsAcceptable);
            if (winner != null)
            {
                return Accept(result, winner, request, remoteClass, remoteWtc, explanation);
            }

            return NoPlausible(result, request, remoteClass, remoteWtc, explanation, original.Typerole);
        }

        /// <summary>
        /// An airline that is not a valid ICAO code (atc_airline "FDX" or a name "FEDEX" in the wrong field, or only the title
        /// "FedEx N234234") is resolved through ICAO_Airlines.dat; the result counts as guessed.
        /// </summary>
        MatchRequest CorrectAirline(MatchRequest request, MatchExplanation explanation)
        {
            AirlineResolution resolution = airlines.Resolve(request.IcaoAirline, request.AtcAirline, request.Title, request.Livery);
            if (!resolution.Changed || resolution.Icao.Equals(request.IcaoAirline, StringComparison.OrdinalIgnoreCase)) return request;

            explanation.RequestNotes.Add($"Airline: {resolution.Note}; '{resolution.Icao}' is used for matching{(resolution.Guessed ? " (guessed - airline points count a fifth)" : "")}.");
            return Copy(request, request.IcaoType, resolution.Icao, resolution.Guessed);
        }

        /// <summary>When the requested airline is valid but no installed model carries it, say so - the airline signal cannot score then.</summary>
        void AddAirlineAvailabilityNote(MatchRequest request, MatchExplanation explanation)
        {
            if (request.IcaoAirline.Length == 0 || !airlines.IsKnownCode(request.IcaoAirline)) return;
            if (catalog.Models.Any(m => m.icaoAirline.Equals(request.IcaoAirline, StringComparison.OrdinalIgnoreCase))) return;

            string name = airlines.NameOf(request.IcaoAirline);
            explanation.RequestNotes.Add($"Airline: '{request.IcaoAirline}'{(name.Length > 0 ? " (" + name + ")" : "")} is a valid ICAO airline code, but no installed model carries it - the airline signal cannot score, the choice rests on type, class, WTC and similarity.");
        }

        /// <summary>
        /// The class code overrules the typerole: not every aircraft has a fitting typerole (JoinFS has none for a tri-motor), while the
        /// class code (given, or from the ICAO type in Doc8643) always describes the airframe. A role derived from it replaces a differing one.
        /// </summary>
        MatchRequest CorrectTyperole(MatchRequest request, MatchExplanation explanation)
        {
            (string classCode, string wtc) = IdentityScorer.ResolveRemoteClass(request, catalog.Doc8643);
            int derived = TypeRole.FromClassCode(request.IcaoType, classCode, wtc);
            if (derived == 0 || derived == request.Typerole) return request;

            string Name(int role) => RoleName(role);
            explanation.RequestNotes.Add($"Typerole: the class code '{classCode}' implies '{Name(derived)}', which overrules the stated '{Name(request.Typerole)}' (the class code is more reliable than the typerole).");
            MatchRequest corrected = Copy(request, request.IcaoType, request.IcaoAirline, false);
            corrected.IcaoAirlineGuessed = request.IcaoAirlineGuessed;
            corrected.Typerole = derived;
            return corrected;
        }

        /// <summary>
        /// Tiers 1 and 2, exactly as Substitution.Match runs them: the substitution the user configured for the title, then an installed model
        /// with exactly the requested title (and livery on builds that have one). True when one of them decided.
        /// </summary>
        bool TryExplicitTiers(MatchRequest request, CombinedResult result, string remoteClass, string remoteWtc)
        {
            string title = request.Title;
            var steps = result.Trace.steps;
            MatchAttribute[] decisive = request.LiveryAware ? [MatchAttribute.Title, MatchAttribute.Livery] : [MatchAttribute.Title];

            if (catalog.Matches.TryGetValue(title, out Model overrideModel))
            {
                Model target = request.LiveryAware ? catalog.GetModel(overrideModel.title, overrideModel.variation) : catalog.GetModel(overrideModel.title);
                if (target != null)
                {
                    steps.Add($"Substitute: found a user-defined override for title '{title}' -> '{target.title}' (Settings > Model Matching), and the target model is currently installed.");
                    Finish(result, target, MatchType.Substitute, request, remoteClass, remoteWtc, null, decisive);
                    return true;
                }
                steps.Add($"Substitute: a user-defined override exists for title '{title}' -> '{overrideModel.title}', but that target model is not currently installed/scanned. Falling through to the next matching tier.");
            }
            else
            {
                steps.Add("Substitute: no user-defined override configured for this title.");
            }

            Model original = request.LiveryAware ? catalog.GetModel(title, request.Livery) : catalog.GetModel(title);
            if (original != null)
            {
                steps.Add(request.LiveryAware
                    ? $"Original: an installed model exactly matches the requested title '{title}' and livery '{request.Livery}'."
                    : $"Original: an installed model exactly matches the requested title '{title}'.");
                Finish(result, original, MatchType.Original, request, remoteClass, remoteWtc, null, decisive);
                return true;
            }

            var siblings = request.LiveryAware ? catalog.Models.Where(m => m.title.Equals(title, StringComparison.Ordinal)).ToList() : [];
            steps.Add(siblings.Count > 0
                ? $"Original: title '{title}' is installed, but not with livery/variation '{request.Livery}'. Installed liveries for this title: {string.Join(", ", siblings.Select(m => "'" + m.variation + "'"))}."
                : $"Original: no installed model has title '{title}'.");
            return false;
        }

        /// <summary>Record the outcome and fill the requested-vs-matched attribute grid.</summary>
        void Finish(CombinedResult result, Model matched, MatchType type, MatchRequest request, string remoteClass, string remoteWtc,
            Dictionary<MatchAttribute, int> attributeScores, params MatchAttribute[] decisiveAttrs)
        {
            result.Model = matched;
            result.Type = type;
            IdentityScorer.FillAttributes(result.Trace, matched, request, remoteClass, remoteWtc, RoleName(request.Typerole),
                matched != null ? RoleName(matched.typerole) : "", attributeScores, decisiveAttrs);
        }

        static MatchRequest Copy(MatchRequest r, string icaoType, string icaoAirline, bool airlineGuessed) => new()
        {
            Callsign = r.Callsign, LiveryAware = r.LiveryAware, Title = r.Title, Livery = r.Livery, IcaoType = icaoType, IcaoAirline = icaoAirline,
            AtcAirline = r.AtcAirline, IcaoAirlineGuessed = airlineGuessed || r.IcaoAirlineGuessed, ClassCode = r.ClassCode, Wtc = r.Wtc,
            ClassCodeConfirmed = r.ClassCodeConfirmed, Typerole = r.Typerole, TyperoleDerived = r.TyperoleDerived, Registration = r.Registration
        };

        /// <summary>A type tag with a curated alias ("500E" -> "H500") is replaced, with a note.</summary>
        MatchRequest CorrectIcaoTag(MatchRequest request, MatchExplanation explanation)
        {
            string icao = request.IcaoType;
            if (icao.Length == 0) return request;

            // an official ICAO designator always rules: the alias table only repairs tags that are not designators
            if (catalog.Doc8643.IsRecognized(icao)) return request;

            string resolved = reference.ResolveAlias(icao);
            if (resolved == icao) return request;

            explanation.RequestNotes.Add($"ICAO type '{icao}': it is not a Doc8643 designator and the alias table maps it to '{resolved}', which is used for matching.");
            return Copy(request, resolved, request.IcaoAirline, false);
        }

        /// <summary>What depends only on a candidate's physical data - computed once per distinct spec set, not once per model.</summary>
        sealed class GroupEvaluation
        {
            public SimilarityResult Similarity;
            public int Points;
            public int NearPoints;
            public int FamilyBonus;
            public string FamilyReason = "";
        }

        List<RankedCandidate> Rank(MatchRequest request, string remoteClass, string remoteWtc, AircraftSpecs remoteSpecs, MatchExplanation explanation)
        {
            string registrationAlnum = TextTokens.AlnumOnly(request.Registration);
            IReadOnlyList<Model> models = catalog.Models;
            specCache.Validate(models);

            // thousands of models share a handful of types (and liveries): judge each distinct spec set once
            Dictionary<ResolvedSpecs, GroupEvaluation> groups = new(ReferenceEqualityComparer.Instance);
            Dictionary<string, ExcludedGroup> excludedByTitle = new(StringComparer.Ordinal);
            List<RankedCandidate> ranked = [];
            // the title-driven matching is only for the designators ICAO collapsed (GLID, GLIM, UHEL ...) and only when the data tells their aircraft apart
            bool foldedRequest = catalog.Doc8643.IsCollapsed(request.IcaoType) && reference.RowCount(request.IcaoType) > 1;
            // the type the remote aircraft stands for: its tag, or the specific type its title narrowed a folded tag down to
            string remoteType = foldedRequest && remoteSpecs.Name.Length > 0 && explanation.RemoteSpecs.EffectiveIcao.Length > 0 ? explanation.RemoteSpecs.EffectiveIcao : request.IcaoType;
            IReadOnlySet<string> remoteTokens = foldedRequest ? TitleTokens.Of(request.Title) : null;
            Dictionary<string, IReadOnlySet<string>> tokensByTitle = new(StringComparer.Ordinal);
            // livery before exact type is for airliners only, and only for an airline that is certain (a stray callsign of a GA plane must never re-type it)
            string verifiedAirline = IsAirlinerKind(request.IcaoType, remoteWtc, remoteSpecs, request.Typerole) ? VerifiedAirline(request) : "";

            foreach (var model in models)
            {
                ResolvedSpecs candidateSpecs = specCache.For(model);
                if (!groups.TryGetValue(candidateSpecs, out GroupEvaluation group))
                {
                    group = Evaluate(remoteSpecs, candidateSpecs);
                    groups[candidateSpecs] = group;
                }

                if (group.Similarity.Gated)
                {
                    NoteExcluded(explanation, excludedByTitle, model, group.Similarity.GateReason);
                    continue;
                }

                CandidateScore baselineScore = IdentityScorer.Score(model, request, remoteClass, remoteWtc, registrationAlnum, typeroleIsWeakHint: true);
                AddTitleInferredIdentity(baselineScore, model, candidateSpecs, remoteType, foldedRequest, remoteClass, remoteWtc);
                if (remoteTokens != null) AddSharedTitleWordPoints(baselineScore, model, remoteTokens, tokensByTitle);
                bool genericFallback = foldedRequest && ApplyFoldedIdentity(baselineScore, model, candidateSpecs, remoteType, request, explanation.RemoteSpecs);
                // for GLID, GLIM ... the title decides what the tag cannot; a physical "almost identical" must not outweigh that
                int nearPoints = foldedRequest ? 0 : group.NearPoints;
                bool liveryFirst = verifiedAirline.Length > 0 && model.icaoAirline.Equals(verifiedAirline, StringComparison.OrdinalIgnoreCase)
                    && group.Similarity.Confidence > 0 && group.Similarity.Score >= NearIdenticalFrom && IsAirlinerKind(model.icaoType, model.wtc, candidateSpecs.Specs, model.typerole);

                ranked.Add(new RankedCandidate
                {
                    Model = model,
                    BaselineScore = baselineScore.Score,
                    BaselineContributions = baselineScore.Contributions,
                    AttributeScores = baselineScore.AttributeScores,
                    CandidateSpecs = candidateSpecs,
                    GenericFallback = genericFallback,
                    Similarity = group.Similarity,
                    SimilarityPoints = group.Points,
                    NearIdenticalPoints = nearPoints,
                    LiveryFirst = liveryFirst,
                    FamilyBonus = group.FamilyBonus,
                    FamilyReason = group.FamilyReason,
                    CombinedScore = baselineScore.Score + group.Points + nearPoints + group.FamilyBonus
                });
            }

            // deterministic order: best score, then most alike, then title/variation alphabetically
            ranked.Sort(CompareCandidates);
            return ranked;
        }

        GroupEvaluation Evaluate(AircraftSpecs remoteSpecs, ResolvedSpecs candidateSpecs)
        {
            SimilarityResult similarity = scorer.Compare(remoteSpecs, candidateSpecs.Specs);
            // a model without any spec data was not really compared: it gets no similarity credit (it can still win on its identity)
            if (candidateSpecs.CoarseOnly && !similarity.Gated) { similarity.Score = 0; similarity.Confidence = 0; }
            (int familyBonus, string familyReason) = similarity.Gated ? (0, "") : SameManufacturerRule(remoteSpecs, candidateSpecs.Specs);
            return new GroupEvaluation
            {
                Similarity = similarity,
                Points = (int)Math.Round(SimilarityPointsMax * similarity.Score * similarity.Confidence),
                NearPoints = similarity.Gated ? 0 : NearIdenticalBonus(similarity),
                FamilyBonus = familyBonus,
                FamilyReason = familyReason
            };
        }

        static int CompareCandidates(RankedCandidate a, RankedCandidate b)
        {
            int byLivery = b.LiveryFirst.CompareTo(a.LiveryFirst);
            if (byLivery != 0) return byLivery;
            int byScore = b.CombinedScore.CompareTo(a.CombinedScore);
            if (byScore != 0) return byScore;
            int bySimilarity = b.Similarity.Score.CompareTo(a.Similarity.Score);
            if (bySimilarity != 0) return bySimilarity;
            int byTitle = string.CompareOrdinal(a.Model.title, b.Model.title);
            return byTitle != 0 ? byTitle : string.CompareOrdinal(a.Model.variation, b.Model.variation);
        }

        static void NoteExcluded(MatchExplanation explanation, Dictionary<string, ExcludedGroup> byTitle, Model model, string reason)
        {
            explanation.ExcludedCount++;
            if (byTitle.TryGetValue(model.title, out ExcludedGroup group))
            {
                group.Count++;
            }
            else if (explanation.ExcludedGroups.Count < MatchExplanation.MaxExcludedGroups)
            {
                group = new ExcludedGroup { Title = model.title, Reason = reason, Count = 1 };
                byTitle[model.title] = group;
                explanation.ExcludedGroups.Add(group);
            }
        }

        /// <summary>
        /// Up to <see cref="NearIdenticalMax"/> points for aircraft that are almost the same: 0 at a similarity of <see cref="NearIdenticalFrom"/>, rising smoothly to the
        /// maximum at identical data, scaled by the confidence and only when at least <see cref="NearIdenticalMinConfidence"/> of the comparison is known. Replaces the
        /// flat bonus of the family list (related.dat): which aircraft look alike is decided by their data, not by a list.
        /// </summary>
        public static int NearIdenticalBonus(SimilarityResult similarity)
        {
            if (!(similarity.Score > NearIdenticalFrom) || !(similarity.Confidence >= NearIdenticalMinConfidence)) return 0;
            double t = Math.Min(1, (similarity.Score - NearIdenticalFrom) / (1 - NearIdenticalFrom));
            return (int)Math.Round(NearIdenticalMax * t * t * (3 - 2 * t) * similarity.Confidence, MidpointRounding.AwayFromZero);
        }

        /// <summary>The airline of the request when it is certain: a known ICAO code that was reported (not guessed from the title), or the prefix of a callsign like UAE123.</summary>
        string VerifiedAirline(MatchRequest request)
        {
            string reported = request.IcaoAirline ?? "";
            if (!request.IcaoAirlineGuessed && airlines.IsKnownCode(reported)) return reported.ToUpperInvariant();

            Match callsign = CallsignWithAirline.Match((request.Callsign ?? "").Trim().ToUpperInvariant());
            return callsign.Success && airlines.IsKnownCode(callsign.Groups[1].Value) ? callsign.Groups[1].Value : "";
        }

        /// <summary>
        /// Not general aviation, a rotorcraft, balloon, airship, glider or motor glider: a fixed-wing type outside the light wake category - jets, turboprops
        /// and piston airliners alike. Judged from the Doc8643 wake category; only without one the weight decides.
        /// </summary>
        bool IsAirlinerKind(string icaoType, string wtc, AircraftSpecs specs, int typerole)
        {
            if (catalog.Doc8643.IsCollapsed(icaoType) || specs.Rotor == true || typerole is TypeRole.Glider or TypeRole.Balloon or TypeRole.Airship) return false;

            string wake = wtc.Length > 0 ? wtc : catalog.Doc8643.TryGet(icaoType, out var row) ? row.Wtc : "";
            return wake.Length > 0 ? wake != LightWake : (specs.MtowKg ?? 0) >= AirlinerMinMtowKg;
        }

        /// <summary>
        /// For a designator several aircraft share (GLID), the tag says little, the title says more. A model that carries the tag, or has no real designator tag and
        /// whose title resolves to the remote aircraft's type, is judged by what its title names compared with the remote title:
        /// the same title hint (the same aircraft) <see cref="SameHintPoints"/>, the same class 200, another class <see cref="OtherKindOfAircraftPoints"/>, and a generic
        /// model (no hint) while the remote names something also that level but flagged as a last resort. Returns true for that last resort.
        /// </summary>
        bool ApplyFoldedIdentity(CandidateScore score, Model model, ResolvedSpecs modelSpecs, string remoteType, MatchRequest request, ResolvedSpecs remote)
        {
            bool exactTag = model.icaoType.Equals(request.IcaoType, StringComparison.OrdinalIgnoreCase);
            bool tagLeavesTypeToTitle = !(model.icaoType.Length > 0 && catalog.Doc8643.IsRecognized(model.icaoType))
                && (modelSpecs.EffectiveIcao.Equals(remoteType, StringComparison.OrdinalIgnoreCase) || reference.IsStandInFor(request.IcaoType, modelSpecs.EffectiveIcao));
            if (!exactTag && !tagLeavesTypeToTitle) return AddStandInPoints(score, model, request);

            bool remoteNamed = remote.MatchedHint.Length > 0, modelNamed = modelSpecs.MatchedHint.Length > 0;
            bool sameRow = modelSpecs.Specs.Name == remote.Specs.Name || reference.IsMemberOfRow(modelSpecs.EffectiveIcao, remote.Specs.Name, request.IcaoType);
            bool genericFallback = false;
            int points;
            string why;
            if (remoteNamed && modelNamed && modelSpecs.MatchedHint.Equals(remote.MatchedHint, StringComparison.OrdinalIgnoreCase))
            {
                points = SameHintPoints;
                why = $"same title hint '{remote.MatchedHint}' as the remote aircraft";
            }
            else if (sameRow)
            {
                points = 200;
                why = $"same kind of aircraft ('{remote.Specs.Name}')";
            }
            else
            {
                points = OtherKindOfAircraftPoints;
                genericFallback = remoteNamed && !modelNamed;
                why = genericFallback
                    ? $"generic model: its title names nothing, the remote aircraft names '{remote.MatchedHint}' (last resort)"
                    : $"another kind of aircraft ('{modelSpecs.Specs.Name}' vs '{remote.Specs.Name}')";
            }

            int before = score.AttributeScores.TryGetValue(MatchAttribute.IcaoType, out int current) ? current : 0;
            score.Score += points - before;
            score.AttributeScores[MatchAttribute.IcaoType] = points;
            score.Contributions.Add($"'{request.IcaoType}' covers several aircraft: {why} ({(before > 0 ? $"type points {before} -> {points}" : $"+{points}")})");
            return genericFallback;
        }

        /// <summary>
        /// A model with a designator of its own that can stand in for the folded designator - an LS8 for a GLID, judged by its physical data (same kind as the designator's
        /// default row), not by a list - is "another kind of aircraft" (<see cref="OtherKindOfAircraftPoints"/>), unless it already scored more for its type.
        /// </summary>
        bool AddStandInPoints(CandidateScore score, Model model, MatchRequest request)
        {
            if (score.AttributeScores.ContainsKey(MatchAttribute.IcaoType) || !reference.IsStandInFor(request.IcaoType, model.icaoType)) return false;

            score.Score += OtherKindOfAircraftPoints;
            score.AttributeScores[MatchAttribute.IcaoType] = OtherKindOfAircraftPoints;
            score.Contributions.Add($"'{request.IcaoType}' covers several aircraft: '{model.icaoType}' is a specific type that can stand in for it (+{OtherKindOfAircraftPoints})");
            return false;
        }

        /// <summary>The title words a model shares with the remote aircraft, when the requested designator covers several aircraft.</summary>
        static void AddSharedTitleWordPoints(CandidateScore score, Model model, IReadOnlySet<string> remoteTokens, Dictionary<string, IReadOnlySet<string>> tokensByTitle)
        {
            if (!tokensByTitle.TryGetValue(model.title, out IReadOnlySet<string> modelTokens))
            {
                modelTokens = TitleTokens.Of(model.title);
                tokensByTitle[model.title] = modelTokens;
            }
            int shared = TitleTokens.SharedCount(remoteTokens, modelTokens);
            int points = TitleTokenBonus(shared);
            if (points == 0) return;

            score.Score += points;
            score.Contributions.Add($"shared title words with the remote aircraft ({shared}, +{points})");
        }

        /// <summary>
        /// A model the simulator left untagged (no ICAO type) but whose title names the requested type - "S12-G: Passengers" for a Stemme S12 - is the
        /// aircraft itself; without this it would score nothing next to models that merely carry a tag. Type, class and WTC count at
        /// <see cref="TitleInferredTypeFactor"/>.
        /// </summary>
        void AddTitleInferredIdentity(CandidateScore score, Model model, ResolvedSpecs modelSpecs, string remoteType, bool collapsedRequest, string remoteClass, string remoteWtc)
        {
            // a model without any tag is typed from its title; for a collapsed designator (GLID ...) so is one whose tag is no real designator ("JS3-15", "AS7")
            // - the title is only the tie-breaker where the collapsed tag cannot tell the aircraft apart; elsewhere a tag is judged by itself and the physical data
            if (remoteType.Length == 0) return;
            if (model.icaoType.Length > 0 && (!collapsedRequest || catalog.Doc8643.IsRecognized(model.icaoType))) return;
            if (!modelSpecs.EffectiveIcao.Equals(remoteType, StringComparison.OrdinalIgnoreCase)) return;

            int type = (int)Math.Round(200 * TitleInferredTypeFactor);
            score.Score += type;
            score.AttributeScores[MatchAttribute.IcaoType] = type;
            score.Contributions.Add($"title names ICAO type '{remoteType}' (title hint, model without a designator tag, +{type})");

            if (catalog.Doc8643.TryGet(remoteType, out var row))
            {
                if (remoteClass.Length == 3 && row.ClassCode == remoteClass && model.classCode.Length == 0)
                {
                    int cls = (int)Math.Round(100 * TitleInferredTypeFactor);
                    score.Score += cls;
                    score.AttributeScores[MatchAttribute.ClassCode] = cls;
                    score.Contributions.Add($"class code '{remoteClass}' via the title-named type (+{cls})");
                }
                if (remoteWtc.Length > 0 && row.Wtc == remoteWtc && model.wtc.Length == 0)
                {
                    int wtc = (int)Math.Round(40 * TitleInferredTypeFactor);
                    score.Score += wtc;
                    score.AttributeScores[MatchAttribute.Wtc] = wtc;
                    score.Contributions.Add($"WTC '{remoteWtc}' via the title-named type (+{wtc})");
                }
            }
        }

        static (int points, string reason) SameManufacturerRule(AircraftSpecs remote, AircraftSpecs candidate)
        {
            if (remote.Manufacturer.Length == 0 || remote.Manufacturer != candidate.Manufacturer) return (0, "");
            if (!remote.Rotor.HasValue || !candidate.Rotor.HasValue || remote.Rotor != candidate.Rotor) return (0, "");

            if (remote.MtowKg.HasValue && candidate.MtowKg.HasValue)
            {
                double ratio = Ratio(remote.MtowKg.Value, candidate.MtowKg.Value);
                return ratio <= FamilyMaxMtowRatio
                    ? (SameManufacturerBonus, $"same manufacturer ({remote.Manufacturer}), same category, weight within {ratio:0.0}x")
                    : (0, "");
            }
            if (remote.SpanM.HasValue && candidate.SpanM.HasValue)
            {
                double ratio = Ratio(remote.SpanM.Value, candidate.SpanM.Value);
                return ratio <= FamilyMaxSpanRatio
                    ? (SameManufacturerBonus, $"same manufacturer ({remote.Manufacturer}), same category, span within {ratio:0.0}x")
                    : (0, "");
            }
            return (0, "");
        }

        static double Ratio(double a, double b) => Math.Max(a, b) / Math.Min(a, b);

        static bool IsExactIcao(RankedCandidate candidate, MatchRequest request) =>
            request.IcaoType.Length > 0 && candidate.Model.icaoType.Equals(request.IcaoType, StringComparison.OrdinalIgnoreCase);

        bool IsAcceptable(RankedCandidate candidate)
        {
            if (candidate.CombinedScore < Substitution.MinMatchScore) return false;
            bool comparable = candidate.Similarity.Confidence > 0;
            return !comparable || candidate.Similarity.Score >= MinSimilarity || candidate.AttributeScores.ContainsKey(MatchAttribute.IcaoType);
        }

        CombinedResult Accept(CombinedResult result, RankedCandidate winner, MatchRequest request, string remoteClass, string remoteWtc, MatchExplanation explanation)
        {
            Model model = winner.Model;
            MatchType type = model.icaoType.Length > 0 && request.IcaoType.Length > 0 && model.icaoType.Equals(request.IcaoType, StringComparison.OrdinalIgnoreCase) ? MatchType.Icao
                : model.classCode.Length == 3 && model.classCode == remoteClass ? MatchType.Category
                : MatchType.Auto;

            result.Trace.steps.Add($"Scoring (combined): {explanation.ModelCount} installed model(s) compared on JoinFS signals plus physical similarity; {explanation.ExcludedCount} excluded as physically implausible. " +
                $"Winner '{model.title}' / '{model.variation}' scored {winner.CombinedScore} = {winner.BaselineScore} (JoinFS signals) + {winner.SimilarityPoints} (similarity {winner.Similarity.Score:0.00} x confidence {winner.Similarity.Confidence:0.00})" +
                (winner.NearIdenticalPoints > 0 ? $" + {winner.NearIdenticalPoints} (almost identical)" : "") +
                (winner.LiveryFirst ? " [airliner of the requested airline and at least 80 % alike: the livery ranks before the exact type]" : "") +
                (winner.FamilyBonus > 0 ? $" + {winner.FamilyBonus} ({winner.FamilyReason})." : "."));

            result.Trace.topCandidates = explanation.Ranking.Take(5).Select(r => new MatchTrace.Candidate
            {
                title = r.Model.title,
                variation = r.Model.variation,
                totalScore = r.CombinedScore,
                contributions = [.. r.BaselineContributions, $"similarity {r.Similarity.Score:0.00} x confidence {r.Similarity.Confidence:0.00} (+{r.SimilarityPoints})",
                    .. (r.NearIdenticalPoints > 0 ? new[] { $"almost identical to the remote aircraft (+{r.NearIdenticalPoints})" } : []),
                    .. (r.LiveryFirst ? new[] { "requested airline on an airliner at least 80 % alike: ranked before the exact type" } : []),
                    .. (r.FamilyBonus > 0 ? new[] { $"{r.FamilyReason} (+{r.FamilyBonus})" } : [])]
            }).ToList();

            Finish(result, model, type, request, remoteClass, remoteWtc, winner.AttributeScores);
            return result;
        }

        CombinedResult NoPlausible(CombinedResult result, MatchRequest request, string remoteClass, string remoteWtc, MatchExplanation explanation, int statedTyperole)
        {
            explanation.NoPlausibleMatch = true;
            RankedCandidate best = explanation.Ranking.FirstOrDefault();
            string why = explanation.ModelCount == 0
                ? "no models are installed/scanned at all"
                : best == null
                    ? $"every installed model was excluded as physically implausible ({string.Join("; ", explanation.ExcludedGroups.Take(3).Select(g => "'" + g.Title + "': " + g.Reason))}{(explanation.ExcludedGroups.Count > 3 || explanation.ExcludedCount > 3 ? "; ..." : "")})"
                    : $"the best candidate '{best.Model.title}' reached {best.CombinedScore} (similarity {best.Similarity.Score:0.00}), below the acceptance rules";
            result.Trace.steps.Add($"Scoring (combined): no physically plausible installed model - {why}.");

            // the default of the aircraft's class, then of related classes - each one only when it is plausible for this aircraft
            string classKey = DefaultClass.For(request, catalog.Doc8643, reference, statedTyperole);
            if (classKey.Length == 0)
            {
                result.Trace.steps.Add("Default: the kind of aircraft is unknown (no folded designator, no class code, no typerole), so there is no default to use.");
            }
            foreach (string key in DefaultClass.Chain(classKey))
            {
                string name = $"'{DefaultClass.NameOf(key)}' ({key})" + (key == classKey ? "" : $", tried for '{DefaultClass.NameOf(classKey)}'");
                Model candidate = catalog.DefaultModel(key, out bool userSet);
                if (candidate == null)
                {
                    result.Trace.steps.Add($"Default: no model of class {name} is installed.");
                    continue;
                }
                RankedCandidate defaultRank = Plausible(candidate);
                if (defaultRank == null && userSet)
                {
                    // the user's choice does not fit this aircraft: the automatic one of the same class still may
                    result.Trace.steps.Add($"Default: the default of class {name} set by you, '{candidate.title}', is not plausible for this aircraft.");
                    userSet = false;
                    candidate = catalog.AutomaticDefault(key);
                    if (candidate == null) continue;
                    defaultRank = Plausible(candidate);
                }
                if (defaultRank == null)
                {
                    result.Trace.steps.Add($"Default: the default of class {name}, '{candidate.title}', is not plausible for this aircraft.");
                    continue;
                }
                result.Trace.steps.Add($"Default: using the default of class {name} -> '{candidate.title}' ({(userSet ? "set by you" : "chosen automatically")}).");
                Finish(result, defaultRank.Model, MatchType.Default, request, remoteClass, remoteWtc, null, MatchAttribute.ClassCode);
                return result;
            }

            result.Trace.steps.Add("Last resort: refused - substituting an implausible model (for example a light single for a wide-body) is worse than showing none.");
            Finish(result, null, MatchType.Default, request, remoteClass, remoteWtc, null);
            return result;

            // the ranking holds every installed model that is not physically implausible for the aircraft
            RankedCandidate Plausible(Model model) => explanation.Ranking.FirstOrDefault(r => r.Model.title == model.title && r.Model.variation == model.variation);
        }
    }
}
