using System;
using System.Collections.Generic;
using System.Linq;
using Model = JoinFS.Substitution.Model;

namespace JoinFS.Matching
{
    /// <summary>One kind of aircraft that has a default model: what it is called, which types are typical for it, and where to look when none is installed.</summary>
    /// <param name="Key">Language-neutral key: a Doc8643 class code ("L1P"), optionally split by wake category ("L2J/H"), or a folded designator ("GLID")</param>
    /// <param name="Name">English name; the UI translates it</param>
    /// <param name="Preferred">ICAO types that are typical for the class, most typical first; the automatic choice takes them in this order</param>
    /// <param name="Related">Classes to try, in order, when this one has no plausible model</param>
    /// <param name="LightSingleLast">After the related classes, a light single (L1P) as the very last resort (gliders)</param>
    public sealed record DefaultClassInfo(string Key, string Name, string[] Preferred, string[] Related, bool LightSingleLast = false);

    /// <summary>
    /// Default models are kept per aircraft class, not per typerole. The class of an aircraft comes from Doc8643: its class code (engines,
    /// engine type, land or rotorcraft) and, where it means size, its wake category; gliders, balloons, airships and microlights have a folded
    /// designator instead (GLID, GLIM, BALL, SHIP, UHEL, GYRO, ULAC). Only the "typical types" lists are JoinFS' own data.
    /// </summary>
    public static class DefaultClass
    {
        /// <summary>Prefix of a default the user set in the matching file ("Default:L2J=..."); cannot collide with a model title or an old typerole key</summary>
        public const string KeyPrefix = "Default:";

        public const string LightSingle = "L1P";

        /// <summary>Every class, in the order the settings list them</summary>
        public static readonly IReadOnlyList<DefaultClassInfo> All =
        [
            new("L1P", "Single piston", ["C172", "C152", "C182", "C150", "P28A", "P28B", "PA32", "SR22", "DR40", "PA18"], ["L1T", "L2P"]),
            new("L2P", "Twin piston", ["BE58", "DA42", "DA62", "PA34", "PA44", "C310", "BE55"], ["L1P", "L2T"]),
            new("L1T", "Single turboprop", ["C208", "K100", "PC12", "TBM9", "PC21"], ["L1P", "L2T"]),
            new("L2T", "Light twin turboprop", ["BE20", "B350", "BE9L", "DHC6", "P180"], ["L2P", "L1T", "L2T/M"]),
            new("L2T/M", "Regional turboprop", ["AT76", "AT75", "AT45", "DH8D", "DH8C"], ["L2T", "L4T"]),
            new("L4T", "Large propeller aircraft (3+ engines)", ["C130", "C30J", "A400", "B17"], ["L2T/M"]),
            new("L1J", "Single jet", ["F16", "F35", "SF50"], ["L2J/L"]),
            new("L2J/L", "Light business jet", ["C25A", "C25B", "C510", "E50P"], ["L1J", "L2J"]),
            new("L2J", "Twin jet (narrow-body)", ["A320", "A20N", "A319", "A321", "A21N", "B738", "B38M", "B737", "B739"], ["L2J/L", "L2J/H", "L3J"]),
            new("L2J/H", "Twin jet (wide-body)", ["B772", "B77W", "A333", "A359", "B788", "B789"], ["L2J", "L3J", "L4J"]),
            new("L3J", "Three-engine jet", ["MD11", "DC10", "B722"], ["L2J/H", "L4J"]),
            new("L4J", "Four-engine jet", ["B744", "B748", "A343", "A346"], ["L4J/J", "L2J/H"]),
            new("L4J/J", "Super heavy jet", ["A388"], ["L4J"]),
            // any helicopter stands in for any other before there is none
            new("H1P", "Piston helicopter", ["R44", "R22"], ["H1T", "UHEL", "H2T"]),
            new("H1T", "Single-engine turbine helicopter", ["EC30", "B06", "B407", "R66", "H500", "AS50"], ["H1P", "H2T", "UHEL"]),
            new("H2T", "Twin-engine helicopter", ["EC35", "EC45", "A109", "B429", "S76", "A139", "H160"], ["H1T", "H1P", "UHEL"]),
            new("GLID", "Glider", [], ["GLIM"], LightSingleLast: true),
            new("GLIM", "Motor glider", [], ["GLID"], LightSingleLast: true),
            new("BALL", "Balloon", [], []),
            new("SHIP", "Airship", [], []),
            // rotorcraft stand in for rotorcraft, the lightest first; a microlight aeroplane is a light single
            new("UHEL", "Microlight helicopter", [], ["H1P", "H1T", "H2T"]),
            new("GYRO", "Gyrocopter", [], ["UHEL", "H1P", "H1T", "H2T"]),
            new("ULAC", "Microlight aircraft", ["FDCT", "C42", "VL3", "PIVI", "SAVG"], ["L1P"]),
        ];

        static readonly Dictionary<string, DefaultClassInfo> byKey = All.ToDictionary(c => c.Key, StringComparer.OrdinalIgnoreCase);

        /// <summary>The class of this key, or null for an unknown key</summary>
        public static DefaultClassInfo Get(string key) => key != null && byKey.TryGetValue(key, out var info) ? info : null;

        /// <summary>The folded designators that are classes of their own</summary>
        static readonly HashSet<string> folded = new(["GLID", "GLIM", "BALL", "SHIP", "UHEL", "GYRO", "ULAC"], StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The class a remote aircraft needs a default of: its folded designator, a glider class when it is a glider, else its class code (and wake
        /// category), else its typerole. "" when nothing is known. <paramref name="statedTyperole"/> is the typerole as sent (before the matcher let the
        /// class code overrule it): Doc 8643 gives a designator only to the powered versions of a glider (DISC = Discus 2cT, L1P), so a plain Discus
        /// would otherwise become a single piston.
        /// </summary>
        public static string For(MatchRequest request, Doc8643 doc8643, ReferenceSpecs reference, int? statedTyperole = null)
        {
            string designator = request.IcaoType ?? "";
            string foldedKey = Folded(designator, doc8643) ?? Folded(reference.ResolveAlias(designator), doc8643);
            if (foldedKey != null) return foldedKey;

            (string classCode, string wtc) = IdentityScorer.ResolveRemoteClass(request, doc8643);
            string text = request.Title + " " + request.Livery;
            // only a class code the sender itself sent tells the engine: the Doc 8643 one of a glider designator describes its powered version
            if (GliderClass(designator, text, statedTyperole ?? request.Typerole, EngineOfClassCode(request.ClassCode), doc8643, reference) is string glider) return glider;

            string key = FromClassCode(classCode, wtc);
            if (key.Length > 0) return Microlight(key, reference.ResolveAlias(designator), null, reference);
            return FromTyperole(request.Typerole);
        }

        /// <summary>The weight limit of a microlight aeroplane (EU, since 2021)</summary>
        public const double MicrolightMaxMtowKg = 600;

        /// <summary>
        /// A single piston of at most <see cref="MicrolightMaxMtowKg"/> (measured, else the type's reference weight) is a microlight aeroplane: Doc 8643
        /// gives the Flight Design CT, Ikarus C42 or VL-3 a designator of their own (L1P), and only an aircraft reported as ULAC would otherwise get one.
        /// </summary>
        static string Microlight(string key, string designator, double? measuredMtowKg, ReferenceSpecs reference)
        {
            if (key != LightSingle) return key;
            double? mtow = measuredMtowKg ?? (string.IsNullOrEmpty(designator) ? null : reference.Find(designator)?.MtowKg);
            return mtow is double kg && kg > 0 && kg <= MicrolightMaxMtowKg ? "ULAC" : key;
        }

        /// <summary>
        /// The class an installed model belongs to, from its ICAO designator (directly, or through the alias table); a model without any tag (the
        /// simulator's own aircraft often have none) or a glider by its title hints. "" when nothing recognised is found - a prop or scenery object,
        /// which carries its own name as tag ("Bulldozer1", "H145 Construction Vehicle"), is never anyone's default.
        /// </summary>
        public static string ForModel(Model model, Doc8643 doc8643, ReferenceSpecs reference) => ForModel(model, doc8643, reference, out _);

        /// <summary><see cref="ForModel(Model, Doc8643, ReferenceSpecs)"/>, also giving the designator the class was taken from ("" for a glider known by its typerole only).</summary>
        public static string ForModel(Model model, Doc8643 doc8643, ReferenceSpecs reference, out string designator)
        {
            designator = RecognizedDesignator(model.icaoType, doc8643, reference);
            if (designator.Length > 0 && Folded(designator, doc8643) is string foldedKey) return foldedKey;

            EngineKind measured = model.specs?.Engine ?? EngineKind.Unknown;
            string text = model.title + " " + model.type + " " + model.variation;
            if (designator.Length == 0)
            {
                // a model with a tag of its own that is no designator (a prop's name) is only placed when it is a glider; a model without any tag
                // is placed by its title ("C172SP G1000 Passengers", "Flight Design CT", "DG-1001-E Neo")
                bool glider = model.typerole == Substitution.TypeRole_Glider;
                if (model.icaoType.Length > 0 && !glider) return "";
                string inferred = reference.InferIcaoFromText(text) ?? "";
                if (Folded(inferred, doc8643) is string inferredFolded) { designator = inferred; return inferredFolded; }
                designator = RecognizedDesignator(inferred, doc8643, reference).ToUpperInvariant();
                if (glider || designator.Length == 0)
                {
                    designator = inferred.ToUpperInvariant();
                    return GliderClass(inferred, text, model.typerole, measured, doc8643, reference) ?? "";
                }
            }
            if (GliderClass(designator, text, model.typerole, measured, doc8643, reference) is string gliderKey) return gliderKey;
            return doc8643.TryGet(designator, out var row) ? Microlight(FromClassCode(row.ClassCode, row.Wtc), designator, model.specs?.MtowKg, reference) : "";
        }

        /// <summary>
        /// GLID or GLIM when the aircraft is a glider: its reference row (by designator, else by title hint) has no engine, or its typerole is Glider.
        /// Then an engine (measured, from the row, or from the class code) makes it a motor glider. Null when it is no glider.
        /// </summary>
        static string GliderClass(string designator, string text, int typerole, EngineKind engine, Doc8643 doc8643, ReferenceSpecs reference)
        {
            AircraftSpecs row = string.IsNullOrEmpty(designator) ? null : reference.FindForText(designator, text);
            // the title is searched only for a declared glider: the hint search over the whole reference data is too slow for every model
            if (row == null && typerole == Substitution.TypeRole_Glider && reference.InferIcaoFromText(text) is string inferred)
            {
                if (Folded(inferred, doc8643) != null) return null;   // a balloon or airship named by the title is not a glider
                row = reference.FindForText(inferred, text);
            }
            if (row?.Rotor == true) return null;
            bool glider = typerole == Substitution.TypeRole_Glider || row?.Engine == EngineKind.None;
            if (!glider) return null;

            if (engine == EngineKind.Unknown) engine = row?.Engine ?? EngineKind.Unknown;
            return engine is EngineKind.Unknown or EngineKind.None ? "GLID" : "GLIM";
        }

        static EngineKind EngineOfClassCode(string classCode)
        {
            if (string.IsNullOrEmpty(classCode) || classCode.Length != 3) return EngineKind.Unknown;
            return char.ToUpperInvariant(classCode[2]) switch
            {
                'P' => EngineKind.Piston,
                'E' => EngineKind.Electric,
                'T' => EngineKind.Turboprop,
                'J' => EngineKind.Jet,
                _ => EngineKind.Unknown
            };
        }

        /// <summary>The model's designator when Doc8643 knows it, else the designator its alias stands for, else "".</summary>
        public static string RecognizedDesignator(string designator, Doc8643 doc8643, ReferenceSpecs reference)
        {
            if (string.IsNullOrEmpty(designator)) return "";
            if (doc8643.IsRecognized(designator)) return designator;
            string aliased = reference.ResolveAlias(designator);
            return !aliased.Equals(designator, StringComparison.OrdinalIgnoreCase) && doc8643.IsRecognized(aliased) ? aliased : "";
        }

        static string Folded(string designator, Doc8643 doc8643) =>
            !string.IsNullOrEmpty(designator) && folded.Contains(designator) && doc8643.IsCollapsed(designator) ? designator.ToUpperInvariant() : null;

        /// <summary>The class of a Doc8643 class code ("L2J") and wake category ("M", "L/M": the first letter counts). "" when the code says nothing usable.</summary>
        public static string FromClassCode(string classCode, string wtc)
        {
            if (string.IsNullOrEmpty(classCode) || classCode.Length != 3 || !char.IsDigit(classCode[1])) return "";
            char platform = char.ToUpperInvariant(classCode[0]);
            int engines = classCode[1] - '0';
            char engine = char.ToUpperInvariant(classCode[2]);
            char wake = string.IsNullOrEmpty(wtc) ? ' ' : char.ToUpperInvariant(wtc[0]);
            if (engine == 'E') engine = 'P';   // electric: flies like a piston single
            if (engines < 1 || engine is not ('P' or 'T' or 'J')) return "";

            if (platform == 'G') return "GYRO";
            if (platform == 'H')
            {
                return engine == 'P' ? "H1P" : engines == 1 ? "H1T" : "H2T";
            }
            if (platform is not ('L' or 'S' or 'A' or 'T')) return "";   // land, sea, amphibian, tiltrotor: fixed-wing classes

            switch (engine)
            {
                case 'P':
                    return engines == 1 ? "L1P" : engines == 2 ? "L2P" : "L4T";
                case 'T':
                    return engines == 1 ? "L1T" : engines == 2 ? (wake is 'M' or 'H' ? "L2T/M" : "L2T") : "L4T";
                default:
                    if (engines == 1) return "L1J";
                    if (engines == 2) return wake is 'H' or 'J' ? "L2J/H" : wake == 'L' ? "L2J/L" : "L2J";
                    if (engines == 3) return "L3J";
                    return wake == 'J' ? "L4J/J" : "L4J";
            }
        }

        /// <summary>The class of a typerole, for an aircraft whose type says nothing (an older peer, an unknown designator).</summary>
        public static string FromTyperole(int typerole) => typerole switch
        {
            Substitution.TypeRole_SingleProp => "L1P",
            Substitution.TypeRole_TwinProp => "L2P",
            Substitution.TypeRole_Airliner => "L2J",
            Substitution.TypeRole_Rotorcraft => "H1T",
            Substitution.TypeRole_Glider => "GLID",
            Substitution.TypeRole_Fighter => "L1J",
            Substitution.TypeRole_Bomber => "L4J",
            Substitution.TypeRole_FourProp => "L4T",
            Substitution.TypeRole_Airship => "SHIP",
            Substitution.TypeRole_Balloon => "BALL",
            _ => ""
        };

        /// <summary>The classes to try for <paramref name="key"/>, in order: itself, its related classes, and for gliders and microlights finally a light single.</summary>
        public static IReadOnlyList<string> Chain(string key)
        {
            DefaultClassInfo info = Get(key);
            if (info == null) return [];
            List<string> chain = [info.Key];
            foreach (string related in info.Related)
            {
                if (!chain.Contains(related)) chain.Add(related);
            }
            if (info.LightSingleLast && !chain.Contains(LightSingle)) chain.Add(LightSingle);
            return chain;
        }

        /// <summary>The English name of a class, or the key itself for an unknown one</summary>
        public static string NameOf(string key) => Get(key)?.Name ?? key;
    }
}
