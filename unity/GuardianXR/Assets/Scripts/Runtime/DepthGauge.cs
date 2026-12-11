using UnityEngine;

namespace Guardian.XR
{
    /// <summary>
    /// Vertical norm gauge. 0 is retracted (top), 1 is max travel (bottom). Markers hide when the norm is missing.
    /// </summary>
    public sealed class DepthGauge : MonoBehaviour
    {
        public RectTransform track;
        public RectTransform actualBar;
        public RectTransform commandedMark;

        public void Set(double? positionNorm, double? targetNorm)
        {
            Place(actualBar, positionNorm);
            Place(commandedMark, targetNorm);
        }

        private void Place(RectTransform marker, double? norm)
        {
            if (marker == null) return;
            bool show = norm.HasValue && !double.IsNaN(norm.Value) && !double.IsInfinity(norm.Value);
            if (marker.gameObject.activeSelf != show) marker.gameObject.SetActive(show);
            if (!show) return;
            float height = track != null && track.rect.height > 1f ? track.rect.height : 300f;
            float n = Mathf.Clamp01((float)norm.Value);
            Vector2 pos = marker.anchoredPosition;
            pos.y = (0.5f - n) * height;
            marker.anchoredPosition = pos;
        }
    }
}
