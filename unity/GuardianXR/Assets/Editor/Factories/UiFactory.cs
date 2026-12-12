using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.TextCore.LowLevel;

namespace Guardian.XR.Editor
{
    /// <summary>World-space canvas helpers. One canvas unit is one millimetre (canvas scale 0.001).</summary>
    public static class UiFactory
    {
        private const string Glyphs = "—–·°±µ→←↑↓●";

        public static TMP_FontAsset InterRegular;
        public static TMP_FontAsset InterMedium;
        public static TMP_FontAsset InterSemiBold;
        public static TMP_FontAsset InterBold;
        public static TMP_FontAsset MonoRegular;
        public static TMP_FontAsset MonoMedium;
        public static TMP_FontAsset MonoSemiBold;

        public static void CreateFonts()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Fonts/SDF"))
            {
                if (!AssetDatabase.IsValidFolder("Assets/Fonts"))
                    AssetDatabase.CreateFolder("Assets", "Fonts");
                AssetDatabase.CreateFolder("Assets/Fonts", "SDF");
            }
            InterRegular = Make("Inter-Regular", "Assets/Fonts/Inter-Regular.ttf");
            InterMedium = Make("Inter-Medium", "Assets/Fonts/Inter-Medium.ttf");
            InterSemiBold = Make("Inter-SemiBold", "Assets/Fonts/Inter-SemiBold.ttf");
            InterBold = Make("Inter-Bold", "Assets/Fonts/Inter-Bold.ttf");
            MonoRegular = Make("JetBrainsMono-Regular", "Assets/Fonts/JetBrainsMono-Regular.ttf");
            MonoMedium = Make("JetBrainsMono-Medium", "Assets/Fonts/JetBrainsMono-Medium.ttf");
            MonoSemiBold = Make("JetBrainsMono-SemiBold", "Assets/Fonts/JetBrainsMono-SemiBold.ttf");
        }

        public static RectTransform WorldCanvas(Transform parent, string name, float width, float height, Vector3 position, Quaternion rotation)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, rotation);
            go.transform.localScale = Vector3.one * 0.001f;
            Canvas canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1
                | AdditionalCanvasShaderChannels.Normal
                | AdditionalCanvasShaderChannels.Tangent;
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(width, height);
            return rt;
        }

        public static void Glass(RectTransform canvas)
        {
            Vector2 size = canvas.sizeDelta;
            Image plate = Image(canvas, "Glass", TextureFactory.Rounded, ConsoleTheme.Panel, 0f, 0f, size.x, size.y, false);
            plate.type = UnityEngine.UI.Image.Type.Sliced;
            Image border = Image(canvas, "Border", TextureFactory.Border, ConsoleTheme.PanelBorder, 0f, 0f, size.x, size.y, false);
            border.type = UnityEngine.UI.Image.Type.Sliced;
        }

        public static Image Image(RectTransform parent, string name, Sprite sprite, Color color, float x, float y, float w, float h, bool raycast)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            Place(rt, x, y, w, h, new Vector2(0.5f, 0.5f));
            Image image = go.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = raycast;
            image.type = sprite != null && sprite.border.sqrMagnitude > 0.01f ? UnityEngine.UI.Image.Type.Sliced : UnityEngine.UI.Image.Type.Simple;
            return image;
        }

        public static TMP_Text Text(RectTransform parent, string name, string value, TMP_FontAsset font, float size, Color color, TextAlignmentOptions alignment, float x, float y, float w, float h, float spacing, bool wrap, Vector2 pivot)
        {
            var go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            Place(rt, x, y, w, h, pivot);
            TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
            text.text = value;
            text.font = font;
            text.fontSize = size;
            text.color = color;
            text.alignment = alignment;
            text.characterSpacing = spacing;
            text.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Overflow;
            text.raycastTarget = false;
            text.richText = false;
            return text;
        }

        public static void Place(RectTransform rt, float x, float y, float w, float h, Vector2 pivot)
        {
            // Coordinates are relative to the parent's centre; the pivot only picks which edge x/y name.
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = pivot;
            rt.sizeDelta = new Vector2(w, h);
            rt.anchoredPosition = new Vector2(x, y);
            rt.localScale = Vector3.one;
            rt.localRotation = Quaternion.identity;
        }

        public static PanelButton Button(RectTransform parent, string name, string action, PanelButton.Kind kind, string caption, TMP_FontAsset font, float fontSize, float x, float y, float w, float h)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            Place(rt, x, y, w, h, new Vector2(0.5f, 0.5f));
            Image background = go.AddComponent<Image>();
            background.sprite = TextureFactory.Rounded;
            background.type = UnityEngine.UI.Image.Type.Sliced;
            background.raycastTarget = false;

            var outlineGo = new GameObject("Outline", typeof(RectTransform), typeof(CanvasRenderer));
            RectTransform outlineRt = outlineGo.GetComponent<RectTransform>();
            outlineRt.SetParent(rt, false);
            Place(outlineRt, 0f, 0f, w, h, new Vector2(0.5f, 0.5f));
            Image outline = outlineGo.AddComponent<Image>();
            outline.sprite = TextureFactory.Border;
            outline.type = UnityEngine.UI.Image.Type.Sliced;
            outline.raycastTarget = false;

            TMP_Text label = Text(rt, "Label", caption, font, fontSize, Color.white, TextAlignmentOptions.Center, 0f, 0f, w - 8f, h - 8f, 1f, false, new Vector2(0.5f, 0.5f));

            BoxCollider box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(w, h, 16f);
            PanelButton button = go.AddComponent<PanelButton>();
            button.action = action;
            button.kind = kind;
            button.background = background;
            button.outline = outline;
            button.label = label;
            button.ApplyImmediate();
            return button;
        }

        private static TMP_FontAsset Make(string assetName, string fontPath)
        {
            string path = "Assets/Fonts/SDF/" + assetName + " SDF.asset";
            try
            {
                Font font = AssetDatabase.LoadAssetAtPath<Font>(fontPath);
                if (font == null)
                {
                    Debug.LogError("Guardian: font missing at " + fontPath);
                    return AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
                }
                if (AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path) != null)
                    AssetDatabase.DeleteAsset(path);
                TMP_FontAsset asset = TMP_FontAsset.CreateFontAsset(font, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
                if (asset == null)
                {
                    Debug.LogError("Guardian: TMP_FontAsset.CreateFontAsset returned null for " + fontPath);
                    return null;
                }
                string characters = AsciiPlus();
                string missing;
                asset.TryAddCharacters(characters, out missing, false);
                if (missing != null && missing.Length > 0)
                    Debug.LogWarning("Guardian: " + assetName + " is missing " + missing.Length + " glyphs.");
                AssetDatabase.CreateAsset(asset, path);
                if (asset.atlasTextures != null)
                {
                    for (int i = 0; i < asset.atlasTextures.Length; i++)
                    {
                        if (asset.atlasTextures[i] != null)
                            AssetDatabase.AddObjectToAsset(asset.atlasTextures[i], asset);
                    }
                }
                if (asset.material != null)
                    AssetDatabase.AddObjectToAsset(asset.material, asset);
                EditorUtility.SetDirty(asset);
                return asset;
            }
            catch (System.Exception ex)
            {
                Debug.LogError("Guardian: font asset " + assetName + " failed: " + ex.Message);
                return AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(path);
            }
        }

        private static string AsciiPlus()
        {
            var builder = new StringBuilder();
            for (int i = 32; i <= 126; i++) builder.Append((char)i);
            builder.Append(Glyphs);
            return builder.ToString();
        }
    }
}
