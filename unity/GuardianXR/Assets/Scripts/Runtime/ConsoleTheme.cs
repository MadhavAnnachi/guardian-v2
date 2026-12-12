using UnityEngine;
using Guardian.Core;

namespace Guardian.XR
{
    /// <summary>sRGB hex colours, converted into the active color space.</summary>
    public static class ConsoleTheme
    {
        public static readonly Color Background = Hex("#0A0E13");
        public static readonly Color Floor = Hex("#10161D");
        public static readonly Color Panel = Hex("#0E151D", 0.90f);
        public static readonly Color PanelBorder = Hex("#24313D");
        public static readonly Color Divider = Hex("#1C2731");
        public static readonly Color TextPrimary = Hex("#E8EEF3");
        public static readonly Color TextSecondary = Hex("#8A9AA8");
        public static readonly Color Tertiary = Hex("#5B6B78");
        public static readonly Color Accent = Hex("#3CC8F0");
        public static readonly Color Ok = Hex("#2FD27E");
        public static readonly Color Caution = Hex("#F2A93B");
        public static readonly Color Alert = Hex("#F05A55");
        public static readonly Color Simulation = Hex("#9B7BFF");
        public static readonly Color Drape = Hex("#1D5664");
        public static readonly Color Pla = Hex("#D9DDE0");
        public static readonly Color Aluminium = Hex("#B9C0C7");
        public static readonly Color Anodised = Hex("#2A3138");
        public static readonly Color Stainless = Hex("#D0D5DA");
        public static readonly Color Tissue = Hex("#B9564F");
        public static readonly Color TissueVein = Hex("#6E2427");
        public static readonly Color TissuePatch = Hex("#D98C7A");
        public static readonly Color Skin = Hex("#C99A84");
        public static readonly Color SkinKnee = Hex("#BC8572");
        public static readonly Color Iodine = Hex("#9A4A1E");
        public static readonly Color SkinMarker = Hex("#5B3C8C");
        public static readonly Color Towel = Hex("#5E8FA8");
        public static readonly Color Stockinette = Hex("#E9E4DA");
        public static readonly Color RobotWhite = Hex("#E9EDF0");
        public static readonly Color Wall = Hex("#141B23");
        public static readonly Color Lamp = Hex("#FFF4E0");
        public static readonly Color Spot = Hex("#FFF1DE");
        public static readonly Color FillLight = Hex("#9FB6CC");
        public static readonly Color Sky = Hex("#2B3846");
        public static readonly Color Equator = Hex("#151C24");
        public static readonly Color Ground = Hex("#0A0D11");
        public static readonly Color Ink = Hex("#0A0E13");

        public static Color For(Tone tone)
        {
            switch (tone)
            {
                case Tone.Live: return Ok;
                case Tone.Simulation: return Simulation;
                case Tone.Ok: return Ok;
                case Tone.Caution: return Caution;
                case Tone.Alert: return Alert;
                case Tone.Accent: return Accent;
                default: return Tertiary;
            }
        }

        public static Color PillFill(Tone tone)
        {
            if (tone == Tone.Neutral) return Divider;
            Color color = For(tone);
            color.a = 0.18f;
            return color;
        }

        public static Color Hex(string html, float alpha = 1f)
        {
            Color color;
            if (!ColorUtility.TryParseHtmlString(html, out color))
                color = Color.magenta;
            color.a = alpha;
            return color;
        }
    }
}
