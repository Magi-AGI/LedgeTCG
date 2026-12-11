using UnityEngine;

namespace Magi.LedgeTCG
{
    /// Resolves the unlit shader the placeholder board visuals use, with a
    /// fallback chain instead of a hard dependency on one shader name.
    ///
    /// `Shader.Find` returns null in two very different situations that used
    /// to look identical at the call site — a `new Material(null)` throw:
    ///   * the player was built without the URP Unlit shader (nothing in the
    ///     project references it as an asset, so the build can strip it), and
    ///   * any `-nographics` run, where Shader.Find always fails.
    /// Both now degrade to a built-in shader, or to a logged warning and a
    /// default material, rather than aborting board construction part-way.
    public static class LedgeShaderFallback
    {
        /// Ordered by preference: the URP shader the board is authored
        /// against, then built-in shaders that are always available.
        private static readonly string[] Candidates =
        {
            "Universal Render Pipeline/Unlit",
            "Unlit/Color",
            "Sprites/Default",
        };

        private static Shader cached;
        private static bool resolved;

        /// First available candidate, or null if none resolve (headless).
        /// Cached, and logs at most one line per process.
        public static Shader ResolveUnlit()
        {
            if (resolved) return cached;
            resolved = true;

            foreach (var name in Candidates)
            {
                var shader = Shader.Find(name);
                if (shader == null) continue;
                cached = shader;
                if (name != Candidates[0])
                {
                    Debug.LogWarning($"[LedgeShaderFallback] '{Candidates[0]}' unavailable; "
                                     + $"falling back to '{name}'.");
                }
                return cached;
            }

            Debug.LogWarning("[LedgeShaderFallback] No unlit shader resolved ("
                             + string.Join(", ", Candidates)
                             + "); board visuals will use default materials. "
                             + "Expected under -nographics.");
            return null;
        }
    }
}
