using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Guardian.Core;

namespace Guardian.XR
{
    /// <summary>
    /// Last 10 s of information age. Null samples break the line. Guide lines are display bands, not enforced limits.
    /// </summary>
    public sealed class SparklineGraphic : MaskableGraphic
    {
        public float yMaxMs = 300f;
        public float lineThickness = 2.5f;
        public float fadeGuideMs = 80f;
        public float disarmGuideMs = 250f;

        private readonly List<float> times = new List<float>(128);
        private readonly List<float> values = new List<float>(128);
        private readonly List<bool> gaps = new List<bool>(128);
        private float windowNow;
        private float windowSpan = 10f;

        public void SetSamples(double nowS, double spanS, List<LatencySample> samples)
        {
            times.Clear();
            values.Clear();
            gaps.Clear();
            windowNow = (float)nowS;
            windowSpan = spanS > 0.001 ? (float)spanS : 10f;
            if (samples != null)
            {
                for (int i = 0; i < samples.Count; i++)
                {
                    times.Add((float)samples[i].TimeS);
                    gaps.Add(!samples[i].Ms.HasValue);
                    values.Add(samples[i].Ms.HasValue ? (float)samples[i].Ms.Value : 0f);
                }
            }
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect rect = GetPixelAdjustedRect();
            Color32 cyan = color * ConsoleTheme.Accent;
            Color32 fill = cyan;
            fill.a = (byte)Mathf.RoundToInt(255f * 0.12f);
            Color32 amber = color * ConsoleTheme.Caution;
            Color32 red = color * ConsoleTheme.Alert;
            AddDashedHorizontal(vh, rect, YOf(rect, fadeGuideMs), 1f, amber);
            AddDashedHorizontal(vh, rect, YOf(rect, disarmGuideMs), 1f, red);
            AddSeries(vh, rect, fill, cyan);
        }

        private float YOf(Rect rect, float ms)
        {
            float t = yMaxMs <= 0f ? 0f : Mathf.Clamp01(ms / yMaxMs);
            return rect.yMin + t * rect.height;
        }

        private float XOf(Rect rect, float time)
        {
            float u = windowSpan <= 0f ? 1f : Mathf.Clamp01((time - (windowNow - windowSpan)) / windowSpan);
            return rect.xMin + u * rect.width;
        }

        private void AddSeries(VertexHelper vh, Rect rect, Color32 fill, Color32 line)
        {
            int runStart = -1;
            for (int i = 0; i <= times.Count; i++)
            {
                bool broken = i == times.Count || gaps[i];
                if (!broken)
                {
                    if (runStart < 0) runStart = i;
                    continue;
                }
                if (runStart >= 0 && i - runStart >= 2)
                    AddRun(vh, rect, runStart, i - 1, fill, line);
                else if (runStart >= 0 && i - runStart == 1)
                    AddPoint(vh, rect, runStart, line);
                runStart = -1;
            }
        }

        private void AddRun(VertexHelper vh, Rect rect, int from, int to, Color32 fill, Color32 line)
        {
            float baseline = rect.yMin;
            for (int i = from; i < to; i++)
            {
                Vector2 a = new Vector2(XOf(rect, times[i]), YOf(rect, values[i]));
                Vector2 b = new Vector2(XOf(rect, times[i + 1]), YOf(rect, values[i + 1]));
                AddQuad(vh,
                    new Vector2(a.x, baseline),
                    new Vector2(b.x, baseline),
                    new Vector2(b.x, b.y),
                    new Vector2(a.x, a.y),
                    fill);
                AddSegment(vh, a, b, lineThickness, line);
            }
        }

        private void AddPoint(VertexHelper vh, Rect rect, int index, Color32 line)
        {
            Vector2 p = new Vector2(XOf(rect, times[index]), YOf(rect, values[index]));
            float h = lineThickness * 0.5f;
            AddQuad(vh, p + new Vector2(-h, -h), p + new Vector2(h, -h), p + new Vector2(h, h), p + new Vector2(-h, h), line);
        }

        private static void AddSegment(VertexHelper vh, Vector2 a, Vector2 b, float thickness, Color32 color)
        {
            Vector2 delta = b - a;
            if (delta.sqrMagnitude < 1e-6f) return;
            Vector2 n = new Vector2(-delta.y, delta.x).normalized * (thickness * 0.5f);
            AddQuad(vh, a - n, a + n, b + n, b - n, color);
        }

        private static void AddDashedHorizontal(VertexHelper vh, Rect rect, float y, float thickness, Color32 color)
        {
            float dash = 4f;
            float gap = 3f;
            float x = rect.xMin;
            float half = thickness * 0.5f;
            while (x < rect.xMax)
            {
                float x1 = Mathf.Min(x + dash, rect.xMax);
                AddQuad(vh, new Vector2(x, y - half), new Vector2(x1, y - half), new Vector2(x1, y + half), new Vector2(x, y + half), color);
                x = x1 + gap;
            }
        }

        private static void AddQuad(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 color)
        {
            int i = vh.currentVertCount;
            vh.AddVert(a, color, Vector2.zero);
            vh.AddVert(b, color, Vector2.zero);
            vh.AddVert(c, color, Vector2.zero);
            vh.AddVert(d, color, Vector2.zero);
            vh.AddTriangle(i, i + 1, i + 2);
            vh.AddTriangle(i, i + 2, i + 3);
        }
    }
}
