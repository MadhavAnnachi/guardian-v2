using System;
using UnityEngine;

namespace Guardian.XR
{
    /// <summary>Places the bench once per XR session and restores its saved floor-space pose.</summary>
    public sealed class ContentAnchor : MonoBehaviour
    {
        public Transform contentRoot;

        private const string SavedPoseKey = "guardian.bench.floorPose.v1";
        private const float ViewerHeight = 1.11f;
        private const float ViewerOffset = 0.46f;

        [Serializable]
        private struct SavedPose
        {
            public Vector3 Position;
            public float Yaw;
        }

        private bool pending = true;
        private bool placed;
        private bool floorSpace;
        private bool placeInView;
        private float validFor;
        private Vector3 dragOffset;

        public bool IsDragging { get; private set; }

        public bool BeginDrag(Vector3 grabPoint)
        {
            if (!placed || contentRoot == null) return false;
            dragOffset = contentRoot.position - grabPoint;
            pending = false;
            IsDragging = true;
            return true;
        }

        public void Drag(Vector3 grabPoint)
        {
            if (!IsDragging || contentRoot == null) return;
            Vector3 position = grabPoint + dragOffset;
            if ((contentRoot.position - position).sqrMagnitude < 1e-8f) return;
            contentRoot.position = position;
            Physics.SyncTransforms();
        }

        public void EndDrag()
        {
            if (!IsDragging) return;
            IsDragging = false;
            SavePose();
        }

        public void PlaceInView()
        {
            pending = true;
            placeInView = true;
        }

        public void Tick(float dt, bool xrActive, bool commanding, Transform head, bool headPoseValid,
                         bool floorOrigin, Vector3? controllerDirection)
        {
            if (!xrActive || contentRoot == null) return;
            if (!floorSpace && floorOrigin) pending = true;
            floorSpace = floorOrigin;
            if (headPoseValid) validFor += Mathf.Max(0f, dt);
            else validFor = 0f;
            if (!pending || commanding || validFor < 0.5f || head == null) return;

            if (!placeInView && floorSpace && TryRestorePose())
            {
                Debug.Log("Guardian bench: restored floor-space placement");
            }
            else
            {
                Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
                if (forward.sqrMagnitude < 0.25f && controllerDirection.HasValue)
                    forward = Vector3.ProjectOnPlane(controllerDirection.Value, Vector3.up);
                if (forward.sqrMagnitude < 0.01f) return;
                Quaternion rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
                Vector3 position = head.position + rotation * Vector3.forward * ViewerOffset;
                position.y = floorSpace ? 0f : head.position.y - ViewerHeight;
                contentRoot.SetPositionAndRotation(position, rotation);
                SavePose();
                Debug.Log("Guardian bench: placed in view");
            }
            // The console buttons move with this root and are raycast this frame.
            Physics.SyncTransforms();
            placeInView = false;
            pending = false;
            placed = true;
        }

        public void ResetOrigin()
        {
            if (contentRoot == null) return;
            EndDrag();
            contentRoot.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            placed = false;
            floorSpace = false;
            validFor = 0f;
            pending = true;
        }

        private void SavePose()
        {
            if (!floorSpace || contentRoot == null) return;
            var pose = new SavedPose { Position = contentRoot.position, Yaw = contentRoot.eulerAngles.y };
            PlayerPrefs.SetString(SavedPoseKey, JsonUtility.ToJson(pose));
            PlayerPrefs.Save();
            Debug.Log("Guardian bench: saved floor-space placement");
        }

        private bool TryRestorePose()
        {
            if (!PlayerPrefs.HasKey(SavedPoseKey)) return false;
            try
            {
                SavedPose pose = JsonUtility.FromJson<SavedPose>(PlayerPrefs.GetString(SavedPoseKey));
                if (!float.IsFinite(pose.Position.x) || !float.IsFinite(pose.Position.y) ||
                    !float.IsFinite(pose.Position.z) || !float.IsFinite(pose.Yaw)) return false;
                contentRoot.SetPositionAndRotation(pose.Position, Quaternion.Euler(0f, pose.Yaw, 0f));
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
