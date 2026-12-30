using System;
using GHPC.Player.Interfaces;
using GHPC.Utility;
using GhpcDestruction.Logic;
using HarmonyLib;
using UnityEngine;
using GameCamera = GHPC.Camera.BufferedCameraFollow;

namespace GhpcDestruction.Runtime
{
    /// <summary>
    /// The game has a free camera (F3) that also works while paused, which is the way to look at damage during a battle. By itself the wheel
    /// changes its speed and Shift with the wheel zooms. Here the wheel zooms, Shift flies fast, and Shift with the wheel changes the speed.
    /// The game still does all the moving; only the numbers it works with are lent to it for one call.
    /// </summary>
    [HarmonyPatch(typeof(GameCamera), "DoFreeFlyMotion")]
    static class FreeCamera
    {
        // While paused the game moves this camera twice in every frame. The wheel must count once, or each click would zoom twice as far as normal.
        static int _frame = -1;

        internal struct Lent { public bool On; public float Speed, Sensitivity; public Vector2 Fov; }

        static void Prefix(GameCamera __instance, ref float ___fovTarget, IPlayerInputState ___playerInputState, out Lent __state)
        {
            __state = default;
            try
            {
                var input = InputUtil.MainPlayer;
                if (!Settings.FreeCamera || input == null || ___playerInputState.SuspendCameraInputs) return;
                bool fast = input.GetButton("LeftShift"); float clicks = _frame == Time.frameCount ? 0 : input.GetAxis("Mouse ScrollWheel"); _frame = Time.frameCount;
                Vector2 speeds = __instance.freeCamSpeedRange, fov = __instance.fovRange;
                float speed = __instance.freeFlySpeed;
                if (fast) speed = (float)FreeFlight.Speed(speed, clicks, speeds.x, speeds.y);
                __state = new Lent { On = true, Speed = speed, Sensitivity = __instance.freeCamSpeedSensitivity, Fov = fov };
                // With Shift the game zooms on the wheel: leave it no room. Without Shift it changes the speed: make that do nothing.
                if (fast) __instance.fovRange = new Vector2(___fovTarget, ___fovTarget);
                else ___fovTarget = (float)FreeFlight.Zoom(___fovTarget, clicks, fov.x, fov.y);
                __instance.freeCamSpeedSensitivity = 0;
                __instance.freeFlySpeed = fast ? (float)FreeFlight.Fast(speed, Settings.FreeCameraBoost, speeds.y) : speed;
            }
            catch (Exception e) { Plugin.Report("free camera", e); }
        }

        /// <summary>A finalizer also runs when the game itself fails half way, so the numbers always go back.</summary>
        static void Finalizer(GameCamera __instance, Lent __state)
        {
            if (!__state.On) return;
            __instance.freeFlySpeed = __state.Speed; __instance.freeCamSpeedSensitivity = __state.Sensitivity; __instance.fovRange = __state.Fov;
        }
    }
}
