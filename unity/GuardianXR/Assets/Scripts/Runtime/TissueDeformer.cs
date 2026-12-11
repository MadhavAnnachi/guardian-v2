using UnityEngine;

namespace Guardian.XR
{
    /// <summary>
    /// Pushes a runtime copy of the tissue mesh down under the tip. Depth 0 or null restores the base mesh.
    /// Recomputes only when the input moves by more than 0.05 mm. No smoothing.
    /// </summary>
    [RequireComponent(typeof(MeshFilter))]
    public sealed class TissueDeformer : MonoBehaviour
    {
        public float tipRadius = 0.0065f;

        private const float ChangeMetres = 0.00005f;

        private Mesh mesh;
        private Vector3[] baseVerts;
        private Vector3[] work;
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
            work = new Vector3[baseVerts.Length];
            appliedDepth = 0f;
            deformed = false;
        }

        public void Apply(float? depthMeters, float localX, float localZ)
        {
            if (mesh == null || baseVerts == null) return;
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
            for (int i = 0; i < baseVerts.Length; i++)
            {
                Vector3 v = baseVerts[i];
                float dx = v.x - localX;
                float dz = v.z - localZ;
                float r2 = dx * dx + dz * dz;
                float y = v.y - depth * Mathf.Exp(-r2 / twoSigma2);
                if (r2 <= radius * radius && y > tipBottom) y = tipBottom;
                v.y = y;
                work[i] = v;
            }
            mesh.SetVertices(work);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            deformed = true;
            appliedDepth = depth;
            appliedX = localX;
            appliedZ = localZ;
        }

        private void Restore()
        {
            mesh.SetVertices(baseVerts);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            deformed = false;
            appliedDepth = 0f;
        }
    }
}
