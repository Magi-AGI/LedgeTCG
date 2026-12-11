using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Magi.LedgeTCG.Demo
{
    /// The player's board camera (v5 zoom; v11 controls, per Lake: "WASD is
    /// used for panning the camera around instead of the middle mouse
    /// button, and ... the middle mouse button becomes a way for us to rotate
    /// and tilt the camera so that we can get different angles on cards").
    ///
    ///   MOUSE WHEEL over the board  zoom in/out. Zooming IN keeps the board
    ///                               point under the cursor fixed on screen, so
    ///                               the card you point at grows in place.
    ///                               Zooming OUT always heads back to the
    ///                               overview centre (see "Home anchor").
    ///   W / A / S / D (v11)         pan across the board relative to where the
    ///                               camera is looking: W = forward along the
    ///                               current heading, S = back, A/D = left/right.
    ///                               Held keys pan smoothly by elapsed time; a
    ///                               diagonal is no faster than one key; the
    ///                               speed falls with the zoom so a close-up
    ///                               creeps card to card.
    ///   MIDDLE-BUTTON DRAG (v11)    turn and tilt about the board point at the
    ///                               centre of the view: horizontal drag turns
    ///                               (yaw, wraps freely), vertical drag tilts
    ///                               (pitch, clamped to MinPitch..MaxPitch so
    ///                               the camera can never dip below or through
    ///                               the board). It never pans — v8's
    ///                               grab-to-pan moved to WASD.
    ///   R                           snap straight back to the overview —
    ///                               position, zoom, centre AND orientation.
    ///                               The ONLY snap: a middle press or release
    ///                               never resets, selects or targets.
    ///
    /// CAMERA-ONLY. The only thing this component ever writes is the board
    /// camera's position and rotation. It never writes the game state, the
    /// selection, the Fight highlight, the context menu or any counter, so no
    /// camera input can advance a turn, change a target or clear a selection.
    /// Field of view is never touched.
    ///
    /// PICKING STAYS EXACT because it was never derived from a fixed camera:
    /// LedgeBoardPicker builds each click's ray from the live camera
    /// (ScreenPointToRay) and intersects the real board plane, so whatever
    /// pose this component leaves the camera in — turned, tilted, panned,
    /// zoomed — is the pose clicks are resolved against.
    ///
    /// THE MATHS, in one place so it can be tested without a scene:
    ///
    ///   State is (magnification m >= 1, pivot C, yaw, pitch). C is the
    ///   board-plane point at the centre of the view; yaw turns about the
    ///   board normal through C; pitch is how far below the horizon the
    ///   camera looks. The rotation is the authored overview rotation,
    ///   tilted by (pitch - homePitch) about its own right axis, then turned
    ///   by yaw about the board normal (OrbitRotation) — so yaw 0 at the home
    ///   pitch IS the authored rotation, and the horizon never rolls. The
    ///   camera sits at C - forward * (homeDistance / m), so orbiting and
    ///   tilting move the camera on a sphere about C and never move C.
    ///
    ///   For a fixed orientation the board point under any pixel is
    ///   C + (homeDistance / m) * w(pixel), so zooming m -> m' about an
    ///   anchor A with  C' = A + (C - A) * (m / m')  keeps A at exactly the
    ///   same pixel — at ANY orientation, which is why the zoom reads the
    ///   live camera rather than a forward vector cached at Bind.
    ///
    ///   Zoom IN uses A = the board point under the cursor (clamped to the
    ///   board's footprint so the view can never be driven off the board).
    ///
    ///   Zoom OUT uses the HOME ANCHOR  A = (C*m - C0) / (m - 1), the unique
    ///   point that walks C in a straight line back to the overview centre
    ///   C0 as m reaches 1, however the player zoomed or panned. The
    ///   player's viewing angle is kept on the way out; R restores it.
    ///
    ///   PAN: for a fixed orientation and magnification, moving C by D
    ///   parallel to the board moves the board point under EVERY pixel by
    ///   exactly D. WASD moves C along the camera's heading projected onto the
    ///   board (and its right), by KeyPanSpeedAtOverview / m board units per
    ///   second. C is clamped to the same convex board footprint the zoom
    ///   uses, so the board can never be pushed out of view.
    ///
    /// INPUT BACKEND: the Input System package (Mouse.current scroll and
    /// middleButton, Keyboard.current W/A/S/D/R), matching LedgeMouseDemo.
    /// The legacy UnityEngine.Input manager is disabled in this project.
    /// WASD is read only while LedgeMatchController.EnableInput is off: the
    /// controller's own hot-seat shortcuts include D, and when they are live
    /// D belongs to them (the demo switches them off, so in the shipped scene
    /// the camera owns WASD).
    ///
    /// Runs after LedgeMouseDemo (execution order 100 vs 0), so a click and a
    /// camera move that land in the same frame resolve the click against the
    /// frame the player was actually looking at.
    [DefaultExecutionOrder(100)]
    public sealed class LedgeBoardZoom : MonoBehaviour
    {
        /// The overview. Zooming out never goes past it.
        public const float MinMagnification = 1f;

        /// The close-up end. Chosen from a real 1280x720 capture of the
        /// shipped player, not guessed: at the overview a seated card is about
        /// 35-45 px tall, and the v5 player capture at this bound shows the
        /// farthest card's name comfortably legible while the neighbouring
        /// spaces stay in view for targeting.
        public const float MaxMagnification = 6f;

        /// Magnification change per wheel notch. 1.25^8 = 5.96, so about
        /// eight notches take the overview to the close-up end.
        public const float StepFactor = 1.25f;

        /// A runaway wheel (or a trackpad flick) moves at most this many
        /// notches in one frame.
        public const float MaxNotchesPerFrame = 3f;

        /// Below this the view snaps exactly onto the overview pose instead of
        /// carrying float residue.
        public const float SnapEpsilon = 1e-3f;

        /// v11: the lowest tilt, in degrees below the horizon. 25 keeps the
        /// camera clearly above the board even at 6x (about 1.3 board units
        /// up) and every pixel of a 40-degree view still looks DOWN at the
        /// board plane (the top edge is 5 degrees below the horizon), so a
        /// low, side-on look at the cards never shows the camera under it.
        public const float MinPitch = 25f;

        /// v11: the highest tilt — near top-down, stopping 2 degrees short of
        /// straight down so the heading (and therefore what W means) stays
        /// well defined.
        public const float MaxPitch = 88f;

        /// v11: middle-drag sensitivity. 300 px = a quarter turn; 1200 px (a
        /// screen width) is about a full turn.
        public const float OrbitDegreesPerPixel = 0.3f;

        /// v11: WASD speed at the overview, in board units per second (about
        /// 45% of the visible board per second). Divided by the
        /// magnification, so at 6x it is 1 unit/s — card to card, readable.
        public const float KeyPanSpeedAtOverview = 6f;

        /// v11: one frame's key pan never covers more than this much time,
        /// so a hitch cannot fling the view across the board.
        public const float MaxKeyPanStepSeconds = 0.1f;

        /// The one-line hint, shown in the mouse HUD after "ZOOM 1.0x: ".
        /// Sized from the shipped player's 1280x720 HUD capture: the panel
        /// wraps at about 52 characters of this text, and a wrapped hint
        /// is no longer a one-line hint. MMB = middle mouse button (drag).
        public const string ControlHint = "wheel=zoom WASD=pan MMB=turn/tilt R=reset";

        private Camera cam;
        private LedgeMatchController controller;
        private Func<Vector2, bool> pointerOverUi;
        private Func<bool> modalOpen;

        private bool bound;
        private Vector3 homePosition;
        private Quaternion homeRotation;
        private Vector3 homeCenter;
        private float homeDistance;
        private float homePitch;

        private Vector3 center;
        private float magnification = MinMagnification;
        private float yaw;
        private float pitch;

        // The board's footprint in the controller's local x/z, padded by one
        // hex and grown to contain the overview centre so that every centre
        // the zoom or the keys can produce stays inside a convex region.
        private Vector2 boundsMin;
        private Vector2 boundsMax;

        private int zoomInSteps;
        private int zoomOutSteps;
        private int resetCount;
        private int blockedScrolls;
        private string lastEvent = string.Empty;

        // v11 middle-drag orbit state. `orbitLast` is where the pointer was
        // on the previous drag frame.
        private bool orbiting;
        private Vector2 orbitLast;
        private int orbitStarts;
        private int orbitMoves;
        private int blockedOrbitStarts;

        // v11 WASD state.
        private bool keyPanning;
        private int keyPanFrames;
        private int blockedKeyPans;
        private float keyPanDistance;
        private float keyPanSeconds;

        // ---- Read-only surface for tests, tooling and the smoke runs ----

        public Camera BoardCamera => cam;
        public bool IsBound => bound;
        public float Magnification => magnification;
        public bool IsZoomed => magnification > MinMagnification + SnapEpsilon;
        public Vector3 HomePosition => homePosition;
        public Quaternion HomeRotation => homeRotation;
        public Vector3 Center => center;
        public Vector3 HomeCenter => homeCenter;
        public int ZoomInSteps => zoomInSteps;
        public int ZoomOutSteps => zoomOutSteps;
        public int ResetCount => resetCount;
        public int BlockedScrolls => blockedScrolls;

        /// Distance from the overview camera to the overview centre.
        public float HomeDistance => homeDistance;

        /// The board's normal (the controller's up).
        public Vector3 BoardUp => controller != null ? controller.transform.up : Vector3.up;

        /// Heading in degrees about the board normal; 0 is the overview's.
        public float Yaw => yaw;

        /// Degrees below the horizon the camera looks; HomePitch at the overview.
        public float Pitch => pitch;
        public float HomePitch => homePitch;

        /// Exactly the authored overview: 1x, centred, home heading and tilt.
        public bool IsAtOverview =>
            !IsZoomed && (center - homeCenter).sqrMagnitude < 1e-10f
            && Mathf.Abs(Mathf.DeltaAngle(0f, yaw)) < 1e-4f && Mathf.Abs(pitch - homePitch) < 1e-4f;

        /// True while a middle-button drag is turning/tilting the view.
        public bool IsOrbiting => orbiting;
        /// Middle-button drags that actually started.
        public int OrbitStarts => orbitStarts;
        /// Frames in which a middle drag actually turned or tilted the view.
        public int OrbitMoves => orbitMoves;
        /// Middle presses refused: over the HUD, with a menu open, or off the window.
        public int BlockedOrbitStarts => blockedOrbitStarts;

        /// True on a frame in which W/A/S/D moved the view.
        public bool IsKeyPanning => keyPanning;
        /// Frames in which W/A/S/D moved the view.
        public int KeyPanFrames => keyPanFrames;
        /// Frames in which held W/A/S/D was refused (a menu is open, or the
        /// controller's own shortcuts own the keyboard).
        public int BlockedKeyPans => blockedKeyPans;
        /// Total key-pan path length (before the board clamp), board units.
        public float KeyPanDistance => keyPanDistance;
        /// Total time over which keys panned, seconds.
        public float KeyPanSeconds => keyPanSeconds;

        /// What the last camera input did, in words — including why an input
        /// was refused. For logs and the smoke runs.
        public string LastEvent => lastEvent;

        /// e.g. "1.0x". Invariant culture so a comma locale cannot change it.
        public string MagnificationLabel =>
            magnification.ToString("0.0", CultureInfo.InvariantCulture) + "x";

        /// Captures the camera's CURRENT pose as the overview and arms the
        /// controls. Call after LedgeMatchController.Initialize (the board
        /// bounds come from the zone views). Safe to call again; it re-homes.
        ///
        /// `isPointerOverUi` says whether a screen point is over a HUD/menu
        /// surface (no zoom, no drag start there). `isModalOpen` says whether
        /// a context menu is open, which pauses the wheel, drags and keys so
        /// the board cannot slide out from under an open menu.
        public bool Bind(
            Camera boardCamera, LedgeMatchController matchController,
            Func<Vector2, bool> isPointerOverUi, Func<bool> isModalOpen)
        {
            bound = false;
            orbiting = false;
            cam = boardCamera;
            controller = matchController;
            pointerOverUi = isPointerOverUi;
            modalOpen = isModalOpen;
            if (cam == null || controller == null)
            {
                Debug.LogWarning("[LedgeBoardZoom] No camera or controller; the camera controls are unavailable.");
                return false;
            }

            var t = cam.transform;
            homePosition = t.position;
            homeRotation = t.rotation;
            var homeForward = homeRotation * Vector3.forward;

            var planeNormal = controller.transform.up;
            float facing = Vector3.Dot(planeNormal, homeForward);
            if (facing > -1e-4f)
            {
                Debug.LogWarning("[LedgeBoardZoom] The camera does not look at the board plane; "
                                 + "the camera controls are unavailable.");
                return false;
            }
            homeDistance = Vector3.Dot(planeNormal, controller.transform.position - homePosition)
                           / facing;
            if (homeDistance <= 0f)
            {
                Debug.LogWarning("[LedgeBoardZoom] The board plane is behind the camera; "
                                 + "the camera controls are unavailable.");
                return false;
            }

            homePitch = PitchOf(homeForward, planeNormal);
            if (homePitch < MinPitch || homePitch > MaxPitch)
                Debug.LogWarning($"[LedgeBoardZoom] The overview tilt ({homePitch:F1}) is outside "
                                 + $"{MinPitch}-{MaxPitch}; the first tilt drag will clamp it.");

            homeCenter = homePosition + homeForward * homeDistance;
            center = homeCenter;
            magnification = MinMagnification;
            yaw = 0f;
            pitch = homePitch;
            ComputeBoardBounds();
            bound = true;
            lastEvent = "bound at overview";
            return true;
        }

        private void Update()
        {
            if (!bound || cam == null) return;

            var mouse = Mouse.current;
            if (mouse != null)
            {
                var pointer = mouse.position.ReadValue();

                // v11: the middle button turns and tilts. Press starts, holding
                // drags, release (or a lost release) ends. Neither the press
                // nor the release resets, selects or targets anything.
                if (mouse.middleButton.wasPressedThisFrame) BeginOrbit(pointer);
                if (orbiting)
                {
                    if (mouse.middleButton.isPressed) DragOrbit(pointer);
                    else EndOrbit();
                }

                float raw = mouse.scroll.ReadValue().y;
                if (raw != 0f) HandleScroll(pointer, NotchesFromScroll(raw));
            }

            var kb = Keyboard.current;
            keyPanning = false;
            if (kb != null)
            {
                if (kb.rKey.wasPressedThisFrame) ResetToOverview("R key");
                else HandleKeyPan(ReadPanKeys(kb), Time.unscaledDeltaTime);
            }
        }

        /// One frame of wheel input at `screenPoint`. Positive notches zoom in.
        /// Returns true when the camera moved. PRIVATE on purpose: the only
        /// way in is a real Input System scroll value read in Update, so the
        /// PlayMode suite and the smoke runs have to drive it with queued
        /// device events rather than by calling the handler.
        private bool HandleScroll(Vector2 screenPoint, float notches)
        {
            if (!bound || notches == 0f) return false;

            if (modalOpen != null && modalOpen())
            {
                blockedScrolls++;
                lastEvent = "scroll ignored: a menu is open";
                return false;
            }
            if (!IsOnScreen(screenPoint))
            {
                blockedScrolls++;
                lastEvent = "scroll ignored: pointer is off the window";
                return false;
            }
            if (pointerOverUi != null && pointerOverUi(screenPoint))
            {
                blockedScrolls++;
                lastEvent = "scroll ignored: pointer is over the HUD";
                return false;
            }

            notches = Mathf.Clamp(notches, -MaxNotchesPerFrame, MaxNotchesPerFrame);
            return notches > 0f ? ZoomInAt(screenPoint, notches) : ZoomOut(-notches);
        }

        /// Middle press. PRIVATE for the same reason as HandleScroll: only a
        /// real Input System press reaches it.
        private bool BeginOrbit(Vector2 screenPoint)
        {
            if (!bound) return false;
            if (modalOpen != null && modalOpen())
            {
                blockedOrbitStarts++;
                lastEvent = "rotate ignored: a menu is open";
                return false;
            }
            if (!IsOnScreen(screenPoint))
            {
                blockedOrbitStarts++;
                lastEvent = "rotate ignored: pointer is off the window";
                return false;
            }
            if (pointerOverUi != null && pointerOverUi(screenPoint))
            {
                blockedOrbitStarts++;
                lastEvent = "rotate ignored: pointer is over the HUD";
                return false;
            }
            orbiting = true;
            orbitLast = screenPoint;
            orbitStarts++;
            lastEvent = "rotate started";
            return true;
        }

        /// Middle held: horizontal pointer travel turns, vertical tilts, about
        /// the pivot at the centre of the view.
        private void DragOrbit(Vector2 screenPoint)
        {
            var delta = screenPoint - orbitLast;
            orbitLast = screenPoint;
            if (delta.sqrMagnitude < 1e-8f) return;
            var angles = OrbitAngles(yaw, pitch, delta);
            if (Mathf.Abs(Mathf.DeltaAngle(angles.x, yaw)) < 1e-6f && Mathf.Abs(angles.y - pitch) < 1e-6f)
            {
                lastEvent = $"tilt held at its limit ({pitch:0.#} degrees)";
                return;
            }
            yaw = angles.x;
            pitch = angles.y;
            ApplyCameraPose();
            orbitMoves++;
            lastEvent = $"rotate to heading {yaw:0.#}, tilt {pitch:0.#}";
        }

        private void EndOrbit()
        {
            orbiting = false;
            lastEvent = "rotate ended";
        }

        /// W/A/S/D held this frame, as (right, forward) in -1..1.
        private static Vector2 ReadPanKeys(Keyboard kb) =>
            new((kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f),
                (kb.wKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed ? 1f : 0f));

        /// One frame of held W/A/S/D. PRIVATE: only real key state reaches it.
        private void HandleKeyPan(Vector2 keys, float deltaTime)
        {
            if (keys == Vector2.zero) return;
            if (controller != null && controller.EnableInput)
            {
                blockedKeyPans++;
                lastEvent = "WASD ignored: the controller's own keyboard shortcuts are live (D is theirs)";
                return;
            }
            if (modalOpen != null && modalOpen())
            {
                blockedKeyPans++;
                lastEvent = "WASD ignored: a menu is open";
                return;
            }

            float dt = Mathf.Clamp(deltaTime, 0f, MaxKeyPanStepSeconds);
            var step = KeyPanDelta(keys, cam.transform.rotation, BoardUp, magnification, dt);
            keyPanSeconds += dt;
            keyPanDistance += step.magnitude;
            var next = ClampToBoard(center + step);
            if ((next - center).sqrMagnitude < 1e-12f)
            {
                lastEvent = "pan held at the edge of the board";
                return;
            }
            center = next;
            ApplyCameraPose();
            keyPanning = true;
            keyPanFrames++;
            lastEvent = $"pan at {MagnificationLabel}";
        }

        /// Snap back to the exact overview pose — position, zoom, centre and
        /// orientation. Always available (R).
        public void ResetToOverview(string source = "reset")
        {
            if (!bound) return;
            orbiting = false;
            magnification = MinMagnification;
            center = homeCenter;
            yaw = 0f;
            pitch = homePitch;
            ApplyCameraPose();
            resetCount++;
            lastEvent = $"reset to overview ({source})";
        }

        private bool ZoomInAt(Vector2 screenPoint, float notches)
        {
            if (!LedgeBoardPicker.TryHitBoardPlane(controller, cam, screenPoint, out var hit))
            {
                lastEvent = "zoom in ignored: pointer is not over the board plane";
                return false;
            }

            float target = ClampMagnification(magnification * Mathf.Pow(StepFactor, notches));
            if (target <= magnification + 1e-5f)
            {
                lastEvent = $"already at maximum zoom ({MagnificationLabel})";
                return false;
            }

            var anchor = ClampToBoard(hit);
            center = ZoomAboutPoint(center, anchor, magnification, target);
            magnification = target;
            ApplyCameraPose();
            zoomInSteps++;
            lastEvent = $"zoom in to {MagnificationLabel}";
            return true;
        }

        private bool ZoomOut(float notches)
        {
            if (!IsZoomed)
            {
                // v11: WASD can move the centre at 1x too; the wheel still
                // brings it home, so zooming out always ends on the overview
                // centre.
                if ((center - homeCenter).sqrMagnitude > 1e-10f)
                {
                    center = homeCenter;
                    ApplyCameraPose();
                    zoomOutSteps++;
                    lastEvent = "zoom out: back to the overview centre";
                    return true;
                }
                lastEvent = "already at the overview";
                return false;
            }

            float target = magnification / Mathf.Pow(StepFactor, notches);
            zoomOutSteps++;
            if (target <= MinMagnification + SnapEpsilon)
            {
                magnification = MinMagnification;
                center = homeCenter;
                ApplyCameraPose();
                lastEvent = "zoom out to the overview";
                return true;
            }

            var anchor = HomeAnchor(center, homeCenter, magnification);
            center = ZoomAboutPoint(center, anchor, magnification, target);
            magnification = target;
            ApplyCameraPose();
            lastEvent = $"zoom out to {MagnificationLabel}";
            return true;
        }

        private void ApplyCameraPose()
        {
            if (cam == null) return;
            if (IsAtOverview)
            {
                // Bit-exact overview, not a float approximation of it.
                cam.transform.SetPositionAndRotation(homePosition, homeRotation);
                return;
            }
            var rotation = OrbitRotation(homeRotation, BoardUp, yaw, pitch, homePitch);
            cam.transform.SetPositionAndRotation(
                CameraPositionFor(center, rotation * Vector3.forward, homeDistance, magnification),
                rotation);
        }

        private bool IsOnScreen(Vector2 p)
        {
            var rect = cam.pixelRect;
            return p.x >= rect.xMin && p.x <= rect.xMax && p.y >= rect.yMin && p.y <= rect.yMax;
        }

        private void ComputeBoardBounds()
        {
            var ct = controller.transform;
            var homeLocal = ct.InverseTransformPoint(homeCenter);
            boundsMin = new Vector2(homeLocal.x, homeLocal.z);
            boundsMax = boundsMin;

            var state = controller.State;
            if (state == null) return;
            for (int z = 0; z < state.Zones.Count; z++)
            {
                var zone = state.Zones[z];
                if (!controller.TryGetZoneView(zone.Index, out var view) || view == null) continue;
                float pad = view.HexSize;
                var spaces = zone.Grid.Spaces;
                for (int i = 0; i < spaces.Count; i++)
                {
                    // v8: the zone view's drawn-position mapping, so the
                    // bounds are the board as actually drawn.
                    var c = view.PlaneCenterOf(spaces[i].Column, spaces[i].Row);
                    var local = ct.InverseTransformPoint(
                        view.transform.TransformPoint(new Vector3(c.x, 0f, c.y)));
                    boundsMin = Vector2.Min(boundsMin, new Vector2(local.x - pad, local.z - pad));
                    boundsMax = Vector2.Max(boundsMax, new Vector2(local.x + pad, local.z + pad));
                }
            }
        }

        private Vector3 ClampToBoard(Vector3 worldPoint)
        {
            var ct = controller.transform;
            var local = ct.InverseTransformPoint(worldPoint);
            local.x = Mathf.Clamp(local.x, boundsMin.x, boundsMax.x);
            local.z = Mathf.Clamp(local.z, boundsMin.y, boundsMax.y);
            local.y = 0f;
            return ct.TransformPoint(local);
        }

        // ---- Pure maths (EditMode-testable) ----

        public static float ClampMagnification(float m) =>
            Mathf.Clamp(m, MinMagnification, MaxMagnification);

        /// The centre after zooming `fromMag` -> `toMag` about `anchor`, such
        /// that `anchor` stays on the same pixel (for any fixed orientation).
        public static Vector3 ZoomAboutPoint(
            Vector3 center, Vector3 anchor, float fromMag, float toMag) =>
            anchor + (center - anchor) * (fromMag / toMag);

        /// The fixed point of the zoom that lands exactly on the overview
        /// centre at magnification 1. Undefined at m == 1 (already home),
        /// which callers avoid by snapping.
        public static Vector3 HomeAnchor(Vector3 center, Vector3 homeCenter, float magnification) =>
            (center * magnification - homeCenter) / (magnification - 1f);

        /// Where the camera sits to look at `center` along `forward` from
        /// homeDistance / magnification away.
        public static Vector3 CameraPositionFor(
            Vector3 center, Vector3 forward, float homeDistance, float magnification) =>
            center - forward * (homeDistance / magnification);

        /// Scroll value -> wheel notches. The project uses the Input System
        /// default (UniformAcrossAllPlatforms: one notch = 1.0); a project
        /// switched to the platform range reports 120 per notch on Windows.
        public static float NotchesFromScroll(float raw)
        {
            var settings = InputSystem.settings;
            bool platformRange = settings != null
                && settings.scrollDeltaBehavior
                   == InputSettings.ScrollDeltaBehavior.KeepPlatformSpecificInputRange;
            return NotchesFromScroll(raw, platformRange);
        }

        public static float NotchesFromScroll(float raw, bool platformSpecificRange) =>
            platformSpecificRange ? raw / 120f : raw;

        /// Degrees below the board's horizon that `forward` looks.
        public static float PitchOf(Vector3 forward, Vector3 boardUp) =>
            Mathf.Asin(Mathf.Clamp(-Vector3.Dot(forward.normalized, boardUp.normalized), -1f, 1f)) * Mathf.Rad2Deg;

        public static float ClampPitch(float pitch) => Mathf.Clamp(pitch, MinPitch, MaxPitch);

        /// Any heading folded into (-180, 180].
        public static float WrapYaw(float yaw)
        {
            float w = Mathf.Repeat(yaw + 180f, 360f) - 180f;
            return w <= -180f ? 180f : w;
        }

        /// (yaw, pitch) after a middle drag of `pixelDelta` (screen pixels, y
        /// up). Dragging right turns the view right; dragging DOWN tilts toward
        /// top-down; dragging UP lowers the camera toward a side-on look (a
        /// "look up"). Yaw wraps freely; pitch is clamped.
        public static Vector2 OrbitAngles(float yaw, float pitch, Vector2 pixelDelta) =>
            new(WrapYaw(yaw + pixelDelta.x * OrbitDegreesPerPixel),
                ClampPitch(pitch - pixelDelta.y * OrbitDegreesPerPixel));

        /// The camera rotation for (yaw, pitch): the authored overview
        /// rotation tilted about its own right axis by (pitch - homePitch),
        /// then turned about the board normal by yaw. Exactly `homeRotation`
        /// at (0, homePitch); roll-free whenever the authored rotation is.
        public static Quaternion OrbitRotation(
            Quaternion homeRotation, Vector3 boardUp, float yaw, float pitch, float homePitch)
        {
            var homeRight = homeRotation * Vector3.right;
            return Quaternion.AngleAxis(yaw, boardUp)
                   * Quaternion.AngleAxis(pitch - homePitch, homeRight)
                   * homeRotation;
        }

        /// Where the camera is looking, flattened onto the board: what W means.
        public static Vector3 BoardHeading(Quaternion cameraRotation, Vector3 boardUp)
        {
            var up = boardUp.normalized;
            var flat = Vector3.ProjectOnPlane(cameraRotation * Vector3.forward, up);
            // Straight down has no forward on the board; the top of the
            // screen is then "forward" instead.
            if (flat.sqrMagnitude < 1e-8f) flat = Vector3.ProjectOnPlane(cameraRotation * Vector3.up, up);
            return flat.normalized;
        }

        /// One frame of W/A/S/D: `keys` is (right, forward) in -1..1. A
        /// diagonal is normalised so it is no faster than one key; the speed
        /// is KeyPanSpeedAtOverview / magnification board units per second.
        public static Vector3 KeyPanDelta(
            Vector2 keys, Quaternion cameraRotation, Vector3 boardUp, float magnification, float dt)
        {
            if (keys.sqrMagnitude > 1f) keys.Normalize();
            var heading = BoardHeading(cameraRotation, boardUp);
            var right = Vector3.Cross(boardUp.normalized, heading);
            float speed = KeyPanSpeedAtOverview / Mathf.Max(MinMagnification, magnification);
            return (right * keys.x + heading * keys.y) * (speed * Mathf.Max(0f, dt));
        }
    }

    /// Where the HUD lives on screen, as plain arithmetic.
    ///
    /// LedgeFightDemoHud and LedgeMouseHud share a reserved RIGHT-HAND gutter
    /// (their CanvasScalers match HEIGHT against 1280x720, so the gutter's
    /// pixel width scales with Screen.height). At the overview the camera
    /// framing keeps the board entirely left of it; once the player zooms in
    /// or turns the view, board geometry can be drawn underneath the panels.
    /// Anything inside the gutter is therefore HUD territory: it must neither
    /// zoom or turn the board nor pick a card through the panel.
    public static class LedgeHudGutter
    {
        /// Gutter left edge in screen pixels for a `screenWidth` x
        /// `screenHeight` window.
        public static float LeftEdgePixels(float screenWidth, float screenHeight)
        {
            float scale = screenHeight / LedgeFightDemoHud.ReferenceResolution.y;
            return screenWidth
                   - (LedgeFightDemoHud.GutterMargin + LedgeFightDemoHud.GutterWidth) * scale;
        }

        public static bool Contains(Vector2 screenPoint, float screenWidth, float screenHeight) =>
            screenPoint.x >= LeftEdgePixels(screenWidth, screenHeight);
    }
}
