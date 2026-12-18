using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JetCombat.Camera
{
    /// <summary>
    /// Shared reusable 360-degree RMB + right-stick orbit, scroll zoom, 5s idle auto-orbit,
    /// SmoothDamp follow, and ground-clamped camera rig used by Showcase and Ejection cameras.
    /// </summary>
    [Serializable]
    public class OrbitCameraRig
    {
        public float minDistance = 4f;
        public float maxDistance = 40f;
        public float minPitch = -25f;
        public float maxPitch = 65f;
        public float orbitSensitivity = 0.25f;
        public float stickSensitivityDegPerSec = 95f;
        public float zoomSensitivity = 2.5f;
        public float autoOrbitDelay = 5.0f;
        public float autoOrbitSpeed = 5.0f;
        public float followSmoothTime = 0.20f;
        public float rotationSmoothTime = 0.25f;

        private float currentYaw;
        private float currentPitch;
        private float targetDistance;
        private float currentDistance;
        private float idleTimer;
        private Vector3 smoothedTarget;
        private Vector3 smoothedTargetVel;
        private Quaternion smoothedRotation = Quaternion.identity;

        public float CurrentYaw => currentYaw;
        public float CurrentPitch => currentPitch;
        public float CurrentDistance => currentDistance;

        public void Reset(Vector3 initialTarget, float yawDeg, float pitchDeg, float distance, Quaternion initialRot)
        {
            currentYaw = yawDeg;
            currentPitch = Mathf.Clamp(pitchDeg, minPitch, maxPitch);
            targetDistance = Mathf.Clamp(distance, minDistance, maxDistance);
            currentDistance = targetDistance;
            idleTimer = 0f;
            smoothedTarget = initialTarget;
            smoothedTargetVel = Vector3.zero;
            smoothedRotation = initialRot;
        }

        public void UpdateInput(float dt)
        {
            bool anyInput = false;

            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                if (mouse.rightButton.isPressed)
                {
                    Vector2 delta = mouse.delta.ReadValue();
                    if (delta.sqrMagnitude > 0.001f)
                    {
                        currentYaw += delta.x * orbitSensitivity;
                        currentPitch = Mathf.Clamp(currentPitch - delta.y * orbitSensitivity, minPitch, maxPitch);
                        anyInput = true;
                    }
                }

                float scrollY = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scrollY) > 0.01f)
                {
                    targetDistance = Mathf.Clamp(targetDistance - Mathf.Sign(scrollY) * zoomSensitivity, minDistance, maxDistance);
                    anyInput = true;
                }
            }

            // Joystick / Gamepad right stick orbit
            Gamepad gp = Gamepad.current;
            if (gp != null)
            {
                Vector2 stick = gp.rightStick.ReadValue();
                if (stick.sqrMagnitude > 0.02f)
                {
                    currentYaw += stick.x * stickSensitivityDegPerSec * dt;
                    currentPitch = Mathf.Clamp(currentPitch - stick.y * stickSensitivityDegPerSec * dt, minPitch, maxPitch);
                    anyInput = true;
                }
            }
            else if (Joystick.current != null)
            {
                var joy = Joystick.current;
                float rx = joy.twist != null ? joy.twist.ReadValue() : 0f;
                float ry = 0f;
                var zCtrl = joy.TryGetChildControl<UnityEngine.InputSystem.Controls.AxisControl>("rz");
                if (zCtrl != null) ry = zCtrl.ReadValue();
                if (Mathf.Abs(rx) > 0.15f || Mathf.Abs(ry) > 0.15f)
                {
                    currentYaw += rx * stickSensitivityDegPerSec * dt;
                    currentPitch = Mathf.Clamp(currentPitch - ry * stickSensitivityDegPerSec * dt, minPitch, maxPitch);
                    anyInput = true;
                }
            }

            if (anyInput) idleTimer = 0f;
            else idleTimer += dt;

            if (idleTimer >= autoOrbitDelay)
            {
                currentYaw += autoOrbitSpeed * dt;
            }

            currentDistance = Mathf.Lerp(currentDistance, targetDistance, 1f - Mathf.Exp(-10f * dt));
        }

        public void EvaluatePose(
            Vector3 targetWorldPos,
            float baseYawOffset,
            float dt,
            float minGroundY,
            out Vector3 camPos,
            out Quaternion camRot,
            bool useSmoothFollow = true)
        {
            smoothedTarget = useSmoothFollow
                ? Vector3.SmoothDamp(smoothedTarget, targetWorldPos, ref smoothedTargetVel, followSmoothTime, Mathf.Infinity, dt)
                : targetWorldPos;

            Quaternion orbitRot = Quaternion.Euler(currentPitch, baseYawOffset + currentYaw, 0f);
            Vector3 desiredPos = smoothedTarget - (orbitRot * Vector3.forward) * currentDistance;

            // Terrain & surface collision check so camera never clips below ground
            if (Physics.Raycast(smoothedTarget + Vector3.up * 0.5f, (desiredPos - smoothedTarget).normalized, out RaycastHit hit, currentDistance, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.distance > 1.2f)
                {
                    desiredPos = smoothedTarget + (desiredPos - smoothedTarget).normalized * (hit.distance - 0.5f);
                }
            }

            if (desiredPos.y < minGroundY) desiredPos.y = minGroundY;

            camPos = desiredPos;
            Vector3 lookDir = (smoothedTarget - camPos);
            Quaternion targetRot = lookDir.sqrMagnitude > 0.001f ? Quaternion.LookRotation(lookDir.normalized, Vector3.up) : orbitRot;

            if (useSmoothFollow && rotationSmoothTime > 0.01f)
            {
                smoothedRotation = Quaternion.Slerp(smoothedRotation, targetRot, 1f - Mathf.Exp(-dt / rotationSmoothTime));
                camRot = smoothedRotation;
            }
            else
            {
                smoothedRotation = targetRot;
                camRot = targetRot;
            }
        }
    }
}
