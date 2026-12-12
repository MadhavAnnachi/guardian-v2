using UnityEditor;
using UnityEngine;

namespace Guardian.XR.Editor
{
    /// <summary>URP Lit and Unlit materials under Assets/Materials/Generated. Missing shaders are logged.</summary>
    public static class MaterialFactory
    {
        public const string Root = "Assets/Materials/Generated";
        private const string LitName = "Universal Render Pipeline/Lit";
        private const string UnlitName = "Universal Render Pipeline/Unlit";

        public static Material Lit(string name, Color color, float metallic, float smoothness, Texture2D albedo, Texture2D normal, Texture2D emissionMap, Color emission, bool doubleSided = false)
        {
            Shader shader = Shader.Find(LitName);
            if (shader == null)
            {
                Debug.LogError("Guardian: shader missing: " + LitName);
                shader = Shader.Find("Sprites/Default");
            }
            Material mat = Save(name, shader);
            mat.SetColor("_BaseColor", color);
            mat.SetColor("_Color", color);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            if (albedo != null)
            {
                mat.SetTexture("_BaseMap", albedo);
                mat.SetTexture("_MainTex", albedo);
            }
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.EnableKeyword("_NORMALMAP");
                mat.SetFloat("_BumpScale", 1f);
            }
            if (doubleSided)
            {
                mat.SetFloat("_Cull", 0f);
                mat.doubleSidedGI = true;
            }
            bool emissive = emission.maxColorComponent > 0.001f || emissionMap != null;
            if (emissive)
            {
                mat.SetColor("_EmissionColor", emission);
                if (emissionMap != null) mat.SetTexture("_EmissionMap", emissionMap);
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        public static Material Unlit(string name, Color color, bool transparent, Texture2D texture)
        {
            Shader shader = Shader.Find(UnlitName);
            if (shader == null)
            {
                Debug.LogError("Guardian: shader missing: " + UnlitName);
                shader = Shader.Find("Sprites/Default");
            }
            Material mat = Save(name, shader);
            mat.SetColor("_BaseColor", color);
            mat.SetColor("_Color", color);
            if (texture != null)
            {
                mat.SetTexture("_BaseMap", texture);
                mat.SetTexture("_MainTex", texture);
            }
            if (transparent) SetTransparent(mat);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void SetTransparent(Material mat)
        {
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetFloat("_ZWrite", 0f);
            mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            mat.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = 3000;
        }

        private static Material Save(string name, Shader shader)
        {
            if (!AssetDatabase.IsValidFolder("Assets/Materials"))
                AssetDatabase.CreateFolder("Assets", "Materials");
            if (!AssetDatabase.IsValidFolder(Root))
                AssetDatabase.CreateFolder("Assets/Materials", "Generated");
            string path = Root + "/" + name + ".mat";
            if (AssetDatabase.LoadAssetAtPath<Material>(path) != null)
                AssetDatabase.DeleteAsset(path);
            var mat = new Material(shader) { name = name };
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }
    }
}
