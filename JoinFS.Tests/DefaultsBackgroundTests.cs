using JoinFS.Matching;
using Sub = JoinFS.Substitution;

namespace JoinFS.Tests
{
    /// <summary>
    /// The automatic defaults are chosen in the background (debounced) and readers get the last published result: no sim or UI thread ever
    /// pays for DefaultModelPicker.Pick, and a published pick that is no longer installed is never handed out.
    /// </summary>
    public class DefaultsBackgroundTests
    {
        static Sub.Model Model(string title, string icao, string manufacturer = "") =>
            new(title, manufacturer, title, "Default", 0, "SingleProp", "0", "", icao, "", "", "", true);

        static Sub Create(params Sub.Model[] models)
        {
            var substitution = new Sub(null!);
            substitution.LoadDoc8643Index();
            substitution.models = [.. models];
            substitution.RebuildTitleIndex();
            substitution.InvalidateDefaults(); // inline, as in every test
            substitution.pickDefaultsInline = false;
            substitution.defaultsDebounce = TimeSpan.FromMilliseconds(20);
            return substitution;
        }

        static void Replace(Sub s, params Sub.Model[] models)
        {
            s.models = [.. models];
            s.RebuildTitleIndex();
        }

        static void WaitUntil(Func<bool> condition)
        {
            Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(10)), "timed out");
        }

        [Fact]
        public void Before_the_first_pass_the_defaults_are_empty_not_null_and_reading_them_picks_nothing()
        {
            int passes = 0;
            var s = new Sub(null!) { pickDefaultsInline = false, pickDefaults = _ => { passes++; return []; } };

            Assert.NotNull(s.AutomaticDefaults);
            Assert.Empty(s.AutomaticDefaults);
            Assert.Null(s.DefaultModel("L1P", out _));
            Assert.Equal(0, passes);
        }

        [Fact]
        public void A_burst_of_invalidations_makes_one_pass()
        {
            var s = Create(Model("Cessna 172 Skyhawk", "C172", "Cessna"));
            int passes = 0;
            s.pickDefaults = _ => { Interlocked.Increment(ref passes); return []; };

            for (int i = 0; i < 50; i++) s.InvalidateDefaults();

            WaitUntil(() => Volatile.Read(ref passes) >= 1);
            Thread.Sleep(150);
            Assert.Equal(1, passes);
        }

        [Fact]
        public void Readers_are_not_held_up_by_a_running_pass_and_get_the_last_result()
        {
            var cessna = Model("Cessna 172 Skyhawk", "C172", "Cessna");
            var s = Create(cessna);
            using ManualResetEventSlim started = new(false), release = new(false);
            s.pickDefaults = _ => { started.Set(); release.Wait(TimeSpan.FromSeconds(10)); return []; };

            s.InvalidateDefaults();
            Assert.True(started.Wait(TimeSpan.FromSeconds(10)));

            // the pass is running now and blocked: reading and invalidating must not wait for it
            Task<Sub.Model?> reader = Task.Run(() => { s.InvalidateDefaults(); return s.DefaultModel("L1P", out _); });
            Assert.True(reader.Wait(TimeSpan.FromSeconds(5)), "the reader waited for the pass");
            Assert.Same(cessna, reader.Result);
            release.Set();
        }

        [Fact]
        public void A_change_while_a_pass_runs_asks_for_another_pass_with_the_newest_models()
        {
            var cessna = Model("Cessna 172 Skyhawk", "C172", "Cessna");
            var piper = Model("Piper Cherokee", "PA28", "Piper");
            var s = Create(cessna);
            using ManualResetEventSlim started = new(false), release = new(false);
            List<int> sizesSeen = [];
            s.pickDefaults = models =>
            {
                lock (sizesSeen) sizesSeen.Add(models.Count);
                started.Set();
                release.Wait(TimeSpan.FromSeconds(10));
                return [];
            };

            s.InvalidateDefaults();
            Assert.True(started.Wait(TimeSpan.FromSeconds(10)));
            Replace(s, cessna, piper);
            s.InvalidateDefaults();
            release.Set();

            WaitUntil(() => { lock (sizesSeen) return sizesSeen.Count == 2; });
            Assert.Equal([1, 2], sizesSeen);
        }

        [Fact]
        public void A_published_pick_that_is_no_longer_installed_is_not_handed_out()
        {
            var cessna = Model("Cessna 172 Skyhawk", "C172", "Cessna");
            var s = Create(cessna);
            Assert.Same(cessna, s.DefaultModel("L1P", out _));

            Replace(s); // removed; the new pass has not run yet

            Assert.Null(s.DefaultModel("L1P", out _));
        }

        [Fact]
        public void A_published_pick_that_was_replaced_by_a_same_title_instance_returns_the_new_instance()
        {
            var old = Model("Cessna 172 Skyhawk", "C172", "Cessna");
            var rescanned = Model("Cessna 172 Skyhawk", "C172", "Cessna");
            var s = Create(old);

            Replace(s, rescanned);

            Assert.Same(rescanned, s.DefaultModel("L1P", out _));
        }

        [Fact]
        public void A_failing_pass_keeps_the_last_result()
        {
            var cessna = Model("Cessna 172 Skyhawk", "C172", "Cessna");
            var s = Create(cessna);
            int calls = 0;
            s.pickDefaults = _ => { Interlocked.Increment(ref calls); throw new InvalidOperationException("boom"); };

            s.InvalidateDefaults();
            WaitUntil(() => Volatile.Read(ref calls) == 1);

            Assert.Same(cessna, s.DefaultModel("L1P", out _));
        }

        [Fact]
        public void An_aircraft_matched_before_the_first_pass_can_be_matched_again_when_the_defaults_are_published()
        {
            var s = new Sub(null!) { pickDefaultsInline = false, defaultsDebounce = TimeSpan.FromMilliseconds(20) };
            s.LoadDoc8643Index();
            Replace(s, Model("Cessna 172 Skyhawk", "C172", "Cessna"));
            MatchRequest glider = new("Diana 2: Default", "", "SZD-56-2", "", "", "L", false, Sub.TypeRole_Glider, "");
            Assert.Null(s.Resolve(glider).model);

            Sub.Model? matchedAgain = null;
            using ManualResetEventSlim published = new(false);
            s.defaultsChanged = () => { matchedAgain = s.Resolve(glider).model; published.Set(); };
            s.InvalidateDefaults();

            Assert.True(published.Wait(TimeSpan.FromSeconds(10)));
            Assert.Equal("Cessna 172 Skyhawk", matchedAgain?.title);
        }

        [Fact]
        public void A_pass_that_chooses_the_same_models_does_not_ask_for_matching_again()
        {
            var s = Create(Model("Cessna 172 Skyhawk", "C172", "Cessna"));
            int changes = 0;
            s.defaultsChanged = () => changes++;

            s.PickDefaults();
            Assert.Equal(0, changes);

            Replace(s, Model("Piper Cherokee", "P28A", "Piper"));
            s.PickDefaults();
            Assert.Equal(1, changes);
        }

        [Fact]
        public void Only_an_injected_object_without_a_model_that_is_not_in_the_simulator_yet_is_matched_again()
        {
            static Sim.Obj Remote() => new Sim.Plane(JoinFS.Net.NodeId.FromLegacy(0x0A000001, 6112, 1), 1);
            var waiting = Remote();
            var matched = Remote();
            matched.subModel = Model("Cessna 172 Skyhawk", "C172");
            var created = Remote();
            created.simId = 5;

            Assert.True(Sim.CanTakeModelNow(waiting));
            Assert.False(Sim.CanTakeModelNow(matched));
            Assert.False(Sim.CanTakeModelNow(created));
        }
    }
}
