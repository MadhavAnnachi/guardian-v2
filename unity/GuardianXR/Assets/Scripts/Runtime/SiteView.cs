using System;
using UnityEngine;
using TMPro;
using Guardian.Core;

namespace Guardian.XR
{
    /// <summary>
    /// Surgical site. The physical probe interpolates measured position between telemetry frames. Null hides that body.
    /// Disconnected or stale telemetry hides the probe, ghost and contact ring and flattens the tissue.
    /// Transforms are in ContentRoot space: this object and the probes sit under ContentRoot.
    /// </summary>
    public sealed class SiteView : MonoBehaviour
    {
        public const float SurfaceY = 0.97f;
        public const float SiteZ = 0.60f;
        public const float TipRadius = 0.0065f;

        public Transform probe;
        public Transform ghost;
        public Transform contactRing;
        public Renderer contactRenderer;
        public Renderer statusRenderer;
        public TissueDeformer[] tissues;
        public TMP_Text siteTag;
        public GameObject siteOverlay;
        public Transform[] billboards;

        private MaterialPropertyBlock block;
        private double? shownPosition;
        private string shownSession;
        private Vector3 contactRingScale;

        private void Awake()
        {
            block = new MaterialPropertyBlock();
            if (contactRing != null) contactRingScale = contactRing.localScale;
        }

        public void Apply(ConsoleState state, Telemetry telemetry)
        {
            if (block == null) block = new MaterialPropertyBlock();
            bool show = state != null && state.ShowProbe && telemetry != null;
            double? position = show ? Finite(telemetry.PositionNorm) : null;
            string physicalSession = show && telemetry.Source == "QNX_LIVE_PHYSICAL" ? telemetry.Session : null;
            if (physicalSession != null && physicalSession == shownSession &&
                position.HasValue && shownPosition.HasValue)
            {
                double alpha = 1.0 - Math.Exp(-Time.unscaledDeltaTime / 0.045);
                position = shownPosition.Value + alpha * (position.Value - shownPosition.Value);
            }
            shownPosition = position;
            shownSession = physicalSession;
            double? target = show ? Finite(telemetry.TargetNorm) : null;
            PlaceTip(probe, position);
            PlaceTip(ghost, target);
            double? indentation = ProcedureGeometry.IndentationMm(position);
            float ringAmount = Mathf.SmoothStep(0f, 1f, (float)(indentation ?? 0) / 2f);
            bool showRing = ringAmount > 0f;
            if (contactRing != null && contactRing.gameObject.activeSelf != showRing)
                contactRing.gameObject.SetActive(showRing);
            if (showRing && contactRing != null)
            {
                contactRing.localPosition = new Vector3(0f, SurfaceY + 0.0015f, SiteZ);
                contactRing.localScale = contactRingScale * ringAmount;
            }
            TintContact(telemetry != null ? telemetry.ArmState : null);
            TintStatus(telemetry != null ? telemetry.ArmState : null);

            float? depth = indentation.HasValue ? (float?)(indentation.Value / 1000.0) : null;
            TissueDeformer[] skin = tissues;
            if (skin != null)
            {
                for (int i = 0; i < skin.Length; i++)
                {
                    if (skin[i] != null) skin[i].Apply(depth, 0f, 0f);
                }
            }

            if (siteOverlay != null)
            {
                bool overlay = state == null || state.ShowSiteOverlay;
                if (siteOverlay.activeSelf != overlay) siteOverlay.SetActive(overlay);
            }
            if (siteTag != null && state != null)
            {
                siteTag.text = state.SiteTagText;
                siteTag.color = ConsoleTheme.For(state.SiteTagTone);
            }
        }

        private void LateUpdate()
        {
            Camera cam = Camera.main;
            if (cam == null || billboards == null) return;
            for (int i = 0; i < billboards.Length; i++)
            {
                Transform tag = billboards[i];
                if (tag == null) continue;
                Vector3 away = tag.position - cam.transform.position;
                away.y = 0f;
                if (away.sqrMagnitude < 1e-8f) continue;
                tag.rotation = Quaternion.LookRotation(away.normalized, Vector3.up);
            }
        }

        private static void PlaceTip(Transform body, double? norm)
        {
            if (body == null) return;
            double? above = ProcedureGeometry.TipAboveSurfaceMm(norm);
            bool visible = above.HasValue;
            if (body.gameObject.activeSelf != visible) body.gameObject.SetActive(visible);
            if (!visible) return;
            float tipY = SurfaceY + (float)(above.Value / 1000.0);
            body.localPosition = new Vector3(0f, tipY, SiteZ);
        }

        private static double? Finite(double? value)
        {
            if (!value.HasValue || double.IsNaN(value.Value) || double.IsInfinity(value.Value)) return null;
            return value;
        }

        private void TintContact(string armState)
        {
            if (contactRenderer == null) return;
            Color color = ConsoleTheme.Accent;
            if (armState == "FADING") color = ConsoleTheme.Caution;
            else if (armState == "DISARMED") color = ConsoleTheme.Alert;
            color.a = 0.6f;
            block.Clear();
            block.SetColor("_BaseColor", color);
            block.SetColor("_Color", color);
            contactRenderer.SetPropertyBlock(block);
        }

        private void TintStatus(string armState)
        {
            if (statusRenderer == null) return;
            Color color = ConsoleTheme.Tertiary;
            if (armState == "ARMED") color = ConsoleTheme.Ok;
            else if (armState == "FADING") color = ConsoleTheme.Caution;
            else if (armState == "DISARMED") color = ConsoleTheme.Alert;
            block.Clear();
            block.SetColor("_BaseColor", color);
            block.SetColor("_EmissionColor", color * 1.6f);
            statusRenderer.SetPropertyBlock(block);
        }
    }
}
