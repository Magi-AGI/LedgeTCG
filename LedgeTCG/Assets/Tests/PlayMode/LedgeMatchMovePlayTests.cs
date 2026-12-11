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
    /// v9 (CP024) through the REAL Match scene and REAL queued Input System
    /// events. Lake, 2026-12-11: selecting a card should light up "the cards
    /// that are legitimate targets ... for its default action" AND "the
    /// adjacent spaces where it could conceivably move", and "if you were to
    /// right-click on a space, it would move to that space".
    ///
    /// The HIGHLIGHT path and the EXECUTION path are tested separately, each
    /// from a FRESH scene load, so neither leans on state the other left:
    ///
    ///   highlight  — select Ashward Sentinel: tied attack reticules on BOTH of
    ///                Bob's front-row cards and move reticules on its empty
    ///                touching hexes, drawn as distinct shapes, covering no
    ///                card face, and changing nothing;
    ///   execution  — right-click the off-column enemy: the Fight runs through
    ///                the engine; right-click an arrowed hex: the card steps
    ///                there and selection, reticules, tooltip and the vacated
    ///                hex all refresh; the free move then holds;
    ///   negatives  — non-touching, occupied, other-board and second-move
    ///                right-clicks change nothing at all.
    public class LedgeMatchMovePlayTests
    {
        private const string MatchScenePath = "Assets/_Project/Scenes/Match.unity";

        private static readonly LedgePosition Ember = LedgeFightDemo.AttackerPosition;     // (0,45) col 3
        private static readonly LedgePosition Ashward = LedgeFightDemo.OwnAllyPosition;    // (0,46) col 4
        private static readonly LedgePosition Cinder = LedgeFightDemo.SeamEnemyPosition;   // (1,45) col 3
        private static readonly LedgePosition Ashfang = LedgeFightDemo.OffSeamEnemyPosition; // (1,46) col 4

        private const int W = LedgeFightDemo.ZoneWidth;
        private static LedgePosition Alice(int col, int row) => new(0, row * W + col);
        private static LedgePosition Bob(int col, int row) => new(1, row * W + col);

        private Mouse mouse;
        private Keyboard keyboard;
        private InputSettings.BackgroundBehavior savedBackground;
        private InputSettings.EditorInputBehaviorInPlayMode savedEditor;

        [SetUp]
        public void AddDevices()
        {
            var settings = InputSystem.settings;
            savedBackground = settings.backgroundBehavior;
            savedEditor = settings.editorInputBehaviorInPlayMode;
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
            var settings = InputSystem.settings;
            settings.backgroundBehavior = savedBackground;
            settings.editorInputBehaviorInPlayMode = savedEditor;
        }

        // ================= highlight path =================

        [UnityTest]
        public IEnumerator Selecting_the_Sentinel_shows_tied_attack_and_move_reticules_at_once()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            string before = Fingerprint(demo);

            yield return Click(PointOf(demo, Ashward), MouseButton.Left);
            Assert.IsTrue(demo.HasSelection && demo.SelectedPosition == Ashward, demo.StatusLine);

            // Attack reticules: exactly the matcher's targets — both of Bob's
            // front-row cards, whatever the column. v10: equal on colour, so the
            // predicted outcome ranks them: Cinderlink first (the Sentinel
            // survives), Ashfang Brute second (both destroyed). Both stay legal.
            var targets = demo.Controller.GetFightTargets(demo.SelectedId);
            CollectionAssert.AreEquivalent(new[] { Cinder, Ashfang }, Positions(targets),
                "Ashward Sentinel (column 4) can Fight Cinderlink (column 3) AND Ashfang Brute (column 4)");
            var cue = new System.Collections.Generic.Dictionary<LedgePosition, (int place, string words)>
            {
                { Cinder, (1, "you survive, it's destroyed") },
                { Ashfang, (2, "both destroyed") },
            };
            foreach (var pos in new[] { Cinder, Ashfang })
            {
                var m = FindMarker(demo, pos);
                Assert.IsTrue(m.HasValue && m.Value.IsAttack, $"{pos} carries an attack reticule");
                Assert.IsFalse(m.Value.IsTied, $"{pos}: survival breaks the colour tie");
                Assert.AreEqual(cue[pos].place, m.Value.PreferencePlace, $"{pos} place");
                StringAssert.Contains("ATTACK", m.Value.Label);
                StringAssert.Contains(cue[pos].words, m.Value.Label, "the preferred-outcome cue");
            }

            // Move reticules: exactly LedgeMovement's steps — the empty hexes
            // touching the Sentinel on Alice's own board.
            var steps = LedgeMovement.GetSteps(demo.Controller.State, demo.SelectedId);
            var stepPositions = new List<LedgePosition>();
            foreach (var st in steps) stepPositions.Add(st.Destination);
            CollectionAssert.AreEquivalent(new[] { Alice(5, 6), Alice(4, 5), Alice(3, 5) }, stepPositions,
                "the Sentinel's empty touching hexes, and only those");
            foreach (var pos in stepPositions)
            {
                var m = FindMarker(demo, pos);
                Assert.IsTrue(m.HasValue, $"{pos} carries a move reticule");
                Assert.AreEqual(LedgeMarkerKind.Move, m.Value.Kind);
                Assert.AreEqual("MOVE HERE", m.Value.Label);
            }

            // Drawn as two different SHAPES: brackets for targets, arrows for moves.
            Assert.AreEqual(2, demo.Overlay.VisibleBracketMarkers, "two targets, two bracket reticules");
            Assert.AreEqual(3, demo.Overlay.VisibleArrowMarkers, "three move hexes, three arrows");
            Assert.AreEqual(demo.Markers.Count, demo.Overlay.VisibleMarkerCount);

            // And they hide no card art, name or stats.
            Assert.IsFalse(demo.Overlay.TryFindOcclusion(demo.Controller, out var occlusion), occlusion);

            Assert.AreEqual(before, Fingerprint(demo).Replace(SelectionPart(demo), SelectionPart(null)),
                "selecting and drawing reticules is a pure query");
        }

        [UnityTest]
        public IEnumerator Reticules_cover_no_card_for_either_card_at_overview_and_close_zoom()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            foreach (var who in new[] { Ember, Ashward })
            {
                yield return Click(PointOf(demo, who), MouseButton.Left);
                Assert.AreEqual(who, demo.SelectedPosition);
                Assert.IsFalse(demo.Overlay.TryFindOcclusion(demo.Controller, out var detail), $"{who}: {detail}");
            }

            var seam = Vector2.Lerp(ScreenOf(demo, Ember), ScreenOf(demo, Cinder), 0.5f);
            for (int i = 0; i < 8; i++) yield return Scroll(seam, +1f);
            Assert.Greater(demo.Zoom.Magnification, 4f);
            Assert.IsFalse(demo.Overlay.TryFindOcclusion(demo.Controller, out var zoomed), zoomed);
        }

        // ================= execution path: Fight =================

        [UnityTest]
        public IEnumerator Right_clicking_the_off_column_enemy_fights_it_through_the_engine()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var state = demo.Controller.State;

            yield return Click(PointOf(demo, Ashward), MouseButton.Left);
            int executed = demo.ExecutedActionCount;
            Assert.AreEqual(1, demo.OptionsFor(Cinder).Count, "one legal action: so no menu");

            yield return Click(PointOf(demo, Cinder), MouseButton.Right);

            Assert.AreEqual(executed + 1, demo.ExecutedActionCount, "executed exactly once");
            Assert.IsFalse(demo.IsMenuOpen);
            // v10: the Sentinel's Dark 2000 (2 counters) meets Cinderlink's
            // Light 2000; Cinderlink's Dark 1000 hits back for 1 counter.
            Assert.IsFalse(state.GetSpaceAt(Cinder).IsOccupied,
                "the off-column Fight landed on Cinderlink and destroyed it");
            Assert.AreEqual(0, state.DarkCountAt(Ashfang), "the other target untouched");
            var sentinel = state.GetCardState(demo.SelectedId);
            Assert.IsTrue(sentinel.Orientation.IsKneeling(), "Fight cost one Down");
            Assert.AreEqual(1, sentinel.Energy.DarkCount, "Cinderlink hit back for one counter");
            Assert.IsFalse(sentinel.HasUsedFreeMove, "Fight did not spend the free move");
            Assert.AreEqual(Ashward, sentinel.Position, "Fight moved nothing");
            StringAssert.Contains("DONE", demo.StatusLine);
        }

        // ================= execution path: Move =================

        [UnityTest]
        public IEnumerator Right_clicking_an_arrowed_hex_moves_the_card_and_refreshes_everything()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var state = demo.Controller.State;
            var dest = Alice(3, 5);   // touching Ember, one row back

            yield return Click(PointOf(demo, Ember), MouseButton.Left);
            var emberId = demo.SelectedId;
            Assert.AreEqual(LedgeMarkerKind.Move, FindMarker(demo, dest)?.Kind);
            int executed = demo.ExecutedActionCount;

            yield return Click(PointOf(demo, dest), MouseButton.Right);

            // Through the engine, exactly once.
            Assert.AreEqual(executed + 1, demo.ExecutedActionCount);
            Assert.IsFalse(demo.IsMenuOpen);
            var ember = state.GetCardState(emberId);
            Assert.AreEqual(dest, ember.Position, "the card stands on the clicked hex");
            Assert.IsTrue(ember.HasUsedFreeMove, "the step spent the free move");
            Assert.IsTrue(ember.Orientation.IsStandingUp(), "a step is not a Down");

            // Board occupancy and the vacated hex.
            Assert.IsTrue(state.GetSpaceAt(Ember).Cards.IsEmpty, "the old hex is empty");
            Assert.IsFalse(FindMarker(demo, Ember).HasValue, "no reticule is left on the vacated hex");

            // Selection follows the card; reticules are recomputed from its new hex.
            Assert.IsTrue(demo.HasSelection);
            Assert.AreEqual(emberId, demo.SelectedId);
            Assert.AreEqual(dest, demo.SelectedPosition);
            Assert.AreEqual(LedgeMarkerKind.Source, FindMarker(demo, dest)?.Kind,
                "the free move is spent, so no posture change is offered either");
            foreach (var m in demo.Markers)
            {
                Assert.AreNotEqual(LedgeMarkerKind.Move, m.Kind, "no more moves this turn");
                Assert.IsFalse(m.IsAttack, "off the front row, nothing across the seam is in reach");
            }
            Assert.AreEqual(0, demo.Overlay.VisibleArrowMarkers);
            Assert.AreEqual(0, demo.Overlay.VisibleBracketMarkers);

            // The card's VIEW goes there too (after its short move tween —
            // waited for in real time, since batchmode frames are very short).
            Assert.IsTrue(demo.Controller.TryGetCardView(emberId, out var view));
            Assert.IsTrue(demo.Controller.TryGetSpaceWorldPosition(dest, out var destWorld));
            float start = Time.realtimeSinceStartup;
            float distance = float.MaxValue;
            while (Time.realtimeSinceStartup - start < 3f)
            {
                distance = Vector2.Distance(new Vector2(view.transform.position.x, view.transform.position.z),
                    new Vector2(destWorld.x, destWorld.z));
                if (distance < 0.01f) break;
                yield return null;
            }
            Assert.Less(distance, 0.01f, "the card is drawn on its new hex");

            // The tooltip on the moved card tells the truth about the spent move.
            yield return Hover(PointOf(demo, dest));
            Assert.AreEqual(LedgeReasonKind.OwnSpaceNoActions, demo.HoverReason.Kind, demo.HoverReason.Text);
            StringAssert.Contains("already used its 1 free move", demo.HoverReason.Text);
        }

        // ================= negatives =================

        [UnityTest]
        public IEnumerator Illegal_move_targets_change_nothing_at_all()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var state = demo.Controller.State;
            yield return Click(PointOf(demo, Ember), MouseButton.Left);

            var cases = new (LedgePosition pos, string why, LedgeReasonKind kind)[]
            {
                (Alice(0, 6), "not one step away", LedgeReasonKind.MoveNotTouching),
                (Ashward, "occupied by our own card (no stacking)", LedgeReasonKind.AlliedSpace),
                (Bob(2, 6), "on the enemy's board", LedgeReasonKind.MoveOffBoard),
            };
            foreach (var (pos, why, kind) in cases)
            {
                string before = Fingerprint(demo);
                int executed = demo.ExecutedActionCount;
                Assert.AreEqual(0, demo.OptionsFor(pos).Count, $"{why}: no legal action");
                yield return Click(PointOf(demo, pos), MouseButton.Right);
                Assert.AreEqual(executed, demo.ExecutedActionCount, $"{why}: nothing executed");
                Assert.AreEqual(before, Fingerprint(demo), $"{why}: nothing changed");
                Assert.AreEqual(kind, demo.LastRefusal.Kind, $"{why}: {demo.LastRefusal.Text}");
                StringAssert.Contains("No legal action", demo.StatusLine);
            }
        }

        [UnityTest]
        public IEnumerator After_one_step_a_second_move_and_a_posture_change_are_refused()
        {
            yield return LoadMatchScene();
            var demo = FindMouseDemo();
            var state = demo.Controller.State;
            yield return Click(PointOf(demo, Ember), MouseButton.Left);
            var emberId = demo.SelectedId;

            yield return Click(PointOf(demo, Alice(2, 6)), MouseButton.Right);   // sideways, still front row
            Assert.AreEqual(Alice(2, 6), state.GetCardState(emberId).Position);

            // A second step: Alice(2,5) touches the new hex and is empty.
            string before = Fingerprint(demo);
            int executed = demo.ExecutedActionCount;
            Assert.AreEqual(0, demo.OptionsFor(Alice(2, 5)).Count);
            yield return Click(PointOf(demo, Alice(2, 5)), MouseButton.Right);
            Assert.AreEqual(executed, demo.ExecutedActionCount, "second move: nothing executed");
            Assert.AreEqual(before, Fingerprint(demo), "second move: nothing changed");
            Assert.AreEqual(LedgeReasonKind.MoveAlreadyUsed, demo.LastRefusal.Kind, demo.LastRefusal.Text);

            // The posture ladder shares the same single free move.
            Assert.AreEqual(0, demo.OptionsFor(Alice(2, 6)).Count, "no stand/kneel after a step");
            yield return Click(PointOf(demo, Alice(2, 6)), MouseButton.Right);
            Assert.AreEqual(before, Fingerprint(demo), "posture change after a step: nothing changed");

            // But Fight is not the free move: from the front row it still works,
            // and it still costs a Down.
            Assert.AreEqual(1, demo.OptionsFor(Cinder).Count, "the stepped card can still Fight");
            yield return Click(PointOf(demo, Cinder), MouseButton.Right);
            Assert.AreEqual(executed + 1, demo.ExecutedActionCount);
            Assert.IsTrue(state.GetCardState(emberId).Orientation.IsKneeling(), "the Fight paid its Down");
            Assert.IsFalse(state.GetSpaceAt(Cinder).IsOccupied, "v10: Ember's 2 counters destroyed Cinderlink");
            Assert.AreEqual(1, state.GetCardState(emberId).Energy.DarkCount,
                "and the counter it took back travels with Ember on its stepped hex");
        }

        // ================= helpers =================

        private static IEnumerator LoadMatchScene()
        {
#if UNITY_EDITOR
            EditorSceneManager.LoadSceneInPlayMode(MatchScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            yield return null;
            yield return null;
            yield return null;
            Assert.AreEqual("Match", SceneManager.GetActiveScene().name);
#else
            Assert.Ignore("Runs from the Editor's PlayMode runner.");
            yield break;
#endif
        }

        private static LedgeMouseDemo FindMouseDemo()
        {
            var demo = Object.FindAnyObjectByType<LedgeMouseDemo>();
            Assert.IsNotNull(demo);
            Assert.IsNotNull(demo.Controller.State);
            Assert.IsNotNull(demo.Overlay, "the overlay draws the reticules");
            Assert.Greater(demo.BoardCamera.pixelWidth, 1);
            return demo;
        }

        private static List<LedgePosition> Positions(IReadOnlyList<LedgeFightCandidate> candidates)
        {
            var list = new List<LedgePosition>();
            foreach (var c in candidates) list.Add(c.Position);
            return list;
        }

        private static LedgeBoardMarker? FindMarker(LedgeMouseDemo demo, LedgePosition pos)
        {
            foreach (var m in demo.Markers)
                if (m.Position == pos) return m;
            return null;
        }

        private static Vector2 ScreenOf(LedgeMouseDemo demo, LedgePosition pos)
        {
            Assert.IsTrue(demo.Controller.TryGetSpaceWorldPosition(pos, out var w), $"{pos} has a world position");
            var sp = demo.BoardCamera.WorldToScreenPoint(w);
            return new Vector2(sp.x, sp.y);
        }

        private static Vector2 PointOf(LedgeMouseDemo demo, LedgePosition pos)
        {
            var p = ScreenOf(demo, pos);
            Assert.IsTrue(p.x > 1f && p.y > 1f && p.x < Screen.width - 1f && p.y < Screen.height - 1f
                          && !demo.IsPointerOverHud(p), $"{pos} must be in the board region ({p})");
            Assert.IsTrue(LedgeBoardPicker.TryPick(demo.Controller, demo.BoardCamera, p, out var picked)
                          && picked == pos, $"{p} must pick {pos}");
            return p;
        }

        /// Turn, every card (position, posture, spent move) and every space's
        /// counters — so "nothing changed" means nothing.
        private static string Fingerprint(LedgeMouseDemo demo)
        {
            var state = demo.Controller.State;
            var sb = new System.Text.StringBuilder();
            sb.Append(state.TurnNumber).Append('|').Append(state.TurnStep).Append('|')
              .Append(state.ActivePlayerIndex).Append('\n');
            var ids = new List<LedgeCardId>(state.CardStates.Keys);
            ids.Sort((a, b) => a.Value.CompareTo(b.Value));
            foreach (var id in ids)
            {
                var cs = state.CardStates[id];
                sb.Append(id.Value).Append('@').Append(cs.Position.ZoneId).Append('/').Append(cs.Position.SpaceId)
                  .Append(' ').Append(cs.Orientation).Append(' ').Append(cs.HasUsedFreeMove).Append('\n');
            }
            foreach (var zone in state.Zones)
                foreach (var sp in zone.Grid.Spaces)
                    sb.Append(sp.Cards.Count).Append(':').Append(state.DarkCountAt(new LedgePosition(zone.Index, sp.Id))).Append(',')
                      .Append(state.LightCountAt(new LedgePosition(zone.Index, sp.Id))).Append(';');
            sb.Append('\n').Append(SelectionPart(demo));
            return sb.ToString();
        }

        private static string SelectionPart(LedgeMouseDemo demo) =>
            demo == null || !demo.HasSelection
                ? "sel=none"
                : $"sel={demo.SelectedId.Value}@{demo.SelectedPosition.ZoneId}/{demo.SelectedPosition.SpaceId}";

        private IEnumerator Hover(Vector2 p)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
            yield return null;
            yield return null;
        }

        private IEnumerator Click(Vector2 p, MouseButton button)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p }.WithButton(button, true));
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
            yield return null;
        }

        private IEnumerator Scroll(Vector2 p, float notches)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p, scroll = new Vector2(0f, notches) });
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = p });
            yield return null;
        }
    }
}
