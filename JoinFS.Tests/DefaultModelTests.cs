using JoinFS.Matching;
using Sub = JoinFS.Substitution;

namespace JoinFS.Tests
{
    /// <summary>
    /// Default models per aircraft class: which class a remote aircraft needs, which installed model is chosen for a class, the fallback
    /// through related classes, and the removal of the old typerole defaults from the matching file.
    /// </summary>
    public class DefaultModelTests
    {
        static Sub.Model Model(string title, string icao, string typerole = "SingleProp", bool confirmed = true, string manufacturer = "", string variation = "Default")
        {
            Sub.Model model = new(title, manufacturer, title, variation, 0, typerole, "0", "", icao, "", "", "", confirmed);
            return model;
        }

        static Sub Create(params Sub.Model[] models)
        {
            var substitution = new Sub(null!);
            substitution.LoadDoc8643Index();
            substitution.models = [.. models];
            substitution.RebuildTitleIndex();
            substitution.InvalidateDefaults();
            return substitution;
        }

        static string ClassOf(string icao, string classCode = "", string wtc = "", int typerole = 0) =>
            DefaultClass.For(new MatchRequest("Remote", "", icao, "", classCode, wtc, false, typerole, ""), MatchingData.Doc8643, MatchingData.Reference);

        // ---- the class a remote aircraft needs --------------------------------------------------------------------------------

        [Theory]
        [InlineData("GLID", "GLID")]
        [InlineData("GLIM", "GLIM")]
        [InlineData("BALL", "BALL")]
        [InlineData("UHEL", "UHEL")]
        [InlineData("SZD-56-2", "GLID")]   // a made-up glider designator, through the alias table
        [InlineData("D2CF", "GLIM")]
        [InlineData("C172", "L1P")]
        [InlineData("BE58", "L2P")]
        [InlineData("C208", "L1T")]
        [InlineData("BE20", "L2T")]        // "L/M": the first letter counts
        [InlineData("AT76", "L2T/M")]
        [InlineData("C130", "L4T")]
        [InlineData("JU52", "L4T")]        // three props
        [InlineData("C510", "L2J/L")]
        [InlineData("A320", "L2J")]
        [InlineData("C25C", "L2J")]        // Doc8643 gives the CJ4 the A320's L2J/M: the wake category cannot pick a business jet
        [InlineData("B738", "L2J")]
        [InlineData("B77W", "L2J/H")]
        [InlineData("MD11", "L3J")]
        [InlineData("B744", "L4J")]
        [InlineData("A388", "L4J/J")]
        [InlineData("B52", "L4J")]         // eight jets
        [InlineData("FDCT", "ULAC")]       // Flight Design CT: L1P in Doc 8643, but 600 kg - a microlight
        [InlineData("C42", "ULAC")]
        [InlineData("J3", "ULAC")]         // the Cub is that light, too
        [InlineData("PA18", "L1P")]
        [InlineData("R44", "H1P")]
        [InlineData("B06", "H1T")]
        [InlineData("EC35", "H2T")]
        public void A_remote_aircraft_needs_the_default_of_its_class(string icao, string expected)
        {
            Assert.Equal(expected, ClassOf(icao));
        }

        [Fact]
        public void A_class_code_that_was_sent_counts_when_the_designator_is_unknown()
        {
            Assert.Equal("L2J/H", ClassOf("XYZ1", classCode: "L2J", wtc: "H"));
            Assert.Equal("H2T", ClassOf("", classCode: "H2T", wtc: "L"));
        }

        [Theory]
        [InlineData(Sub.TypeRole_Glider, "GLID")]
        [InlineData(Sub.TypeRole_Balloon, "BALL")]
        [InlineData(Sub.TypeRole_Airship, "SHIP")]
        [InlineData(Sub.TypeRole_Rotorcraft, "H1T")]
        [InlineData(Sub.TypeRole_Airliner, "L2J")]
        [InlineData(Sub.TypeRole_SingleProp, "L1P")]
        public void Without_designator_and_class_code_the_typerole_decides(int typerole, string expected)
        {
            Assert.Equal(expected, ClassOf("NOPE", typerole: typerole));
        }

        [Fact]
        public void Gliders_and_microlights_end_with_a_light_single_rotorcraft_with_a_helicopter_balloons_and_airships_with_nothing()
        {
            Assert.Equal(["GLID", "GLIM", "L1P"], DefaultClass.Chain("GLID"));
            Assert.Equal(["GLIM", "GLID", "L1P"], DefaultClass.Chain("GLIM"));
            Assert.Equal(["ULAC", "L1P"], DefaultClass.Chain("ULAC"));
            Assert.Equal(["GYRO", "UHEL", "H1P", "H1T", "H2T"], DefaultClass.Chain("GYRO"));
            Assert.Equal(["UHEL", "H1P", "H1T", "H2T"], DefaultClass.Chain("UHEL"));
            Assert.Equal(["BALL"], DefaultClass.Chain("BALL"));
            Assert.Equal(["SHIP"], DefaultClass.Chain("SHIP"));
            Assert.Empty(DefaultClass.Chain(""));
        }

        [Fact]
        public void Every_class_has_a_name_and_its_typical_types_are_real_designators_of_that_class()
        {
            foreach (DefaultClassInfo info in DefaultClass.All)
            {
                Assert.False(string.IsNullOrWhiteSpace(info.Name));
                foreach (string type in info.Preferred)
                {
                    Assert.True(MatchingData.Doc8643.IsRecognized(type), $"{info.Key}: {type} is not a Doc8643 designator");
                    Assert.Equal(info.Key, ClassOf(type));
                }
                foreach (string related in info.Related) Assert.NotNull(DefaultClass.Get(related));
            }
        }

        // ---- the automatic choice -----------------------------------------------------------------------------------------------

        [Fact]
        public void A_prop_or_scenery_object_is_never_a_default()
        {
            var s = Create(Model("Bulldozer1", "H145 Construction Vehicle", "Rotorcraft"), Model("Juice Goose", "Juice Goose"));

            Assert.Empty(s.AutomaticDefaults);
        }

        [Fact]
        public void The_typical_type_wins_over_an_other_type_of_the_class()
        {
            var s = Create(Model("VL-3 915iS", "VL3", manufacturer: "JMB Aviation"), Model("Cessna 172 Skyhawk", "C172", manufacturer: "Cessna"),
                Model("Embraer E195", "E195", "Airliner", manufacturer: "Embraer"), Model("Boeing 737-800", "B738", "Airliner", manufacturer: "Boeing"));

            Assert.Equal("Cessna 172 Skyhawk", s.DefaultModel("L1P", out bool userSet)!.title);
            Assert.False(userSet);
            Assert.Equal("Boeing 737-800", s.DefaultModel("L2J", out _)!.title);
        }

        [Fact]
        public void A_model_that_only_carries_the_tag_loses_to_one_that_names_its_aircraft()
        {
            // the ApronLife jetway helper is tagged B772 (the most typical wide-body) but names nothing
            var s = Create(Model("ApronLife_JetwayHelper_H", "B772", "Airliner", manufacturer: "ApronLife"),
                Model("FSLTL_B77W_DLH", "B77W", "Airliner"));

            Assert.Equal("FSLTL_B77W_DLH", s.DefaultModel("L2J/H", out _)!.title);
        }

        [Fact]
        public void A_tag_guessed_from_an_ordinary_title_word_is_no_evidence()
        {
            // "CGS Hawk" is an ultralight; JoinFS guessed HAWK (the BAE Hawk jet) from the title word alone
            var s = Create(Model("CGS Hawk Arrow II", "HAWK", "Airliner", confirmed: false));

            Assert.Null(s.DefaultModel("L1J", out _));
        }

        [Fact]
        public void A_tag_guessed_from_a_common_model_name_is_no_evidence()
        {
            // "Kodiak Commuter Amphibian": JoinFS guessed BE20 from the Beech "Commuter"; the title names no King Air
            var s = Create(Model("Kodiak Commuter Amphibian", "BE20", confirmed: false));

            Assert.Null(s.DefaultModel("L2T", out _));
        }

        [Fact]
        public void A_guessed_tag_the_title_names_still_counts()
        {
            var s = Create(Model("Douglas DC-3 Aviators Club modern", "DC3", "TwinProp", confirmed: false), Model("Cessna C152", "C152", confirmed: false));

            Assert.Equal("Douglas DC-3 Aviators Club modern", s.DefaultModel("L2P", out _)!.title);
            Assert.Equal("Cessna C152", s.DefaultModel("L1P", out _)!.title);
        }

        [Fact]
        public void A_model_with_a_tag_from_its_own_configuration_wins_over_a_guessed_tag()
        {
            var s = Create(Model("Cessna 172 guessed", "C172", confirmed: false, manufacturer: "Cessna"), Model("Piper Cherokee", "P28A", manufacturer: "Piper"));

            Assert.Equal("Piper Cherokee", s.DefaultModel("L1P", out _)!.title);
        }

        [Fact]
        public void The_choice_is_the_same_whatever_order_the_models_come_in()
        {
            var a = Model("Cessna 172 B", "C172", manufacturer: "Cessna");
            var b = Model("Cessna 172 A", "C172", manufacturer: "Cessna");

            Assert.Equal("Cessna 172 A", Create(a, b).DefaultModel("L1P", out _)!.title);
            Assert.Equal("Cessna 172 A", Create(b, a).DefaultModel("L1P", out _)!.title);
        }

        [Fact]
        public void A_default_the_user_set_wins_over_the_automatic_one()
        {
            var cessna = Model("Cessna 172 Skyhawk", "C172", manufacturer: "Cessna");
            var piper = Model("Piper Cherokee", "P28A", manufacturer: "Piper");
            var s = Create(cessna, piper);
            s.matches = new() { [DefaultClass.KeyPrefix + "L1P"] = piper };

            Assert.Same(piper, s.DefaultModel("L1P", out bool userSet));
            Assert.True(userSet);
        }

        [Fact]
        public void A_class_without_a_fitting_model_has_no_default()
        {
            var s = Create(Model("Cessna 172 Skyhawk", "C172", manufacturer: "Cessna"));

            Assert.Null(s.DefaultModel("L2J/H", out _));
            Assert.Null(s.DefaultModel("GLID", out _));
        }

        [Fact]
        public void A_glider_without_a_tag_is_placed_by_its_title_and_an_engine_makes_it_a_motor_glider()
        {
            var dg = Model("DG-1001-E Neo", "", "Glider", confirmed: false);
            var stemme = Model("S12-G: Passengers", "", "Glider", confirmed: false);
            var s = Create(dg, stemme);

            Assert.Equal("GLID", DefaultClass.ForModel(dg, MatchingData.Doc8643, s.Reference));
            Assert.Equal("GLIM", DefaultClass.ForModel(stemme, MatchingData.Doc8643, s.Reference));
            Assert.Same(dg, s.DefaultModel("GLID", out _));
            Assert.Same(stemme, s.DefaultModel("GLIM", out _));
        }

        [Fact]
        public void A_model_without_a_tag_whose_title_names_nothing_is_never_a_default()
        {
            var s = Create(Model("My Fancy Plane", "", "SingleProp", confirmed: false), Model("Mystery Thing", "", "SingleProp", confirmed: false));
            Assert.Empty(s.AutomaticDefaults);
        }

        [Fact]
        public void A_pure_glider_with_the_designator_of_its_powered_version_is_a_glider()
        {
            // Doc 8643 has LS8 only as the LS-8ST (L1P); the reference row of a plain LS8 has no engine
            Assert.Equal("GLID", ClassOf("LS8"));
            // the typerole as sent counts, not the one the class code made of it
            Assert.Equal("GLID", DefaultClass.For(new MatchRequest("Discus-2c", "", "DISC", "", "", "", false, Sub.TypeRole_SingleProp, ""),
                MatchingData.Doc8643, MatchingData.Reference, statedTyperole: Sub.TypeRole_Glider) is "GLID" or "GLIM" ? "GLID" : "no glider");
        }

        [Fact]
        public void Any_helicopter_stands_in_for_any_other_before_there_is_none()
        {
            var s = Create(Model("Airbus H135", "EC35", "Rotorcraft", manufacturer: "Airbus"));

            Assert.Null(s.DefaultModel("H1P", out _));
            Assert.Equal("Airbus H135", s.EffectiveDefault("H1P", out _, out string via)!.title);
            Assert.Equal("H2T", via);
            Assert.Equal("Airbus H135", s.EffectiveDefault("UHEL", out _, out _)!.title);
            Assert.Equal("Airbus H135", s.EffectiveDefault("H2T", out _, out string none)!.title);
            Assert.Equal("", none);
        }

        [Fact]
        public void A_model_without_any_tag_is_placed_by_its_title()
        {
            var cessna = Model("C172SP G1000 Passengers", "", confirmed: false);
            var ct = Model("Flight Design CT", "", confirmed: false);
            var s = Create(cessna, ct);

            Assert.Equal("L1P", DefaultClass.ForModel(cessna, MatchingData.Doc8643, s.Reference));
            Assert.Equal("ULAC", DefaultClass.ForModel(ct, MatchingData.Doc8643, s.Reference));
            Assert.Same(cessna, s.DefaultModel("L1P", out _));
            Assert.Same(ct, s.DefaultModel("ULAC", out _));
        }

        [Fact]
        public void A_model_whose_tag_is_its_own_name_stays_out_even_when_its_title_names_an_aircraft()
        {
            // an H145 action-pack prop: tag "H145 Construction Vehicle", title naming the H145
            var s = Create(Model("Airbus H145 Construction Vehicle", "H145 Construction Vehicle", "Rotorcraft", confirmed: false));
            Assert.Empty(s.AutomaticDefaults);
        }

        [Fact]
        public void A_remote_microlight_gets_the_microlight_default_and_falls_back_to_a_light_single()
        {
            var cessna = Model("Cessna 172 Skyhawk", "C172", manufacturer: "Cessna");
            var withCt = Create(cessna, Model("Flight Design CT", "FDCT", manufacturer: "Flight Design"));
            var withoutCt = Create(cessna);

            var request = new MatchRequest("Remote CT", "", "FDCT", "", "", "", false, Sub.TypeRole_SingleProp, "");
            Assert.Equal("ULAC", DefaultClass.For(request, MatchingData.Doc8643, withCt.Reference));
            Assert.Equal("Flight Design CT", withCt.EffectiveDefault("ULAC", out _, out _)!.title);
            Assert.Equal("Cessna 172 Skyhawk", withoutCt.EffectiveDefault("ULAC", out _, out string via)!.title);
            Assert.Equal("L1P", via);
        }

        // ---- the default in the matcher -------------------------------------------------------------------------------------------

        [Fact]
        public void A_glider_with_no_glider_installed_falls_back_to_a_light_single()
        {
            var s = Create(Model("Cessna 172 Skyhawk", "C172", manufacturer: "Cessna"), Model("Boeing 777-300ER", "B77W", "Airliner", manufacturer: "Boeing"));

            var (model, _, trace) = s.Resolve(new MatchRequest("Diana 2: Default", "", "SZD-56-2", "", "", "L", false, Sub.TypeRole_Glider, ""));

            Assert.Equal("Cessna 172 Skyhawk", model!.title);
            Assert.Contains(trace.steps, step => step.Contains("no model of class 'Glider' (GLID) is installed"));
        }

        [Fact]
        public void A_balloon_is_never_shown_as_a_light_single()
        {
            var s = Create(Model("Cessna 172 Skyhawk", "C172", manufacturer: "Cessna"));

            var (model, _, trace) = s.Resolve(new MatchRequest("Hot Air Balloon", "", "BALL", "", "", "L", false, Sub.TypeRole_Balloon, ""));

            Assert.Null(model);
            Assert.Contains(trace.steps, step => step.Contains("'Balloon' (BALL)"));
        }

        [Fact]
        public void A_user_default_that_does_not_fit_gives_way_to_the_automatic_one_of_the_class()
        {
            // a P-51 is a single piston, but more than 8 times as heavy as a glider
            var mustang = Model("P-51D Mustang", "P51", manufacturer: "North American");
            var s = Create(Model("Cessna 172 Skyhawk", "C172", manufacturer: "Cessna"), mustang);
            s.matches = new() { [DefaultClass.KeyPrefix + "L1P"] = mustang };

            var (model, _, trace) = s.Resolve(new MatchRequest("Diana 2: Default", "", "SZD-56-2", "", "", "L", false, Sub.TypeRole_Glider, ""));

            Assert.Equal("Cessna 172 Skyhawk", model!.title);
            Assert.Contains(trace.steps, step => step.Contains("set by you, 'P-51D Mustang', is not plausible"));
            Assert.Contains(trace.steps, step => step.Contains("'Cessna 172 Skyhawk' (chosen automatically)"));
        }

        // ---- tags that were read, in builds that never guess (all but FS2024) -------------------------------------------------------

        static Dictionary<string, Sub.Model> PickWithoutGuessing(params Sub.Model[] models) =>
            DefaultModelPicker.Pick(models, MatchingData.Doc8643, MatchingData.Reference, tagsMayBeGuessed: false);

        [Fact]
        public void A_scanned_tag_counts_as_read_even_when_the_title_names_nothing()
        {
            var trainer = Model("Flight School Trainer G-ABCD", "C172", confirmed: false);

            Assert.Same(trainer, PickWithoutGuessing(trainer)["L1P"]);
            // FS2024 cannot tell that tag from a guessed one
            Assert.Empty(DefaultModelPicker.Pick([trainer], MatchingData.Doc8643, MatchingData.Reference, tagsMayBeGuessed: true));
        }

        [Fact]
        public void A_model_seen_live_does_not_outrank_a_more_typical_scanned_one()
        {
            var seen = Model("Piper Cherokee", "P28A", confirmed: true, manufacturer: "Piper");
            var scanned = Model("Cessna 172 Skyhawk", "C172", confirmed: false, manufacturer: "Cessna");

            Assert.Same(scanned, PickWithoutGuessing(seen, scanned)["L1P"]);
        }

        [Fact]
        public void A_model_placed_by_its_title_loses_to_one_with_a_read_tag()
        {
            var untagged = Model("Cessna 172 Skyhawk", "", confirmed: false, manufacturer: "Cessna");
            var tagged = Model("Piper Cherokee", "P28A", confirmed: false, manufacturer: "Piper");

            Assert.Same(tagged, PickWithoutGuessing(untagged, tagged)["L1P"]);
        }

        // ---- the old typerole defaults ---------------------------------------------------------------------------------------------

        [Theory]
        [InlineData("Default SingleProp", true)]
        [InlineData("Default Glider", true)]
        [InlineData("Default Airliner L2J M", true)]
        [InlineData("Default Rotorcraft H2T L", true)]
        [InlineData("Default TwinProp L2T L/M", true)]
        [InlineData("Default Airliner L2J L/M/H", false)]
        [InlineData("Default:L1P", false)]
        [InlineData("Default SingleProp Cessna", false)]
        [InlineData("Cessna 172 Skyhawk", false)]
        public void Only_the_old_typerole_defaults_count_as_old_defaults(string key, bool expected)
        {
            Assert.Equal(expected, Sub.IsLegacyDefaultKey(key));
        }

        [Fact]
        public void Loading_drops_the_old_defaults_and_keeps_substitutions_and_the_users_class_defaults()
        {
            var cessna = Model("Cessna 172 Skyhawk", "C172", manufacturer: "Cessna");
            var s = Create(cessna);
            s.matches = new()
            {
                ["Default SingleProp"] = cessna,
                ["Default Airliner L2J M"] = cessna,
                ["Default Balloon"] = cessna,
                ["Default TwinProp L2T L/M"] = cessna,
                ["Some Other Plane"] = cessna,
                [DefaultClass.KeyPrefix + "L1P"] = cessna,
            };

            s.ChooseDefaults();

            Assert.Equal(["Default:L1P", "Some Other Plane"], s.matches.Keys.Order());
        }
    }
}
