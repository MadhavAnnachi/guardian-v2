using UnityEngine;

namespace Guardian.XR
{
    /// <summary>
    /// In XR, once the head pose has been valid for 0.5 s, puts the user's eye at (0, 1.55, 0) in ContentRoot.
    /// Repeats on recenter and when focus returns. Defers while a hold or grip is active. Desktop is a no-op.
    /// </summary>
    public sealed class ContentAnchor : MonoBehaviour
    {
        public Transform contentRoot;

        private bool pending = true;
        private bool placed;
        private float validFor;

        public void Tick(float dt, bool xrActive, bool commanding, Transform head, bool headPoseValid)
        {
            if (!xrActive || contentRoot == null) return;
            if (headPoseValid) validFor += Mathf.Max(0f, dt);
            else validFor = 0f;
            if (!placed && validFor >= 0.5f) pending = true;
            if (!pending || commanding || validFor < 0.5f || head == null) return;
            Place(head);
            pending = false;
            placed = true;
        }

        public void Request()
        {
            pending = true;
        }

        public void ResetOrigin()
        {
            if (contentRoot == null) return;
            contentRoot.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            placed = false;
            validFor = 0f;
            pending = true;
        }

        private void Place(Transform head)
        {
            Vector3 forward = head.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.forward;
            Quaternion yaw = Quaternion.LookRotation(forward.normalized, Vector3.up);
            Vector3 eye = yaw * new Vector3(0f, 1.55f, 0f);
            contentRoot.SetPositionAndRotation(head.position - eye, yaw);
        }
    }
}
