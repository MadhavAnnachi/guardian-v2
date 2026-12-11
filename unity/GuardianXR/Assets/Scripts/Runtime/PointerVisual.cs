using UnityEngine;

namespace Guardian.XR
{
    /// <summary>Controller ray. Width fades from 2 mm to 0.5 mm. The reticle appears on a PanelButton hit.</summary>
    public sealed class PointerVisual : MonoBehaviour
    {
        public LineRenderer line;
        public Transform reticle;
        public Transform faceCamera;

        public void Show(bool active, Vector3 origin, Vector3 direction, bool hasHit, Vector3 hitPoint, bool showReticle)
        {
            if (line != null)
            {
                line.enabled = active;
                if (active && direction.sqrMagnitude > 1e-8f)
                {
                    Vector3 dir = direction.normalized;
                    float length = hasHit ? Vector3.Distance(origin, hitPoint) : 1.5f;
                    if (line.positionCount != 2) line.positionCount = 2;
                    line.SetPosition(0, origin);
                    line.SetPosition(1, origin + dir * length);
                }
            }
            if (reticle == null) return;
            bool visible = active && showReticle;
            if (reticle.gameObject.activeSelf != visible) reticle.gameObject.SetActive(visible);
            if (!visible) return;
            reticle.position = hitPoint;
            if (faceCamera != null)
            {
                Vector3 toEye = faceCamera.position - hitPoint;
                if (toEye.sqrMagnitude > 1e-8f)
                    reticle.rotation = Quaternion.FromToRotation(Vector3.up, toEye.normalized);
            }
        }
    }
}
