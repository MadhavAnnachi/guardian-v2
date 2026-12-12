using System.IO;
using UnityEditor;
using UnityEngine;

namespace Guardian.XR.Editor
{
    /// <summary>PNG textures and 9-slice sprites under Assets/Generated/Textures. Re-running overwrites them.</summary>
    public static class TextureFactory
    {
        public const string Root = "Assets/Generated/Textures";

        public static Texture2D LegAlbedo { get; private set; }
        public static Texture2D LegNormal { get; private set; }
        public static Texture2D Cloth { get; private set; }
        public static Texture2D Glow { get; private set; }
        public static Texture2D Dash { get; private set; }
        public static Sprite Rounded { get; private set; }
        public static Sprite Border { get; private set; }
        public static Sprite Solid { get; private set; }
        public static Sprite Chevron { get; private set; }
        public static Sprite Circle { get; private set; }
        public static Sprite Recenter { get; private set; }

        public static void BuildAll()
        {
            Ensure();
            LegAlbedo = SaveTexture("LegAlbedo", 1024, 1024, LegAlbedoPixels(1024), true, false, false, false, true);
            LegNormal = SaveTexture("LegNormal", 1024, 1024, LegNormalPixels(1024), false, true, false, false, true);
            Cloth = SaveTexture("Cloth", 512, 512, ClothPixels(512), false, true, false, true);
            Glow = SaveTexture("Glow", 128, 128, GlowPixels(128), true, false, false, false);
            Dash = SaveTexture("Dash", 16, 4, DashPixels(), true, false, true, true);
            Rounded = SaveSprite("Rounded", 128, 128, RoundedPixels(false), new Vector4(18f, 18f, 18f, 18f));
            Border = SaveSprite("Border", 128, 128, RoundedPixels(true), new Vector4(18f, 18f, 18f, 18f));
            Solid = SaveSprite("Solid", 8, 8, SolidPixels(), Vector4.zero);
            Chevron = SaveSprite("Chevron", 64, 64, ChevronPixels(), Vector4.zero);
            Circle = SaveSprite("Circle", 64, 64, CirclePixels(), Vector4.zero);
            Recenter = SaveSprite("Recenter", 64, 64, RecenterPixels(), Vector4.zero);
        }

        private static void Ensure()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Generated"))
                AssetDatabase.CreateFolder("Assets", "Generated");
            if (!AssetDatabase.IsValidFolder(Root))
                AssetDatabase.CreateFolder("Assets/Generated", "Textures");
        }

        // Periodic in v: the sample sits on a circle so v = 0 and v = 1 match (the leg's UV seam).
        private static float CircleNoise(float u, float v, float freq, float seed)
        {
            float a = v * Mathf.PI * 2f;
            float k = freq * 0.18f;
            float x = u * freq + Mathf.Cos(a) * k + seed;
            float y = Mathf.Sin(a) * k + seed * 0.37f;
            return Mathf.PerlinNoise(x, y);
        }

        private static float CircleFbm(float u, float v, float freq, int octaves, float seed)
        {
            float sum = 0f, amp = 0.5f, norm = 0f, f = freq;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * CircleNoise(u, v, f, seed + i * 19.7f);
                norm += amp;
                amp *= 0.5f;
                f *= 2.02f;
            }
            return sum / Mathf.Max(norm, 1e-5f);
        }

        // Periodic in both axes so the cloth normal can repeat.
        private static float TorusNoise(float u, float v, float freq, float seed)
        {
            float au = u * Mathf.PI * 2f;
            float av = v * Mathf.PI * 2f;
            float k = freq * 0.22f;
            float x = Mathf.Cos(au) * k + Mathf.Sin(av) * k + seed;
            float y = Mathf.Sin(au) * k - Mathf.Cos(av) * k + seed * 1.3f;
            return Mathf.PerlinNoise(x + 0.5f, y + 0.5f);
        }

        private static float TorusFbm(float u, float v, float freq, int octaves, float seed)
        {
            float sum = 0f, amp = 0.5f, norm = 0f, f = freq;
            for (int i = 0; i < octaves; i++)
            {
                sum += amp * TorusNoise(u, v, f, seed + i * 11.3f);
                norm += amp;
                amp *= 0.5f;
                f *= 2.05f;
            }
            return sum / Mathf.Max(norm, 1e-5f);
        }

        /// <summary>GLSL-style smoothstep: 0 at edge0, 1 at edge1 (Unity's Mathf.SmoothStep interpolates instead).</summary>
        internal static float Ss(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        private static Color32 LegColor(float u, float v)
        {
            float x = u * 1.02f - 0.40f;
            float dv = Mathf.Repeat(v - 0.25f + 0.5f, 1f) - 0.5f;
            float arc = dv * (Mathf.PI * 2f * 0.064f);
            float mottle = (CircleFbm(u, v, 6.5f, 4, 1.7f) - 0.5f) * 0.08f;
            float fine = (CircleFbm(u, v, 22f, 2, 4.2f) - 0.5f) * 0.03f;
            float knee = Mathf.Exp(-Mathf.Pow((x - 0.20f) / 0.07f, 2f));
            float cap = Mathf.Exp(-Mathf.Pow(dv / 0.055f, 2f));
            float redden = Mathf.Clamp01(knee * 0.55f + knee * cap * 0.85f);
            Color color = Color.Lerp(ConsoleTheme.Skin, ConsoleTheme.SkinKnee, redden);
            float shade = 1f + mottle + fine;
            color.r = Mathf.Clamp01(color.r * shade);
            color.g = Mathf.Clamp01(color.g * shade);
            color.b = Mathf.Clamp01(color.b * shade);

            float wob = (CircleFbm(u * 2.4f, v, 3.5f, 3, 5.5f) - 0.5f) * 0.016f;
            float nx = x / (0.13f + wob);
            float ny = arc / (0.10f + wob * 0.7f);
            float e = Mathf.Sqrt(nx * nx + ny * ny);
            float fall = 0.010f / 0.115f;
            float iodine = 1f - Ss(1f - fall, 1f + fall * 0.35f, e);
            if (iodine > 0.001f)
            {
                float streak = 0.5f + 0.5f * Mathf.Sin(x * 95f + arc * 28f + CircleFbm(u, v, 9f, 2, 9.4f) * 2.4f);
                Color stain = ConsoleTheme.Iodine * Mathf.Lerp(0.78f, 1f, Ss(0.35f, 0.8f, streak));
                color = Color.Lerp(color, stain, iodine * 0.75f);
            }

            float dist = Mathf.Sqrt(x * x + arc * arc);
            float ring = 1f - Ss(0.00045f, 0.0008f, Mathf.Abs(dist - 0.018f));
            float ang = Mathf.Atan2(arc, x);
            float dash = Ss(0.02f, 0.28f, Mathf.Sin(ang * 10f));
            float hx = 1f - Ss(0.0025f, 0.0032f, Mathf.Abs(x));
            float hy = 1f - Ss(0.00045f, 0.00085f, Mathf.Abs(arc));
            float vx = 1f - Ss(0.00045f, 0.00085f, Mathf.Abs(x));
            float vy = 1f - Ss(0.0025f, 0.0032f, Mathf.Abs(arc));
            float mark = Mathf.Clamp01(ring * dash + Mathf.Max(hx * hy, vx * vy));
            color = Color.Lerp(color, ConsoleTheme.SkinMarker, mark);
            color.a = 1f;
            return color;
        }

        private static Color32[] LegAlbedoPixels(int size)
        {
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                    pixels[y * size + x] = LegColor(x / (float)size, v);
            }
            return pixels;
        }

        private static float Pore(float u, float v)
        {
            return CircleFbm(u, v, 16f, 3, 2.6f) * 0.65f + CircleFbm(u, v, 5f, 2, 8.1f) * 0.35f;
        }

        private static Color32[] LegNormalPixels(int size)
        {
            var pixels = new Color32[size * size];
            float du = 1f / size;
            for (int y = 0; y < size; y++)
            {
                int ym = (y - 1 + size) % size;
                int yp = (y + 1) % size;
                float v = y / (float)size;
                float vd = ym / (float)size;
                float vu = yp / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float hl = Pore(u - du, v);
                    float hr = Pore(u + du, v);
                    float hd = Pore(u, vd);
                    float hu = Pore(u, vu);
                    Vector3 normal = new Vector3((hl - hr) * 1.15f, (hd - hu) * 1.15f, 1f).normalized;
                    pixels[y * size + x] = new Color(normal.x * 0.5f + 0.5f, normal.y * 0.5f + 0.5f, normal.z * 0.5f + 0.5f, 1f);
                }
            }
            return pixels;
        }

        private static float ClothHeight(float u, float v)
        {
            const float threads = 34f;
            float fu = u * threads;
            float fv = v * threads;
            float tu = Mathf.Abs(Mathf.Repeat(fu, 1f) - 0.5f);
            float tv = Mathf.Abs(Mathf.Repeat(fv, 1f) - 0.5f);
            float yarnU = Mathf.Cos(tu * Mathf.PI);
            float yarnV = Mathf.Cos(tv * Mathf.PI);
            int warpOver = ((Mathf.FloorToInt(fu) + Mathf.FloorToInt(fv)) & 1) == 0 ? 1 : 0;
            float weave = warpOver == 1 ? yarnU * 0.72f + yarnV * 0.22f : yarnV * 0.72f + yarnU * 0.22f;
            float wrinkle = (TorusFbm(u, v, 3.1f, 4, 1.4f) - 0.5f) * 2f;
            return weave * 0.42f + wrinkle * 0.58f;
        }

        private static Color32[] ClothPixels(int size)
        {
            var pixels = new Color32[size * size];
            float du = 1f / size;
            for (int y = 0; y < size; y++)
            {
                int ym = (y - 1 + size) % size;
                int yp = (y + 1) % size;
                for (int x = 0; x < size; x++)
                {
                    int xm = (x - 1 + size) % size;
                    int xp = (x + 1) % size;
                    float u = x / (float)size;
                    float v = y / (float)size;
                    float hl = ClothHeight(xm / (float)size, v);
                    float hr = ClothHeight(xp / (float)size, v);
                    float hd = ClothHeight(u, ym / (float)size);
                    float hu = ClothHeight(u, yp / (float)size);
                    Vector3 normal = new Vector3((hl - hr) * 2.4f, (hd - hu) * 2.4f, 1f).normalized;
                    pixels[y * size + x] = new Color(normal.x * 0.5f + 0.5f, normal.y * 0.5f + 0.5f, normal.z * 0.5f + 0.5f, 1f);
                }
            }
            return pixels;
        }

        private static Color32[] GlowPixels(int size)
        {
            var pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x - half) / half;
                float dy = (y - half) / half;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d);
                a = a * a;
                pixels[y * size + x] = new Color(1f, 1f, 1f, a);
            }
            return pixels;
        }

        private static Color32[] DashPixels()
        {
            const int w = 16;
            const int h = 4;
            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool on = x < 8;
                pixels[y * w + x] = on ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
            }
            return pixels;
        }

        private static float SdRound(float px, float py, float half, float radius)
        {
            float qx = Mathf.Abs(px) - (half - radius);
            float qy = Mathf.Abs(py) - (half - radius);
            float outside = Mathf.Sqrt(Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) + Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f));
            float inside = Mathf.Min(Mathf.Max(qx, qy), 0f);
            return outside + inside - radius;
        }

        private static Color32[] RoundedPixels(bool strokeOnly)
        {
            const int size = 128;
            const float radius = 18f;
            const float stroke = 1.5f;
            float half = (size - 1) * 0.5f;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float sd = SdRound(x - half, y - half, half, radius);
                float cover = Mathf.Clamp01(0.5f - sd);
                float alpha = cover;
                if (strokeOnly)
                {
                    float inner = Mathf.Clamp01(0.5f - (sd + stroke));
                    alpha = Mathf.Clamp01(cover - inner);
                }
                byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
            return pixels;
        }

        private static Color32[] SolidPixels()
        {
            var pixels = new Color32[8 * 8];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255, 255, 255, 255);
            return pixels;
        }

        private static Color32[] CirclePixels()
        {
            const int size = 64;
            var pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(half, half));
                float a = Mathf.Clamp01(half - 1f - d);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
            return pixels;
        }

        private static Color32[] ChevronPixels()
        {
            const int size = 64;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float nx = x / (float)(size - 1);
                float ny = y / (float)(size - 1);
                float spine = Mathf.Abs(ny - 0.5f) * 1.15f + 0.18f;
                float dist = Mathf.Abs(nx - spine);
                bool on = dist < 0.09f && nx > 0.16f && nx < 0.82f;
                pixels[y * size + x] = on ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
            }
            return pixels;
        }

        private static Color32[] RecenterPixels()
        {
            const int size = 64;
            var pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = x - half;
                float dy = y - half;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                bool ring = d > 16f && d < 22f && !(dx > 6f && dy > 6f);
                bool arrow = dx > 4f && dy > 4f && dx < 24f && dy < 24f && (Mathf.Abs(dy - dx) < 3.2f || (dx > 16f && dy > 8f && dy < 24f) || (dy > 16f && dx > 8f && dx < 24f));
                bool on = ring || arrow;
                pixels[y * size + x] = on ? new Color32(255, 255, 255, 255) : new Color32(255, 255, 255, 0);
            }
            return pixels;
        }

        private static Texture2D SaveTexture(string name, int width, int height, Color32[] pixels, bool srgb, bool normal, bool point, bool repeat, bool repeatV = false)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.SetPixels32(pixels);
            tex.Apply();
            string path = Root + "/" + name + ".png";
            File.WriteAllBytes(Absolute(path), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = srgb && !normal;
            if (normal)
            {
                importer.textureType = TextureImporterType.NormalMap;
                SerializedObject so = new SerializedObject(importer);
                SerializedProperty convert = so.FindProperty("m_ConvertToNormalMap");
                if (convert != null) convert.boolValue = false;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            importer.alphaIsTransparency = !normal;
            importer.mipmapEnabled = !point;
            importer.filterMode = point ? FilterMode.Point : FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.wrapModeU = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            importer.wrapModeV = (repeat || repeatV) ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static string Absolute(string assetPath)
        {
            string project = Path.GetDirectoryName(Application.dataPath);
            return Path.Combine(project, assetPath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static Sprite SaveSprite(string name, int width, int height, Color32[] pixels, Vector4 border)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.SetPixels32(pixels);
            tex.Apply();
            string path = Root + "/" + name + ".png";
            File.WriteAllBytes(Absolute(path), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 100f;
            importer.spriteBorder = border;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.sRGBTexture = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }
    }
}
