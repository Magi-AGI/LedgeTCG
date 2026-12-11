using UnityEngine;

namespace Magi.LedgeTCG
{
    /// The one correct rotation for any world-space text (or world-space
    /// Canvas) that must lie flat on the tabletop and be READ by an overhead
    /// camera.
    ///
    /// WHY THIS TYPE EXISTS. Four separate call sites independently wrote
    ///
    ///     Quaternion.FromToRotation(Vector3.forward, Vector3.up)
    ///
    /// which is Euler(-90, 0, 0). That maps the text's local +Z (its FRONT
    /// FACE normal) to world +Y — i.e. it points the readable face STRAIGHT
    /// DOWN AT THE TABLE. An overhead camera then sees the glyph BACKFACES,
    /// and because TMP's distance-field shader does not backface-cull, the
    /// text stays perfectly visible but MIRRORED: every label reads
    /// right-to-left. That is exactly the defect Lake reported from the v3
    /// playtest ("all the cards reversed in their text ... I have to read
    /// backwards from right to left").
    ///
    /// The fix is the opposite target vector:
    ///
    ///     Quaternion.FromToRotation(Vector3.forward, Vector3.down)
    ///
    /// which is Euler(+90, 0, 0): local +Z -> world -Y (the face now looks UP
    /// at the camera) and local +Y -> world +Z (which the camera reads as
    /// screen-up). With the Match scene's camera basis the three agreement
    /// dots are all positive, so text reads left-to-right and upright.
    ///
    /// Centralised deliberately. The bug was not one typo, it was the same
    /// misconception copy-pasted four times, so the mapping now has exactly
    /// one implementation that a test can pin. Do not re-inline it.
    public static class LedgeWorldTextOrientation
    {
        /// Local rotation for flat-on-the-table, readable-from-above text.
        ///
        /// Equivalent to Euler(90, 0, 0). Readability is a property of this
        /// rotation TOGETHER with the camera, so prefer asserting
        /// <see cref="ReadsCorrectlyFrom"/> in tests rather than comparing
        /// quaternion components.
        public static Quaternion Flat =>
            Quaternion.FromToRotation(Vector3.forward, Vector3.down);

        /// True when text carrying <see cref="Flat"/> (or any rotation
        /// producing `textForward` / `textUp`) is readable left-to-right and
        /// upright from a camera with the given basis.
        ///
        /// Two independent conditions, and BOTH matter:
        ///   - dot(textForward, cameraForward) &gt; 0: the camera is looking at
        ///     the text's FRONT face, not its mirrored backface.
        ///   - dot(textUp, cameraUp) &gt; 0: the text's up axis agrees with
        ///     screen-up, so it is not upside down.
        /// The old rotation failed both at -0.866, which is precisely how it
        /// produced readable-but-reversed glyphs.
        public static bool ReadsCorrectlyFrom(
            Vector3 textForward, Vector3 textUp, Vector3 cameraForward, Vector3 cameraUp) =>
            Vector3.Dot(textForward, cameraForward) > 0f
            && Vector3.Dot(textUp, cameraUp) > 0f;

        /// Convenience overload for a live transform and camera.
        public static bool ReadsCorrectlyFrom(Transform text, Camera cam) =>
            text != null && cam != null
            && ReadsCorrectlyFrom(
                text.forward, text.up, cam.transform.forward, cam.transform.up);
    }
}
