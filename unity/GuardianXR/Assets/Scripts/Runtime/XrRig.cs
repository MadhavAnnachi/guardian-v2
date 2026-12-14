using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.OpenXR.Features.Interactions;
using XRController = UnityEngine.InputSystem.XR.XRController;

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
        private bool selectWasDown;
        private bool bWasDown;
        private bool xWasDown = true;
        private Vector3 rightLocalPosition;

        public bool XrActive { get { return XRSettings.isDeviceActive; } }
        public bool FloorOriginApplied => originApplied;
        public bool XPressedThisFrame { get; private set; }
        public bool HeadTracked { get; private set; }
        public bool RightTracked { get; private set; }
        public bool GripHeld { get { return gripHeld; } }
        public bool RightTriggerHeld { get; private set; }
        public bool RightTriggerPressedThisFrame { get; private set; }
        private bool triggerWasDown;
        public bool SelectPressedThisFrame { get; private set; }
        public bool BPressedThisFrame { get; private set; }
        public Vector3 RightLocalPosition { get { return rightLocalPosition; } }

        public bool TryGetPointerRay(out Ray ray)
        {
            ray = default;
            if (!RightTracked || rightHand == null) return false;

            // The grip's forward axis runs along the handle. Point across it,
            // toward the panel when the controller is held upright.
            ray = new Ray(rightHand.position, -rightHand.up);
            return true;
        }

        private void Start()
        {
            originApplied = TryFloorOrigin();
        }

        private void Update()
        {
            SelectPressedThisFrame = false;
            XPressedThisFrame = false;
            RightTriggerPressedThisFrame = false;
            RightTriggerHeld = false;
            BPressedThisFrame = false;
            if (!originApplied && XrActive)
                originApplied = TryFloorOrigin();
            // The controller model and ray only exist with a headset.
            if (rightHand != null && rightHand.gameObject.activeSelf != XrActive)
                rightHand.gameObject.SetActive(XrActive);
            if (!XrActive)
            {
                xWasDown = true;
                HeadTracked = false;
                triggerWasDown = true;
                selectWasDown = true;
                RightTracked = false;
                return;
            }
            HeadTracked = TryApplyNode(XRNode.CenterEye, head) || TryApplyNode(XRNode.Head, head);
            ReadRightHand();
            InputDevice left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
            bool leftAvailable = left.isValid && (!left.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || tracked);
            bool xDown = !leftAvailable || (left.TryGetFeatureValue(CommonUsages.primaryButton, out bool x) && x);
            XPressedThisFrame = leftAvailable && xDown && !xWasDown;
            xWasDown = xDown;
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
                // Treat buttons as still held: a reconnecting controller with a select control
                // already down must not produce a "press" (which could hit Arm).
                RightTracked = false;
                selectWasDown = true;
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
            RightTracked = gotPose && (!reportedTracking || tracked);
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

            // Quest exposes select controls through its OpenXR controller layout.
            // Keep the generic XR readings available for compatible controllers.
            bool triggerDown = XRController.rightHand switch
            {
                MetaQuestTouchPlusControllerProfile.QuestTouchPlusController touchPlus =>
                    touchPlus.triggerPressed.isPressed,
                OculusTouchControllerProfile.OculusTouchController touch =>
                    touch.triggerPressed.isPressed,
                _ => false
            };
            triggerDown |= (device.TryGetFeatureValue(CommonUsages.trigger, out float trigger) && trigger > 0.6f)
                        || (device.TryGetFeatureValue(CommonUsages.triggerButton, out bool triggerButton) && triggerButton);
            bool primaryDown = XRController.rightHand switch
            {
                MetaQuestTouchPlusControllerProfile.QuestTouchPlusController touchPlus =>
                    touchPlus.primaryButton.isPressed,
                OculusTouchControllerProfile.OculusTouchController touch =>
                    touch.primaryButton.isPressed,
                _ => false
            };
            primaryDown |= device.TryGetFeatureValue(CommonUsages.primaryButton, out bool primary) && primary;
            RightTriggerHeld = RightTracked && triggerDown;
            RightTriggerPressedThisFrame = RightTriggerHeld && !triggerWasDown;
            SelectPressedThisFrame = RightTriggerPressedThisFrame || (RightTracked && primaryDown && !selectWasDown);
            triggerWasDown = !RightTracked || triggerDown;
            selectWasDown = !RightTracked || primaryDown;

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
            if (device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && !tracked) return false;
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
