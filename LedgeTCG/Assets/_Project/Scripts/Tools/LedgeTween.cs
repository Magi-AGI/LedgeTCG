using System;
using System.Collections;
using UnityEngine;

namespace Magi.LedgeTCG
{
    /// Shared coroutine tween primitive matching the LedgeBoardGame convention:
    /// ease-out quad (1 - (1 - t)^2), elapsed accumulated via Time.unscaledDeltaTime.
    /// Call sites drive their own interpolation in onUpdate (Vector3.Lerp,
    /// Quaternion.Slerp, float lerp, etc.) so this stays one primitive.
    public static class LedgeTween
    {
        /// Ticks eased t from 0 to 1 over duration seconds and snaps to 1 at the end.
        /// If duration is zero or negative, invokes onUpdate(1f) once and exits.
        public static IEnumerator Normalized(float duration, Action<float> onUpdate)
        {
            if (onUpdate == null) throw new ArgumentNullException(nameof(onUpdate));
            if (duration <= 0f)
            {
                onUpdate(1f);
                yield break;
            }
            float elapsed = 0f;
            while (elapsed < duration)
            {
                float t = elapsed / duration;
                onUpdate(1f - (1f - t) * (1f - t));
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            onUpdate(1f);
        }
    }
}
