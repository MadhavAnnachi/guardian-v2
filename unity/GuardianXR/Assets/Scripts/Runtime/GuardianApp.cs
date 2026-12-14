using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Guardian.Core;

namespace Guardian.XR
{
    /// <summary>
    /// Operator shell. Arm is sent only from an explicit button or the R key.
    /// Connect, reconnect, Start, and Awake never arm. The site shows bridge
    /// telemetry, not the local slider, and hides the probe when the link is down.
    /// </summary>
    [DefaultExecutionOrder(0)]
    public sealed class GuardianApp : MonoBehaviour
    {
        public XrRig xrRig;
        public ConsoleHud hud;
        public SiteView site;
        public DesktopOverlay desktopOverlay;
        public PointerVisual pointer;
        public ContentAnchor contentAnchor;
        public UiSounds uiSounds;
        public Transform benchOrigin;
        public Camera desktopCamera;
        public PanelButton[] buttons;

        private OperatorSession session;
        private TargetShaper shaper;
        private BridgeClient client;
        private readonly LatencyHistory latency = new LatencyHistory(1024);
        private float desktopSlider = 0.1f;
        private bool holdToCommand;
        private string lastReply = "";
        private string loggedError;
        private bool quitHandled;
        private bool lastXr;
        private bool physicalInput;
        private bool appFocused = true;
        private bool appPaused;
        private float sceneDragDistance;
        private long? seenSeq;
        private string lastArm;

        private void Awake()
        {
            session = new OperatorSession(OperatorSession.NewId(new System.Random()));
            shaper = new TargetShaper();
            client = new BridgeClient();
            // Post-processing (tonemapping, bloom) is a desktop-only finish; on the headset it costs frame time.
            if (desktopCamera != null && Application.isMobilePlatform)
            {
                var cameraData = desktopCamera.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                if (cameraData != null) cameraData.renderPostProcessing = false;
            }
            string bridgeUrl = GuardianConfig.LoadBridgeUrl();
            if (desktopOverlay != null)
            {
                desktopOverlay.SetUrl(bridgeUrl);
                if (desktopOverlay.reconnectButton != null)
                    desktopOverlay.reconnectButton.onClick.AddListener(Reconnect);
            }
            Debug.Log("Guardian bridge URL: " + bridgeUrl);
            client.Start(bridgeUrl);
        }

        private void Update()
        {
            if (session == null || shaper == null || client == null) return;
            float dt = Time.deltaTime;
            bool xr = xrRig != null && xrRig.XrActive;
            if (xr != lastXr)
            {
                // Headset started or stopped: stop, disarm and require a fresh press in the new mode.
                bool enteredDesktop = !xr;
                lastXr = xr;
                holdToCommand = false;
                EndSceneDrag();
                StopCommanding();
                if (enteredDesktop && contentAnchor != null) contentAnchor.ResetOrigin();
            }
            if (appPaused || !appFocused)
            {
                // Not in front (Quest system menu, other window): only disabled targets go out, no
                // input is read and the latch from StopCommanding stays set until we are back.
                string idle = session.TickTarget(new ShapedTarget { Target = shaper.Current, Enabled = false }, dt);
                if (idle != null) client.Send(idle);
                DrainReplies();
                NoteBridgeError();
                Render(xr);
                return;
            }
            if (contentAnchor != null)
            {
                bool commanding = xr && (contentAnchor.IsDragging || xrRig.GripHeld);
                bool headValid = xr && xrRig.HeadTracked;
                if (xr && xrRig.XPressedThisFrame && !commanding)
                {
                    StopCommanding();
                    contentAnchor.PlaceInView();
                }
                Vector3? pointing = xr && xrRig.TryGetPointerRay(out Ray controllerRay)
                    ? controllerRay.direction : (Vector3?)null;
                contentAnchor.Tick(dt, xr, commanding, xrRig != null ? xrRig.head : null,
                                   headValid, xr && xrRig.FloorOriginApplied, pointing);
            }
            bool dragging = xr && UpdateSceneDrag();
            if (!dragging)
            {
                PollPointer(xr);
                dragging = contentAnchor != null && contentAnchor.IsDragging;
                if (!dragging) PollExplicitCommands(xr);
            }

            ShapedTarget shaped = dragging
                ? new ShapedTarget { Target = shaper.Current, Enabled = false }
                : xr ? UpdateXr(dt) : UpdateDesktop(dt);
            if (shaped.Invalidated)
                SendAll(session.Invalidate(shaper.Current));
            string targetMsg = session.TickTarget(shaped, dt);
            if (targetMsg != null) client.Send(targetMsg);

            UpdateHover(xr);
            DrainReplies();
            NoteBridgeError();
            Render(xr);
        }

        private bool UpdateSceneDrag()
        {
            if (contentAnchor == null || !contentAnchor.IsDragging) return false;
            if (!xrRig.RightTriggerHeld || !xrRig.TryGetPointerRay(out Ray pointerRay))
            {
                EndSceneDrag();
                return false;
            }
            contentAnchor.Drag(pointerRay.GetPoint(sceneDragDistance));
            return true;
        }

        private void EndSceneDrag()
        {
            if (contentAnchor != null) contentAnchor.EndDrag();
        }

        private ShapedTarget UpdateXr(float dt)
        {
            if (client.TryGetLatest(out var telemetry, out var age) &&
                age <= StatusFormatter.StaleTelemetrySeconds &&
                StatusFormatter.Kind(telemetry, true, age) != SourceKind.Disconnected)
            {
                bool physical = telemetry.Source == "QNX_LIVE_PHYSICAL";
                if (physical != physicalInput && xrRig.GripHeld)
                {
                    shaper.Latch();
                    SendAll(session.Invalidate(shaper.Current));
                }
                physicalInput = physical;
            }

            double displacement = physicalInput ? HandPitchDisplacement() : HandDisplacement();
            return shaper.UpdateRelative(xrRig.GripHeld, xrRig.RightTracked, displacement, dt,
                                         physicalInput ? 0.5 : (double?)null,
                                         physicalInput ? 0.0025 : (double?)null);
        }

        private double HandPitchDisplacement()
        {
            if (!xrRig.TryGetPointerRay(out Ray ray)) return double.NaN;
            return TargetShaper.PitchDisplacement(Vector3.Dot(ray.direction, Vector3.down));
        }

        private double HandDisplacement()
        {
            if (xrRig.rightHand == null) return double.NaN;
            Vector3 axis = benchOrigin != null ? benchOrigin.TransformDirection(Vector3.right) : Vector3.right;
            if (axis.sqrMagnitude < 1e-8f) return double.NaN;
            axis.Normalize();
            return Vector3.Dot(xrRig.rightHand.position, axis);
        }

        private ShapedTarget UpdateDesktop(float dt)
        {
            if (!TextFieldFocused())
            {
                // Down and scroll-down deepen (norm increases). Up and scroll-up retract.
                if (Held(Key.DownArrow)) desktopSlider += 0.5f * dt;
                if (Held(Key.UpArrow)) desktopSlider -= 0.5f * dt;
                Mouse mouse = Mouse.current;
                float wheel = mouse != null ? mouse.scroll.ReadValue().y : 0f;
                if (wheel > 0f) desktopSlider -= 0.05f;
                else if (wheel < 0f) desktopSlider += 0.05f;
            }
            desktopSlider = Clamp01(desktopSlider);
            bool held = holdToCommand || (!TextFieldFocused() && Held(Key.Space));
            return shaper.UpdateAbsolute(held, desktopSlider, dt);
        }

        private void PollExplicitCommands(bool xr)
        {
            if (xr && xrRig.BPressedThisFrame)
                SendCommand(session.RequestDisarm());
            if (TextFieldFocused()) return;
            if (Pressed(Key.X)) SendCommand(session.RequestDisarm());
            if (Pressed(Key.R)) SendCommand(session.RequestArm());
            if (!xr && Pressed(Key.H)) holdToCommand = !holdToCommand;
            if (!xr && Pressed(Key.F2) && desktopOverlay != null) desktopOverlay.ToggleBridge();
            if (Pressed(Key.Digit0) || Pressed(Key.Numpad0)) SendPreset(0);
            if (Pressed(Key.Digit1) || Pressed(Key.Numpad1)) SendPreset(1);
            if (Pressed(Key.Digit2) || Pressed(Key.Numpad2)) SendPreset(2);
            if (Pressed(Key.Digit3) || Pressed(Key.Numpad3)) SendPreset(3);
            if (Pressed(Key.Digit4) || Pressed(Key.Numpad4)) SendPreset(4);
            if (Pressed(Key.Digit5) || Pressed(Key.Numpad5)) SendPreset(5);
            if (Pressed(Key.Digit6) || Pressed(Key.Numpad6)) SendPreset(6);
            if (Pressed(Key.Digit7) || Pressed(Key.Numpad7)) SendPreset(7);
            if (Pressed(Key.Digit8) || Pressed(Key.Numpad8)) SendPreset(8);
            if (Pressed(Key.Digit9) || Pressed(Key.Numpad9)) SendPreset(9);
        }

        private void SendPreset(int index)
        {
            if (index < 0 || index >= BridgeProtocol.FaultPresets.Length) return;
            SendCommand(session.SetFaultPreset(BridgeProtocol.FaultPresets[index]));
        }

        private void PollPointer(bool xr)
        {
            if (xr)
            {
                if (xrRig.SelectPressedThisFrame && xrRig.TryGetPointerRay(out Ray pointerRay))
                    TryPress(pointerRay, xrRig.RightTriggerPressedThisFrame);
                return;
            }
            Mouse pointerMouse = Mouse.current;
            if (pointerMouse == null || !pointerMouse.leftButton.wasPressedThisFrame || desktopCamera == null) return;
            if (IsPointerOverUi()) return;
            Vector2 mouse = pointerMouse.position.ReadValue();
            TryPress(desktopCamera.ScreenPointToRay(new Vector3(mouse.x, mouse.y, 0f)));
        }

        private void UpdateHover(bool xr)
        {
            ClearHover();
            Ray ray = default;
            bool showRay = xr && xrRig != null && xrRig.TryGetPointerRay(out ray);
            bool haveRay = showRay;
            if (!xr && desktopCamera != null && Mouse.current != null && !IsPointerOverUi())
            {
                Vector2 mouse = Mouse.current.position.ReadValue();
                ray = desktopCamera.ScreenPointToRay(new Vector3(mouse.x, mouse.y, 0f));
                haveRay = true;
            }
            bool hasHit = false;
            bool hitButton = false;
            Vector3 point = default(Vector3);
            if (haveRay)
            {
                RaycastHit hit;
                if (Physics.Raycast(ray, out hit, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    hasHit = true;
                    point = hit.point;
                    PanelButton button = ButtonOn(hit.collider);
                    if (button != null)
                    {
                        hitButton = true;
                        button.SetHover(true);
                    }
                }
            }
            if (pointer != null)
                pointer.Show(showRay, ray.origin, ray.direction, hasHit, point, hitButton);
        }

        private void ClearHover()
        {
            if (buttons == null) return;
            for (int i = 0; i < buttons.Length; i++)
            {
                if (buttons[i] != null) buttons[i].SetHover(false);
            }
        }

        private void TryPress(Ray ray, bool triggerPressed = false)
        {
            RaycastHit hit;
            if (!Physics.Raycast(ray, out hit, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                return;
            PanelButton button = ButtonOn(hit.collider);
            if (button == null) return;
            if (button.action == "move")
            {
                if (triggerPressed && contentAnchor != null && contentAnchor.BeginDrag(hit.point))
                {
                    sceneDragDistance = hit.distance;
                    StopCommanding();
                    button.Pulse();
                }
                return;
            }
            Activate(button);
        }

        private static PanelButton ButtonOn(Collider collider)
        {
            if (collider == null) return null;
            PanelButton button = collider.GetComponent<PanelButton>();
            if (button == null) button = collider.GetComponentInParent<PanelButton>();
            return button;
        }

        private void Activate(PanelButton button)
        {
            button.Pulse();
            string action = button.action;
            if (action == "arm") SendCommand(session.RequestArm());
            else if (action == "disarm") SendCommand(session.RequestDisarm());
            else if (action != null && action.StartsWith("preset:"))
            {
                string preset = action.Substring("preset:".Length);
                if (System.Array.IndexOf(BridgeProtocol.FaultPresets, preset) < 0)
                {
                    lastReply = "error: unknown preset";
                    return;
                }
                SendCommand(session.SetFaultPreset(preset));
            }
        }

        private void SendCommand(string json)
        {
            if (json == null || client == null) return;
            if (!client.Send(json)) lastReply = "not sent (no bridge)";
        }

        /// <summary>Stop messages go ahead of anything still queued (pending motion is dropped).</summary>
        private void SendAll(string[] messages)
        {
            if (messages == null || client == null) return;
            client.SendStop(messages);
        }

        private void DrainReplies()
        {
            BridgeReply reply;
            while (client.TryDequeueReply(out reply))
            {
                if (reply == null) continue;
                if (reply.Type == "error")
                    lastReply = "error: " + reply.Reason;
                else if (reply.Type == "ack")
                {
                    string name = string.IsNullOrEmpty(reply.For) ? "ack" : reply.For;
                    lastReply = reply.Ok ? name + ": ok" : name + ": refused (" + reply.Reason + ")";
                }
            }
        }

        private void NoteBridgeError()
        {
            string err = client.LastError;
            if (string.IsNullOrEmpty(err))
            {
                loggedError = null;
                return;
            }
            if (err == loggedError) return;
            loggedError = err;
            Debug.LogWarning("Guardian bridge: " + err);
        }

        private void Render(bool xr)
        {
            Telemetry telemetry;
            double age;
            if (!client.TryGetLatest(out telemetry, out age))
            {
                telemetry = null;
                age = 0;
            }
            bool connected = client.Connected;
            // Side effects (latency graph, disarm alarm) only from telemetry that is current and from a known source.
            bool current = StatusFormatter.Kind(telemetry, connected, age) != SourceKind.Disconnected;
            FeedLatency(current ? telemetry : null);
            NoteArm(current ? telemetry : null);
            ConsoleState state = ConsoleModel.Build(telemetry, connected, age);
            if (hud != null) hud.Apply(state, telemetry, latency, Time.unscaledTimeAsDouble, lastReply);
            if (site != null) site.Apply(state, telemetry);
            if (desktopOverlay != null)
            {
                desktopOverlay.SetDesktop(!xr);
                bool commanding = !xr && (holdToCommand || (!TextFieldFocused() && Held(Key.Space)));
                desktopOverlay.SetStatus(shaper.Current, commanding);
            }
        }

        private void FeedLatency(Telemetry telemetry)
        {
            if (telemetry == null || !telemetry.Seq.HasValue) return;
            if (seenSeq.HasValue && seenSeq.Value == telemetry.Seq.Value) return;
            seenSeq = telemetry.Seq;
            latency.Add(Time.unscaledTimeAsDouble, telemetry.InfoAgeMs);
        }

        private void NoteArm(Telemetry telemetry)
        {
            string arm = telemetry != null ? telemetry.ArmState : null;
            if ((lastArm == "ARMED" || lastArm == "FADING") && arm == "DISARMED" && uiSounds != null)
                uiSounds.PlayAlert();
            lastArm = arm;
        }

        private void OnApplicationPause(bool pause)
        {
            appPaused = pause;
            if (!pause) return;
            EndSceneDrag();
            holdToCommand = false;
            StopCommanding();
        }

        private void OnApplicationFocus(bool focus)
        {
            appFocused = focus;
            if (focus) return;
            EndSceneDrag();
            // A window or headset app that is not in front must not keep commanding motion.
            holdToCommand = false;
            StopCommanding();
        }

        /// <summary>
        /// Pause, focus loss or input mode change, desktop or headset. Latch the shaper so
        /// enabled=true cannot resume until the grip / Space is released, then disarm.
        /// </summary>
        private void StopCommanding()
        {
            if (session == null || shaper == null) return;
            shaper.Latch();
            SendAll(session.Invalidate(shaper.Current));
        }

        private void OnDisable()
        {
            // A disabled controller stops updating: treat it like losing focus (stop, latch, disarm).
            if (quitHandled) return;
            holdToCommand = false;
            StopCommanding();
        }

        private void OnApplicationQuit()
        {
            if (quitHandled) return;
            quitHandled = true;
            if (session != null && shaper != null)
                SendAll(session.Invalidate(shaper.Current));
            if (client != null)
                client.FlushBestEffort(TimeSpan.FromMilliseconds(250));
        }

        private void OnDestroy()
        {
            if (client == null) return;
            client.Dispose();
            client = null;
        }

        private void Reconnect()
        {
            string raw = desktopOverlay != null ? desktopOverlay.Url : "";
            string trimmed = raw == null ? "" : raw.Trim();
            if (!GuardianConfig.IsWsUrl(trimmed))
            {
                lastReply = "error: bridge URL must be ws://";
                return;
            }
            GuardianConfig.SaveOverride(trimmed);
            if (desktopOverlay != null) desktopOverlay.SetUrl(trimmed);
            client.Start(trimmed);
        }

        private static bool IsPointerOverUi()
        {
            EventSystem events = EventSystem.current;
            if (events == null) return false;
            Mouse mouse = Mouse.current;
            if (mouse == null) return events.IsPointerOverGameObject();
            return events.IsPointerOverGameObject(mouse.deviceId);
        }

        /// <summary>True while the bridge URL field is focused or selected, so typing never fires R/X/H shortcuts.</summary>
        private bool TextFieldFocused()
        {
            if (desktopOverlay == null) return false;
            if (desktopOverlay.UrlFocused) return true;
            EventSystem events = EventSystem.current;
            return events != null && desktopOverlay.urlField != null &&
                   events.currentSelectedGameObject == desktopOverlay.urlField.gameObject;
        }

        private static bool Held(Key key)
        {
            Keyboard kb = Keyboard.current;
            return kb != null && kb[key].isPressed;
        }

        private static bool Pressed(Key key)
        {
            Keyboard kb = Keyboard.current;
            return kb != null && kb[key].wasPressedThisFrame;
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }
    }
}
