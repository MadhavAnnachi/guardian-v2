using UnityEngine;
using Guardian.Core;

namespace Guardian.XR
{
    /// <summary>
    /// Banner and body come from StatusFormatter. Missing fields stay "--" / "N/A".
    /// </summary>
    public sealed class StatusPanel : MonoBehaviour
    {
        public TextMesh banner;
        public TextMesh body;
        public Renderer bannerBackground;

        private MaterialPropertyBlock block;

        private static readonly Color Live = new Color(0.05f, 0.42f, 0.14f, 1f);
        private static readonly Color Mock = new Color(0.55f, 0.08f, 0.42f, 1f);
        private static readonly Color Disconnected = new Color(0.32f, 0.03f, 0.03f, 1f);

        public void Render(Telemetry t, bool connected, double ageS, string lastReply)
        {
            if (banner != null)
                banner.text = StatusFormatter.Banner(t, connected, ageS);
            if (body != null)
                body.text = StatusFormatter.Body(t, lastReply);
            if (bannerBackground == null) return;
            SourceKind kind = StatusFormatter.Kind(t, connected, ageS);
            Color color = Disconnected;
            if (kind == SourceKind.Live) color = Live;
            else if (kind == SourceKind.Mock) color = Mock;
            if (block == null) block = new MaterialPropertyBlock();
            block.Clear();
            block.SetColor("_BaseColor", color);
            block.SetColor("_Color", color);
            bannerBackground.SetPropertyBlock(block);
        }
    }
}
