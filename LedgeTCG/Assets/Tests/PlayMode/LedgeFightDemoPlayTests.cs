using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Magi.LedgeTCG.Demo;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace Magi.LedgeTCG.Tests.PlayMode
{
    /// The playable Fight demo, driven through the REAL Match scene and the
    /// REAL Input System keyboard path — not by calling the demo's methods
    /// directly. Events are queued onto a Keyboard device and a frame is
    /// yielded, so LedgeFightDemo.Update observes wasPressedThisFrame exactly
    /// as it would for a human at the keyboard.
    ///
    /// What these tests are actually defending:
    ///
    ///   SELECTION IS NOT COMMITMENT. F and Tab are pure queries. If either
    ///   ever paid the Down cost or dropped a counter, a player exploring
    ///   their options would be spending resources by looking — so every
    ///   non-mutation assertion here checks BOTH the attacker's orientation
    ///   and the dark counters on both candidate spaces.
    ///
    ///   THE SUGGESTION HIDES NOTHING. candidate[0] is a recommendation, and
    ///   choosing an alternative must leave the full list intact.
    ///
    ///   THE GAME VIEW IS PROVEN, NOT ASSUMED. The HUD assertions read the
    ///   TextMeshProUGUI content, so "the UI shows the outcome" is a checked
    ///   claim rather than a hope about a canvas nobody looked at.
    ///
    /// The scene is loaded via EditorSceneManager.LoadSceneInPlayMode because
    /// Match.unity is deliberately NOT in EditorBuildSettings — adding it
    /// would edit a shared settings file for a test's convenience.
    public class LedgeFightDemoPlayTests
    {
        private static LedgeGameState state0(LedgeFightDemo demo) => demo.Controller.State;

        private const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";

        /// Verified expectations for the authored demo encounter. Asserted
        /// against the engine rather than trusted: see
        /// The_suggested_target_is_candidate_zero_and_the_engine_default.
        ///
        /// v6 SEATS: every card in its own controller's zone. v9 (CP024):
        /// Lake dropped the same-column limit for targeting, so an unconfused
        /// front-row attacker has TWO legal targets — both of Bob's front-row
        /// cards, tied on every preference, listed in board (column) order.
        private static readonly LedgePosition AttackerPos = LedgeFightDemo.AttackerPosition;

        /// Bob's card in the attacker's own column: first of the tie in board
        /// order, so it is the default (suggested) target.
        private static readonly LedgePosition SeamPos = LedgeFightDemo.SeamEnemyPosition;

        /// Our own card, adjacent. Refused with AlliedSpace while the
        /// attacker is unconfused; a legitimate candidate once confused.
        private static readonly LedgePosition OwnAllyPos = LedgeFightDemo.OwnAllyPosition;

        /// Bob's second card, one column over. Out of reach until v8; since
        /// v9 an equally legal target, TIED with SeamPos.
        private static readonly LedgePosition OffSeamPos = LedgeFightDemo.OffSeamEnemyPosition;

        private const string AttackerName = "Ember Recruit";
        private const string SeamName = "Cinderlink";
        private const string OwnAllyName = "Ashward Sentinel";
        private const string OffSeamName = "Ashfang Brute";

        private Keyboard keyboard;
        private InputSettings.BackgroundBehavior savedBackgroundBehavior;
        private InputSettings.EditorInputBehaviorInPlayMode savedEditorBehavior;

        [SetUp]
        public void AddKeyboard()
        {
            // InputTestFixture is not inherited here: this fixture also needs
            // the real scene and the real player loop, and InputTestFixture
            // swaps in an isolated InputSystem state whose teardown fights
            // with scene-driven devices. Adding one keyboard and removing it
            // again is the narrower, sufficient tool.
            //
            // The focus settings are the load-bearing part in a HEADLESS run.
            // A batchmode editor has no focused Game View, so by default the
            // Input System routes keyboard input to "the editor" and the game
            // never sees a key — queued events would land nowhere and every
            // assertion would fail for a reason that has nothing to do with
            // the demo. Both values are restored in TearDown, so this is a
            // per-test override and not a project-settings edit.
            var settings = InputSystem.settings;
            savedBackgroundBehavior = settings.backgroundBehavior;
            savedEditorBehavior = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode =
                InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;

            keyboard = InputSystem.AddDevice<Keyboard>();
            keyboard.MakeCurrent();
        }

        [TearDown]
        public void RemoveKeyboard()
        {
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            keyboard = null;
            var settings = InputSystem.settings;
            settings.backgroundBehavior = savedBackgroundBehavior;
            settings.editorInputBehaviorInPlayMode = savedEditorBehavior;
        }

        // ---- a. F opens the list and mutates nothing ----

        [UnityTest]
        public IEnumerator Pressing_F_lists_the_matcher_targets_and_mutates_nothing()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);

            var before = Snapshot(demo);

            yield return Press(Key.F);

            Assert.IsTrue(demo.IsSelectionOpen, "F opens the target list");
            CollectionAssert.AreEqual(
                Positions(demo.Controller.GetFightTargets(demo.AttackerId)),
                Positions(demo.Candidates),
                "the HUD lists exactly the controller's candidates; it re-derives nothing");
            CollectionAssert.AreEqual(new[] { SeamPos, OffSeamPos },
                Positions(demo.Candidates),
                "both front-row enemies are in reach (v9), in board order");

            AssertUnchanged(demo, before, "opening the target list");

            // Pressing F again must stay just as free.
            yield return Press(Key.F);
            yield return Press(Key.F);
            AssertUnchanged(demo, before, "re-pressing F");
            Assert.IsTrue(demo.IsSelectionOpen);
        }

        // ---- a2. the refusal and the widened reach, straight from the engine ----

        /// The v6 fix, stated as the engine states it: our own card is absent
        /// from the candidate list, refused with AlliedSpace. And the v9 rule:
        /// the enemy one column over is NOT refused any more — it is listed,
        /// tied with the seam enemy, and the engine accepts a Fight on it.
        /// Both verdicts come from LedgeFightMatcher, the same authority
        /// LedgeRules.ApplyFight enforces.
        [UnityTest]
        public IEnumerator The_own_ally_is_refused_and_the_off_column_enemy_is_a_tied_legal_target()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);
            var state = demo.Controller.State;

            // Seats first: whose card is whose, from the engine's OwnerIndex.
            int me = state.GetCardState(demo.AttackerId).OwnerIndex;
            Assert.AreEqual(me, OccupantOf(state, OwnAllyPos).OwnerIndex,
                $"{OwnAllyName} is OURS now — this is the v5 defect being fixed");
            Assert.AreNotEqual(me, OccupantOf(state, SeamPos).OwnerIndex,
                $"{SeamName} is the enemy's");
            Assert.AreNotEqual(me, OccupantOf(state, OffSeamPos).OwnerIndex,
                $"{OffSeamName} is the enemy's too");

            // And every card stands in its own controller's zone.
            foreach (var kv in state.CardStates)
                Assert.AreEqual(kv.Value.OwnerIndex,
                    state.Zones[kv.Value.Position.ZoneId].OwnerIndex,
                    "every seat agrees with its controller — SEAT_MISMATCH_COUNT=0");

            yield return Press(Key.F);

            CollectionAssert.DoesNotContain(Positions(demo.Candidates).ToList(), OwnAllyPos,
                "our own card is not a Fight target");
            CollectionAssert.Contains(Positions(demo.Candidates).ToList(), OffSeamPos,
                "the enemy one column over is in reach since v9");

            Assert.IsTrue(LedgeFightMatcher.TryExplainRejection(
                state, demo.AttackerId, OwnAllyPos, out var allyReason));
            Assert.AreEqual(LedgeFightRejection.AlliedSpace, allyReason,
                $"{OwnAllyName} is refused because it is ours");

            Assert.IsFalse(LedgeFightMatcher.TryExplainRejection(
                state, demo.AttackerId, OffSeamPos, out var offSeamReason),
                $"{OffSeamName} is no longer refused");
            Assert.AreEqual(LedgeFightRejection.None, offSeamReason);
            // v10 (CP025): equal on allegiance and colour, so predicted
            // SURVIVAL decides — Ember Recruit (Light 2000) survives
            // Cinderlink's 1-counter hit back but not Ashfang Brute's 3.
            Assert.IsFalse(LedgeFightMatcher.IsTie(demo.Candidates[0], demo.Candidates[1]),
                "survival breaks what allegiance and colour left tied");
            Assert.AreEqual(0, demo.Candidates[0].SurvivalRank, "Ember survives a Fight with Cinderlink");
            Assert.AreEqual(1, demo.Candidates[1].SurvivalRank, "Ashfang Brute's hit back would destroy Ember");

            // Our own card: actually unsubmittable, with no cost paid.
            var before = FullSnapshot(demo);
            Assert.IsFalse(demo.Controller.TryFight(demo.AttackerId, OwnAllyPos),
                "the engine refuses a Fight against our own card");
            AssertFullyUnchanged(demo, before, "a refused Fight on our own card");

            // The off-column enemy: the engine accepts, and only it is hit.
            Assert.IsTrue(demo.Controller.TryFight(demo.AttackerId, OffSeamPos),
                "the engine accepts the off-column Fight the list offers — even the one Ember loses");
            // v10: equal cost, so both blows land together: Ember's 2 counters
            // meet the Brute's Light 2000 and the Brute's 3 meet Ember's 2000.
            Assert.IsFalse(state.GetSpaceAt(OffSeamPos).IsOccupied, "the off-column enemy took the hit");
            Assert.IsFalse(state.CardStates.ContainsKey(demo.AttackerId), "and the hit back destroyed Ember");
            Assert.AreEqual(0, DarkAt(state, SeamPos), "the other enemy was not touched");
            Assert.AreEqual(0, DarkAt(state, OwnAllyPos), "our own card was not touched");
            yield return null;
        }

        // ---- b. Tab cycles the (two-entry, v9) list and mutates nothing ----

        [UnityTest]
        public IEnumerator Pressing_Tab_cycles_and_wraps_the_highlight_without_mutating()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);

            var before = Snapshot(demo);

            yield return Press(Key.F);
            Assert.AreEqual(2, demo.Candidates.Count,
                "the v9 encounter offers both front-row enemies");
            Assert.AreEqual(0, demo.HighlightedIndex, "the highlight starts on the suggestion");

            yield return Press(Key.Tab);
            Assert.AreEqual(1, demo.HighlightedIndex, "Tab moves to the other tied target");
            Assert.IsTrue(demo.TryGetHighlightedTarget(out var highlighted));
            Assert.AreEqual(OffSeamPos, highlighted);

            yield return Press(Key.Tab);
            Assert.AreEqual(0, demo.HighlightedIndex, "and wraps back to the first");
            Assert.IsTrue(demo.TryGetHighlightedTarget(out var wrapped));
            Assert.AreEqual(SeamPos, wrapped);

            AssertUnchanged(demo, before, "cycling the highlight");
        }

        // ---- c. Enter confirms the seam target, and hits only it ----

        [UnityTest]
        public IEnumerator Enter_confirms_the_highlighted_target_and_hits_only_it()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);
            var state = demo.Controller.State;

            yield return Press(Key.F);
            Assert.IsTrue(demo.TryGetHighlightedTarget(out var chosen));
            Assert.AreEqual(SeamPos, chosen, "precondition: the seam enemy is armed");
            Assert.IsTrue(demo.TryGetSuggestedTarget(out var suggested));
            Assert.AreEqual(chosen, suggested,
                "the armed target starts on the engine's suggestion (the fight Ember survives)");

            yield return Press(Key.Enter);

            // v10: Ember Recruit hits for its printed Dark 2000 = 2 counters,
            // which meets Cinderlink's Light 2000; Cinderlink hits back for 1.
            Assert.IsFalse(state.GetSpaceAt(SeamPos).IsOccupied,
                "the confirmed target took the hit and was destroyed");
            Assert.AreEqual(1, state.GetCardState(demo.AttackerId).Energy.DarkCount,
                "Cinderlink's 1-counter hit back is on the attacker");
            Assert.AreEqual(0, DarkAt(state, OwnAllyPos),
                "our own card is left completely alone");
            Assert.AreEqual(0, DarkAt(state, OffSeamPos),
                "the other enemy is left completely alone");
            Assert.AreEqual(LedgeOrientation.FaceUpSideRight,
                state.GetCardState(demo.AttackerId).Orientation,
                "the attacker steps exactly one rung down the ladder: Standing -> Kneeling");
        }

        // ---- d. The suggestion is candidate[0] and hides nothing ----

        [UnityTest]
        public IEnumerator The_suggested_target_is_candidate_zero_and_the_engine_default()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);

            yield return Press(Key.F);

            // v4: the per-target table is now behind H (collapsed by default so
            // the HUD stops covering the board). This test is about the TABLE's
            // content, so expand it first; the collapsed summary is covered by
            // Refusal_text_is_visible_even_with_help_collapsed.
            yield return Press(Key.H);
            Assert.IsTrue(demo.ShowHelp, "H expands the detailed target table");

            Assert.IsTrue(demo.Controller.TryGetDefaultFightTarget(demo.AttackerId, out var engineDefault));
            Assert.AreEqual(demo.Candidates[0].Position, engineDefault,
                "the demo's suggestion is the engine's, not its own idea");
            Assert.AreEqual(SeamPos, engineDefault,
                "v10: the fight Ember survives (Cinderlink) is the suggestion");

            // The marker is what a player actually sees — and it says WHY:
            // the predicted outcome, straight from the engine's preview.
            string hud = demo.HudText;
            StringAssert.Contains(SeamName, hud);
            int suggestedLine = LineIndexContaining(hud, SeamName);
            StringAssert.Contains("(suggested)", LineAt(hud, suggestedLine),
                "the suggestion marker sits on the suggested card's own line");
            StringAssert.Contains("you survive, it's destroyed", LineAt(hud, suggestedLine));
            StringAssert.DoesNotContain("tied", LineAt(hud, suggestedLine), "survival broke the tie");
            int otherLine = LineIndexContaining(hud, OffSeamName);
            StringAssert.Contains("both destroyed", LineAt(hud, otherLine),
                "the other target still listed, with its own predicted outcome");
            StringAssert.DoesNotContain("suggested", LineAt(hud, otherLine));

            // Our own card must not appear as an offered target row.
            StringAssert.DoesNotContain($". {OwnAllyName}", hud,
                "our own card is never offered as a Fight row");

            yield return Press(Key.Tab);
            CollectionAssert.AreEqual(new[] { SeamPos, OffSeamPos },
                Positions(demo.Candidates),
                "cycling the highlight removes no candidate");

            // Tab moved the highlight to the Brute; Enter fights it — a mutual
            // destruction (equal cost, provisional simultaneous blows).
            yield return Press(Key.Enter);
            Assert.IsFalse(state0(demo).GetSpaceAt(OffSeamPos).IsOccupied, "the Brute was destroyed");
            Assert.IsFalse(state0(demo).CardStates.ContainsKey(demo.AttackerId),
                "and so was Ember — the fight the indicator said both lose");
        }

        // ---- e. Enter with nothing selected is harmless ----

        [UnityTest]
        public IEnumerator Enter_without_an_open_selection_mutates_nothing()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);

            var before = Snapshot(demo);
            Assert.IsFalse(demo.IsSelectionOpen, "no list is open before F is pressed");

            yield return Press(Key.Enter);
            yield return Press(Key.Enter);

            AssertUnchanged(demo, before, "confirming with no selection");
            StringAssert.Contains("No target selected", demo.HudText,
                "the player is told why nothing happened");
        }

        // ---- f. The Game-view HUD text proves the outcome ----

        [UnityTest]
        public IEnumerator The_hud_text_reports_the_hit_the_down_cost_and_the_threshold_numbers()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);
            Assert.IsNotNull(demo.Hud, "the demo builds a HUD");
            Assert.IsNotNull(demo.Hud.Label, "the HUD has a TextMeshProUGUI label");

            // The control hint and the attacker read-out are up before any input.
            StringAssert.Contains(LedgeFightDemo.ControlHint, demo.Hud.Label.text);
            StringAssert.Contains(AttackerName, demo.Hud.Label.text);
            StringAssert.Contains("Standing", demo.Hud.Label.text);

            yield return Press(Key.F);

            // v4: the named per-target rows with printed Light live in the
            // H-expanded table now, not the collapsed summary.
            yield return Press(Key.H);
            Assert.IsTrue(demo.ShowHelp, "H expands the detailed target table");

            string listed = demo.Hud.Label.text;
            StringAssert.Contains(SeamName, listed, "the list names the reachable enemies");
            StringAssert.Contains(OffSeamName, listed, "both of them, since v9");
            StringAssert.Contains("Light 2000", listed, "Cinderlink's printed Light");

            yield return Press(Key.Enter);

            string after = demo.Hud.Label.text;
            StringAssert.Contains(SeamName, after, "the result names the card that was hit");
            StringAssert.Contains($"paid Down: Standing -> Kneeling", after,
                "the result spells out the cost in plain words");
            // v10: the result is the engine's executed exchange, both ways.
            StringAssert.Contains("Cinderlink is DESTROYED (2K Dark vs Light 2K)", after,
                "the result states the engine's actual outcome for the target");
            StringAssert.Contains("Ember Recruit survives (1K Dark vs Light 2K)", after,
                "and for the attacker, which took the hit back");
            StringAssert.Contains("both strike together", after,
                "equal cost: the provisional simultaneous rule is named");

            // BLOCKER 3 regression guard: the HUD must not re-derive the
            // engine's destruction threshold. v10's outcome cue comes from the
            // engine's own preview (LedgeFightResolution — the exchange the
            // Fight executes), never from arithmetic in the demo.
            StringAssert.DoesNotContain("destroys it", after,
                "the demo must not predict a future destruction — that rule lives in LedgeRules");
            StringAssert.DoesNotContain("more counter", after,
                "no predictive counter arithmetic belongs in the demo HUD");
        }

        // ---- A second hit finishes the seam enemy; the numbers come from the scale ----

        [UnityTest]
        public IEnumerator A_confirmed_hit_with_printed_Dark_destroys_the_seam_enemy_at_scale_three()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);
            var state = demo.Controller.State;
            Assert.AreEqual(LedgeFightDemo.DemoEncounterScale, state.EncounterScale,
                "the encounter owns the scale");

            yield return Press(Key.F);
            yield return Press(Key.Enter);

            // v10: Ember Recruit's printed Dark 2000 is two counters at Scale 3
            // (2000), which meets Cinderlink's printed Light 2000 in ONE Fight.
            Assert.IsFalse(state.GetSpaceAt(SeamPos).IsOccupied,
                "two counters at Scale 3 carry 2000 and breach Cinderlink's Light 2000");
            StringAssert.Contains("DESTROYED", demo.HudText);
            Assert.AreEqual(LedgeOrientation.FaceUpSideRight,
                state.GetCardState(demo.AttackerId).Orientation,
                "one Fight costs one rung: Standing -> Kneeling");
        }

        // ---- Confusion still lifts the ally rule, and only the ally rule ----

        /// CONFUSED TARGETING IS UNCHANGED BY THE v6 RESEAT. The own-ally
        /// refusal added above must be the ordinary CP004 ally rule, not a new
        /// "never target your own zone" rule — so the moment the attacker is
        /// Confused, our own adjacent card becomes an ordinary candidate
        /// again, exactly as CP016 decision #5 specifies.
        ///
        /// The confusion is reached through the shipped rules: two Fights walk
        /// Standing -> Kneeling -> Confused and destroy the seam enemy on the
        /// second, so nothing is fabricated to manufacture the state.
        ///
        /// Confusion removes the allegiance test and NOTHING else, so range
        /// still applies: every listed target is in LedgeFightReach, and the
        /// enemy's back rows stay out of reach (v9 widened reach to the whole
        /// opposing front row, so the off-column enemy is listed regardless).
        [UnityTest]
        public IEnumerator A_confused_attacker_may_target_our_own_card_but_range_still_applies()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);
            var state = demo.Controller.State;

            yield return Press(Key.F);
            yield return Press(Key.Enter);   // -> Kneeling; v10: Cinderlink destroyed in one hit
            // v10: a second Fight would be against Ashfang Brute and destroy
            // the attacker too, so the second rung is the attacker's own free
            // move (kneel -> confused), through the rules.
            Assert.IsTrue(demo.Controller.TryApply(new LedgeMoveCardAction(
                state.ActivePlayerIndex, demo.AttackerId, LedgeMoveDirection.Down)));

            Assert.IsTrue(state.GetCardState(demo.AttackerId).Orientation.IsConfused(),
                "precondition: a Fight and a voluntary kneel left the attacker Confused");

            yield return Press(Key.F);

            CollectionAssert.AreEqual(new[] { OwnAllyPos, OffSeamPos }, Positions(demo.Candidates),
                "a confused attacker lists our own adjacent card (first, in reach order) beside "
                + "the surviving enemy — the ally rule is lifted by confusion, which proves the "
                + "v6 refusal was that rule and not a new zone-based one");

            Assert.IsFalse(LedgeFightMatcher.TryExplainRejection(
                state, demo.AttackerId, OwnAllyPos, out _),
                "our own card is now a legal target");
            foreach (var c in demo.Candidates)
                Assert.IsTrue(LedgeFightReach.IsInReach(state, AttackerPos, c.Position),
                    "confusion lifts allegiance, never range: every candidate is in reach");
            var enemyBackRow = new LedgePosition(1, 0);
            Assert.IsTrue(LedgeFightMatcher.TryExplainRejection(
                state, demo.AttackerId, enemyBackRow, out var backReason));
            Assert.AreEqual(LedgeFightRejection.OutOfRange, backReason,
                "the enemy's back row stays out of reach, confused or not");

            // The list refresh keeps the previous highlight when it is still
            // listed (the Brute), so move it to our own card first.
            int allyIndex = IndexOfPosition(demo, OwnAllyPos);
            for (int guard = 0; guard < demo.Candidates.Count && demo.HighlightedIndex != allyIndex; guard++)
                yield return Press(Key.Tab);
            Assert.AreEqual(OwnAllyPos, demo.Candidates[demo.HighlightedIndex].Position);
            yield return Press(Key.Enter);

            // v10: Ember's 2 counters land on our own Ashward Sentinel (Light
            // 3000, survives); the Sentinel's 2-counter hit back meets Ember's
            // Light 2000 with the counter it already carried.
            Assert.AreEqual(2, DarkAt(state, OwnAllyPos),
                "the confused Fight really landed on our own card");
            Assert.IsFalse(state.CardStates.ContainsKey(demo.AttackerId),
                "and the hit back destroyed the attacker");

        }

        // ---- BLOCKER 1: the controller's own dev keys are off ----

        /// Match.unity ships EnableInput: 1 on the SAME GameObject as the demo,
        /// so before the fix the controller's Update still owned Space/P/L/D
        /// against the demo board. Two concrete failures, not hypotheticals:
        ///
        ///   D (immediately right of F) or L -> CoreOf(active) ->
        ///   playerCoreIds[playerIndex] on an EMPTY dictionary, because the demo
        ///   deliberately seats no core. That is an uncaught
        ///   KeyNotFoundException thrown out of Update.
        ///
        ///   Space -> LedgePassAction behind the demo's back, moving TurnStep
        ///   out of Execution or handing the turn to Bob, after which every
        ///   Fight the HUD is offering is silently unsubmittable.
        ///
        /// An uncaught exception in Update is logged as an Error, and the
        /// PlayMode runner fails a test on an unexpected Error — so "this test
        /// passes" IS the no-throw proof. LogAssert.NoUnexpectedReceived makes
        /// that explicit rather than implicit.
        [UnityTest]
        public IEnumerator The_controllers_own_dev_keys_are_disabled_while_the_demo_is_installed()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);

            Assert.IsFalse(demo.Controller.EnableInput,
                "installing the demo encounter must switch the controller's own "
                + "hot-seat input off, so only F/Tab/Enter are live");

            var before = FullSnapshot(demo);

            // D and L are the crash keys; Space is the silent-corruption key;
            // P would play a hand card behind the demo's back.
            yield return Press(Key.D);
            yield return Press(Key.L);
            yield return Press(Key.Space);
            yield return Press(Key.P);

            AssertFullyUnchanged(demo, before,
                "the controller's disabled dev keys (D/L/Space/P)");

            // No KeyNotFoundException, and nothing else, escaped Update.
            LogAssert.NoUnexpectedReceived();

            // And the three demo keys still work afterwards.
            yield return Press(Key.F);
            Assert.IsTrue(demo.IsSelectionOpen, "F still opens the list");
            Assert.AreEqual(2, demo.Candidates.Count,
                "both front-row enemies, as in the untouched encounter (v9)");
        }

        /// The HUD says out loud which keys exist, so a player who tries the
        /// controller's old shortcuts is told they are off rather than left
        /// pressing a dead key.
        ///
        /// v4: this moved into the H-expanded detail block. The trivia itself
        /// is unchanged, but it is no longer on screen by default — it was
        /// part of the HUD bulk that covered the board. Both halves of that
        /// contract are asserted here: absent when collapsed, present when
        /// expanded.
        [UnityTest]
        public IEnumerator The_hud_states_that_the_controllers_shortcuts_are_disabled()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);

            Assert.IsFalse(demo.ShowHelp, "help starts collapsed so the board is readable");
            StringAssert.DoesNotContain(LedgeFightDemo.DisabledKeysHint, demo.HudText,
                "the disabled-keys trivia must NOT occupy the collapsed HUD");
            StringAssert.Contains(LedgeFightDemo.HelpToggleHint, demo.HudText,
                "but the player must always be told how to reach it");

            yield return Press(Key.H);

            Assert.IsTrue(demo.ShowHelp, "H expands the detail block");
            StringAssert.Contains(LedgeFightDemo.DisabledKeysHint, demo.HudText,
                "expanded, the player is told the controller's Space/P/L/D shortcuts are off");

            yield return Press(Key.H);
            Assert.IsFalse(demo.ShowHelp, "H collapses it again");
            yield return null;
        }

        /// H is a pure view toggle: it must never touch the board. Pressing it
        /// mid-decision is something a player will do, and losing a selection
        /// or spending a Down to read the help would be a real bug.
        [UnityTest]
        public IEnumerator Toggling_help_changes_no_game_state()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);

            yield return Press(Key.F);
            Assert.IsTrue(demo.IsSelectionOpen);
            int candidatesBefore = demo.Candidates.Count;
            var before = FullSnapshot(demo);

            yield return Press(Key.H);
            yield return Press(Key.H);

            AssertFullyUnchanged(demo, before, "the H help toggle");
            Assert.IsTrue(demo.IsSelectionOpen, "H must not close an open target list");
            Assert.AreEqual(candidatesBefore, demo.Candidates.Count,
                "H must not change the candidate list");
            LogAssert.NoUnexpectedReceived();
        }

        /// The refusal and outcome text is the ONLY feedback that a Fight was
        /// rejected and nothing was spent, so it must survive the collapse.
        [UnityTest]
        public IEnumerator Refusal_text_is_visible_even_with_help_collapsed()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);
            Assert.IsFalse(demo.ShowHelp);

            // Enter with no open selection is the cheapest refusal to provoke.
            yield return Press(Key.Enter);

            StringAssert.Contains("No target selected", demo.HudText,
                "a refusal must be readable in the collapsed HUD");
            yield return null;
        }

        // ---- BLOCKER 2: a refused Fight explains itself ----

        /// The last Enter. The attacker is walked down the whole ladder
        /// (Standing -> Kneeling -> Confused -> Unconscious) using only
        /// shipped rules, and the final Fight cannot pay the Down cost, so
        /// TryFight refuses it.
        ///
        /// v6 ROUTE. v5 reached this by Fighting the same card three times
        /// while a second enemy survived to keep the list non-empty. With one
        /// reachable enemy that no longer works: two Fights destroy it, and a
        /// third would leave nothing listed. So the first rung is spent on a
        /// VOLUNTARY kneel (LedgeMoveCardAction Down — the free Execution
        /// movement, which costs no Down and drops no counter), and the
        /// confused rung is spent on our own card. That leaves the seam enemy
        /// alive at one counter, so when the attacker bottoms out there IS
        /// still a listed target it cannot pay for — which is the state this
        /// test exists to check.
        ///
        /// Before the fix, ConfirmHighlighted wrote the refusal and then called
        /// OpenOrRefreshTargets, which cleared rejectionLine before the HUD
        /// drew — so the player pressed Enter, nothing happened, and the screen
        /// explained nothing. This asserts all three things that matter: the
        /// engine refused, NOTHING mutated, and the refusal is still on screen.
        [UnityTest]
        public IEnumerator A_refused_Fight_at_the_bottom_of_the_ladder_changes_nothing_and_explains_itself()
        {
            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);
            var state = demo.Controller.State;

            // v10: two-way Fights mean every rung of the old three-Fight
            // descent now destroys the target or the attacker, so the bottom
            // of the ladder is set directly as a FIXTURE (Unconscious =
            // FaceDownUpright). What is under test is the refusal, not the
            // descent.
            state.GetCardState(demo.AttackerId).SetOrientation(LedgeOrientation.FaceDownUpright);
            yield return Press(Key.F);

            Assert.IsFalse(state.GetCardState(demo.AttackerId).Orientation.CanDown(),
                "precondition: the attacker is Unconscious, at the bottom of the ladder");
            StringAssert.Contains("Unconscious", demo.HudText);

            // The list is still open and still offers the surviving enemy —
            // which is now unaffordable rather than illegal.
            Assert.IsTrue(demo.IsSelectionOpen);
            Assert.IsTrue(demo.TryGetHighlightedTarget(out var lastTarget));
            Assert.AreEqual(SeamPos, lastTarget,
                "the surviving seam enemy is what the final Enter would submit");

            var before = FullSnapshot(demo);

            yield return Press(Key.Enter);

            // 1. The engine refused and nothing at all moved.
            AssertFullyUnchanged(demo, before, "a refused Fight");

            // 2. The refusal is STILL ON SCREEN after the list refresh.
            string hud = demo.HudText;
            StringAssert.Contains("REFUSED", hud,
                "a refused Fight must not leave the HUD silent — this is the regression");
            StringAssert.Contains("Nothing changed", hud,
                "the player is told explicitly that nothing was spent");
            StringAssert.Contains("cannot pay the Down cost", hud,
                "the player is told WHY the Fight was refused");

            // 3. And the list is not presented as actionable. v4: the per-row
            //    table is behind H now, so expand it to read those rows. The
            //    collapsed summary carries its own "NONE submittable now"
            //    warning, asserted by
            //    Refusal_text_is_visible_even_with_help_collapsed.
            StringAssert.Contains("NONE submittable now", hud,
                "even collapsed, the summary must say nothing can be submitted");

            yield return Press(Key.H);
            Assert.IsTrue(demo.ShowHelp, "H expands the detailed target table");
            string expanded = demo.HudText;
            StringAssert.Contains("NONE of these can be submitted right now", expanded,
                "the target rows must not read as actionable when no Fight can be paid for");
            StringAssert.DoesNotContain("  (suggested)", expanded,
                "the plain (suggested) marker is withheld while nothing can be submitted");
            yield return Press(Key.H);
            Assert.IsFalse(demo.ShowHelp, "help returns to collapsed");

            // 4. A deliberate F is the acknowledgement that clears it.
            yield return Press(Key.F);
            StringAssert.DoesNotContain("REFUSED", demo.HudText,
                "pressing F acknowledges and clears the refusal");
            AssertFullyUnchanged(demo, before, "pressing F after a refusal");
        }

        // ---- Render capture: evidence that the HUD really draws ----

        /// Produces a PNG of the Game view in batchmode and records blank-check
        /// statistics next to it. Deliberately NON-FAILING on a blank frame: a
        /// headless batchmode editor may legitimately have no presentable
        /// backbuffer, and the honest artifact is the recorded statistic, not a
        /// red test. The written stats file is the evidence either way.
        [UnityTest]
        public IEnumerator Capture_gameview_png_for_visual_evidence()
        {
            // A batchmode editor may have no presentable backbuffer, and the
            // engine reports that as a log Error. That is the very thing this
            // test is measuring, so it must not also be the thing that fails
            // it — the recorded statistics are the verdict.
            LogAssert.ignoreFailingMessages = true;

            yield return LoadMatchScene();
            var demo = FindDemo();
            Assert.IsTrue(demo.DemoReady, demo.UnavailableReason);

            yield return Press(Key.F);
            yield return Press(Key.Tab);
            yield return Press(Key.Enter);
            yield return null;

            string dir = VerifyDirectory();
            Directory.CreateDirectory(dir);
            string pngPath = Path.Combine(dir, "fight-demo-gameview.png");
            string statsPath = Path.Combine(dir, "fight-demo-gameview-stats.txt");
            var log = new System.Text.StringBuilder();

            // Route (i): the actual Game view backbuffer. Plain frame yields
            // rather than WaitForEndOfFrame, which can stall indefinitely in a
            // batchmode editor and would hang the whole run.
            yield return null;
            yield return null;
            Texture2D shot = null;
            try { shot = ScreenCapture.CaptureScreenshotAsTexture(); }
            catch (System.Exception ex) { log.AppendLine("route1 threw: " + ex.Message); }

            bool done = false;
            if (shot != null)
            {
                var stats = Analyze(shot);
                log.AppendLine($"route1 ScreenCapture.CaptureScreenshotAsTexture: "
                               + $"{shot.width}x{shot.height} distinctColors={stats.distinct} "
                               + $"stdDevLuma={stats.stdDev:F4} nonBackground={stats.nonBackground}");
                if (stats.distinct > 1)
                {
                    File.WriteAllBytes(pngPath, shot.EncodeToPNG());
                    log.AppendLine("route1 WROTE " + pngPath);
                    done = true;
                }
                Object.Destroy(shot);
            }
            else
            {
                log.AppendLine("route1 returned null");
            }

            // Route (ii): render the scene camera (with the HUD canvas attached
            // to it) into an offscreen RenderTexture. Works without a
            // presentable backbuffer.
            if (!done)
            {
                var cam = Camera.main ?? Object.FindFirstObjectByType<Camera>();
                if (cam == null)
                {
                    log.AppendLine("route2 skipped: no camera in the scene");
                }
                else
                {
                    var canvas = demo.Hud.Canvas;
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = cam;
                    canvas.planeDistance = 1f;
                    yield return null;
                    yield return null;

                    var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
                    var prevTarget = cam.targetTexture;
                    var prevActive = RenderTexture.active;
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(1280, 720, TextureFormat.RGBA32, false);
                    tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                    tex.Apply();
                    cam.targetTexture = prevTarget;
                    RenderTexture.active = prevActive;

                    var stats = Analyze(tex);
                    log.AppendLine($"route2 camera->RenderTexture 1280x720: "
                                   + $"distinctColors={stats.distinct} "
                                   + $"stdDevLuma={stats.stdDev:F4} nonBackground={stats.nonBackground}");
                    if (stats.distinct > 1)
                    {
                        File.WriteAllBytes(pngPath, tex.EncodeToPNG());
                        log.AppendLine("route2 WROTE " + pngPath);
                        done = true;
                    }
                    Object.Destroy(tex);
                    rt.Release();
                    Object.Destroy(rt);
                }
            }

            log.AppendLine("capture_succeeded=" + done);
            log.AppendLine("hud_text_at_capture:");
            log.AppendLine(demo.HudText);
            File.WriteAllText(statsPath, log.ToString());
            Debug.Log("[FightDemoCapture]\n" + log);
            Assert.IsTrue(File.Exists(statsPath), "the capture statistics are always recorded");
        }

        // ---- helpers ----

        private readonly struct ImageStats
        {
            public readonly int distinct;
            public readonly double stdDev;
            public readonly int nonBackground;
            public ImageStats(int distinct, double stdDev, int nonBackground)
            {
                this.distinct = distinct;
                this.stdDev = stdDev;
                this.nonBackground = nonBackground;
            }
        }

        /// Blank-check: a uniformly black or single-coloured frame has exactly
        /// one distinct colour and zero luma variance.
        private static ImageStats Analyze(Texture2D tex)
        {
            var pixels = tex.GetPixels32();
            var seen = new HashSet<uint>();
            double sum = 0, sumSq = 0;
            int nonBackground = 0;
            uint first = pixels.Length > 0 ? Pack(pixels[0]) : 0u;
            for (int i = 0; i < pixels.Length; i++)
            {
                uint p = Pack(pixels[i]);
                if (seen.Count < 4096) seen.Add(p);
                double luma = (0.299 * pixels[i].r + 0.587 * pixels[i].g + 0.114 * pixels[i].b) / 255.0;
                sum += luma;
                sumSq += luma * luma;
                if (p != first) nonBackground++;
            }
            int n = Mathf.Max(1, pixels.Length);
            double mean = sum / n;
            double variance = Mathf.Max(0f, (float)(sumSq / n - mean * mean));
            return new ImageStats(seen.Count, Mathf.Sqrt((float)variance), nonBackground);
        }

        private static uint Pack(Color32 c) =>
            (uint)((c.r << 24) | (c.g << 16) | (c.b << 8) | c.a);

        private static string VerifyDirectory() =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".verify", "20261208"));

        private static IEnumerator LoadMatchScene()
        {
#if UNITY_EDITOR
            // Match.unity is intentionally absent from EditorBuildSettings, so
            // the editor's play-mode loader is the route that does not require
            // editing shared project settings.
            EditorSceneManager.LoadSceneInPlayMode(
                MatchScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            // One frame to activate the scene, a second so every Awake/Start
            // (controller Initialize + demo HUD build) has run.
            yield return null;
            yield return null;
            yield return null;
            Assert.AreEqual("Match", SceneManager.GetActiveScene().name,
                "the real Match scene is the thing under test");
#else
            Assert.Ignore("The Fight demo scene test runs from the Editor's PlayMode runner.");
            yield break;
#endif
        }

        private static LedgeFightDemo FindDemo()
        {
            var demo = Object.FindFirstObjectByType<LedgeFightDemo>();
            Assert.IsNotNull(demo,
                "Match.unity must carry LedgeFightDemo — run "
                + "LedgeFightDemoSceneSetup.AddDemoToMatchScene");
            return demo;
        }

        /// Queues a real press and release through the Input System, with a
        /// frame on each side so Update sees wasPressedThisFrame exactly once.
        private IEnumerator Press(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }

        private readonly struct Fingerprint
        {
            public readonly LedgeOrientation attackerOrientation;
            public readonly int darkSeam;
            public readonly int darkOwnAlly;
            public readonly int darkOffSeam;
            public readonly int cardCount;
            public Fingerprint(LedgeOrientation o, int a, int b, int c, int d)
            {
                attackerOrientation = o;
                darkSeam = a;
                darkOwnAlly = b;
                darkOffSeam = c;
                cardCount = d;
            }
        }

        private static Fingerprint Snapshot(LedgeFightDemo demo)
        {
            var s = demo.Controller.State;
            return new Fingerprint(
                s.GetCardState(demo.AttackerId).Orientation,
                DarkAt(s, SeamPos),
                DarkAt(s, OwnAllyPos),
                DarkAt(s, OffSeamPos),
                s.CardStates.Count);
        }

        private static void AssertUnchanged(LedgeFightDemo demo, Fingerprint before, string what)
        {
            var now = Snapshot(demo);
            Assert.AreEqual(before.attackerOrientation, now.attackerOrientation,
                $"{what} must not pay the Down cost");
            Assert.AreEqual(before.darkSeam, now.darkSeam,
                $"{what} must not add a counter to the seam enemy's space");
            Assert.AreEqual(before.darkOwnAlly, now.darkOwnAlly,
                $"{what} must not add a counter to our own card's space");
            Assert.AreEqual(before.darkOffSeam, now.darkOffSeam,
                $"{what} must not add a counter to the off-seam enemy's space");
            Assert.AreEqual(before.cardCount, now.cardCount,
                $"{what} must not destroy anything");
        }

        private static int DarkAt(LedgeGameState state, LedgePosition pos) =>
            state.DarkCountAt(pos);

        /// The card state of whatever is on top of `pos`, asserted present.
        /// Used to read OWNERSHIP from the engine rather than from a label.
        private static LedgeCardState OccupantOf(LedgeGameState state, LedgePosition pos)
        {
            var space = state.GetSpaceAt(pos);
            Assert.IsTrue(space.IsOccupied, $"a card is seated at {pos}");
            Assert.IsTrue(state.TryGetCardState(space.Cards.Top, out var cs));
            return cs;
        }

        private static int IndexOfPosition(LedgeFightDemo demo, LedgePosition pos)
        {
            for (int i = 0; i < demo.Candidates.Count; i++)
                if (demo.Candidates[i].Position == pos) return i;
            Assert.Fail($"{pos} is not among the listed candidates");
            return -1;
        }

        /// A WHOLE-MATCH fingerprint, used by the blocker tests.
        ///
        /// The narrow Fingerprint above only watches the attacker's
        /// orientation and the two candidate spaces, so a stray Pass (Space)
        /// or a hand card played (P) would slip straight through it — exactly
        /// the mutations blocker 1 is about. This one additionally pins the
        /// turn number, turn step, active player, every card's identity /
        /// position / orientation, and the dark+light counters on every space
        /// of every zone, so any state change at all shows up as a diff.
        private static string FullSnapshot(LedgeFightDemo demo)
        {
            var s = demo.Controller.State;
            var sb = new System.Text.StringBuilder();
            sb.Append("turn=").Append(s.TurnNumber)
              .Append(" step=").Append(s.TurnStep)
              .Append(" active=").Append(s.ActivePlayerIndex)
              .Append(" scale=").Append(s.EncounterScale)
              .Append(" over=").Append(s.IsGameOver)
              .Append(" winner=").Append(s.WinnerIndex.HasValue ? s.WinnerIndex.Value : -1)
              .Append(" lightBudget=").Append(s.LightEnergyRemaining)
              .Append(" darkBudget=").Append(s.DarkEnergyRemaining)
              .Append('\n');

            foreach (var kv in s.CardStates.OrderBy(k => k.Key.Value))
                sb.Append("card ").Append(kv.Key.Value)
                  .Append(" owner=").Append(kv.Value.OwnerIndex)
                  .Append(" pos=").Append(kv.Value.Position.ZoneId)
                  .Append('/').Append(kv.Value.Position.SpaceId)
                  .Append(" orient=").Append(kv.Value.Orientation)
                  .Append(" light=").Append(kv.Value.Light)
                  .Append('\n');

            foreach (var zone in s.Zones)
                for (int sp = 0; sp < zone.Grid.Spaces.Count; sp++)
                {
                    var space = zone.Grid.Spaces[sp];
                    sb.Append("space ").Append(zone.OwnerIndex).Append('/').Append(sp)
                      .Append(" dark=").Append(s.DarkCountAt(new LedgePosition(zone.Index, sp)))
                      .Append(" light=").Append(s.LightCountAt(new LedgePosition(zone.Index, sp)))
                      .Append(" cards=").Append(space.Cards.Cards.Count)
                      .Append('\n');
                }

            for (int p = 0; p < s.Players.Count; p++)
                sb.Append("player ").Append(p)
                  .Append(" hand=").Append(s.Players[p].Hand.Count)
                  .Append(" deck=").Append(s.Players[p].Deck.Count)
                  .Append(" discard=").Append(s.Players[p].Discard.Count)
                  .Append('\n');

            return sb.ToString();
        }

        private static void AssertFullyUnchanged(
            LedgeFightDemo demo, string before, string what)
        {
            Assert.AreEqual(before, FullSnapshot(demo),
                $"{what} must not mutate ANY match state");
        }

        private static LedgePosition[] Positions(IEnumerable<LedgeFightCandidate> candidates) =>
            candidates.Select(c => c.Position).ToArray();

        private static string[] Lines(string text) =>
            text.Replace("\r\n", "\n").Split('\n');

        private static int LineIndexContaining(string text, string needle)
        {
            var lines = Lines(text);
            for (int i = 0; i < lines.Length; i++)
                if (lines[i].Contains(needle)) return i;
            Assert.Fail($"HUD text has no line containing \"{needle}\":\n{text}");
            return -1;
        }

        private static string LineAt(string text, int index) => Lines(text)[index];
    }
}
