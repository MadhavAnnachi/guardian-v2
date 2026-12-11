using UnityEngine;
using UnityEngine.UI;
using TMPro;

namespace Guardian.XR
{
    /// <summary>
    /// World button. <c>action</c> is arm, disarm, preset:&lt;name&gt; or recenter.
    /// The button sends nothing; GuardianApp does.
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public sealed class PanelButton : MonoBehaviour
    {
        public enum Kind { Arm, Disarm, Segment, Utility }

        public string action;
        public Kind kind;
        public Image background;
        public Image outline;
        public TMP_Text label;
        public Image icon;

        private bool hover;
        private bool selected;
        private float pulseUntil = -1f;
        private Color fill = Color.black;
        private Color ink = Color.white;
        private Color stroke = Color.white;
        private Color glyph = Color.white;
        private bool snapped;

        public void SetHover(bool value) { hover = value; }

        public void SetSelected(bool value) { selected = value; }

        public void Pulse()
        {
            pulseUntil = Time.unscaledTime + 0.09f;
            if (UiSounds.Instance != null) UiSounds.Instance.PlayClick();
        }

        private void OnEnable()
        {
            if (!Application.isPlaying) return;
            Snap();
        }

        private void Update()
        {
            if (!Application.isPlaying) return;
            if (!snapped) Snap();
            bool pulsing = Time.unscaledTime < pulseUntil;
            float target = pulsing ? 0.96f : 1f;
            float scale = Mathf.MoveTowards(transform.localScale.x, target, Time.unscaledDeltaTime / 0.09f);
            transform.localScale = new Vector3(scale, scale, scale);
            Color wantFill, wantInk, wantStroke, wantGlyph;
            Resolve(pulsing, out wantFill, out wantInk, out wantStroke, out wantGlyph);
            float blend = 1f - Mathf.Exp(-Time.unscaledDeltaTime / 0.05f);
            fill = Color.Lerp(fill, wantFill, blend);
            ink = Color.Lerp(ink, wantInk, blend);
            stroke = Color.Lerp(stroke, wantStroke, blend);
            glyph = Color.Lerp(glyph, wantGlyph, blend);
            Write();
        }

        /// <summary>Editor build calls this so the saved scene already shows the idle colours.</summary>
        public void ApplyImmediate()
        {
            Snap();
        }

        private void Snap()
        {
            Resolve(false, out fill, out ink, out stroke, out glyph);
            Write();
            if (Application.isPlaying) transform.localScale = Vector3.one;
            snapped = true;
        }

        private void Resolve(bool pulsing, out Color wantFill, out Color wantInk, out Color wantStroke, out Color wantGlyph)
        {
            Color dark = ConsoleTheme.Ink;
            Color panel = ConsoleTheme.Hex("#10161D");
            bool hot = hover || pulsing;
            switch (kind)
            {
                case Kind.Arm:
                    wantStroke = ConsoleTheme.Ok;
                    wantFill = hot ? ConsoleTheme.Ok : ConsoleTheme.Hex("#10241A", 0.55f);
                    wantInk = hot ? dark : ConsoleTheme.Ok;
                    break;
                case Kind.Disarm:
                    wantStroke = ConsoleTheme.Alert;
                    wantFill = hot ? Bright(ConsoleTheme.Alert) : ConsoleTheme.Alert;
                    wantInk = dark;
                    break;
                case Kind.Segment:
                    if (selected)
                    {
                        wantFill = hot ? Bright(ConsoleTheme.Accent) : ConsoleTheme.Accent;
                        wantInk = dark;
                        wantStroke = ConsoleTheme.Accent;
                    }
                    else
                    {
                        wantFill = hot ? ConsoleTheme.Divider : panel;
                        wantInk = ConsoleTheme.TextSecondary;
                        wantStroke = ConsoleTheme.PanelBorder;
                    }
                    break;
                default:
                    wantFill = hot ? ConsoleTheme.Hex("#14303A") : panel;
                    wantInk = ConsoleTheme.Accent;
                    wantStroke = hot ? ConsoleTheme.Accent : ConsoleTheme.PanelBorder;
                    break;
            }
            if (pulsing) wantFill = Bright(wantFill);
            wantGlyph = wantInk;
        }

        private static Color Bright(Color color)
        {
            float a = color.a;
            Color brighter = color * 1.28f;
            brighter.a = a;
            return brighter;
        }

        private void Write()
        {
            if (background != null) background.color = fill;
            if (outline != null) outline.color = stroke;
            if (label != null) label.color = ink;
            if (icon != null) icon.color = glyph;
        }
    }
}
