using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// v8 board facing (ask B): the far zone is DRAWN with its front row on
    /// its near edge so the two front rows meet at the seam. These pin that
    /// it is a pure presentation mapping — ids, columns and the neighbour
    /// structure the rules compute all survive it unchanged.
    public sealed class LedgeSeamLayoutTests
    {
        private const float HexSize = 0.6f;

        private static LedgeZoneView BuildView(int width, int height, bool flipped, out GameObject go)
        {
            go = new GameObject("SeamLayoutGuard");
            var view = go.AddComponent<LedgeZoneView>();
            view.HexSize = HexSize;
            view.FrontRowAtNearEdge = flipped;
            view.Initialize(new LedgeZone(1, ownerIndex: 1, width: width, height: height));
            return view;
        }

        [Test]
        public void NearZone_DrawsExactlyTheLegacyLayout()
        {
            var view = BuildView(7, 7, flipped: false, out var go);
            try
            {
                foreach (var space in view.Zone.Grid.Spaces)
                    Assert.AreEqual(LedgeHexLayout.GetHexCenter(space.Column, space.Row, HexSize),
                        view.PlaneCenterOf(space.Column, space.Row),
                        "an unflipped zone is drawn exactly as before v8");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void FarZone_DrawsItsFrontRowAtTheNearEdge_ColumnsAndIdsUnchanged()
        {
            var view = BuildView(7, 7, flipped: true, out var go);
            try
            {
                int h = view.Zone.Grid.Height;
                foreach (var space in view.Zone.Grid.Spaces)
                {
                    var legacy = LedgeHexLayout.GetHexCenter(space.Column, space.Row, HexSize);
                    var drawn = view.PlaneCenterOf(space.Column, space.Row);
                    Assert.AreEqual(legacy.x, drawn.x, 1e-5f,
                        $"space {space.Id}: columns are never mirrored, so x is unchanged");
                    Assert.AreEqual((h - 1 - space.Row) * 1.5f * HexSize, drawn.y, 1e-5f,
                        $"space {space.Id}: row {space.Row} is drawn {h - 1 - space.Row} rows from the near edge");

                    // The view's own placement and its hex outline agree.
                    var local = view.LocalPositionFor(new LedgePosition(1, space.Id), 0, 0.03f);
                    Assert.AreEqual(drawn.x, local.x, 1e-5f);
                    Assert.AreEqual(drawn.y, local.z, 1e-5f);
                    var hex = view.transform.Find($"Hex_{space.Id}");
                    Assert.IsNotNull(hex);
                    Assert.AreEqual(drawn.x, hex.localPosition.x, 1e-5f);
                    Assert.AreEqual(drawn.y, hex.localPosition.z, 1e-5f);
                }

                // The front row (the row the rules join across zones) is the
                // near edge; the back row is the far edge.
                var front = view.PlaneCenterOf(3, h - 1);
                var back = view.PlaneCenterOf(3, 0);
                Assert.AreEqual(0f, front.y, 1e-5f, "the front row sits on the edge facing the other zone");
                Assert.Greater(back.y, front.y);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void FlippedZone_DrawsTheRulesNeighboursAsTouchingHexes_AnyHeight()
        {
            foreach (int height in new[] { 7, 6 })
            {
                var view = BuildView(7, height, flipped: true, out var go);
                try
                {
                    float pitch = Mathf.Sqrt(3f) * HexSize;
                    var grid = view.Zone.Grid;
                    foreach (var a in grid.Spaces)
                    {
                        var pa = view.PlaneCenterOf(a.Column, a.Row);
                        var neighbours = new System.Collections.Generic.HashSet<int>(grid.Neighbors(a.Id));
                        foreach (var b in grid.Spaces)
                        {
                            if (b.Id == a.Id) continue;
                            float d = Vector2.Distance(pa, view.PlaneCenterOf(b.Column, b.Row));
                            if (neighbours.Contains(b.Id))
                                Assert.AreEqual(pitch, d, 1e-4f,
                                    $"h={height}: rules-neighbours {a.Id}/{b.Id} must be drawn touching");
                            else
                                Assert.Greater(d, pitch + 1e-3f,
                                    $"h={height}: non-neighbours {a.Id}/{b.Id} must not be drawn touching");
                        }
                    }
                }
                finally { Object.DestroyImmediate(go); }
            }
        }
    }
}
