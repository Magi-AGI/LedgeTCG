using System;
using Magi.LedgeBoardGame.Models;
using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.PlayMode
{
    public class LedgeViewTests
    {
        [Test]
        public void ZoneView_local_position_matches_hex_layout()
        {
            var go = new GameObject("ZoneUnderTest");
            try
            {
                var view = go.AddComponent<LedgeZoneView>();
                view.HexSize = 1f;
                view.Initialize(new LedgeZone(0, ownerIndex: 0, width: 3, height: 3));

                int spaceId = view.Zone.Grid.SpaceId(column: 1, row: 1);
                var local = view.LocalPositionFor(new LedgePosition(0, spaceId), stackIndex: 0, cardThickness: 0.02f);

                var expected = LedgeHexLayout.GetHexCenter(1, 1, 1f);
                Assert.AreEqual(expected.x, local.x, 1e-5f);
                Assert.AreEqual(0f, local.y, 1e-5f);
                Assert.AreEqual(expected.y, local.z, 1e-5f);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void ZoneView_stack_index_raises_y()
        {
            var go = new GameObject("ZoneUnderTest");
            try
            {
                var view = go.AddComponent<LedgeZoneView>();
                view.Initialize(new LedgeZone(0, ownerIndex: 0, width: 3, height: 3));
                var bottom = view.LocalPositionFor(new LedgePosition(0, 0), 0, 0.04f);
                var top = view.LocalPositionFor(new LedgePosition(0, 0), 2, 0.04f);
                Assert.AreEqual(0f, bottom.y, 1e-5f);
                Assert.AreEqual(0.08f, top.y, 1e-5f);
                Assert.AreEqual(bottom.x, top.x, 1e-5f);
                Assert.AreEqual(bottom.z, top.z, 1e-5f);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void ZoneView_rejects_foreign_zone_position()
        {
            var go = new GameObject("ZoneUnderTest");
            try
            {
                var view = go.AddComponent<LedgeZoneView>();
                view.Initialize(new LedgeZone(0, ownerIndex: 0, width: 3, height: 3));
                Assert.Throws<InvalidOperationException>(
                    () => view.LocalPositionFor(new LedgePosition(1, 0), 0, 0.02f));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void CardView_snap_updates_transform()
        {
            var go = new GameObject("CardUnderTest");
            try
            {
                var view = go.AddComponent<LedgeCardView>();
                view.Build(new LedgeCardId(7), null);
                var pos = new Vector3(1.5f, 0.2f, -3.1f);
                var rot = Quaternion.AngleAxis(37f, Vector3.up);
                view.SnapTo(pos, rot);
                Assert.AreEqual(pos, view.transform.position);
                Assert.That(Quaternion.Angle(rot, view.transform.rotation), Is.LessThan(1e-3f));
                Assert.AreEqual(new LedgeCardId(7), view.Id);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void CardView_zero_duration_animate_snaps()
        {
            var go = new GameObject("CardUnderTest");
            try
            {
                var view = go.AddComponent<LedgeCardView>();
                view.Build(new LedgeCardId(1), null);
                view.AnimateTo(new Vector3(2f, 0f, 0f), Quaternion.identity, 0f);
                Assert.AreEqual(new Vector3(2f, 0f, 0f), view.transform.position);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void Zone_hexes_carry_no_energy_glyph_and_a_card_carries_its_own_counters()
        {
            // v10 (CP025): a hex holds no energy, so the zone view builds no
            // energy child; each CARD view draws its own counters as board-game
            // discs (LedgeCardCounterView), hidden while the card has none.
            var go = new GameObject("ZoneUnderTest");
            var cardGo = new GameObject("CardUnderTest");
            try
            {
                var view = go.AddComponent<LedgeZoneView>();
                view.HexSize = 1f;
                view.CardThickness = 0.04f;
                view.Initialize(new LedgeZone(0, ownerIndex: 0, width: 3, height: 3));
                Assert.IsNull(view.transform.Find("Hex_0/Energy"), "no per-hex energy glyph any more");

                var card = cardGo.AddComponent<LedgeCardView>();
                card.Build(new LedgeCardId(1), null);
                card.RefreshCounters(new TokenStack());
                Assert.IsFalse(card.Counters.IsShowing, "no counters, nothing drawn");

                var stack = new TokenStack();
                stack.ResolveEntry(Tone.Dark, 1);
                card.RefreshCounters(stack);
                Assert.IsTrue(card.Counters.IsShowing);
                Assert.AreEqual(1, card.Counters.DarkDiscs);
                Assert.AreSame(cardGo.transform, card.Counters.transform.parent,
                    "the counters are part of the card, so they move with it");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(cardGo);
            }
        }
    }
}
