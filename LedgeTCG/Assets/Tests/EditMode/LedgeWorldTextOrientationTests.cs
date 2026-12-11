using Magi.LedgeTCG;
using Magi.LedgeTCG.Demo;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// Guards for the two v4 defects Lake reported from the v3 playtest:
    /// mirrored world text, and a board that was not the canonical size.
    ///
    /// These are the tests that WOULD HAVE CAUGHT the mirror. v3 shipped with
    /// every world-space label rotated FromToRotation(forward, up), which
    /// aims the glyph front face at the table so an overhead camera reads
    /// mirrored backfaces. Nothing asserted the readability relationship
    /// between a label's basis and the camera's, so the suite stayed green
    /// while every card name read right-to-left on screen.
    public sealed class LedgeWorldTextOrientationTests
    {
        /// The Match scene camera basis: pitch 65° about X, no Y/Z.
        private static (Vector3 forward, Vector3 up) MatchCameraBasis()
        {
            var rot = Quaternion.Euler(65f, 0f, 0f);
            return (rot * Vector3.forward, rot * Vector3.up);
        }

        [Test]
        public void Flat_IsEuler90AboutX_NotMinus90()
        {
            var euler = LedgeWorldTextOrientation.Flat.eulerAngles;
            Assert.AreEqual(0f, Mathf.DeltaAngle(euler.x, 90f), 0.01f,
                "Flat must be Euler(+90,0,0). Euler(-90,0,0) is the v3 bug: it "
                + "points the text's readable face down at the table.");
            Assert.AreEqual(0f, Mathf.DeltaAngle(euler.y, 0f), 0.01f);
            Assert.AreEqual(0f, Mathf.DeltaAngle(euler.z, 0f), 0.01f);
        }

        [Test]
        public void Flat_MapsLocalForwardToWorldDown_AndLocalUpToWorldForward()
        {
            var q = LedgeWorldTextOrientation.Flat;
            Assert.Less(Vector3.Distance(q * Vector3.forward, Vector3.down), 0.001f,
                "Local +Z (the front-face normal) must point DOWN, i.e. up at an "
                + "overhead camera looking down.");
            Assert.Less(Vector3.Distance(q * Vector3.up, Vector3.forward), 0.001f,
                "Local +Y must map to world +Z so the camera reads it as screen-up.");
        }

        [Test]
        public void Flat_ReadsCorrectlyFromMatchSceneCamera()
        {
            var (camF, camU) = MatchCameraBasis();
            var q = LedgeWorldTextOrientation.Flat;
            Assert.IsTrue(
                LedgeWorldTextOrientation.ReadsCorrectlyFrom(
                    q * Vector3.forward, q * Vector3.up, camF, camU),
                "Flat text must read left-to-right and upright from the overhead camera.");
        }

        /// The exact v3 rotation, asserted to FAIL. Without this the fix could
        /// silently regress to the mirrored form and the suite would not care.
        [Test]
        public void LegacyForwardToUpRotation_IsDetectedAsMirrored()
        {
            var (camF, camU) = MatchCameraBasis();
            var legacy = Quaternion.FromToRotation(Vector3.forward, Vector3.up);
            Assert.IsFalse(
                LedgeWorldTextOrientation.ReadsCorrectlyFrom(
                    legacy * Vector3.forward, legacy * Vector3.up, camF, camU),
                "FromToRotation(forward, up) is the mirrored v3 rotation and must "
                + "be rejected by the readability predicate.");
        }

        [Test]
        public void MirroredAndCorrectRotations_DisagreeOnBothAxes()
        {
            var (camF, camU) = MatchCameraBasis();
            var good = LedgeWorldTextOrientation.Flat;
            var bad = Quaternion.FromToRotation(Vector3.forward, Vector3.up);

            Assert.Greater(Vector3.Dot(good * Vector3.forward, camF), 0f);
            Assert.Greater(Vector3.Dot(good * Vector3.up, camU), 0f);
            // The v3 failure signature: both dots negative (-0.866 each at 60°
            // pitch), which is readable-but-reflected rather than invisible.
            Assert.Less(Vector3.Dot(bad * Vector3.forward, camF), 0f);
            Assert.Less(Vector3.Dot(bad * Vector3.up, camU), 0f);
        }

        /// Unity's Quad primitive faces local -Z, so the card FACE needs the
        /// same rotation as the text. v3 had Face/Back swapped, which showed
        /// the player the back tone.
        [Test]
        public void CardFaceQuad_NormalPointsAtOverheadCamera()
        {
            var (camF, _) = MatchCameraBasis();
            var faceNormal = LedgeWorldTextOrientation.Flat * Vector3.back;
            Assert.Less(Vector3.Dot(faceNormal, camF), 0f,
                "The face quad's normal must oppose the camera's forward vector, "
                + "i.e. face the viewer.");
        }

        /// THE GUARD THAT WAS MISSING. Every other test above pins the
        /// LedgeWorldTextOrientation TYPE; none pinned the CALL SITE that
        /// actually renders a card name. LedgeCardView.Build kept the legacy
        /// FromToRotation(forward, up) on its "NameLabel" child long after the
        /// Face quad, LedgeEnergyView, LedgeCardFaceRenderer and
        /// LedgeMouseOverlay had all been migrated, so "Ember Recruit"
        /// rendered as "Ewpeɹ Recɹnif" while the whole suite stayed green.
        ///
        /// This asserts readability on the REAL instantiated NameLabel
        /// transform, from the real Match-scene camera basis, so the mirror
        /// cannot come back through that call site.
        [Test]
        public void CardNameLabel_ReadsCorrectly_FromMatchSceneCamera()
        {
            var (camF, camU) = MatchCameraBasis();
            var host = new GameObject("CardNameLabelGuard");
            // LedgeCardView.Build calls Object.Destroy on the primitives'
            // colliders, which Unity refuses outside play mode and reports as
            // an error log. That is a harmless artefact of exercising runtime
            // construction from an EditMode test and must not be read as a
            // test failure; the orientation assertions below are unaffected.
            bool priorIgnore = LogAssert.ignoreFailingMessages;
            try
            {
                LogAssert.ignoreFailingMessages = true;
                var view = host.AddComponent<LedgeCardView>();
                // data == null is the documented placeholder path: Build
                // null-checks `data` at every use and falls back to
                // "Card {id.Value}", so it reaches the NameLabel branch
                // without needing a LedgeCard asset.
                view.Build(new LedgeCardId(1), null);

                var label = host.transform.Find("NameLabel");
                Assert.IsNotNull(label,
                    "Build must create the NameLabel child for a card with no baked HTML.");

                Assert.IsTrue(
                    LedgeWorldTextOrientation.ReadsCorrectlyFrom(
                        label.forward, label.up, camF, camU),
                    "The instantiated card NameLabel must read left-to-right and "
                    + "upright from the Match-scene camera. A failure here means the "
                    + "legacy mirrored rotation is back on the label call site, which "
                    + "is the v3/v4 'read backwards from right to left' defect.");

                // Pin the exact failure signature too, so a regression reports
                // WHY rather than just false: the legacy rotation drives both
                // agreement dots negative.
                Assert.Greater(Vector3.Dot(label.forward, camF), 0f,
                    "The label's front face must point at the camera, not the table.");
                Assert.Greater(Vector3.Dot(label.up, camU), 0f,
                    "The label's up axis must agree with screen-up.");

                // And it must be the centralised rotation, not a hand-rolled
                // equivalent that could drift again.
                Assert.Less(
                    Quaternion.Angle(label.localRotation, LedgeWorldTextOrientation.Flat), 0.01f,
                    "The NameLabel must use LedgeWorldTextOrientation.Flat. Do not "
                    + "re-inline a rotation at this call site.");
            }
            finally
            {
                LogAssert.ignoreFailingMessages = priorIgnore;
                Object.DestroyImmediate(host);
            }
        }
    }

    /// Board dimensions, pinned by tooling rather than asserted from memory.
    public sealed class LedgeBoardDimensionTests
    {
        [Test]
        public void DemoZone_Is7x7_49SpacesPerZone()
        {
            Assert.AreEqual(7, LedgeFightDemo.ZoneWidth);
            Assert.AreEqual(7, LedgeFightDemo.ZoneHeight);
            var grid = new LedgeHexGrid(LedgeFightDemo.ZoneWidth, LedgeFightDemo.ZoneHeight);
            Assert.AreEqual(49, grid.SpaceCount, "7x7 must be 49 spaces per zone.");
        }

        [Test]
        public void BothZones_Total98RealSpaces()
        {
            var state = new LedgeGameState();
            state.AddPlayer(new LedgePlayer(0, "Alice"));
            state.AddPlayer(new LedgePlayer(1, "Bob"));
            state.AddZone(new LedgeZone(0, 0, LedgeFightDemo.ZoneWidth, LedgeFightDemo.ZoneHeight));
            state.AddZone(new LedgeZone(1, 1, LedgeFightDemo.ZoneWidth, LedgeFightDemo.ZoneHeight));

            int total = 0;
            foreach (var zone in state.Zones)
            {
                Assert.AreEqual(49, zone.Grid.SpaceCount);
                // Every space must be a REAL addressable space, not decoration.
                for (int id = 0; id < zone.Grid.SpaceCount; id++)
                    Assert.IsNotNull(zone.Grid.GetSpace(id));
                total += zone.Grid.SpaceCount;
            }
            Assert.AreEqual(98, total, "Two 7x7 zones must expose 98 real spaces.");
        }

        /// The demo seats are only meaningful if they are genuinely on the
        /// seam row and genuinely adjacent — the old hardcoded ids were not,
        /// once the zone grew.
        [Test]
        public void DemoPositions_AreOnFrontRow_AndMutuallyAdjacent()
        {
            var state = new LedgeGameState();
            state.AddPlayer(new LedgePlayer(0, "Alice"));
            state.AddPlayer(new LedgePlayer(1, "Bob"));
            state.AddZone(new LedgeZone(0, 0, LedgeFightDemo.ZoneWidth, LedgeFightDemo.ZoneHeight));
            state.AddZone(new LedgeZone(1, 1, LedgeFightDemo.ZoneWidth, LedgeFightDemo.ZoneHeight));

            int frontRow = LedgeFightDemo.ZoneHeight - 1;
            var attacker = LedgeFightDemo.AttackerPosition;
            var ownAlly = LedgeFightDemo.OwnAllyPosition;
            var seamEnemy = LedgeFightDemo.SeamEnemyPosition;
            var offSeamEnemy = LedgeFightDemo.OffSeamEnemyPosition;

            Assert.AreEqual(frontRow, state.GetSpaceAt(attacker).Row,
                "The attacker must sit on the seam row (Grid.Height - 1).");
            Assert.AreEqual(frontRow, state.GetSpaceAt(ownAlly).Row);
            Assert.AreEqual(frontRow, state.GetSpaceAt(seamEnemy).Row);
            Assert.AreEqual(frontRow, state.GetSpaceAt(offSeamEnemy).Row);

            Assert.IsTrue(state.AreAdjacent(attacker, ownAlly),
                "Our own adjacent card must be a real local neighbour.");
            Assert.IsTrue(state.AreAdjacent(attacker, seamEnemy),
                "The seam enemy must be reachable over the front-row join.");

            // BOARD GEOMETRY, PINNED. The cross-zone ADJACENCY join is
            // strictly same-column front-row-to-front-row, and stays so —
            // asserted FALSE on purpose, because an engine change that
            // silently widened board adjacency would otherwise ship unnoticed.
            //
            // v9 (CP024): that geometry no longer limits TARGETING. Lake
            // dropped the same-column rule for Fights, so the off-seam enemy is
            // in Fight reach (LedgeFightReach) while still NOT adjacent — two
            // separate predicates, deliberately not conflated.
            Assert.IsFalse(state.AreAdjacent(attacker, offSeamEnemy),
                "The off-seam enemy must NOT be adjacent: board adjacency across the seam "
                + "is same-column only (geometry, not targeting).");
            Assert.IsTrue(LedgeFightReach.IsInReach(state, attacker, offSeamEnemy),
                "...yet it IS in Fight reach since v9: the column does not limit targeting.");

            Assert.AreEqual(0, attacker.ZoneId);
            Assert.AreEqual(0, ownAlly.ZoneId,
                "Our own card stands in OUR zone.");
            Assert.AreEqual(1, seamEnemy.ZoneId,
                "The seam target must be in the OPPOSING zone.");
            Assert.AreEqual(1, offSeamEnemy.ZoneId,
                "The off-seam enemy is in the opposing zone too.");
        }

        /// The computed core space must still reproduce the old hardcoded 4 on
        /// a 3x3 grid, so replacing the constant changed no existing behaviour.
        [Test]
        public void ComputedCoreSpace_MatchesLegacyValueOn3x3_AndCentreOn7x7()
        {
            var small = new LedgeHexGrid(3, 3);
            Assert.AreEqual(4, small.SpaceId(small.Width / 2, small.Height / 2),
                "On a 3x3 zone the computed centre must equal the old constant 4.");

            var big = new LedgeHexGrid(7, 7);
            Assert.AreEqual(24, big.SpaceId(big.Width / 2, big.Height / 2));
            var centre = big.GetSpace(24);
            Assert.AreEqual(3, centre.Column);
            Assert.AreEqual(3, centre.Row);
        }

        /// Card footprint must fit the hex pitch. The v3 card was 1.0 tall in
        /// a 0.9 row pitch, so cards overlapped the row behind them.
        [Test]
        public void CardFootprint_FitsHexPitch()
        {
            const float hexSize = 0.6f;
            float columnPitch = Mathf.Sqrt(3f) * hexSize;
            float rowPitch = 1.5f * hexSize;

            Assert.Less(LedgeCardView.WidthUnits, columnPitch,
                "Card width must fit the column pitch.");
            Assert.Less(LedgeCardView.HeightUnits, rowPitch,
                "Card height must fit the row pitch — 1.0 in a 0.9 pitch was the "
                + "v3 overlap bug.");
        }
    }
}
