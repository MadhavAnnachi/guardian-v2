using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Guardian.XR.Editor
{
    /// <summary>Meshes the scene builder saves under Assets/Generated/Meshes. Units are metres.</summary>
    public static class MeshFactory
    {
        public static Mesh Box(Vector3 size)
        {
            var b = new Builder();
            Vector3 h = size * 0.5f;
            b.Face(new Vector3(0f, h.y, 0f), new Vector3(h.x, 0f, 0f), new Vector3(0f, 0f, h.z), Vector3.up);
            b.Face(new Vector3(0f, -h.y, 0f), new Vector3(h.x, 0f, 0f), new Vector3(0f, 0f, -h.z), Vector3.down);
            b.Face(new Vector3(h.x, 0f, 0f), new Vector3(0f, 0f, h.z), new Vector3(0f, h.y, 0f), Vector3.right);
            b.Face(new Vector3(-h.x, 0f, 0f), new Vector3(0f, 0f, -h.z), new Vector3(0f, h.y, 0f), Vector3.left);
            b.Face(new Vector3(0f, 0f, h.z), new Vector3(-h.x, 0f, 0f), new Vector3(0f, h.y, 0f), Vector3.forward);
            b.Face(new Vector3(0f, 0f, -h.z), new Vector3(h.x, 0f, 0f), new Vector3(0f, h.y, 0f), Vector3.back);
            return b.Build("Box");
        }

        /// <summary>Axis-aligned box with rounded edges. <paramref name="radius"/> is clamped to half the shortest side.</summary>
        public static Mesh RoundedBox(Vector3 size, float radius, int segments)
        {
            if (segments < 1) segments = 1;
            float limit = Mathf.Min(size.x, Mathf.Min(size.y, size.z)) * 0.5f - 0.00005f;
            if (limit < 0.0001f) return Box(size);
            radius = Mathf.Clamp(radius, 0.0001f, limit);
            Vector3 inner = size * 0.5f - Vector3.one * radius;
            var b = new Builder();

            b.Face(new Vector3(0f, inner.y + radius, 0f), new Vector3(inner.x, 0f, 0f), new Vector3(0f, 0f, inner.z), Vector3.up);
            b.Face(new Vector3(0f, -(inner.y + radius), 0f), new Vector3(inner.x, 0f, 0f), new Vector3(0f, 0f, -inner.z), Vector3.down);
            b.Face(new Vector3(inner.x + radius, 0f, 0f), new Vector3(0f, 0f, inner.z), new Vector3(0f, inner.y, 0f), Vector3.right);
            b.Face(new Vector3(-(inner.x + radius), 0f, 0f), new Vector3(0f, 0f, -inner.z), new Vector3(0f, inner.y, 0f), Vector3.left);
            b.Face(new Vector3(0f, 0f, inner.z + radius), new Vector3(-inner.x, 0f, 0f), new Vector3(0f, inner.y, 0f), Vector3.forward);
            b.Face(new Vector3(0f, 0f, -(inner.z + radius)), new Vector3(inner.x, 0f, 0f), new Vector3(0f, inner.y, 0f), Vector3.back);

            int[] signs = { -1, 1 };
            for (int iy = 0; iy < 2; iy++)
            for (int iz = 0; iz < 2; iz++)
                EdgeX(b, inner, radius, segments, signs[iy], signs[iz]);
            for (int ix = 0; ix < 2; ix++)
            for (int iz = 0; iz < 2; iz++)
                EdgeY(b, inner, radius, segments, signs[ix], signs[iz]);
            for (int ix = 0; ix < 2; ix++)
            for (int iy = 0; iy < 2; iy++)
                EdgeZ(b, inner, radius, segments, signs[ix], signs[iy]);
            for (int ix = 0; ix < 2; ix++)
            for (int iy = 0; iy < 2; iy++)
            for (int iz = 0; iz < 2; iz++)
                Corner(b, inner, radius, segments, signs[ix], signs[iy], signs[iz]);

            return b.Build("RoundedBox");
        }

        public static Mesh Cylinder(float radius, float height, int segments)
        {
            if (segments < 3) segments = 3;
            var b = new Builder();
            float hy = height * 0.5f;
            int cap = segments;
            var top = new int[cap];
            var bottom = new int[cap];
            for (int i = 0; i < cap; i++)
            {
                float a = i * Mathf.PI * 2f / cap;
                float x = Mathf.Cos(a) * radius;
                float z = Mathf.Sin(a) * radius;
                Vector3 side = new Vector3(x, 0f, z).normalized;
                int upper = b.Add(new Vector3(x, hy, z), side, new Vector2((float)i / cap, 1f));
                int lower = b.Add(new Vector3(x, -hy, z), side, new Vector2((float)i / cap, 0f));
                int next = (i + 1) % cap;
                float a2 = next * Mathf.PI * 2f / cap;
                int upper2 = b.Add(new Vector3(Mathf.Cos(a2) * radius, hy, Mathf.Sin(a2) * radius), new Vector3(Mathf.Cos(a2), 0f, Mathf.Sin(a2)), new Vector2((float)next / cap, 1f));
                int lower2 = b.Add(new Vector3(Mathf.Cos(a2) * radius, -hy, Mathf.Sin(a2) * radius), new Vector3(Mathf.Cos(a2), 0f, Mathf.Sin(a2)), new Vector2((float)next / cap, 0f));
                b.Tri(upper, lower2, upper2, side);
                b.Tri(upper, lower, lower2, side);
                top[i] = b.Add(new Vector3(x, hy, z), Vector3.up, new Vector2(x / radius * 0.5f + 0.5f, z / radius * 0.5f + 0.5f));
                bottom[i] = b.Add(new Vector3(x, -hy, z), Vector3.down, new Vector2(x / radius * 0.5f + 0.5f, z / radius * 0.5f + 0.5f));
            }
            int topCenter = b.Add(new Vector3(0f, hy, 0f), Vector3.up, new Vector2(0.5f, 0.5f));
            int botCenter = b.Add(new Vector3(0f, -hy, 0f), Vector3.down, new Vector2(0.5f, 0.5f));
            for (int i = 0; i < cap; i++)
            {
                int next = (i + 1) % cap;
                b.Tri(topCenter, top[i], top[next], Vector3.up);
                b.Tri(botCenter, bottom[next], bottom[i], Vector3.down);
            }
            return b.Build("Cylinder");
        }

        public static Mesh Disc(float radius, int segments)
        {
            if (segments < 3) segments = 3;
            var b = new Builder();
            int center = b.Add(Vector3.zero, Vector3.up, new Vector2(0.5f, 0.5f));
            int first = -1;
            int prev = -1;
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                var p = new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
                int v = b.Add(p, Vector3.up, new Vector2(p.x / radius * 0.5f + 0.5f, p.z / radius * 0.5f + 0.5f));
                if (i == 0) first = v;
                else b.Tri(center, prev, v, Vector3.up);
                prev = v;
            }
            if (first >= 0) { }
            return b.Build("Disc");
        }

        public static Mesh Annulus(float inner, float outer, int segments)
        {
            if (segments < 3) segments = 3;
            if (outer < inner) { float s = outer; outer = inner; inner = s; }
            var b = new Builder();
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * Mathf.PI * 2f / segments;
                float a1 = (i + 1) * Mathf.PI * 2f / segments;
                Vector3 i0 = new Vector3(Mathf.Cos(a0) * inner, 0f, Mathf.Sin(a0) * inner);
                Vector3 o0 = new Vector3(Mathf.Cos(a0) * outer, 0f, Mathf.Sin(a0) * outer);
                Vector3 i1 = new Vector3(Mathf.Cos(a1) * inner, 0f, Mathf.Sin(a1) * inner);
                Vector3 o1 = new Vector3(Mathf.Cos(a1) * outer, 0f, Mathf.Sin(a1) * outer);
                int a = b.Add(i0, Vector3.up, UvRadial(i0, outer));
                int c = b.Add(o0, Vector3.up, UvRadial(o0, outer));
                int d = b.Add(o1, Vector3.up, UvRadial(o1, outer));
                int e = b.Add(i1, Vector3.up, UvRadial(i1, outer));
                b.Tri(a, c, d, Vector3.up);
                b.Tri(a, d, e, Vector3.up);
            }
            return b.Build("Annulus");
        }

        public static Mesh Sphere(float radius, int lat, int lon)
        {
            if (lat < 2) lat = 2;
            if (lon < 3) lon = 3;
            var b = new Builder();
            for (int y = 0; y < lat; y++)
            {
                float v0 = (float)y / lat;
                float v1 = (float)(y + 1) / lat;
                float p0 = v0 * Mathf.PI;
                float p1 = v1 * Mathf.PI;
                for (int x = 0; x < lon; x++)
                {
                    float u0 = (float)x / lon;
                    float u1 = (float)(x + 1) / lon;
                    Vector3 n00 = SphereDir(p0, u0 * Mathf.PI * 2f);
                    Vector3 n10 = SphereDir(p0, u1 * Mathf.PI * 2f);
                    Vector3 n01 = SphereDir(p1, u0 * Mathf.PI * 2f);
                    Vector3 n11 = SphereDir(p1, u1 * Mathf.PI * 2f);
                    int a = b.Add(n00 * radius, n00, new Vector2(u0, 1f - v0));
                    int c = b.Add(n10 * radius, n10, new Vector2(u1, 1f - v0));
                    int d = b.Add(n11 * radius, n11, new Vector2(u1, 1f - v1));
                    int e = b.Add(n01 * radius, n01, new Vector2(u0, 1f - v1));
                    if (y > 0) b.Tri(a, e, c, n00);
                    if (y < lat - 1) b.Tri(c, e, d, n11);
                }
            }
            return b.Build("Sphere");
        }

        /// <summary>Tissue grid in the XZ plane. Height stays within ±amplitude (metres).</summary>
        public static Mesh Tissue(float width, float depth, int quadsX, int quadsZ, float amplitude)
        {
            if (quadsX < 1) quadsX = 1;
            if (quadsZ < 1) quadsZ = 1;
            var b = new Builder();
            int vx = quadsX + 1;
            int vz = quadsZ + 1;
            var ids = new int[vx * vz];
            for (int z = 0; z < vz; z++)
            {
                float tz = (float)z / quadsZ;
                for (int x = 0; x < vx; x++)
                {
                    float tx = (float)x / quadsX;
                    float px = (tx - 0.5f) * width;
                    float pz = (tz - 0.5f) * depth;
                    float n = Mathf.PerlinNoise(tx * 3.1f + 2.2f, tz * 3.4f + 1.7f);
                    float n2 = Mathf.PerlinNoise(tx * 8.5f + 0.4f, tz * 7.5f + 0.8f);
                    float h = ((n * 0.7f + n2 * 0.3f) - 0.5f) * 2f * amplitude;
                    // Meniscus: the phantom curves down ~4 mm into the tray walls; the centre stays at the surface.
                    float ex = Mathf.Min(tx, 1f - tx) * width;
                    float ez = Mathf.Min(tz, 1f - tz) * depth;
                    float edge = Mathf.Clamp01(Mathf.Min(ex, ez) / 0.018f);
                    h -= (1f - edge * edge * (3f - 2f * edge)) * 0.004f;
                    var normal = Vector3.up;
                    ids[z * vx + x] = b.Add(new Vector3(px, h, pz), normal, new Vector2(tx, tz));
                }
            }
            for (int z = 0; z < quadsZ; z++)
            for (int x = 0; x < quadsX; x++)
            {
                int a = ids[z * vx + x];
                int c = ids[z * vx + x + 1];
                int d = ids[(z + 1) * vx + x + 1];
                int e = ids[(z + 1) * vx + x];
                b.Tri(a, e, c, Vector3.up);
                b.Tri(c, e, d, Vector3.up);
            }
            Mesh mesh = b.Build("Tissue");
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            return mesh;
        }

        /// <summary>Inclusive samples from <paramref name="from"/> to <paramref name="to"/>, spaced by about <paramref name="step"/>.</summary>
        public static float[] Range(float from, float to, float step)
        {
            if (step < 1e-5f) step = 1e-5f;
            if (to < from)
            {
                float swap = from;
                from = to;
                to = swap;
            }
            float span = to - from;
            int n = Mathf.Max(1, Mathf.RoundToInt(span / step));
            var samples = new float[n + 1];
            for (int i = 0; i <= n; i++)
                samples[i] = i == n ? to : from + span * (i / (float)n);
            return samples;
        }

        /// <summary>
        /// Loft a tube along <paramref name="centres"/>. Ring angle 0.25 is up, 0.75 is down.
        /// The seam column is duplicated at v = 1. Triangles face outward.
        /// </summary>
        public static Mesh Loft(string name, Vector3[] centres, float[] halfWidth, float[] halfHeightTop, float[] halfHeightBottom, float[] stationU, float[] ringV, bool capStart, bool capEnd)
        {
            int n = centres != null ? centres.Length : 0;
            int ring = ringV != null ? ringV.Length : 0;
            if (n < 2 || ring < 3
                || halfWidth == null || halfWidth.Length < n
                || halfHeightTop == null || halfHeightTop.Length < n
                || halfHeightBottom == null || halfHeightBottom.Length < n
                || stationU == null || stationU.Length < n)
            {
                Debug.LogError("Guardian: Loft '" + name + "' needs at least two stations, three ring samples, and matching arrays.");
                return new Mesh { name = name };
            }

            var tangent = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 raw = i == 0 ? centres[1] - centres[0]
                    : i == n - 1 ? centres[i] - centres[i - 1]
                    : centres[i + 1] - centres[i - 1];
                tangent[i] = raw.sqrMagnitude > 1e-12f ? raw.normalized : Vector3.right;
            }

            var side = new Vector3[n];
            var up = new Vector3[n];
            Vector3 carry = Vector3.Cross(tangent[0], Vector3.up);
            if (carry.sqrMagnitude < 1e-8f) carry = Vector3.Cross(tangent[0], Vector3.forward);
            carry.Normalize();
            for (int i = 0; i < n; i++)
            {
                Vector3 t = tangent[i];
                if (i > 0)
                {
                    Vector3 transported = carry - t * Vector3.Dot(carry, t);
                    if (transported.sqrMagnitude < 1e-8f)
                    {
                        transported = Vector3.Cross(t, Vector3.up);
                        if (transported.sqrMagnitude < 1e-8f) transported = Vector3.Cross(t, Vector3.forward);
                    }
                    carry = transported.normalized;
                }
                Vector3 frameUp = Vector3.Cross(carry, t);
                if (frameUp.y < -0.02f)
                {
                    carry = -carry;
                    frameUp = -frameUp;
                }
                if (frameUp.sqrMagnitude < 1e-8f) frameUp = Vector3.up;
                side[i] = carry;
                up[i] = frameUp.normalized;
            }

            int cols = ring + 1;
            var b = new Builder();
            var ids = new int[n, cols];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < cols; j++)
                {
                    float v = j == ring ? 1f : ringV[j];
                    float a = v * Mathf.PI * 2f;
                    float ca = Mathf.Cos(a);
                    float sa = Mathf.Sin(a);
                    float hh = sa >= 0f ? halfHeightTop[i] : halfHeightBottom[i];
                    Vector3 radial = side[i] * (ca * halfWidth[i]) + up[i] * (sa * hh);
                    Vector3 normal = radial.sqrMagnitude > 1e-10f ? radial : up[i];
                    ids[i, j] = b.Add(centres[i] + radial, normal, new Vector2(stationU[i], v));
                }
            }

            for (int i = 0; i < n - 1; i++)
            {
                for (int j = 0; j < ring; j++)
                {
                    float a = ringV[j] * Mathf.PI * 2f;
                    Vector3 hint = side[i] * Mathf.Cos(a) + up[i] * Mathf.Sin(a);
                    if (hint.sqrMagnitude < 1e-8f) hint = up[i];
                    int a0 = ids[i, j];
                    int a1 = ids[i, j + 1];
                    int b1 = ids[i + 1, j + 1];
                    int b0 = ids[i + 1, j];
                    b.Tri(a0, b0, b1, hint);
                    b.Tri(a0, b1, a1, hint);
                }
            }

            if (capStart)
            {
                int center = b.Add(centres[0], -tangent[0], new Vector2(stationU[0], 0.5f));
                for (int j = 0; j < ring; j++)
                    b.Tri(center, ids[0, j], ids[0, j + 1], -tangent[0]);
            }
            if (capEnd)
            {
                int center = b.Add(centres[n - 1], tangent[n - 1], new Vector2(stationU[n - 1], 0.5f));
                for (int j = 0; j < ring; j++)
                    b.Tri(center, ids[n - 1, j + 1], ids[n - 1, j], tangent[n - 1]);
            }
            return Finish(b, name);
        }

        /// <summary>Table pad height in the leg's local frame. Content-root pad top is SurfaceY + this.</summary>
        public const float PatientLegTableTop = -0.1073f;

        private static readonly float[] LegKeyX = { -0.40f, -0.30f, -0.15f, 0f, 0.10f, 0.17f, 0.21f, 0.25f, 0.33f, 0.42f, 0.52f, 0.62f };
        private static readonly float[] LegKeyW = { 0.090f, 0.086f, 0.078f, 0.070f, 0.058f, 0.050f, 0.050f, 0.053f, 0.059f, 0.052f, 0.038f, 0.032f };
        private static readonly float[] LegKeyH = { 0.074f, 0.070f, 0.064f, 0.058f, 0.048f, 0.044f, 0.046f, 0.045f, 0.046f, 0.041f, 0.033f, 0.029f };

        /// <summary>Cross-section of the operative leg at local x. Top skin at x = 0 is y = 0.</summary>
        public static void PatientLegSection(float x, out float halfWidth, out float halfHeightTop, out float halfHeightBottom, out float centreY)
        {
            halfWidth = Mathf.Max(0.01f, SampleKeys(LegKeyX, LegKeyW, x));
            halfHeightTop = Mathf.Max(0.01f, SampleKeys(LegKeyX, LegKeyH, x));
            halfHeightBottom = 0.85f * halfHeightTop;
            centreY = PatientLegTableTop + halfHeightBottom;
        }

        public static Mesh PatientLeg()
        {
            float[] xs = LegStations();
            int n = xs.Length;
            var centres = new Vector3[n];
            var hw = new float[n];
            var ht = new float[n];
            var hb = new float[n];
            var su = new float[n];
            for (int i = 0; i < n; i++)
            {
                PatientLegSection(xs[i], out hw[i], out ht[i], out hb[i], out float cy);
                centres[i] = new Vector3(xs[i], cy, 0f);
                su[i] = (xs[i] + 0.40f) / 1.02f;
            }
            Mesh mesh = Loft("PatientLeg", centres, hw, ht, hb, su, LegRingV(), true, true);
            ApplyLegDetail(mesh);
            return mesh;
        }

        /// <summary>Blue towels over the thigh with a window on the anterior mid-thigh, flaring down onto the pad.</summary>
        public static Mesh SurgicalTowelFrame()
        {
            float[] xs = TowelStations();
            float[] degs = TowelAngles();
            int n = xs.Length;
            int m = degs.Length;
            const float offset = 0.0025f;
            var b = new Builder();
            var ids = new int[n, m];
            var pos = new Vector3[n, m];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < m; j++)
                {
                    float rad = degs[j] * Mathf.Deg2Rad;
                    pos[i, j] = LegPoint(xs[i], rad, offset);
                    Vector3 radial = pos[i, j] - new Vector3(xs[i], 0f, 0f);
                    float u = (xs[i] + 0.15f) / 0.30f;
                    float v = (degs[j] - 15f) / 150f;
                    ids[i, j] = b.Add(pos[i, j], radial.sqrMagnitude > 1e-8f ? radial : Vector3.up, new Vector2(u, v));
                }
            }
            for (int i = 0; i < n - 1; i++)
            {
                for (int j = 0; j < m - 1; j++)
                {
                    if (TowelCellInHole(xs[i], xs[i + 1], degs[j], degs[j + 1])) continue;
                    float rad = degs[j] * Mathf.Deg2Rad;
                    Vector3 hint = new Vector3(0f, Mathf.Sin(rad), Mathf.Cos(rad));
                    b.Tri(ids[i, j], ids[i + 1, j], ids[i + 1, j + 1], hint);
                    b.Tri(ids[i, j], ids[i + 1, j + 1], ids[i, j + 1], hint);
                }
            }
            AddTowelFlare(b, xs, pos, ids, 0, 1f);
            AddTowelFlare(b, xs, pos, ids, m - 1, -1f);
            return Finish(b, "SurgicalTowel");
        }

        /// <summary>3 mm darker hem on the cloth side of the operative window.</summary>
        public static Mesh SurgicalTowelHem()
        {
            var b = new Builder();
            const float lift = 0.0031f;
            const int arcSteps = 36;
            const int xSteps = 40;
            AddRibbon(b, ArcRow(-0.070f, -0.063f, 0.063f, arcSteps, lift), ArcRow(-0.073f, -0.063f, 0.063f, arcSteps, lift));
            AddRibbon(b, ArcRow(0.070f, -0.063f, 0.063f, arcSteps, lift), ArcRow(0.073f, -0.063f, 0.063f, arcSteps, lift));
            AddRibbon(b, XRow(0.060f, -0.073f, 0.073f, xSteps, lift), XRow(0.063f, -0.073f, 0.073f, xSteps, lift));
            AddRibbon(b, XRow(-0.060f, -0.073f, 0.073f, xSteps, lift), XRow(-0.063f, -0.073f, 0.073f, xSteps, lift));
            return Finish(b, "TowelHem");
        }

        /// <summary>Soft mound over the hips, in content-root space. <paramref name="tableTop"/> is the pad's top.</summary>
        public static Mesh TorsoDrape(float tableTop)
        {
            float[] xs = Range(-0.98f, -0.27f, 0.02f);
            int n = xs.Length;
            var centres = new Vector3[n];
            var hw = new float[n];
            var ht = new float[n];
            var hb = new float[n];
            var su = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = Mathf.InverseLerp(-0.27f, -0.45f, xs[i]);
                float h = Mathf.Lerp(0.05f, 0.13f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t)));
                hw[i] = 0.26f;
                ht[i] = h;
                hb[i] = 0.004f;
                centres[i] = new Vector3(xs[i], tableTop, 0.66f);
                su[i] = (xs[i] + 0.98f) / 0.71f;
            }
            return Loft("TorsoDrape", centres, hw, ht, hb, su, RingFractions(32), true, false);
        }

        /// <summary>Contralateral leg under a drape, in content-root space, resting on the pad.</summary>
        public static Mesh DrapedLeg(float tableTop)
        {
            float[] xs = Range(-0.40f, 0.66f, 0.018f);
            int n = xs.Length;
            var centres = new Vector3[n];
            var hw = new float[n];
            var ht = new float[n];
            var hb = new float[n];
            var su = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.40f, 0.66f, xs[i]));
                float top = Mathf.Lerp(0.07f, 0.045f, t);
                float bottom = 0.85f * top;
                hw[i] = Mathf.Lerp(0.07f, 0.045f, t);
                ht[i] = top;
                hb[i] = bottom;
                centres[i] = new Vector3(xs[i], tableTop + bottom, 0.80f);
                su[i] = (xs[i] + 0.40f) / 1.06f;
            }
            return Loft("DrapedLeg", centres, hw, ht, hb, su, RingFractions(28), true, true);
        }

        /// <summary>Stockinette on the operative foot, in the leg's local frame. Heel on the pad, toes up.</summary>
        public static Mesh StockinetteFoot()
        {
            const int n = 16;
            PatientLegSection(0.62f, out _, out _, out _, out float ankleY);
            Vector3 p0 = new Vector3(0.62f, ankleY, 0f);
            Vector3 p1 = new Vector3(0.675f, PatientLegTableTop + 0.02f, -0.012f);
            Vector3 p2 = new Vector3(0.68f, PatientLegTableTop + 0.14f, -0.030f);
            var centres = new Vector3[n];
            var hw = new float[n];
            var ht = new float[n];
            var hb = new float[n];
            var su = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)(n - 1);
                float u = 1f - t;
                Vector3 p = (u * u * p0) + (2f * u * t * p1) + (t * t * p2);
                float width = t < 0.55f
                    ? Mathf.SmoothStep(0.035f, 0.045f, t / 0.55f)
                    : Mathf.SmoothStep(0.045f, 0.040f, (t - 0.55f) / 0.45f);
                float dome = 1f;
                if (t > 0.78f) dome = Mathf.Cos((t - 0.78f) / 0.22f * Mathf.PI * 0.5f);
                centres[i] = p;
                hw[i] = Mathf.Max(0.008f, width * dome);
                ht[i] = Mathf.Max(0.008f, 0.04f * dome);
                float room = p.y - PatientLegTableTop - 0.0015f;
                hb[i] = Mathf.Max(0.008f, Mathf.Min(ht[i], room));
                su[i] = t;
            }
            return Loft("StockinetteFoot", centres, hw, ht, hb, su, RingFractions(28), false, true);
        }

        /// <summary>Short cuff over the operative ankle, 4 mm outside the skin, in the leg's local frame.</summary>
        public static Mesh StockinetteCuff()
        {
            float[] xs = Range(0.56f, 0.62f, 0.004f);
            int n = xs.Length;
            var centres = new Vector3[n];
            var hw = new float[n];
            var ht = new float[n];
            var hb = new float[n];
            var su = new float[n];
            for (int i = 0; i < n; i++)
            {
                PatientLegSection(xs[i], out float w, out float top, out float bottom, out float cy);
                hw[i] = w + 0.004f;
                ht[i] = top + 0.004f;
                hb[i] = bottom + 0.004f;
                centres[i] = new Vector3(xs[i], cy, 0f);
                su[i] = (xs[i] - 0.56f) / 0.06f;
            }
            return Loft("StockinetteCuff", centres, hw, ht, hb, su, RingFractions(36), false, false);
        }

        private static Mesh Finish(Builder b, string name)
        {
            Mesh mesh = b.Build(name);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static float SampleKeys(float[] xs, float[] ys, float x)
        {
            int n = xs.Length;
            if (x <= xs[0]) return ys[0];
            if (x >= xs[n - 1]) return ys[n - 1];
            int i = 1;
            while (i < n && xs[i] < x) i++;
            int i1 = i - 1;
            int i2 = i;
            int i0 = i1 > 0 ? i1 - 1 : i1;
            int i3 = i2 < n - 1 ? i2 + 1 : i2;
            float span = xs[i2] - xs[i1];
            float t = span > 1e-6f ? (x - xs[i1]) / span : 0f;
            return Catmull(ys[i0], ys[i1], ys[i2], ys[i3], t);
        }

        private static float Catmull(float p0, float p1, float p2, float p3, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return 0.5f * ((2f * p1) + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
        }

        private static float[] LegStations()
        {
            var xs = new List<float>(180);
            for (int mm = -400; mm <= 620;)
            {
                xs.Add(mm / 1000f);
                if (mm == 620) break;
                int step = (mm >= -90 && mm < 90) ? 2 : 12;
                int next = mm + step;
                if (mm < -90 && next > -90) next = -90;
                else if (mm < 90 && next > 90) next = 90;
                if (next > 620) next = 620;
                mm = next;
            }
            return xs.ToArray();
        }

        private static float[] LegRingV()
        {
            var degs = new List<float>(128);
            void Add(float d)
            {
                if (d >= 360f) return;
                if (degs.Count == 0 || d > degs[degs.Count - 1] + 0.01f) degs.Add(d);
            }
            for (int t = 0; t < 450; t += 60) Add(t / 10f);
            for (int t = 450; t <= 1350; t += 12)
            {
                if (t / 10f > 90f) Add(90f);
                Add(t / 10f);
            }
            for (int t = 1350 + 60; t < 3600; t += 60) Add(t / 10f);
            var v = new float[degs.Count];
            for (int i = 0; i < degs.Count; i++) v[i] = degs[i] / 360f;
            return v;
        }

        private static float[] RingFractions(int segments)
        {
            if (segments < 3) segments = 3;
            var v = new float[segments];
            for (int i = 0; i < segments; i++) v[i] = i / (float)segments;
            return v;
        }

        private static void ApplyLegDetail(Mesh mesh)
        {
            Vector3[] verts = mesh.vertices;
            float patellaSigma = 0.18f * Mathf.PI;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 v = verts[i];
                PatientLegSection(v.x, out _, out _, out _, out float cy);
                float dy = v.y - cy;
                float ang = Mathf.Atan2(v.z, dy);
                float xg = (v.x - 0.205f) / 0.022f;
                float ag = ang / patellaSigma;
                float patella = 0.014f * Mathf.Exp(-0.5f * (xg * xg + ag * ag));
                float window = 0f;
                if (v.x > 0.26f && v.x < 0.58f)
                    window = TextureFactory.Ss(0.26f, 0.32f, v.x) * (1f - TextureFactory.Ss(0.52f, 0.58f, v.x));
                float crestAng = ang / 0.20f;
                float crest = 0.003f * window * Mathf.Exp(-0.5f * crestAng * crestAng);
                v.y += patella + crest;
                verts[i] = v;
            }
            mesh.vertices = verts;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
        }

        private static Vector3 LegPoint(float x, float angleRad, float offset)
        {
            PatientLegSection(x, out float hw, out float ht, out float hb, out float cy);
            float ca = Mathf.Cos(angleRad);
            float sa = Mathf.Sin(angleRad);
            float hh = sa >= 0f ? ht : hb;
            Vector3 radial = new Vector3(0f, sa * hh, ca * hw);
            Vector3 n = radial.sqrMagnitude > 1e-8f ? radial.normalized : Vector3.up;
            return new Vector3(x, cy, 0f) + radial + n * offset;
        }

        private static float[] TowelStations()
        {
            var xs = new List<float>(140);
            for (int mm = -150; mm <= 150;)
            {
                xs.Add(mm / 1000f);
                if (mm == 150) break;
                int step = (mm >= -90 && mm < 90) ? 2 : 4;
                int next = mm + step;
                if (mm < -90 && next > -90) next = -90;
                else if (mm < -70 && next > -70) next = -70;
                else if (mm < 70 && next > 70) next = 70;
                else if (mm < 90 && next > 90) next = 90;
                if (next > 150) next = 150;
                mm = next;
            }
            return xs.ToArray();
        }

        private static float[] TowelAngles()
        {
            float hole = (0.06f / 0.064f) * Mathf.Rad2Deg;
            var list = new List<float>();
            void Add(float d) { list.Add(d); }
            Add(15f);
            Add(90f);
            Add(90f - hole);
            Add(90f + hole);
            Add(45f);
            Add(135f);
            Add(165f);
            for (float d = 21f; d < 45f; d += 6f) Add(d);
            for (int i = 1; i < 75; i++) Add(45f + i * 1.2f);
            for (float d = 141f; d < 165f; d += 6f) Add(d);
            list.Sort();
            var unique = new List<float>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                if (unique.Count == 0 || list[i] > unique[unique.Count - 1] + 0.02f)
                    unique.Add(list[i]);
            }
            return unique.ToArray();
        }

        private static float ArcFromTop(float degrees)
        {
            return Mathf.Abs(degrees - 90f) * Mathf.Deg2Rad * 0.064f;
        }

        private static bool TowelCellInHole(float x0, float x1, float d0, float d1)
        {
            float maxX = Mathf.Max(Mathf.Abs(x0), Mathf.Abs(x1));
            float maxArc = Mathf.Max(ArcFromTop(d0), ArcFromTop(d1));
            return maxX <= 0.0704f && maxArc <= 0.0604f;
        }

        private static void AddTowelFlare(Builder b, float[] xs, Vector3[,] pos, int[,] ids, int edge, float zSign)
        {
            int n = xs.Length;
            var mid = new int[n];
            var drop = new int[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 p = pos[i, edge];
                Vector3 down = p;
                down.z += zSign * 0.04f;
                down.y = PatientLegTableTop + 0.003f;
                Vector3 hang = Vector3.Lerp(p, down, 0.5f);
                hang.y = Mathf.Lerp(p.y, down.y, 0.35f);
                float u = (xs[i] + 0.15f) / 0.30f;
                Vector3 hint = new Vector3(0f, 0.65f, zSign);
                mid[i] = b.Add(hang, hint, new Vector2(u, zSign > 0f ? -0.35f : 1.35f));
                drop[i] = b.Add(down, hint, new Vector2(u, zSign > 0f ? -0.7f : 1.7f));
            }
            for (int i = 0; i < n - 1; i++)
            {
                Vector3 hint = new Vector3(0f, 0.65f, zSign);
                b.Tri(ids[i, edge], ids[i + 1, edge], mid[i + 1], hint);
                b.Tri(ids[i, edge], mid[i + 1], mid[i], hint);
                b.Tri(mid[i], mid[i + 1], drop[i + 1], hint);
                b.Tri(mid[i], drop[i + 1], drop[i], hint);
            }
        }

        private static Vector3[] ArcRow(float x, float arc0, float arc1, int steps, float offset)
        {
            var row = new Vector3[steps + 1];
            for (int i = 0; i <= steps; i++)
            {
                float arc = Mathf.Lerp(arc0, arc1, i / (float)steps);
                row[i] = LegPoint(x, Mathf.PI * 0.5f + arc / 0.064f, offset);
            }
            return row;
        }

        private static Vector3[] XRow(float arc, float x0, float x1, int steps, float offset)
        {
            float angle = Mathf.PI * 0.5f + arc / 0.064f;
            var row = new Vector3[steps + 1];
            for (int i = 0; i <= steps; i++)
                row[i] = LegPoint(Mathf.Lerp(x0, x1, i / (float)steps), angle, offset);
            return row;
        }

        private static void AddRibbon(Builder b, Vector3[] inner, Vector3[] outer)
        {
            int n = inner.Length;
            var a = new int[n];
            var c = new int[n];
            for (int i = 0; i < n; i++)
            {
                Vector3 nrm = outer[i] - inner[i];
                if (nrm.sqrMagnitude < 1e-10f) nrm = Vector3.up;
                float u = n <= 1 ? 0f : i / (float)(n - 1);
                a[i] = b.Add(inner[i], nrm, new Vector2(u, 0f));
                c[i] = b.Add(outer[i], nrm, new Vector2(u, 1f));
            }
            for (int i = 0; i < n - 1; i++)
            {
                b.Tri(a[i], c[i], c[i + 1], Vector3.up);
                b.Tri(a[i], c[i + 1], a[i + 1], Vector3.up);
            }
        }

        private static void EdgeX(Builder b, Vector3 inner, float radius, int segments, int sy, int sz)
        {
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * (Mathf.PI * 0.5f) / segments;
                float a1 = (i + 1) * (Mathf.PI * 0.5f) / segments;
                Vector3 n0 = new Vector3(0f, sy * Mathf.Cos(a0), sz * Mathf.Sin(a0));
                Vector3 n1 = new Vector3(0f, sy * Mathf.Cos(a1), sz * Mathf.Sin(a1));
                Vector3 origin = new Vector3(0f, sy * inner.y, sz * inner.z);
                Vector3 along = new Vector3(inner.x, 0f, 0f);
                int p0 = b.Add(origin - along + n0 * radius, n0, new Vector2(0f, (float)i / segments));
                int p1 = b.Add(origin + along + n0 * radius, n0, new Vector2(1f, (float)i / segments));
                int p2 = b.Add(origin + along + n1 * radius, n1, new Vector2(1f, (float)(i + 1) / segments));
                int p3 = b.Add(origin - along + n1 * radius, n1, new Vector2(0f, (float)(i + 1) / segments));
                b.Quad(p0, p1, p2, p3, n0 + n1);
            }
        }

        private static void EdgeY(Builder b, Vector3 inner, float radius, int segments, int sx, int sz)
        {
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * (Mathf.PI * 0.5f) / segments;
                float a1 = (i + 1) * (Mathf.PI * 0.5f) / segments;
                Vector3 n0 = new Vector3(sx * Mathf.Cos(a0), 0f, sz * Mathf.Sin(a0));
                Vector3 n1 = new Vector3(sx * Mathf.Cos(a1), 0f, sz * Mathf.Sin(a1));
                Vector3 origin = new Vector3(sx * inner.x, 0f, sz * inner.z);
                Vector3 along = new Vector3(0f, inner.y, 0f);
                int p0 = b.Add(origin - along + n0 * radius, n0, new Vector2(0f, (float)i / segments));
                int p1 = b.Add(origin + along + n0 * radius, n0, new Vector2(1f, (float)i / segments));
                int p2 = b.Add(origin + along + n1 * radius, n1, new Vector2(1f, (float)(i + 1) / segments));
                int p3 = b.Add(origin - along + n1 * radius, n1, new Vector2(0f, (float)(i + 1) / segments));
                b.Quad(p0, p1, p2, p3, n0 + n1);
            }
        }

        private static void EdgeZ(Builder b, Vector3 inner, float radius, int segments, int sx, int sy)
        {
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * (Mathf.PI * 0.5f) / segments;
                float a1 = (i + 1) * (Mathf.PI * 0.5f) / segments;
                Vector3 n0 = new Vector3(sx * Mathf.Sin(a0), sy * Mathf.Cos(a0), 0f);
                Vector3 n1 = new Vector3(sx * Mathf.Sin(a1), sy * Mathf.Cos(a1), 0f);
                Vector3 origin = new Vector3(sx * inner.x, sy * inner.y, 0f);
                Vector3 along = new Vector3(0f, 0f, inner.z);
                int p0 = b.Add(origin - along + n0 * radius, n0, new Vector2(0f, (float)i / segments));
                int p1 = b.Add(origin + along + n0 * radius, n0, new Vector2(1f, (float)i / segments));
                int p2 = b.Add(origin + along + n1 * radius, n1, new Vector2(1f, (float)(i + 1) / segments));
                int p3 = b.Add(origin - along + n1 * radius, n1, new Vector2(0f, (float)(i + 1) / segments));
                b.Quad(p0, p1, p2, p3, n0 + n1);
            }
        }

        private static void Corner(Builder b, Vector3 inner, float radius, int segments, int sx, int sy, int sz)
        {
            var grid = new int[segments + 1, segments + 1];
            var normals = new Vector3[segments + 1, segments + 1];
            Vector3 corner = new Vector3(sx * inner.x, sy * inner.y, sz * inner.z);
            for (int i = 0; i <= segments; i++)
            {
                float phi = i * (Mathf.PI * 0.5f) / segments;
                for (int j = 0; j <= segments; j++)
                {
                    float theta = j * (Mathf.PI * 0.5f) / segments;
                    var normal = new Vector3(
                        sx * Mathf.Sin(phi) * Mathf.Cos(theta),
                        sy * Mathf.Cos(phi),
                        sz * Mathf.Sin(phi) * Mathf.Sin(theta));
                    normals[i, j] = normal;
                    grid[i, j] = b.Add(corner + normal * radius, normal, new Vector2((float)j / segments, (float)i / segments));
                }
            }
            for (int i = 0; i < segments; i++)
            for (int j = 0; j < segments; j++)
            {
                Vector3 n = normals[i, j] + normals[i + 1, j + 1];
                b.Quad(grid[i, j], grid[i, j + 1], grid[i + 1, j + 1], grid[i + 1, j], n);
            }
        }

        private static Vector3 SphereDir(float polar, float azimuth)
        {
            float sp = Mathf.Sin(polar);
            return new Vector3(sp * Mathf.Cos(azimuth), Mathf.Cos(polar), sp * Mathf.Sin(azimuth));
        }

        private static Vector2 UvRadial(Vector3 p, float scale)
        {
            return new Vector2(p.x / scale * 0.5f + 0.5f, p.z / scale * 0.5f + 0.5f);
        }

        private sealed class Builder
        {
            private readonly List<Vector3> verts = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Vector2> uvs = new List<Vector2>();
            private readonly List<int> tris = new List<int>();

            public int Add(Vector3 position, Vector3 normal, Vector2 uv)
            {
                verts.Add(position);
                normals.Add(normal.sqrMagnitude > 1e-8f ? normal.normalized : Vector3.up);
                uvs.Add(uv);
                return verts.Count - 1;
            }

            public void Face(Vector3 center, Vector3 axisU, Vector3 axisV, Vector3 normal)
            {
                int a = Add(center - axisU - axisV, normal, new Vector2(0f, 0f));
                int c = Add(center + axisU - axisV, normal, new Vector2(1f, 0f));
                int d = Add(center + axisU + axisV, normal, new Vector2(1f, 1f));
                int e = Add(center - axisU + axisV, normal, new Vector2(0f, 1f));
                Quad(a, c, d, e, normal);
            }

            public void Quad(int a, int b, int c, int d, Vector3 normal)
            {
                Tri(a, b, c, normal);
                Tri(a, c, d, normal);
            }

            public void Tri(int a, int b, int c, Vector3 normal)
            {
                Vector3 cross = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]);
                if (Vector3.Dot(cross, normal) < 0f)
                {
                    tris.Add(a);
                    tris.Add(c);
                    tris.Add(b);
                }
                else
                {
                    tris.Add(a);
                    tris.Add(b);
                    tris.Add(c);
                }
            }

            public Mesh Build(string meshName)
            {
                var mesh = new Mesh { name = meshName };
                if (verts.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(verts);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
