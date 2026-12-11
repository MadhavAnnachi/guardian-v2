using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Guardian.Core;

namespace Guardian.XR
{
    /// <summary>Binds a ConsoleState onto the world-space panels. Numbers come only from that state.</summary>
    public sealed class ConsoleHud : MonoBehaviour
    {
        public TMP_Text sourceText;
        public Image sourceFill;
        public TMP_Text armText;
        public Image armFill;
        public Image armDot;
        public TMP_Text infoAgeText;
        public SparklineGraphic sparkline;
        public TMP_Text authorityText;
        public Image authorityFill;
        public TMP_Text linkAgeText;
        public TMP_Text scenarioText;
        public TMP_Text supervisorText;
        public TMP_Text faultText;
        public TMP_Text sessionText;
        public DepthGauge depthGauge;
        public TMP_Text indentationText;
        public TMP_Text commandedText;
        public TMP_Text tissueLoadText;
        public TMP_Text forceSensorText;
        public TMP_Text dutyText;
        public TMP_Text toastText;
        public PanelButton[] segments;

        private readonly List<LatencySample> sparkSamples = new List<LatencySample>(128);
        private string shownReply;
        private float toastUntil = -1f;

        public void Apply(ConsoleState state, Telemetry telemetry, LatencyHistory history, double nowS, string reply)
        {
            if (state == null) return;
            Pill(sourceText, sourceFill, null, state.SourceText, state.SourceTone);
            Pill(armText, armFill, armDot, state.ArmText, state.ArmTone);
            SetPlain(infoAgeText, state.InfoAgeText, false);
            SetPlain(authorityText, state.AuthorityText, false);
            SetPlain(linkAgeText, state.LinkAgeText, false);
            SetPlain(scenarioText, state.ScenarioText, false);
            SetToned(supervisorText, state.SupervisorText, state.SupervisorTone);
            SetToned(faultText, state.FaultText, state.FaultTone);
            SetPlain(sessionText, state.SessionText, false);
            SetPlain(indentationText, state.IndentationText, false);
            SetPlain(commandedText, state.CommandedText, false);
            SetPlain(tissueLoadText, state.TissueLoadText, false);
            SetPlain(forceSensorText, state.ForceSensorText, state.ForceSensorText == "Not fitted");
            SetPlain(dutyText, state.DutyText, false);
            ApplyAuthorityBar(state);
            ApplySegments(state);
            ApplyGauge(state, telemetry);
            ApplySpark(history, nowS);
            NoteReply(reply);
        }

        private void Update()
        {
            if (toastText == null) return;
            float remain = toastUntil - Time.unscaledTime;
            Color color = ConsoleTheme.TextSecondary;
            if (remain <= 0f) color.a = 0f;
            else if (remain < 0.4f) color.a = remain / 0.4f;
            toastText.color = color;
        }

        private void ApplyAuthorityBar(ConsoleState state)
        {
            if (authorityFill == null) return;
            float fraction = 0f;
            if (state.AuthorityFraction.HasValue && !double.IsNaN(state.AuthorityFraction.Value) && !double.IsInfinity(state.AuthorityFraction.Value))
                fraction = Mathf.Clamp01((float)state.AuthorityFraction.Value);
            RectTransform rt = authorityFill.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(fraction, 1f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            Color color = state.AuthorityFraction.HasValue ? ConsoleTheme.For(state.AuthorityTone) : ConsoleTheme.Divider;
            color.a = 1f;
            authorityFill.color = color;
        }

        private void ApplySegments(ConsoleState state)
        {
            if (segments == null) return;
            for (int i = 0; i < segments.Length; i++)
            {
                PanelButton button = segments[i];
                if (button == null) continue;
                bool on = state.ActivePreset != null && button.action == "preset:" + state.ActivePreset;
                button.SetSelected(on);
            }
        }

        private void ApplyGauge(ConsoleState state, Telemetry telemetry)
        {
            if (depthGauge == null) return;
            if (state.ShowProbe && telemetry != null)
                depthGauge.Set(telemetry.PositionNorm, telemetry.TargetNorm);
            else
                depthGauge.Set(null, null);
        }

        private void ApplySpark(LatencyHistory history, double nowS)
        {
            if (sparkline == null || history == null) return;
            sparkSamples.Clear();
            foreach (LatencySample sample in history.Window(nowS, 10.0))
                sparkSamples.Add(sample);
            sparkline.SetSamples(nowS, 10.0, sparkSamples);
        }

        private void NoteReply(string reply)
        {
            if (reply == shownReply) return;
            shownReply = reply;
            if (toastText == null || string.IsNullOrEmpty(reply)) return;
            toastText.text = reply;
            toastUntil = Time.unscaledTime + 3f;
        }

        private static void Pill(TMP_Text text, Image fill, Image dot, string value, Tone tone)
        {
            if (text != null)
            {
                text.text = value;
                text.color = ConsoleTheme.For(tone);
            }
            if (fill != null) fill.color = ConsoleTheme.PillFill(tone);
            if (dot != null) dot.color = ConsoleTheme.For(tone);
        }

        private static void SetPlain(TMP_Text text, string value, bool quiet)
        {
            if (text == null) return;
            text.text = value;
            text.color = quiet || value == ConsoleModel.Missing ? ConsoleTheme.Tertiary : ConsoleTheme.TextPrimary;
        }

        private static void SetToned(TMP_Text text, string value, Tone tone)
        {
            if (text == null) return;
            text.text = value;
            if (value == ConsoleModel.Missing || tone == Tone.Neutral) text.color = value == ConsoleModel.Missing ? ConsoleTheme.Tertiary : ConsoleTheme.TextPrimary;
            else text.color = ConsoleTheme.For(tone);
        }
    }
}
