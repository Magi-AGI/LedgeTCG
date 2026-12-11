using System;
using System.Collections.Generic;
using UnityEngine;

namespace Magi.LedgeTCG
{
    /// Visual placeholder for a LedgeZone: renders each hex as a LineRenderer
    /// outline and offers a pure local-space layout helper. Holds no card
    /// state; LedgeMatchController is responsible for placing card views.
    public sealed class LedgeZoneView : MonoBehaviour
    {
        public float HexSize = 0.6f;
        public float CardThickness = 0.03f;
        public Color OutlineColor = new(1f, 1f, 1f, 0.35f);
        public float OutlineWidth = 0.01f;

        public LedgeZone Zone { get; private set; }

        /// v8 — WHICH EDGE OF THIS ZONE IS DRAWN AS ITS FRONT.
        ///
        /// LedgeGameState defines a zone's front row as `Grid.Height - 1` and
        /// joins front rows across zones (LedgeGameState.NeighborsOf). The
        /// default drawing puts row 0 at this view's local z = 0 and the front
        /// row at the far edge — correct for the near seat, whose far edge IS
        /// the seam. For the far seat that put its front row on the far side
        /// of its own board, as far from the seam as it could possibly be,
        /// which is what Lake reported: "the front of their board would be the
        /// bottom of their board, the one closest to mine."
        ///
        /// When true, rows are DRAWN mirrored front-to-back, so the front row
        /// lies on this view's near edge (local z = 0) — the edge facing the
        /// other zone. PRESENTATION ONLY: zone and space ids, rows, columns,
        /// ownership, which row counts as the front, and every adjacency the
        /// rules compute are untouched; only where a space is drawn moves.
        /// Columns are NOT mirrored, so a space and its same-column
        /// cross-front neighbour sit at exactly the same x. Implemented as a
        /// position mapping rather than a negative transform scale, which
        /// would mirror every glyph drawn on the board.
        ///
        /// Must be set before Initialize (the hex outlines are laid out
        /// there). LedgeMatchController sets it for the far zone.
        public bool FrontRowAtNearEdge;

        /// v5: the text colour for anything printed ON the card with this id.
        /// Set by LedgeMatchController from the card's authored face tone.
        /// (v10: energy is no longer printed here — it is drawn as board-game
        /// counters on the card itself, LedgeCardCounterView.)
        public Func<LedgeCardId, Color> OnCardTextColor;

        private readonly List<Material> ownedMaterials = new();

        public void Initialize(LedgeZone zone)
        {
            if (zone == null) throw new ArgumentNullException(nameof(zone));
            Zone = zone;
            BuildHexOutlines();
        }

        /// Plane→world mapping: hex 2D x→world X, hex 2D y→world Z (tabletop).
        /// StackIndex climbs world Y via the card-thickness ladder.
        public Vector3 LocalPositionFor(LedgePosition pos, int stackIndex, float cardThickness)
        {
            if (Zone == null) throw new InvalidOperationException("Zone view not initialized");
            if (pos.ZoneId != Zone.Index)
                throw new InvalidOperationException(
                    $"Position zone {pos.ZoneId} does not belong to zone view {Zone.Index}");
            var space = Zone.Grid.GetSpace(pos.SpaceId);
            var hex = PlaneCenterOf(space.Column, space.Row);
            var y = LedgeHexLayout.GetStackOffset(stackIndex, cardThickness);
            return new Vector3(hex.x, y, hex.y);
        }

        /// THE drawn position of grid cell (column, row) in this view's local
        /// plane (x -> local X, y -> local Z). Every consumer that needs to
        /// know where a space is drawn — card placement, the hex outlines,
        /// mouse picking, the zoom's board bounds — goes through here, so the
        /// drawn board and the picked board cannot drift apart.
        ///
        /// The odd-r stagger stays keyed to the LOGICAL row's parity, so a
        /// space's x is identical whether or not rows are mirrored, for any
        /// zone height; only y (the row's distance from the near edge) flips.
        public Vector2 PlaneCenterOf(int column, int row)
        {
            var c = LedgeHexLayout.GetHexCenter(column, row, HexSize);
            if (FrontRowAtNearEdge && Zone != null)
                c.y = (Zone.Grid.Height - 1) * 1.5f * HexSize - c.y;
            return c;
        }

        // v10 (CP025): the per-hex energy glyph (LedgeEnergyView) is gone.
        // A hex holds no energy any more — each card carries its own
        // TokenStack and draws it as board-game counters (LedgeCardCounterView),
        // so the counters travel with the card when it moves.

        private void OnDestroy()
        {
            foreach (var mat in ownedMaterials)
                if (mat != null) Destroy(mat);
            ownedMaterials.Clear();
        }

        private void BuildHexOutlines()
        {
            var shader = LedgeShaderFallback.ResolveUnlit();
            Material mat = null;
            if (shader != null)
            {
                mat = new Material(shader) { color = OutlineColor };
                ownedMaterials.Add(mat);
            }
            foreach (var space in Zone.Grid.Spaces)
            {
                var go = new GameObject($"Hex_{space.Id}");
                go.transform.SetParent(transform, false);
                var center = PlaneCenterOf(space.Column, space.Row);
                go.transform.localPosition = new Vector3(center.x, 0f, center.y);

                var lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.loop = true;
                lr.positionCount = 6;
                lr.startWidth = OutlineWidth;
                lr.endWidth = OutlineWidth;
                if (mat != null) lr.sharedMaterial = mat;
                for (int i = 0; i < 6; i++)
                {
                    float a = Mathf.Deg2Rad * (90f + i * 60f);
                    lr.SetPosition(i, new Vector3(
                        Mathf.Cos(a) * HexSize, 0f, Mathf.Sin(a) * HexSize));
                }

            }
        }
    }
}
