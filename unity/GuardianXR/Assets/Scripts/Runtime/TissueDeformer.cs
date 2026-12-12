using System.Collections.Generic;
using UnityEngine;

namespace Guardian.XR
{
    /// <summary>
    /// Pushes a runtime copy of the skin mesh down under the tip. Depth 0 or null restores the base mesh.
    /// Recomputes only when the input moves by more than 0.05 mm. No smoothing.
    /// Only the upward-facing surface near the contact point is written, so the underside of a limb stays put.
    /// </summary>
    [RequireComponent(typeof(MeshFilter))]
    public sealed class TissueDeformer : MonoBehaviour
    {
        public float tipRadius = 0.0065f;

        private const float ChangeMetres = 0.00005f;
        private const float ActiveRadius = 0.20f;

        private Mesh mesh;
        private Vector3[] baseVerts;
        private Vector3[] baseNormals;
        private Vector4[] baseTangents;
        private Vector3[] work;
        private int[] active;
        private bool deformed;
        private float appliedDepth;
        private float appliedX;
        private float appliedZ;

        private void Awake()
        {
            MeshFilter filter = GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return;
            mesh = filter.mesh;
            mesh.MarkDynamic();
            baseVerts = mesh.vertices;
            baseNormals = mesh.normals;
            baseTangents = mesh.tangents;
            work = new Vector3[baseVerts.Length];
            for (int i = 0; i < baseVerts.Length; i++) work[i] = baseVerts[i];
            float limit = ActiveRadius * ActiveRadius;
            var ids = new List<int>();
            for (int i = 0; i < baseVerts.Length; i++)
            {
                float ny = baseNormals != null && i < baseNormals.Length ? baseNormals[i].y : 0f;
                Vector3 v = baseVerts[i];
                if (ny > 0.2f && v.x * v.x + v.z * v.z <= limit)
                    ids.Add(i);
            }
            active = ids.ToArray();
            appliedDepth = 0f;
            deformed = false;
        }

        public void Apply(float? depthMeters, float localX, float localZ)
        {
            if (mesh == null || baseVerts == null || active == null) return;
            bool clear = !depthMeters.HasValue || float.IsNaN(depthMeters.Value) || float.IsInfinity(depthMeters.Value) || depthMeters.Value <= 0f;
            if (clear)
            {
                if (!deformed) return;
                Restore();
                return;
            }
            float depth = depthMeters.Value;
            if (deformed &&
                Mathf.Abs(depth - appliedDepth) <= ChangeMetres &&
                Mathf.Abs(localX - appliedX) <= ChangeMetres &&
                Mathf.Abs(localZ - appliedZ) <= ChangeMetres)
                return;
            Deform(depth, localX, localZ);
        }

        private void Deform(float depth, float localX, float localZ)
        {
            float sigma = 0.014f + 0.9f * depth;
            float twoSigma2 = 2f * sigma * sigma;
            float radius = tipRadius;
            float tipBottom = -depth;
            if (twoSigma2 < 1e-12f) twoSigma2 = 1e-12f;
            for (int k = 0; k < active.Length; k++)
            {
                int i = active[k];
                Vector3 v = baseVerts[i];
                float dx = v.x - localX;
                float dz = v.z - localZ;
                float r2 = dx * dx + dz * dz;
                float ny = baseNormals != null && i < baseNormals.Length ? baseNormals[i].y : 0f;
                float w = Mathf.SmoothStep(0f, 1f, (ny - 0.2f) / 0.5f);
                float y = v.y - depth * Mathf.Exp(-r2 / twoSigma2) * w;
                if (w > 0f && r2 <= radius * radius && y > tipBottom) y = tipBottom;
                v.y = y;
                work[i] = v;
            }
            mesh.SetVertices(work);
            mesh.RecalculateNormals();
            KeepTangents();
            mesh.RecalculateBounds();
            deformed = true;
            appliedDepth = depth;
            appliedX = localX;
            appliedZ = localZ;
        }

        private void Restore()
        {
            for (int k = 0; k < active.Length; k++)
            {
                int i = active[k];
                work[i] = baseVerts[i];
            }
            mesh.SetVertices(baseVerts);
            // Put back the authored normals, so a cleared surface (and the UV seam) looks exactly as built.
            if (baseNormals != null && baseNormals.Length == baseVerts.Length) mesh.SetNormals(baseNormals);
            else mesh.RecalculateNormals();
            KeepTangents();
            mesh.RecalculateBounds();
            deformed = false;
            appliedDepth = 0f;
        }

        private void KeepTangents()
        {
            if (baseTangents != null && baseTangents.Length == baseVerts.Length)
                mesh.tangents = baseTangents;
        }
    }
}
