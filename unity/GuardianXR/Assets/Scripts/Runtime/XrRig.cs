using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace Guardian.XR
{
    /// <summary>
    /// Head and right-controller poses. When no headset is active the camera is left
    /// on its desktop pose. Grip uses hysteresis so a noisy analog value does not chatter.
    /// Losing tracking while the grip is held stays "held" so the shaper invalidates
    /// instead of looking like a deliberate release.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public sealed class XrRig : MonoBehaviour
    {
        public Transform head;
        public Transform rightHand;

        private readonly List<XRInputSubsystem> inputSubsystems = new List<XRInputSubsystem>();
        private bool originApplied;
        private bool gripHeld;
        private bool triggerWasDown;
        private bool bWasDown;
        private Vector3 rightLocalPosition;

        public bool XrActive { get { return XRSettings.isDeviceActive; } }
        public bool RightTracked { get; private set; }
        public bool GripHeld { get { return gripHeld; } }
        public bool TriggerPressedThisFrame { get; private set; }
        public bool BPressedThisFrame { get; private set; }
        public Vector3 RightLocalPosition { get { return rightLocalPosition; } }

        private void Start()
        {
            originApplied = TryFloorOrigin();
        }

        private void Update()
        {
            TriggerPressedThisFrame = false;
            BPressedThisFrame = false;
            if (!originApplied && XrActive)
                originApplied = TryFloorOrigin();
            // The controller model and ray only exist with a headset.
            if (rightHand != null && rightHand.gameObject.activeSelf != XrActive)
                rightHand.gameObject.SetActive(XrActive);
            if (!XrActive)
            {
                RightTracked = false;
                return;
            }
            if (!TryApplyNode(XRNode.CenterEye, head))
                TryApplyNode(XRNode.Head, head);
            ReadRightHand();
        }

        private bool TryFloorOrigin()
        {
            inputSubsystems.Clear();
            SubsystemManager.GetSubsystems(inputSubsystems);
            bool applied = false;
            for (int i = 0; i < inputSubsystems.Count; i++)
            {
                XRInputSubsystem subsystem = inputSubsystems[i];
                if (subsystem != null && subsystem.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor))
                    applied = true;
            }
            return applied;
        }

        private void ReadRightHand()
        {
            InputDevice device = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (!device.isValid)
            {
                // Treat buttons as still held: a reconnecting controller with the trigger
                // already down must not produce a "press" (which could hit Arm).
                RightTracked = false;
                triggerWasDown = true;
                bWasDown = true;
                return;
            }
            Vector3 pos = Vector3.zero;
            Quaternion rot = Quaternion.identity;
            bool gotPose = device.TryGetFeatureValue(CommonUsages.devicePosition, out pos) &&
                           device.TryGetFeatureValue(CommonUsages.deviceRotation, out rot);
            bool tracked;
            bool reportedTracking = device.TryGetFeatureValue(CommonUsages.isTracked, out tracked);
            RightTracked = reportedTracking && tracked;
            // Ignore an untracked zero pose so a lost controller does not jump to the floor.
            if (gotPose && (!reportedTracking || tracked))
            {
                rightLocalPosition = pos;
                if (rightHand != null)
                {
                    rightHand.localPosition = pos;
                    rightHand.localRotation = rot;
                }
            }

            float grip;
            if (device.TryGetFeatureValue(CommonUsages.grip, out grip))
            {
                if (gripHeld)
                {
                    if (grip < 0.4f) gripHeld = false;
                }
                else if (grip > 0.5f)
                {
                    gripHeld = true;
                }
            }

            float trigger;
            bool triggerDown = device.TryGetFeatureValue(CommonUsages.trigger, out trigger) && trigger > 0.6f;
            TriggerPressedThisFrame = triggerDown && !triggerWasDown;
            triggerWasDown = triggerDown;

            bool b;
            if (device.TryGetFeatureValue(CommonUsages.secondaryButton, out b))
            {
                BPressedThisFrame = b && !bWasDown;
                bWasDown = b;
            }
        }

        private static bool TryApplyNode(XRNode node, Transform target)
        {
            if (target == null) return false;
            InputDevice device = InputDevices.GetDeviceAtXRNode(node);
            if (!device.isValid) return false;
            Vector3 pos;
            Quaternion rot;
            if (!device.TryGetFeatureValue(CommonUsages.devicePosition, out pos)) return false;
            if (!device.TryGetFeatureValue(CommonUsages.deviceRotation, out rot)) return false;
            target.localPosition = pos;
            target.localRotation = rot;
            return true;
        }
    }
}
