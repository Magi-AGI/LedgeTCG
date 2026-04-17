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

        private readonly List<Material> ownedMaterials = new();
        private readonly Dictionary<int, LedgeEnergyView> energyViews = new();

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
            var hex = LedgeHexLayout.GetHexCenter(space.Column, space.Row, HexSize);
            var y = LedgeHexLayout.GetStackOffset(stackIndex, cardThickness);
            return new Vector3(hex.x, y, hex.y);
        }

        /// Syncs a single space's energy glyph to its current TokenStack and
        /// card-stack height. Callers invoke this after any state change that
        /// touches the space (card placed/removed/moved, energy added/removed).
        public void RefreshEnergy(int spaceId)
        {
            if (Zone == null) throw new InvalidOperationException("Zone view not initialized");
            if (!energyViews.TryGetValue(spaceId, out var ev)) return;
            var space = Zone.Grid.GetSpace(spaceId);
            float stackHeight = LedgeHexLayout.GetStackHeight(space.Cards.Count, CardThickness);
            ev.Refresh(space.Energy, stackHeight);
        }

        /// Refreshes every space's energy glyph; cheap for 3x3 boards and
        /// keeps the controller from having to track affected spaces.
        public void RefreshAllEnergy()
        {
            if (Zone == null) return;
            foreach (var space in Zone.Grid.Spaces)
                RefreshEnergy(space.Id);
        }

        private void OnDestroy()
        {
            foreach (var mat in ownedMaterials)
                if (mat != null) Destroy(mat);
            ownedMaterials.Clear();
        }

        private void BuildHexOutlines()
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            var mat = new Material(shader) { color = OutlineColor };
            ownedMaterials.Add(mat);
            foreach (var space in Zone.Grid.Spaces)
            {
                var go = new GameObject($"Hex_{space.Id}");
                go.transform.SetParent(transform, false);
                var center = LedgeHexLayout.GetHexCenter(space.Column, space.Row, HexSize);
                go.transform.localPosition = new Vector3(center.x, 0f, center.y);

                var lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.loop = true;
                lr.positionCount = 6;
                lr.startWidth = OutlineWidth;
                lr.endWidth = OutlineWidth;
                lr.sharedMaterial = mat;
                for (int i = 0; i < 6; i++)
                {
                    float a = Mathf.Deg2Rad * (90f + i * 60f);
                    lr.SetPosition(i, new Vector3(
                        Mathf.Cos(a) * HexSize, 0f, Mathf.Sin(a) * HexSize));
                }

                var energyGo = new GameObject("Energy");
                energyGo.transform.SetParent(go.transform, false);
                var ev = energyGo.AddComponent<LedgeEnergyView>();
                ev.Build();
                energyViews[space.Id] = ev;
            }
        }
    }
}
