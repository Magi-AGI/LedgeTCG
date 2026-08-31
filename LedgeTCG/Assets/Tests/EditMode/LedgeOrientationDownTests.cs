using System;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// CP003 Lake decision #2 — the Down ladder and its vocabulary.
    ///
    ///   face-up upright      = standing up
    ///   face-up sideways     = kneeling / step-down (90 degrees)
    ///   face-up upside-down  = confused
    ///   face-down            = unconscious / sleeping
    ///
    /// Down walks that ladder one rung at a time and bottoms out at
    /// unconscious. It is an ORIENTATION change only: "Out" is a
    /// different action entirely (2D movement backward toward the back
    /// lines) and must never be conflated with Down. The position-
    /// invariance test below is the guard for that.
    ///
    /// Distinct from RotateClockwise, which cycles all four rotations
    /// forever and never flips the card. Down is a one-way ladder.
    public class LedgeOrientationDownTests
    {
        [Test]
        public void Standing_downs_to_kneeling()
        {
            Assert.AreEqual(
                LedgeOrientation.FaceUpSideRight,
                LedgeOrientation.FaceUpUpright.Down());
        }

        [Test]
        public void Kneeling_downs_to_confused()
        {
            Assert.AreEqual(
                LedgeOrientation.FaceUpUpsideDown,
                LedgeOrientation.FaceUpSideRight.Down());
        }

        [Test]
        public void Mirrored_kneeling_also_downs_to_confused()
        {
            // FaceUpSideLeft is the other 90-degree state. Lake's
            // vocabulary treats "sideways" as one rung regardless of
            // which way the card was turned, so both sideways values
            // step to confused rather than one of them stepping back up.
            Assert.AreEqual(
                LedgeOrientation.FaceUpUpsideDown,
                LedgeOrientation.FaceUpSideLeft.Down());
        }

        [Test]
        public void Confused_downs_to_unconscious()
        {
            Assert.AreEqual(
                LedgeOrientation.FaceDownUpright,
                LedgeOrientation.FaceUpUpsideDown.Down());
        }

        [Test]
        public void Full_ladder_from_standing_reaches_unconscious_in_three_steps()
        {
            var o = LedgeOrientation.FaceUpUpright;
            o = o.Down();
            o = o.Down();
            o = o.Down();
            Assert.AreEqual(LedgeOrientation.FaceDownUpright, o);
            Assert.IsTrue(o.IsFaceDown());
        }

        [Test]
        public void Face_up_states_can_down()
        {
            Assert.IsTrue(LedgeOrientation.FaceUpUpright.CanDown());
            Assert.IsTrue(LedgeOrientation.FaceUpSideRight.CanDown());
            Assert.IsTrue(LedgeOrientation.FaceUpSideLeft.CanDown());
            Assert.IsTrue(LedgeOrientation.FaceUpUpsideDown.CanDown());
        }

        [Test]
        public void Unconscious_is_terminal_and_cannot_down_further()
        {
            foreach (LedgeOrientation o in Enum.GetValues(typeof(LedgeOrientation)))
            {
                if (!o.IsFaceDown()) continue;
                Assert.IsFalse(o.CanDown(), $"{o} is already unconscious");
                Assert.Throws<InvalidOperationException>(() => o.Down());
            }
        }

        [Test]
        public void Down_is_never_a_no_op_when_it_is_legal()
        {
            foreach (LedgeOrientation o in Enum.GetValues(typeof(LedgeOrientation)))
            {
                if (!o.CanDown()) continue;
                Assert.AreNotEqual(o, o.Down(), $"{o}.Down() must change state");
            }
        }

        [Test]
        public void Vocabulary_predicates_partition_the_enum()
        {
            Assert.IsTrue(LedgeOrientation.FaceUpUpright.IsStandingUp());
            Assert.IsTrue(LedgeOrientation.FaceUpSideRight.IsKneeling());
            Assert.IsTrue(LedgeOrientation.FaceUpSideLeft.IsKneeling());
            Assert.IsTrue(LedgeOrientation.FaceUpUpsideDown.IsConfused());
            Assert.IsTrue(LedgeOrientation.FaceDownUpright.IsUnconscious());
            Assert.IsTrue(LedgeOrientation.FaceDownSideLeft.IsUnconscious());

            // Exactly one predicate is true for every value.
            foreach (LedgeOrientation o in Enum.GetValues(typeof(LedgeOrientation)))
            {
                int hits = 0;
                if (o.IsStandingUp()) hits++;
                if (o.IsKneeling()) hits++;
                if (o.IsConfused()) hits++;
                if (o.IsUnconscious()) hits++;
                Assert.AreEqual(1, hits, $"{o} must match exactly one vocabulary predicate");
            }
        }

        // ---- CP004 decision #4: ratified linear ladder ----

        [Test]
        public void Down_never_produces_a_face_down_rotation_variant()
        {
            // "There are no side-down or upside-down states for face-down
            // cards conceptually." The enum still carries those values for
            // the rig/UI, but Down must never route into them.
            foreach (LedgeOrientation o in Enum.GetValues(typeof(LedgeOrientation)))
            {
                if (!o.CanDown()) continue;
                var next = o.Down();
                if (!next.IsFaceDown()) continue;
                Assert.AreEqual(
                    LedgeOrientation.FaceDownUpright, next,
                    $"{o}.Down() reached a face-down rotation variant");
            }
        }

        [Test]
        public void FaceDownUpright_is_the_only_face_down_state_the_ladder_can_reach()
        {
            var reachable = new System.Collections.Generic.HashSet<LedgeOrientation>();
            foreach (LedgeOrientation o in Enum.GetValues(typeof(LedgeOrientation)))
                if (o.CanDown()) reachable.Add(o.Down());

            foreach (var r in reachable)
                if (r.IsFaceDown())
                    Assert.AreEqual(LedgeOrientation.FaceDownUpright, r);
        }

        [Test]
        public void Ladder_is_linear_with_no_skips_from_standing()
        {
            // Exactly the ratified sequence, one rung at a time:
            // standing → kneeling → upside-down → face-down.
            var o = LedgeOrientation.FaceUpUpright;
            Assert.IsTrue(o.IsStandingUp());

            o = o.Down();
            Assert.IsTrue(o.IsKneeling(), "rung 2 is kneeling, not upside-down");

            o = o.Down();
            Assert.IsTrue(o.IsConfused(), "rung 3 is upside-down");

            o = o.Down();
            Assert.IsTrue(o.IsUnconscious(), "rung 4 is face-down");
            Assert.IsFalse(o.CanDown(), "the ladder ends here");
        }

        // ---- CP007: Up, the inverse rung ----
        //
        // Lake's CP007 rule makes Down renewable: a card that pays Down to
        // Fight can spend a free Execution movement to come back up, rather
        // than ratcheting toward confused over successive turns.
        //
        // Up deliberately stops at the face-up/face-down boundary. Turning a
        // card face-up is Reveal — a Mental MAJOR state change, which CP003
        // decision #1 says requires declared intent. A free movement action
        // must not perform one. See the checkpoint for the full rationale.

        [Test]
        public void Kneeling_ups_to_standing()
        {
            Assert.AreEqual(
                LedgeOrientation.FaceUpUpright,
                LedgeOrientation.FaceUpSideRight.Up());
        }

        [Test]
        public void Mirrored_kneeling_also_ups_to_standing()
        {
            Assert.AreEqual(
                LedgeOrientation.FaceUpUpright,
                LedgeOrientation.FaceUpSideLeft.Up());
        }

        [Test]
        public void Confused_ups_to_kneeling()
        {
            // Lands on the canonical kneel — the same rung Down produces from
            // standing — so the ladder has one shape, not two.
            Assert.AreEqual(
                LedgeOrientation.FaceUpSideRight,
                LedgeOrientation.FaceUpUpsideDown.Up());
        }

        [Test]
        public void Standing_is_the_top_of_the_ladder()
        {
            Assert.IsFalse(LedgeOrientation.FaceUpUpright.CanUp());
            Assert.Throws<InvalidOperationException>(
                () => LedgeOrientation.FaceUpUpright.Up());
        }

        [Test]
        public void Unconscious_cannot_Up_because_that_would_be_a_Reveal()
        {
            foreach (LedgeOrientation o in Enum.GetValues(typeof(LedgeOrientation)))
            {
                if (!o.IsFaceDown()) continue;
                Assert.IsFalse(o.CanUp(), $"{o} would need Reveal, not a free move");
                Assert.Throws<InvalidOperationException>(() => o.Up());
            }
        }

        [Test]
        public void Up_never_produces_a_face_down_state()
        {
            foreach (LedgeOrientation o in Enum.GetValues(typeof(LedgeOrientation)))
            {
                if (!o.CanUp()) continue;
                Assert.IsFalse(o.Up().IsFaceDown(), $"{o}.Up() flipped the card");
            }
        }

        [Test]
        public void Down_then_Up_round_trips_on_the_canonical_rungs()
        {
            foreach (var o in new[]
                     {
                         LedgeOrientation.FaceUpUpright,
                         LedgeOrientation.FaceUpSideRight,
                     })
            {
                Assert.AreEqual(o, o.Down().Up(), $"{o} did not round-trip");
            }
        }

        [Test]
        public void Down_then_Up_normalises_mirrored_kneeling_to_the_canonical_rung()
        {
            // Not a defect: both sideways states are one rung, and Up returns
            // the canonical one. Pinned so the asymmetry is deliberate and
            // visible rather than discovered later.
            Assert.AreEqual(
                LedgeOrientation.FaceUpSideRight,
                LedgeOrientation.FaceUpSideLeft.Down().Up());
        }

        [Test]
        public void Up_on_a_card_state_changes_orientation_but_never_position()
        {
            var pos = new LedgePosition(0, 4);
            var cs = new LedgeCardState(
                new LedgeCardId(1), 0, LedgeOrientation.FaceUpSideRight, pos, stackIndex: 0);

            cs.Up();

            Assert.AreEqual(LedgeOrientation.FaceUpUpright, cs.Orientation);
            Assert.AreEqual(pos, cs.Position, "Up must not move the card");
            Assert.AreEqual(0, cs.StackIndex);
        }

        [Test]
        public void Down_on_a_card_state_changes_orientation_but_never_position()
        {
            // The Out/Down guard. Down is orientation-only; Out is the
            // action that moves a card backward on the 2D plane.
            var pos = new LedgePosition(0, 4);
            var cs = new LedgeCardState(
                new LedgeCardId(1), 0, LedgeOrientation.FaceUpUpright, pos, stackIndex: 0);

            cs.Down();

            Assert.AreEqual(LedgeOrientation.FaceUpSideRight, cs.Orientation);
            Assert.AreEqual(pos, cs.Position, "Down must not move the card");
            Assert.AreEqual(0, cs.StackIndex);
        }
    }
}
