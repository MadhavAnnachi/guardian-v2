using UnityEngine;
using Guardian.Core;

namespace Guardian.XR
{
    /// <summary>
    /// Bench probes follow bridge telemetry only. Null hides the probe; nothing is invented.
    /// The wall sits at 0.35 of the axis (v1 wall at 0.35 rad of a 1 rad span).
    /// </summary>
    public sealed class BenchView : MonoBehaviour
    {
        public Transform benchOrigin;
        public float benchLengthMeters = 0.6f;
        public Transform ghostProbe;
        public Transform actualProbe;
        public Transform wall;
        public Renderer actualRenderer;

        private const float WallNorm = 0.35f;
        private Renderer ghostRenderer;
        private MaterialPropertyBlock block;

        private static readonly Color Armed = new Color(0.15f, 0.75f, 0.22f, 1f);
        private static readonly Color Fading = new Color(0.95f, 0.62f, 0.08f, 1f);
        private static readonly Color Disarmed = new Color(0.78f, 0.14f, 0.12f, 1f);
        private static readonly Color Unknown = new Color(0.45f, 0.45f, 0.45f, 1f);
        private static readonly Color MockGhost = new Color(0.92f, 0.22f, 0.78f, 0.55f);

        private void Awake()
        {
            block = new MaterialPropertyBlock();
            if (ghostProbe != null) ghostRenderer = ghostProbe.GetComponent<Renderer>();
            Place(wall, WallNorm, true);
        }

        public void Show(double? targetNorm, double? positionNorm, SourceKind kind, string armState)
        {
            Place(wall, WallNorm, true);
            Place(ghostProbe, targetNorm, false);
            Place(actualProbe, positionNorm, false);
            Tint(actualRenderer, ColorForArm(armState));
            if (ghostRenderer == null) return;
            if (kind == SourceKind.Mock && targetNorm.HasValue)
                Tint(ghostRenderer, MockGhost);
            else
                ghostRenderer.SetPropertyBlock(null);
        }

        private static Color ColorForArm(string armState)
        {
            if (armState == "ARMED") return Armed;
            if (armState == "FADING") return Fading;
            if (armState == "DISARMED") return Disarmed;
            return Unknown;
        }

        private void Place(Transform probe, double? norm, bool always)
        {
            if (probe == null) return;
            if (!always && !norm.HasValue)
            {
                SetVisible(probe, false);
                return;
            }
            double value = norm.HasValue ? norm.Value : WallNorm;
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                SetVisible(probe, false);
                return;
            }
            SetVisible(probe, true);
            float distance = (float)value * benchLengthMeters;
            if (benchOrigin != null)
                probe.position = benchOrigin.TransformPoint(new Vector3(distance, 0f, 0f));
            else
                probe.localPosition = new Vector3(distance, probe.localPosition.y, probe.localPosition.z);
        }

        private static void SetVisible(Transform probe, bool visible)
        {
            if (probe.gameObject.activeSelf != visible)
                probe.gameObject.SetActive(visible);
        }

        private void Tint(Renderer renderer, Color color)
        {
            if (renderer == null) return;
            block.Clear();
            block.SetColor("_BaseColor", color);
            block.SetColor("_Color", color);
            renderer.SetPropertyBlock(block);
        }
    }
}
