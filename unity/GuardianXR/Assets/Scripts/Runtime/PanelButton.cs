using UnityEngine;

namespace Guardian.XR
{
    /// <summary>
    /// World-space button. <c>action</c> is arm, disarm, or preset:&lt;name&gt;.
    /// The app sends that through OperatorSession; the button itself sends nothing.
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public sealed class PanelButton : MonoBehaviour
    {
        public string action;
        public TextMesh label;
        public Renderer highlight;

        private MaterialPropertyBlock block;
        private float highlightUntil;
        private bool highlighted;

        private static readonly Color Hot = new Color(0.95f, 0.78f, 0.22f, 1f);

        private void Awake()
        {
            if (highlight == null) highlight = GetComponentInChildren<Renderer>();
            block = new MaterialPropertyBlock();
        }

        public void Pulse()
        {
            highlightUntil = Time.time + 0.18f;
            highlighted = true;
            Apply(Hot);
        }

        private void Update()
        {
            if (!highlighted || Time.time < highlightUntil) return;
            highlighted = false;
            if (highlight != null) highlight.SetPropertyBlock(null);
        }

        private void Apply(Color color)
        {
            if (highlight == null) return;
            block.Clear();
            block.SetColor("_BaseColor", color);
            block.SetColor("_Color", color);
            highlight.SetPropertyBlock(block);
        }
    }
}
