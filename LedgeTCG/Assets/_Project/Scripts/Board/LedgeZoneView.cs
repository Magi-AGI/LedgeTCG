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
        public Color OutlineColor = new(1f, 1f, 1f, 0.35f);
        public float OutlineWidth = 0.01f;

        public LedgeZone Zone { get; private set; }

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
            var hex = LedgeHexLayout.GetHexCenter(space.Column, space.Row, HexSize);
            var y = LedgeHexLayout.GetStackOffset(stackIndex, cardThickness);
            return new Vector3(hex.x, y, hex.y);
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
            }
        }
    }
}
