using UnityEngine;

namespace Guardian.XR
{
    /// <summary>
    /// In XR, once tracking is stable, places the console in front of the user's eye.
    /// Repeats on focus until the scene is manually placed. Defers while a hold or grip is active. Desktop is a no-op.
    /// </summary>
    public sealed class ContentAnchor : MonoBehaviour
    {
        public Transform contentRoot;

        // A level gaze reaches the surgical site overlay. The contact surface
        // sits just below it, with the viewer back from the front of the bench.
        private static readonly Vector3 ViewerPosition = new Vector3(0f, 1.11f, -0.46f);

        private bool pending = true;
        private bool placed;
        private float validFor;
        private bool manuallyPlaced;
        private Vector3 dragOffset;

        public bool IsDragging { get; private set; }

        public bool BeginDrag(Vector3 grabPoint)
        {
            if (!placed || contentRoot == null) return false;
            dragOffset = contentRoot.position - grabPoint;
            pending = false;
            manuallyPlaced = true;
            IsDragging = true;
            return true;
        }

        public void Drag(Vector3 grabPoint)
        {
            Vector3 position = grabPoint + dragOffset;
            if ((contentRoot.position - position).sqrMagnitude < 1e-8f) return;
            contentRoot.position = position;
            Physics.SyncTransforms();
        }

        public void EndDrag() => IsDragging = false;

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

        public void RequestOnFocus()
        {
            if (!manuallyPlaced) pending = true;
        }

        public void ResetOrigin()
        {
            if (contentRoot == null) return;
            contentRoot.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            EndDrag();
            manuallyPlaced = false;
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
            contentRoot.SetPositionAndRotation(head.position - yaw * ViewerPosition, yaw);
            // The console buttons move with this root and are raycast this frame.
            Physics.SyncTransforms();
        }
    }
}
