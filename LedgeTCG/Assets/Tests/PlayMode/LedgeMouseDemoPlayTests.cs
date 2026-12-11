using System.Collections;
using System.Collections.Generic;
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
    /// The v3 MOUSE path, driven through the REAL Match scene and the REAL
    /// Input System mouse device — events are queued onto a Mouse at computed
    /// screen coordinates and a frame is yielded, so LedgeMouseDemo.Update
    /// observes wasPressedThisFrame exactly as it would for Lake's hand on
    /// the mouse, and production camera picking chooses the target.
    ///
    /// What these tests actually defend:
    ///
    ///   THE THREE DISPATCH ARMS ARE DISTINCT. Zero legal actions must be a
    ///   true no-op; exactly one must execute ONCE with no dialog; two or
    ///   more must open a menu that commits nothing. Those are three
    ///   different promises and each is checked against a whole-match
    ///   fingerprint, not just the one field it was expected to touch.
    ///
    ///   OPENING A MENU IS NOT PLAYING. A player must be able to right-click,
    ///   read every option and cancel, having spent nothing — same
    ///   selection-is-not-commitment rule the keyboard path holds to.
    ///
    ///   THE OPTIONS ARE THE RULES'. Every listed action is cross-checked
    ///   against LedgeFightMatcher / the orientation ladder rather than
    ///   against a hardcoded expectation, so the menu cannot drift from what
    ///   the engine will accept.
    ///
    ///   THE HIGHLIGHTS ARE NOT COLOUR-ONLY. Each marker's label is asserted,
    ///   because a colour-blind player and a greyscale screenshot both need
    ///   the cue to survive without hue.
    public class LedgeMouseDemoPlayTests
    {
        private const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";

        private static readonly LedgePosition AttackerPos = LedgeFightDemo.AttackerPosition;

        /// The seam enemy in the attacker's own column. The adjacent
        /// same-zone card is OURS, so every right-click-to-Fight aims across
        /// the seam.
        private static readonly LedgePosition FightPos = LedgeFightDemo.SeamEnemyPosition;

        /// Our own adjacent card. Right-clicking it offers no Fight (and, being
        /// occupied, no move either).
        private static readonly LedgePosition OwnAllyPos = LedgeFightDemo.OwnAllyPosition;

        /// Bob's other front-row card, one column over. v9 (CP024): in reach,
        /// and TIED with FightPos — the column no longer limits targeting.
        private static readonly LedgePosition OffSeamPos = LedgeFightDemo.OffSeamEnemyPosition;

        /// v9: an empty hex on our own front row that does NOT touch the
        /// attacker (column 0) — no Fight (empty) and no move (not one step).
        private static readonly LedgePosition FarEmptyPos =
            new(0, (LedgeFightDemo.ZoneHeight - 1) * LedgeFightDemo.ZoneWidth);

        private Mouse mouse;
        private Keyboard keyboard;
        private InputSettings.BackgroundBehavior savedBackgroundBehavior;
        private InputSettings.EditorInputBehaviorInPlayMode savedEditorBehavior;

        [SetUp]
        public void AddDevices()
        {
            // The focus settings are load-bearing in a HEADLESS run: a
            // batchmode editor has no focused Game View, so by default the
            // Input System routes input to "the editor" and game code never
            // sees a click — every assertion would fail for a reason that has
            // nothing to do with the feature. Both values are restored in
            // TearDown, so this stays a per-test override rather than a
            // ProjectSettings edit.
            var settings = InputSystem.settings;
            savedBackgroundBehavior = settings.backgroundBehavior;
            savedEditorBehavior = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode =
                InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;

            mouse = InputSystem.AddDevice<Mouse>();
            mouse.MakeCurrent();
            keyboard = InputSystem.AddDevice<Keyboard>();
            keyboard.MakeCurrent();
        }

        [TearDown]
        public void RemoveDevices()
        {
            if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            mouse = null;
            keyboard = null;
            var settings = InputSystem.settings;
            settings.backgroundBehavior = savedBackgroundBehavior;
            settings.editorInputBehaviorInPlayMode = savedEditorBehavior;
        }

        // ================= selection =================

        [UnityTest]
        public IEnumerator Left_click_on_a_card_selects_that_individual_card()
        {
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();
            Assert.IsFalse(mouseDemo.HasSelection, "nothing is selected before the first click");

            var before = Fingerprint(mouseDemo);
            yield return LeftClickSpace(mouseDemo, AttackerPos);

            Assert.IsTrue(mouseDemo.HasSelection,
                $"a left-click on the attacker selects it (status: {mouseDemo.StatusLine})");
            Assert.AreEqual(AttackerPos, mouseDemo.SelectedPosition,
                "the selected card is the one that was clicked, not a list cursor");

            var state = mouseDemo.Controller.State;
            Assert.AreEqual(state.GetSpaceAt(AttackerPos).Cards.Top, mouseDemo.SelectedId,
                "clicking a space selects the card actually sitting there");

            Assert.AreEqual(before, Fingerprint(mouseDemo),
                "selecting is a pure query and must mutate nothing");
        }

        [UnityTest]
        public IEnumerator Re_clicking_the_selected_card_deselects_it_harmlessly()
        {
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();

            yield return LeftClickSpace(mouseDemo, AttackerPos);
            Assert.IsTrue(mouseDemo.HasSelection);
            var before = Fingerprint(mouseDemo);

            yield return LeftClickSpace(mouseDemo, AttackerPos);

            Assert.IsFalse(mouseDemo.HasSelection, "re-clicking the source deselects it");
            Assert.AreEqual(0, mouseDemo.Markers.Count, "deselecting clears the highlights");
            Assert.AreEqual(before, Fingerprint(mouseDemo), "deselecting mutates nothing");
        }

        [UnityTest]
        public IEnumerator Clicking_an_empty_space_clears_the_selection_without_mutating()
        {
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();
            yield return LeftClickSpace(mouseDemo, AttackerPos);
            Assert.IsTrue(mouseDemo.HasSelection);

            var state = mouseDemo.Controller.State;
            Assert.IsTrue(TryFindEmptySpace(state, out var empty),
                "the demo board has at least one empty space");
            var before = Fingerprint(mouseDemo);

            yield return LeftClickSpace(mouseDemo, empty);

            Assert.IsFalse(mouseDemo.HasSelection, "clicking empty ground clears the selection");
            Assert.AreEqual(before, Fingerprint(mouseDemo),
                "clicking empty ground must be harmless");
        }

        // ================= highlights =================

        [UnityTest]
        public IEnumerator Selecting_highlights_legal_attack_targets_with_non_colour_cues()
        {
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();
            yield return LeftClickSpace(mouseDemo, AttackerPos);

            // The highlight set must agree with the matcher, not with a
            // hardcoded list. Every matcher candidate is expected to carry an
            // attack marker.
            var candidates = mouseDemo.Controller.GetFightTargets(mouseDemo.SelectedId);
            Assert.Greater(candidates.Count, 0, "the demo attacker has reachable targets");

            foreach (var candidate in candidates)
            {
                var marker = FindMarker(mouseDemo, candidate.Position);
                Assert.IsTrue(marker.HasValue,
                    $"matcher candidate {candidate.Position} must be highlighted");
                Assert.That(marker.Value.Kind, Is.EqualTo(LedgeMarkerKind.Attack)
                        .Or.EqualTo(LedgeMarkerKind.AttackNeutral)
                        .Or.EqualTo(LedgeMarkerKind.AttackConfusedAlly),
                    $"{candidate.Position} is a legal Fight target and must read as one");
                Assert.Greater(marker.Value.OptionCount, 0,
                    "a highlighted attack target must offer at least one action");

                // NOT COLOUR ALONE: the label carries the meaning in text, so
                // the cue survives greyscale and colour blindness.
                StringAssert.Contains("ATTACK", marker.Value.Label,
                    "the attack cue must be readable without colour");
            }

            var sourceMarker = FindMarker(mouseDemo, AttackerPos);
            Assert.IsTrue(sourceMarker.HasValue, "the source card is marked");
            StringAssert.Contains("SOURCE", sourceMarker.Value.Label,
                "the selected source is labelled in text, not only tinted");

            // The overlay must actually be drawing them, not merely hold a list.
            Assert.IsNotNull(mouseDemo.Overlay, "the overlay component exists");
            Assert.AreEqual(mouseDemo.Markers.Count, mouseDemo.Overlay.VisibleMarkerCount,
                "the overlay draws exactly the markers the model computed");
        }

        [UnityTest]
        public IEnumerator A_legal_move_space_is_highlighted_distinctly_from_an_attack()
        {
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();
            yield return LeftClickSpace(mouseDemo, AttackerPos);

            var sourceMarker = FindMarker(mouseDemo, AttackerPos);
            Assert.IsTrue(sourceMarker.HasValue);

            // The card's OWN hex is posture in place (stand / kneel), never a
            // destination, so it is labelled KNEEL — not MOVE.
            Assert.AreEqual(LedgeMarkerKind.SourceWithMove, sourceMarker.Value.Kind,
                "the standing attacker has a legal ladder move, so its own space is marked");
            StringAssert.Contains("KNEEL", sourceMarker.Value.Label,
                "the orientation cue is spelled out, not just coloured");
            StringAssert.DoesNotContain("MOVE", sourceMarker.Value.Label,
                "the source hex must not be labelled MOVE — it is not a destination");

            // v9: every hex the free move can step into is a MOVE marker —
            // exactly LedgeMovement's steps, each offering the one Step action.
            var state = mouseDemo.Controller.State;
            var steps = LedgeMovement.GetSteps(state, mouseDemo.SelectedId);
            Assert.Greater(steps.Count, 0, "the attacker has empty touching hexes to step into");
            int moveMarkers = 0;
            foreach (var m in mouseDemo.Markers) if (m.Kind == LedgeMarkerKind.Move) moveMarkers++;
            Assert.AreEqual(steps.Count, moveMarkers, "one MOVE marker per legal step, no more");
            foreach (var step in steps)
            {
                var moveMarker = FindMarker(mouseDemo, step.Destination);
                Assert.IsTrue(moveMarker.HasValue, $"step destination {step.Destination} is marked");
                Assert.AreEqual(LedgeMarkerKind.Move, moveMarker.Value.Kind);
                StringAssert.Contains("MOVE", moveMarker.Value.Label);
                StringAssert.DoesNotContain("ATTACK", moveMarker.Value.Label);
                var options = mouseDemo.OptionsFor(step.Destination);
                Assert.AreEqual(1, options.Count);
                Assert.AreEqual(LedgeActionKind.Step, options[0].Kind);
            }

            var attackMarker = FindMarker(mouseDemo, FightPos);
            Assert.IsTrue(attackMarker.HasValue);
            Assert.AreNotEqual(LedgeMarkerKind.Move, attackMarker.Value.Kind,
                "move and attack must not be the same marker kind");
            StringAssert.DoesNotContain("MOVE", attackMarker.Value.Label,
                "move and attack must not read alike");

            // And the overlay DRAWS them as different shapes: brackets lock
            // onto each target, an arrow points into each move hex.
            Assert.AreEqual(moveMarkers, mouseDemo.Overlay.VisibleArrowMarkers,
                "every MOVE marker draws an arrow");
            int attackMarkers = 0;
            foreach (var m in mouseDemo.Markers) if (IsAttackMarker(m.Kind)) attackMarkers++;
            Assert.AreEqual(attackMarkers, mouseDemo.Overlay.VisibleBracketMarkers,
                "every attack marker draws brackets, and nothing else does");
        }

        // ================= v6: no attack marker where no attack exists ======

        /// v6 fixed attack markers on our own card; v9 (CP024) widens the
        /// targets to Lake's rule — the column does not limit targeting — so
        /// BOTH of Bob's front-row cards carry attack markers, marked as TIED
        /// (equal criteria; their order is only board order), while our own
        /// card still carries none.
        [UnityTest]
        public IEnumerator Both_front_row_enemies_carry_tied_attack_markers_and_our_own_card_none()
        {
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();
            yield return LeftClickSpace(mouseDemo, AttackerPos);

            Assert.AreEqual(0, mouseDemo.OptionsFor(OwnAllyPos).Count,
                "our own card offers no legal action — it is not a Fight target");
            Assert.AreEqual(1, mouseDemo.OptionsFor(OffSeamPos).Count,
                "the enemy one column over is in reach since v9");
            Assert.AreEqual(1, mouseDemo.OptionsFor(FightPos).Count,
                "the enemy in our column is in reach too");

            var ownAllyMarker = FindMarker(mouseDemo, OwnAllyPos);
            Assert.IsFalse(
                ownAllyMarker.HasValue && IsAttackMarker(ownAllyMarker.Value.Kind),
                "NO attack marker on our own card — the v5 defect stays fixed");

            foreach (var pos in new[] { FightPos, OffSeamPos })
            {
                var marker = FindMarker(mouseDemo, pos);
                Assert.IsTrue(marker.HasValue && IsAttackMarker(marker.Value.Kind),
                    $"{pos} is marked as an ATTACK");
                // v10: same colour, so the predicted outcome ranks them —
                // Ember survives Cinderlink (1st), not Ashfang Brute (2nd).
                Assert.IsFalse(marker.Value.IsTied, $"{pos}: survival breaks the colour tie");
                Assert.AreEqual(pos == FightPos ? 1 : 2, marker.Value.PreferencePlace, $"{pos} place");
                Assert.AreEqual(1, marker.Value.SharedBy);
                StringAssert.Contains(pos == FightPos ? "you survive" : "both destroyed", marker.Value.Label,
                    "the preferred-outcome cue is spelled out on the board");
            }

            // Count across every marker, so a stray attack ring anywhere else
            // on the board also fails.
            int attackMarkers = 0;
            foreach (var m in mouseDemo.Markers)
                if (IsAttackMarker(m.Kind)) attackMarkers++;
            Assert.AreEqual(2, attackMarkers,
                "exactly the two front-row enemies carry attack markers");

            // A right-click on our own card is a harmless no-op that says so.
            var before = Fingerprint(mouseDemo);
            int executedBefore = mouseDemo.ExecutedActionCount;
            yield return RightClickSpace(mouseDemo, OwnAllyPos);
            Assert.IsFalse(mouseDemo.IsMenuOpen);
            Assert.AreEqual(executedBefore, mouseDemo.ExecutedActionCount,
                "right-clicking our own card executes nothing");
            Assert.AreEqual(before, Fingerprint(mouseDemo),
                "and mutates nothing");
            StringAssert.Contains("No legal action", mouseDemo.StatusLine,
                "the player is told why nothing happened");
        }

        private static bool IsAttackMarker(LedgeMarkerKind kind) =>
            kind == LedgeMarkerKind.Attack
            || kind == LedgeMarkerKind.AttackNeutral
            || kind == LedgeMarkerKind.AttackConfusedAlly;

        // ================= arm 1: zero options =================

        [UnityTest]
        public IEnumerator Right_click_with_zero_legal_actions_is_a_harmless_no_op()
        {
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();
            yield return LeftClickSpace(mouseDemo, AttackerPos);

            // v9: an empty TOUCHING hex is a legal move now, so the zero-option
            // case is an empty hex that does not touch the attacker.
            var emptyNeighbour = FarEmptyPos;
            Assert.IsFalse(mouseDemo.Controller.State.GetSpaceAt(emptyNeighbour).IsOccupied);
            Assert.AreEqual(0, mouseDemo.OptionsFor(emptyNeighbour).Count,
                "an empty hex that is not one step away offers no legal action");

            var before = Fingerprint(mouseDemo);
            int executedBefore = mouseDemo.ExecutedActionCount;

            yield return RightClickSpace(mouseDemo, emptyNeighbour);

            Assert.IsFalse(mouseDemo.IsMenuOpen, "zero options must not open a menu");
            Assert.AreEqual(executedBefore, mouseDemo.ExecutedActionCount,
                "zero options must execute nothing");
            Assert.AreEqual(before, Fingerprint(mouseDemo),
                "a zero-option right-click must mutate no match state at all");
            StringAssert.Contains("No legal action", mouseDemo.StatusLine,
                "the player is told why nothing happened");
        }

        // ================= arm 2: exactly one option =================

        [UnityTest]
        public IEnumerator Right_click_with_one_legal_action_executes_it_once_with_no_dialog()
        {
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();
            yield return LeftClickSpace(mouseDemo, AttackerPos);

            // A standing attacker on an enemy space has exactly one legal
            // action: Fight. Asserted, not assumed.
            var options = mouseDemo.OptionsFor(FightPos);
            Assert.AreEqual(1, options.Count,
                "the attack target offers exactly one legal action in this scenario");
            Assert.AreEqual(LedgeActionKind.Fight, options[0].Kind);

            var state = mouseDemo.Controller.State;
            var orientationBefore = state.GetCardState(mouseDemo.SelectedId).Orientation;
            var defender = state.GetSpaceAt(FightPos).Cards.Top;
            int executedBefore = mouseDemo.ExecutedActionCount;

            yield return RightClickSpace(mouseDemo, FightPos);

            Assert.IsFalse(mouseDemo.IsMenuOpen,
                "a sole legal action must execute immediately, with no confirmation dialog");
            Assert.AreEqual(executedBefore + 1, mouseDemo.ExecutedActionCount,
                "a sole legal action executes EXACTLY once — no double-apply");

            var orientationAfter = state.GetCardState(mouseDemo.SelectedId).Orientation;
            Assert.AreNotEqual(orientationBefore, orientationAfter,
                "the Fight's Down cost was paid, so the board really changed");
            // v10: one two-way exchange, executed by the engine.
            Assert.IsNotNull(state.LastFight);
            Assert.AreEqual(defender, state.LastFight.DefenderId, "the Fight hit the right-clicked card");
            Assert.IsTrue(state.LastFight.DefenderDestroyed,
                "Ember Recruit's 2 counters meet Cinderlink's Light 2000");
            StringAssert.Contains("DONE", mouseDemo.StatusLine);
        }

        [UnityTest]
        public IEnumerator A_sole_option_move_executes_through_the_rules_and_changes_state()
        {
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();
            yield return LeftClickSpace(mouseDemo, AttackerPos);

            // Standing: CanUp is false (already at the top of the ladder) and
            // CanDown is true, so the card's own space has exactly one legal
            // action — a voluntary Move Down.
            var options = mouseDemo.OptionsFor(AttackerPos);
            Assert.AreEqual(1, options.Count,
                "a standing card that has not moved has exactly one ladder move");
            Assert.AreEqual(LedgeActionKind.MoveDown, options[0].Kind);

            var state = mouseDemo.Controller.State;
            Assert.IsTrue(state.GetCardState(mouseDemo.SelectedId).Orientation.IsStandingUp());
            int executedBefore = mouseDemo.ExecutedActionCount;

            yield return RightClickSpace(mouseDemo, AttackerPos);

            Assert.AreEqual(executedBefore + 1, mouseDemo.ExecutedActionCount,
                "the move executed exactly once");
            var after = state.GetCardState(mouseDemo.SelectedId);
            Assert.IsTrue(after.Orientation.IsKneeling(),
                "a sole-option Move Down really moved the card down the ladder");
            Assert.IsTrue(after.HasUsedFreeMove,
                "the move went through LedgeRules.ApplyMoveCard, which spends the free move");
        }

        // ================= arm 3: two or more options =================

        [UnityTest]
        public IEnumerator Right_click_with_two_real_legal_actions_opens_a_menu_and_mutates_nothing()
        {
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();
            yield return LeftClickSpace(mouseDemo, AttackerPos);

            // Reach a GENUINE two-option state using only the shipped rules:
            // after Fighting, the attacker is Kneeling and still holds its one
            // free movement, so its own space legitimately offers both Move Up
            // and Move Down. Nothing is fabricated to manufacture the case.
            yield return RightClickSpace(mouseDemo, FightPos);
            var state = mouseDemo.Controller.State;
            Assert.IsTrue(state.GetCardState(mouseDemo.SelectedId).Orientation.IsKneeling(),
                "the Fight left the attacker kneeling");

            var options = mouseDemo.OptionsFor(AttackerPos);
            Assert.AreEqual(2, options.Count,
                "a kneeling card holding its free move can go Up or Down — a real 2-option case");
            CollectionAssert.AreEquivalent(
                new[] { LedgeActionKind.MoveUp, LedgeActionKind.MoveDown },
                new[] { options[0].Kind, options[1].Kind });

            var before = Fingerprint(mouseDemo);
            int executedBefore = mouseDemo.ExecutedActionCount;

            yield return RightClickSpace(mouseDemo, AttackerPos);

            Assert.IsTrue(mouseDemo.IsMenuOpen, "two legal actions open the contextual menu");
            Assert.AreEqual(2, mouseDemo.Menu.Options.Count,
                "the menu lists exactly the real options — no padding, no invented rows");
            Assert.AreEqual(before, Fingerprint(mouseDemo),
                "OPENING the menu must mutate nothing; the player has not chosen yet");
            Assert.AreEqual(executedBefore, mouseDemo.ExecutedActionCount,
                "opening the menu executes nothing");

            foreach (var label in mouseDemo.Menu.OptionLabels)
                Assert.IsNotEmpty(label, "every menu row says what it does");
        }

        [UnityTest]
        public IEnumerator Clicking_a_menu_row_executes_exactly_that_action_once()
        {
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();
            yield return LeftClickSpace(mouseDemo, AttackerPos);
            yield return RightClickSpace(mouseDemo, FightPos);   // -> kneeling
            yield return RightClickSpace(mouseDemo, AttackerPos); // -> menu
            Assert.IsTrue(mouseDemo.IsMenuOpen);

            int upIndex = IndexOfKind(mouseDemo.Menu, LedgeActionKind.MoveUp);
            Assert.GreaterOrEqual(upIndex, 0, "Move Up is one of the offered options");

            var state = mouseDemo.Controller.State;
            int executedBefore = mouseDemo.ExecutedActionCount;

            yield return ClickMenuRow(mouseDemo, upIndex);

            Assert.IsFalse(mouseDemo.IsMenuOpen, "choosing closes the menu");
            Assert.AreEqual(executedBefore + 1, mouseDemo.ExecutedActionCount,
                "the chosen action ran exactly once");
            Assert.IsTrue(state.GetCardState(mouseDemo.SelectedId).Orientation.IsStandingUp(),
                "Move Up was the action that ran, standing the card back up");
        }

        [UnityTest]
        public IEnumerator Clicking_away_from_an_open_menu_cancels_with_no_mutation()
        {
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();
            yield return LeftClickSpace(mouseDemo, AttackerPos);
            yield return RightClickSpace(mouseDemo, FightPos);
            yield return RightClickSpace(mouseDemo, AttackerPos);
            Assert.IsTrue(mouseDemo.IsMenuOpen);

            var before = Fingerprint(mouseDemo);
            int executedBefore = mouseDemo.ExecutedActionCount;

            // Click a point that is not over any row.
            yield return QueueClick(new Vector2(4f, 4f), left: true);

            Assert.IsFalse(mouseDemo.IsMenuOpen, "clicking away closes the menu");
            Assert.AreEqual(before, Fingerprint(mouseDemo),
                "cancelling must mutate nothing");
            Assert.AreEqual(executedBefore, mouseDemo.ExecutedActionCount,
                "cancelling executes nothing");
        }

        [UnityTest]
        public IEnumerator Escape_cancels_an_open_menu_with_no_mutation()
        {
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();
            yield return LeftClickSpace(mouseDemo, AttackerPos);
            yield return RightClickSpace(mouseDemo, FightPos);
            yield return RightClickSpace(mouseDemo, AttackerPos);
            Assert.IsTrue(mouseDemo.IsMenuOpen);

            var before = Fingerprint(mouseDemo);
            int executedBefore = mouseDemo.ExecutedActionCount;

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;

            Assert.IsFalse(mouseDemo.IsMenuOpen, "Esc closes the menu");
            Assert.AreEqual(before, Fingerprint(mouseDemo), "Esc mutates nothing");
            Assert.AreEqual(executedBefore, mouseDemo.ExecutedActionCount);
        }

        // ---- the stub seam, labelled as such ----

        [UnityTest]
        public IEnumerator A_three_option_menu_lists_every_option_and_runs_only_the_chosen_one()
        {
            yield return LoadMatchScene();
            var mouseDemo = FindMouseDemo();

            // EXPLICIT TEST SEAM. The shipped rules top out at two legal
            // actions per (source, target) pair today, and that real case is
            // covered above. This substitutes a controlled provider ONLY to
            // prove the menu's N-option plumbing — list exactly N rows, mutate
            // nothing until a choice, run exactly the chosen one — without
            // inventing a rule in production code. The options it yields are
            // still real LedgeMoveCardAction shapes the engine accepts.
            yield return LeftClickSpace(mouseDemo, AttackerPos);
            mouseDemo.SetOptionSourceForTesting(new ThreeOptionStub(mouseDemo.SelectedId));

            var options = mouseDemo.OptionsFor(AttackerPos);
            Assert.AreEqual(3, options.Count, "the stub offers three options");

            var before = Fingerprint(mouseDemo);
            yield return RightClickSpace(mouseDemo, AttackerPos);

            Assert.IsTrue(mouseDemo.IsMenuOpen);
            Assert.AreEqual(3, mouseDemo.Menu.Options.Count,
                "the menu lists exactly the three options it was given");
            Assert.AreEqual(before, Fingerprint(mouseDemo),
                "a three-row menu still commits nothing on open");

            int executedBefore = mouseDemo.ExecutedActionCount;
            int downIndex = IndexOfKind(mouseDemo.Menu, LedgeActionKind.MoveDown);
            Assert.GreaterOrEqual(downIndex, 0);

            var state = mouseDemo.Controller.State;
            yield return ClickMenuRow(mouseDemo, downIndex);

            Assert.AreEqual(executedBefore + 1, mouseDemo.ExecutedActionCount,
                "exactly one of the three ran");
            Assert.IsTrue(state.GetCardState(mouseDemo.SelectedId).Orientation.IsKneeling(),
                "the chosen Move Down is the action that actually happened");
        }

        /// A controlled option provider. Test-only, lives in the test
        /// assembly, and never ships.
        private sealed class ThreeOptionStub : ILedgeActionOptionSource
        {
            private readonly LedgeCardId sourceId;
            public ThreeOptionStub(LedgeCardId sourceId) { this.sourceId = sourceId; }

            public void Collect(
                LedgeMatchController controller, LedgeCardId id, LedgePosition target,
                List<LedgeActionOption> into)
            {
                into.Clear();
                if (!id.Equals(sourceId)) return;
                var state = controller.State;
                if (state == null || !state.TryGetCardState(id, out var card)) return;
                if (target != card.Position) return;
                into.Add(new LedgeActionOption(
                    LedgeActionKind.MoveDown, id, target, "Stub A — Move Down"));
                into.Add(new LedgeActionOption(
                    LedgeActionKind.MoveDown, id, target, "Stub B — Move Down (duplicate shape)"));
                into.Add(new LedgeActionOption(
                    LedgeActionKind.MoveDown, id, target, "Stub C — Move Down (third row)"));
            }
        }

        // ================= keyboard fallback still works =================

        [UnityTest]
        public IEnumerator The_keyboard_F_path_still_works_alongside_the_mouse_path()
        {
            yield return LoadMatchScene();
            var fight = Object.FindFirstObjectByType<LedgeFightDemo>();
            Assert.IsNotNull(fight, "the keyboard demo is still in the scene");
            Assert.IsTrue(fight.DemoReady, fight.UnavailableReason);

            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;

            Assert.IsTrue(fight.IsSelectionOpen,
                "F still opens the keyboard target list in the v3 build");
            Assert.Greater(fight.Candidates.Count, 0,
                "the keyboard path still sees the matcher's candidates");
        }

        // ================= helpers =================

        private static IEnumerator LoadMatchScene()
        {
#if UNITY_EDITOR
            EditorSceneManager.LoadSceneInPlayMode(
                MatchScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;
            Assert.AreEqual("Match", SceneManager.GetActiveScene().name,
                "the real Match scene is the thing under test");
#else
            Assert.Ignore("The mouse demo scene test runs from the Editor's PlayMode runner.");
            yield break;
#endif
        }

        private static LedgeMouseDemo FindMouseDemo()
        {
            var demo = Object.FindFirstObjectByType<LedgeMouseDemo>();
            Assert.IsNotNull(demo,
                "Match.unity must carry LedgeMouseDemo — run "
                + "LedgeMouseDemoSceneSetup.AddMouseDemoToMatchScene");
            Assert.IsNotNull(demo.Controller.State, "the controller initialised");
            return demo;
        }

        /// A real left-click at the screen point of a board space.
        ///
        /// NO FALLBACK. This used to degrade to calling demo.HandleLeftClick
        /// directly when the viewport looked unusable, which meant a GREEN
        /// result XML did not actually prove the queued-input path had been
        /// exercised — the very thing this suite exists to prove. The viewport
        /// is now asserted, so a run that cannot click for real FAILS and says
        /// so instead of quietly passing on a weaker route.
        private IEnumerator LeftClickSpace(LedgeMouseDemo demo, LedgePosition position)
        {
            var screenPoint = RequireScreenPoint(demo, position);
            yield return QueueClick(screenPoint, left: true);
        }

        private IEnumerator RightClickSpace(LedgeMouseDemo demo, LedgePosition position)
        {
            var screenPoint = RequireScreenPoint(demo, position);
            yield return QueueClick(screenPoint, left: false);
        }

        private IEnumerator ClickMenuRow(LedgeMouseDemo demo, int index)
        {
            AssertViewportUsable(demo);
            Assert.IsNotNull(demo.Menu, "the context menu component exists");
            Assert.IsTrue(demo.Menu.TryGetOptionScreenPoint(index, out var screenPoint),
                $"menu row {index} must have a clickable screen rect");

            yield return QueueClick(screenPoint, left: true);

            Assert.IsFalse(demo.IsMenuOpen,
                $"the queued click at {screenPoint} must land on menu row {index} and close "
                + "the menu — a miss would mean the row rect and the hit test disagree");
        }

        /// Screen point for a board space, asserted rather than probed.
        private static Vector2 RequireScreenPoint(LedgeMouseDemo demo, LedgePosition position)
        {
            AssertViewportUsable(demo);
            Assert.IsTrue(demo.TryGetScreenPointFor(position, out var screenPoint),
                $"{position} must project to a screen point for a real click");
            var cam = demo.BoardCamera;
            Assert.That(screenPoint.x, Is.InRange(0f, (float)cam.pixelWidth),
                $"the screen point for {position} must be inside the viewport");
            Assert.That(screenPoint.y, Is.InRange(0f, (float)cam.pixelHeight),
                $"the screen point for {position} must be inside the viewport");
            return screenPoint;
        }

        /// A batchmode player with no backbuffer reports a 1x1-or-smaller
        /// camera rect, which would make every coordinate land in the same
        /// place. That is a genuinely unusable run and must be reported as a
        /// failure, not worked around.
        private static void AssertViewportUsable(LedgeMouseDemo demo)
        {
            var cam = demo.BoardCamera;
            Assert.IsNotNull(cam, "the demo resolved a board camera to pick against");
            Assert.Greater(cam.pixelWidth, 1,
                "the camera needs a real viewport width for queued mouse input to mean anything");
            Assert.Greater(cam.pixelHeight, 1,
                "the camera needs a real viewport height for queued mouse input to mean anything");
            Assert.Greater(Screen.width, 1, "Screen.width must be a real resolution");
            Assert.Greater(Screen.height, 1, "Screen.height must be a real resolution");
        }

        /// A real press+release through the Input System, with a frame on each
        /// side so Update sees wasPressedThisFrame exactly once.
        private IEnumerator QueueClick(Vector2 screenPoint, bool left)
        {
            var down = new MouseState { position = screenPoint }
                .WithButton(left ? MouseButton.Left : MouseButton.Right, true);
            InputSystem.QueueStateEvent(mouse, down);
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = screenPoint });
            yield return null;
        }

        private static int IndexOfKind(LedgeContextMenu menu, LedgeActionKind kind)
        {
            for (int i = 0; i < menu.Options.Count; i++)
                if (menu.Options[i].Kind == kind) return i;
            return -1;
        }

        private static LedgeBoardMarker? FindMarker(LedgeMouseDemo demo, LedgePosition pos)
        {
            var markers = demo.Markers;
            for (int i = 0; i < markers.Count; i++)
                if (markers[i].Position == pos) return markers[i];
            return null;
        }

        private static bool TryFindEmptySpace(LedgeGameState state, out LedgePosition empty)
        {
            for (int z = 0; z < state.Zones.Count; z++)
            {
                var zone = state.Zones[z];
                for (int s = 0; s < zone.Grid.Spaces.Count; s++)
                {
                    var pos = new LedgePosition(zone.Index, s);
                    if (state.GetSpaceAt(pos).IsOccupied) continue;
                    empty = pos;
                    return true;
                }
            }
            empty = default;
            return false;
        }

        /// Whole-match fingerprint. A narrow "did the orientation change"
        /// check would let a stray Pass, an extra counter or a destroyed card
        /// slip through a "nothing mutated" assertion; this pins the turn
        /// state, every card and every space.
        private static string Fingerprint(LedgeMouseDemo demo)
        {
            var state = demo.Controller.State;
            var sb = new System.Text.StringBuilder();
            sb.Append("turn=").Append(state.TurnNumber)
              .Append(" step=").Append(state.TurnStep)
              .Append(" active=").Append(state.ActivePlayerIndex)
              .Append(" over=").Append(state.IsGameOver).Append('\n');

            var ids = new List<LedgeCardId>(state.CardStates.Keys);
            ids.Sort((a, b) => a.Value.CompareTo(b.Value));
            foreach (var id in ids)
            {
                var cs = state.CardStates[id];
                sb.Append("card ").Append(id.Value)
                  .Append(" owner=").Append(cs.OwnerIndex)
                  .Append(" pos=").Append(cs.Position.ZoneId).Append('/').Append(cs.Position.SpaceId)
                  .Append(" orient=").Append(cs.Orientation)
                  .Append(" moved=").Append(cs.HasUsedFreeMove).Append('\n');
            }

            foreach (var zone in state.Zones)
                for (int s = 0; s < zone.Grid.Spaces.Count; s++)
                {
                    var space = zone.Grid.Spaces[s];
                    sb.Append("space ").Append(zone.Index).Append('/').Append(s)
                      .Append(" dark=").Append(state.DarkCountAt(new LedgePosition(zone.Index, s)))
                      .Append(" light=").Append(state.LightCountAt(new LedgePosition(zone.Index, s)))
                      .Append(" cards=").Append(space.Cards.Count).Append('\n');
                }

            for (int p = 0; p < state.Players.Count; p++)
                sb.Append("player ").Append(p)
                  .Append(" hand=").Append(state.Players[p].Hand.Count)
                  .Append(" discard=").Append(state.Players[p].Discard.Count).Append('\n');

            return sb.ToString();
        }
    }
}
