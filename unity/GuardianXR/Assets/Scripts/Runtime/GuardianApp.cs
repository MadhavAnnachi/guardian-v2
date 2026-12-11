using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Guardian.Core;

namespace Guardian.XR
{
    /// <summary>
    /// Operator shell. Arm is sent only from an explicit button or the R key.
    /// Connect, reconnect, Start, and Awake never arm. The bench shows bridge
    /// telemetry, not the local slider, and hides it when the link is down.
    /// </summary>
    [DefaultExecutionOrder(0)]
    public sealed class GuardianApp : MonoBehaviour
    {
        public XrRig xrRig;
        public BenchView benchView;
        public StatusPanel statusPanel;
        public Transform benchOrigin;
        public Camera desktopCamera;
        public LineRenderer handRay;

        private OperatorSession session;
        private TargetShaper shaper;
        private BridgeClient client;
        private float desktopSlider = 0.1f;
        private bool holdToCommand;
        private string lastReply = "";
        private string bannerText = "";
        private string urlField = "";
        private string loggedError;
        private Rect windowRect = new Rect(12f, 12f, 440f, 268f);
        private bool quitHandled;
        private bool lastXr;
        private bool appFocused = true;
        private bool appPaused;

        private void Awake()
        {
            session = new OperatorSession(OperatorSession.NewId(new System.Random()));
            shaper = new TargetShaper();
            client = new BridgeClient();
            string bridgeUrl = GuardianConfig.LoadBridgeUrl();
            urlField = bridgeUrl;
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
                lastXr = xr;
                holdToCommand = false;
                StopCommanding();
            }
            if (appPaused || !appFocused)
            {
                // Not in front (Quest system menu, other window): only disabled targets go out, no
                // input is read and the latch from StopCommanding stays set until we are back.
                string idle = session.TickTarget(new ShapedTarget { Target = shaper.Current, Enabled = false }, dt);
                if (idle != null) client.Send(idle);
                DrainReplies();
                NoteBridgeError();
                Render();
                return;
            }
            ShapedTarget shaped = xr ? UpdateXr(dt) : UpdateDesktop(dt);
            if (shaped.Invalidated)
                SendAll(session.Invalidate(shaper.Current));
            string targetMsg = session.TickTarget(shaped, dt);
            if (targetMsg != null) client.Send(targetMsg);

            PollExplicitCommands(xr);
            PollPointer(xr);
            UpdateHandRay(xr);
            DrainReplies();
            NoteBridgeError();
            Render();
        }

        private ShapedTarget UpdateXr(float dt)
        {
            double displacement = HandDisplacement();
            return shaper.UpdateRelative(xrRig.GripHeld, xrRig.RightTracked, displacement, dt);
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
                if (Held(Key.UpArrow)) desktopSlider += 0.5f * dt;
                if (Held(Key.DownArrow)) desktopSlider -= 0.5f * dt;
                // Scroll units differ by platform; one step per frame with scroll, by sign.
                Mouse mouse = Mouse.current;
                float wheel = mouse != null ? mouse.scroll.ReadValue().y : 0f;
                if (wheel > 0f) desktopSlider += 0.05f;
                else if (wheel < 0f) desktopSlider -= 0.05f;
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
            if (Pressed(Key.Digit0) || Pressed(Key.Numpad0)) SendPreset(0);
            if (Pressed(Key.Digit1) || Pressed(Key.Numpad1)) SendPreset(1);
            if (Pressed(Key.Digit2) || Pressed(Key.Numpad2)) SendPreset(2);
            if (Pressed(Key.Digit3) || Pressed(Key.Numpad3)) SendPreset(3);
            if (Pressed(Key.Digit4) || Pressed(Key.Numpad4)) SendPreset(4);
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
                if (xrRig.TriggerPressedThisFrame && xrRig.RightTracked && xrRig.rightHand != null)
                    TryPress(new Ray(xrRig.rightHand.position, xrRig.rightHand.forward));
                return;
            }
            Mouse pointer = Mouse.current;
            if (pointer == null || !pointer.leftButton.wasPressedThisFrame || desktopCamera == null) return;
            Vector2 mouse = pointer.position.ReadValue();
            Vector2 gui = new Vector2(mouse.x, Screen.height - mouse.y);
            if (windowRect.Contains(gui)) return;
            TryPress(desktopCamera.ScreenPointToRay(new Vector3(mouse.x, mouse.y, 0f)));
        }

        private void TryPress(Ray ray)
        {
            RaycastHit hit;
            if (!Physics.Raycast(ray, out hit, 8f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                return;
            PanelButton button = hit.collider.GetComponent<PanelButton>();
            if (button == null) button = hit.collider.GetComponentInParent<PanelButton>();
            if (button == null) return;
            Activate(button);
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

        private void Render()
        {
            Telemetry telemetry;
            double age;
            if (!client.TryGetLatest(out telemetry, out age))
            {
                telemetry = null;
                age = 0;
            }
            bool connected = client.Connected;
            SourceKind kind = StatusFormatter.Kind(telemetry, connected, age);
            bannerText = StatusFormatter.Banner(telemetry, connected, age);
            if (statusPanel != null)
                statusPanel.Render(telemetry, connected, age, lastReply);
            if (benchView == null) return;
            if (kind == SourceKind.Disconnected || telemetry == null)
                benchView.Show(null, null, kind, null);
            else
                benchView.Show(telemetry.TargetNorm, telemetry.PositionNorm, kind, telemetry.ArmState);
        }

        private void UpdateHandRay(bool xr)
        {
            if (handRay == null) return;
            bool show = xr && xrRig != null && xrRig.rightHand != null;
            handRay.enabled = show;
            if (!show) return;
            handRay.useWorldSpace = true;
            Transform hand = xrRig.rightHand;
            if (handRay.positionCount != 2) handRay.positionCount = 2;
            handRay.SetPosition(0, hand.position);
            handRay.SetPosition(1, hand.position + hand.forward * 3f);
        }

        private void OnApplicationPause(bool pause)
        {
            appPaused = pause;
            if (!pause) return;
            holdToCommand = false;
            StopCommanding();
        }

        private void OnApplicationFocus(bool focus)
        {
            appFocused = focus;
            if (focus) return;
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

        private void OnGUI()
        {
            if (xrRig != null && xrRig.XrActive) return;
            if (session == null || client == null) return;
            windowRect = GUILayout.Window(0x4758, windowRect, DrawDesktopWindow, "Guardian");
        }

        private void DrawDesktopWindow(int id)
        {
            GUILayout.Label(string.IsNullOrEmpty(bannerText) ? "WAITING FOR TELEMETRY" : bannerText);
            GUILayout.BeginHorizontal();
            urlField = GUILayout.TextField(urlField ?? "", GUILayout.MinWidth(200f));
            if (GUILayout.Button("Reconnect", GUILayout.Width(96f)))
                Reconnect();
            GUILayout.EndHorizontal();
            GUILayout.Label("target " + desktopSlider.ToString("0.00"));
            desktopSlider = Clamp01(GUILayout.HorizontalSlider(desktopSlider, 0f, 1f));
            holdToCommand = GUILayout.Toggle(holdToCommand, "hold to command");
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Arm")) SendCommand(session.RequestArm());
            if (GUILayout.Button("Disarm")) SendCommand(session.RequestDisarm());
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Healthy")) SendCommand(session.SetFaultPreset("healthy"));
            if (GUILayout.Button("100 ms")) SendCommand(session.SetFaultPreset("delay_100ms"));
            if (GUILayout.Button("200 ms")) SendCommand(session.SetFaultPreset("delay_200ms"));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("300 ms")) SendCommand(session.SetFaultPreset("delay_300ms"));
            if (GUILayout.Button("Dropout")) SendCommand(session.SetFaultPreset("dropout"));
            GUILayout.EndHorizontal();
            GUI.DragWindow(new Rect(0f, 0f, 10000f, 18f));
        }

        private void Reconnect()
        {
            string trimmed = urlField == null ? "" : urlField.Trim();
            if (!GuardianConfig.IsWsUrl(trimmed))
            {
                lastReply = "error: bridge URL must be ws://";
                return;
            }
            GuardianConfig.SaveOverride(trimmed);
            urlField = trimmed;
            client.Start(trimmed);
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

        private static bool TextFieldFocused()
        {
            return GUIUtility.keyboardControl != 0;
        }

        private static float Clamp01(float v)
        {
            if (v < 0f) return 0f;
            if (v > 1f) return 1f;
            return v;
        }
    }
}
