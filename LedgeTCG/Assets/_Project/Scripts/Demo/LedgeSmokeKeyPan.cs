using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Magi.LedgeTCG.Demo
{
    /// Smoke-run helper (v11): frames the view the way a player now does,
    /// with W/A/S/D instead of v8's middle-drag. Holds the keys that slide
    /// `point` toward `goal` until it sits within `tolerance` pixels, the
    /// view stops moving (the board clamp), or `maxSeconds` of real time
    /// pass. It only queues keyboard state; the production LedgeBoardZoom
    /// does all the moving, exactly as it would for Lake's keyboard.
    ///
    /// Steering works at any heading because the keys are camera-relative:
    /// W always slides the board DOWN the screen and D always slides it LEFT.
    public static class LedgeSmokeKeyPan
    {
        /// Frames without camera movement, while keys are held, that count as
        /// "the board clamp stopped us".
        public const int StillFramesToStop = 30;

        public static IEnumerator Toward(
            Keyboard keyboard, LedgeBoardZoom zoom, Func<Vector2> point, Vector2 goal,
            float tolerance, float maxSeconds, Action<string> log = null)
        {
            var keys = new List<Key>(2);
            float until = Time.realtimeSinceStartup + maxSeconds;
            int still = 0, frames = 0;
            var last = zoom.Center;
            string why = "timed out";
            while (Time.realtimeSinceStartup < until)
            {
                var e = goal - point();
                if (Mathf.Abs(e.x) <= tolerance && Mathf.Abs(e.y) <= tolerance) { why = "on target"; break; }
                keys.Clear();
                if (e.y < -tolerance) keys.Add(Key.W);        // above the goal: slide the board down
                else if (e.y > tolerance) keys.Add(Key.S);
                if (e.x < -tolerance) keys.Add(Key.D);        // right of the goal: slide the board left
                else if (e.x > tolerance) keys.Add(Key.A);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys.ToArray()));
                yield return null;
                frames++;
                still = (zoom.Center - last).sqrMagnitude < 1e-12f ? still + 1 : 0;
                last = zoom.Center;
                if (still >= StillFramesToStop) { why = "held at the edge of the board"; break; }
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            yield return null;
            log?.Invoke($"key-pan framing: {why} after {frames} frames, point {point():F0} goal {goal:F0}");
        }

        /// Holds `keys` for `seconds` of real time (at least one frame).
        public static IEnumerator Hold(Keyboard keyboard, Key[] keys, float seconds)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
            float until = Time.realtimeSinceStartup + seconds;
            do { yield return null; } while (Time.realtimeSinceStartup < until);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
            yield return null;
        }
    }
}
