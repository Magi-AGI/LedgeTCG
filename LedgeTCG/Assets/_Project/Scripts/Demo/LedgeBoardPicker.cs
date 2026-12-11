using UnityEngine;

namespace Magi.LedgeTCG.Demo
{
    /// Screen point -> board space, with no colliders involved.
    ///
    /// LedgeCardView deliberately destroys the collider on every quad it
    /// builds and LedgeZoneView draws hexes as LineRenderers, so there is
    /// nothing in the scene for Physics.Raycast to hit. Rather than bolt
    /// colliders onto the view layer (and change what LedgeViewTests is
    /// looking at), picking is done analytically:
    ///
    ///   1. Build the camera ray for the screen point.
    ///   2. Intersect it with the board plane — the plane through the
    ///      controller's own transform, using the controller's up vector, so
    ///      a tilted or moved board still picks correctly.
    ///   3. Push the hit point into each zone view's local space and find the
    ///      nearest hex centre using LedgeZoneView.PlaneCenterOf — the very
    ///      function the view draws those hexes with (including the v8
    ///      front-to-front row mirror of the far zone), so the picked space
    ///      and the drawn space cannot drift apart.
    ///
    /// Clicking a CARD therefore resolves to that card's SPACE, which is the
    /// right granularity: Fight targets a space (destruction resolves against
    /// everything stacked there), so a per-card hit test would have invented
    /// a precision the rules do not have.
    public static class LedgeBoardPicker
    {
        /// Pick radius as a multiple of the hex circumradius. 1.0 keeps a
        /// click inside the drawn outline while nearest-centre resolution
        /// makes the overlap between neighbours behave like a Voronoi cell.
        public const float PickRadiusFactor = 1.0f;

        /// The space under `screenPoint`, or false when the ray misses the
        /// board entirely (sky, behind the camera, off the grid).
        public static bool TryPick(
            LedgeMatchController controller, Camera cam, Vector2 screenPoint,
            out LedgePosition position)
        {
            position = default;
            if (controller == null || cam == null) return false;
            var state = controller.State;
            if (state == null) return false;

            if (!TryHitBoardPlane(controller, cam, screenPoint, out var hit)) return false;

            float bestSqr = float.MaxValue;
            bool found = false;

            for (int z = 0; z < state.Zones.Count; z++)
            {
                var zone = state.Zones[z];
                if (!controller.TryGetZoneView(zone.Index, out var view) || view == null) continue;

                var local = view.transform.InverseTransformPoint(hit);
                float radius = view.HexSize * PickRadiusFactor;
                float radiusSqr = radius * radius;

                var spaces = zone.Grid.Spaces;
                for (int i = 0; i < spaces.Count; i++)
                {
                    var space = spaces[i];
                    // v8: the zone view's own drawn-position mapping, so a
                    // far zone drawn front-row-to-the-seam is picked exactly
                    // where it is drawn (LedgeZoneView.PlaneCenterOf).
                    var centre = view.PlaneCenterOf(space.Column, space.Row);
                    float dx = local.x - centre.x;
                    float dz = local.z - centre.y;
                    float distSqr = dx * dx + dz * dz;
                    if (distSqr > radiusSqr) continue;
                    if (distSqr >= bestSqr) continue;
                    bestSqr = distSqr;
                    position = new LedgePosition(zone.Index, space.Id);
                    found = true;
                }
            }

            return found;
        }

        /// Where the camera ray for `screenPoint` meets the board plane.
        /// Public so a smoke run can report the geometry it is clicking on.
        public static bool TryHitBoardPlane(
            LedgeMatchController controller, Camera cam, Vector2 screenPoint, out Vector3 hit)
        {
            hit = default;
            if (controller == null || cam == null) return false;

            var ray = cam.ScreenPointToRay(new Vector3(screenPoint.x, screenPoint.y, 0f));
            var planePoint = controller.transform.position;
            var planeNormal = controller.transform.up;

            float denom = Vector3.Dot(ray.direction, planeNormal);
            if (Mathf.Abs(denom) < 1e-6f) return false; // ray parallel to the board

            float t = Vector3.Dot(planePoint - ray.origin, planeNormal) / denom;
            if (t <= 0f) return false; // the board is behind the camera

            hit = ray.origin + ray.direction * t;
            return true;
        }

        /// The screen point at the centre of `position`, for driving a click
        /// at a known space (smoke runs and PlayMode tests). False when the
        /// space has no view or the camera puts it behind the near plane.
        public static bool TryScreenPointFor(
            LedgeMatchController controller, Camera cam, LedgePosition position,
            out Vector2 screenPoint)
        {
            screenPoint = default;
            if (controller == null || cam == null) return false;
            if (!controller.TryGetSpaceWorldPosition(position, out var world)) return false;

            var sp = cam.WorldToScreenPoint(world);
            if (sp.z <= 0f) return false;
            screenPoint = new Vector2(sp.x, sp.y);
            return true;
        }
    }
}
