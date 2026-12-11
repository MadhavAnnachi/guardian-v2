using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Guardian.XR.Editor
{
    public static partial class GuardianProjectSetup
    {
        private const string SettingsFolder = "Assets/Settings";
        private const string DesktopRendererPath = "Assets/Settings/GuardianRenderer_Desktop.asset";
        private const string QuestRendererPath = "Assets/Settings/GuardianRenderer_Quest.asset";
        private const string DesktopPipelinePath = "Assets/Settings/GuardianURP_Desktop.asset";
        private const string QuestPipelinePath = "Assets/Settings/GuardianURP_Quest.asset";
        private const string PostPath = "Assets/Settings/GuardianPost.asset";

        public static void ConfigureRendering()
        {
            if (!AssetDatabase.IsValidFolder(SettingsFolder))
                AssetDatabase.CreateFolder("Assets", "Settings");

            PostProcessData post = FindPostProcessData();
            UniversalRendererData desktopRenderer = Renderer(DesktopRendererPath, post);
            UniversalRendererData questRenderer = Renderer(QuestRendererPath, post);
            UniversalRenderPipelineAsset desktop = Pipeline(DesktopPipelinePath, desktopRenderer);
            UniversalRenderPipelineAsset quest = Pipeline(QuestPipelinePath, questRenderer);

            ApplyPipeline(desktop, true, 4f, 2048, 2, true);
            ApplyPipeline(quest, false, 3f, 1024, 1, false);
            ReloadNulls(desktopRenderer);
            ReloadNulls(questRenderer);
            ReloadNulls(desktop);
            ReloadNulls(quest);

            GraphicsSettings.defaultRenderPipeline = desktop;
            Debug.Log("Guardian: GraphicsSettings.defaultRenderPipeline = GuardianURP_Desktop.");
            ApplyQuality(desktop, quest);
            BuildVolumeProfile();
        }

        public static void ImportTmpEssentials()
        {
            if (AssetDatabase.IsValidFolder("Assets/TextMesh Pro"))
            {
                Debug.Log("Guardian: TMP essentials already present.");
                return;
            }
            UnityEditor.PackageManager.PackageInfo info = UnityEditor.PackageManager.PackageInfo.FindForPackageName("com.unity.ugui");
            if (info == null || string.IsNullOrEmpty(info.resolvedPath))
            {
                Debug.LogWarning("Guardian: com.unity.ugui is not resolved; TMP essentials were not imported.");
                return;
            }
            string package = Path.Combine(info.resolvedPath, "Package Resources", "TMP Essential Resources.unitypackage");
            if (!File.Exists(package))
            {
                Debug.LogWarning("Guardian: TMP essentials package was not found at " + package);
                return;
            }
            AssetDatabase.ImportPackage(package, false);
            Debug.Log("Guardian: started TMP essentials import (AssetDatabase.ImportPackage is async) from " + package);
        }

        private static UniversalRendererData Renderer(string path, PostProcessData post)
        {
            UniversalRendererData data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
            if (data == null)
            {
                data = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(data, path);
                Debug.Log("Guardian: created " + path);
            }
            if (post != null)
            {
                SerializedObject so = new SerializedObject(data);
                SerializedProperty prop = so.FindProperty("postProcessData");
                if (prop != null)
                {
                    prop.objectReferenceValue = post;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    Debug.Log("Guardian: " + path + " postProcessData assigned.");
                }
                else Debug.LogWarning("Guardian: " + path + " has no postProcessData property.");
            }
            EditorUtility.SetDirty(data);
            return data;
        }

        private static UniversalRenderPipelineAsset Pipeline(string path, UniversalRendererData renderer)
        {
            UniversalRenderPipelineAsset asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
            if (asset == null)
            {
                asset = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(asset, path);
                Debug.Log("Guardian: created " + path);
            }
            SerializedObject so = new SerializedObject(asset);
            SetObject(so, "m_RendererDataList", renderer);
            SerializedProperty list = so.FindProperty("m_RendererDataList");
            if (list != null && list.isArray)
            {
                if (list.arraySize < 1) list.arraySize = 1;
                list.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
                Debug.Log("Guardian: " + path + " renderer 0 = " + renderer.name);
            }
            SetInt(so, "m_DefaultRendererIndex", 0);
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return asset;
        }

        private static void ApplyPipeline(UniversalRenderPipelineAsset asset, bool desktop, float shadowDistance, int atlas, int cascades, bool depth)
        {
            SerializedObject so = new SerializedObject(asset);
            SetBool(so, "m_SupportsHDR", desktop);
            SetInt(so, "m_MSAA", 4);
            SetFloat(so, "m_RenderScale", 1f);
            SetFloat(so, "m_ShadowDistance", shadowDistance);
            SetInt(so, "m_MainLightShadowmapResolution", atlas);
            SetInt(so, "m_AdditionalLightsShadowmapResolution", atlas);
            SetBool(so, "m_SoftShadowsSupported", true);
            SetBool(so, "m_MainLightShadowsSupported", true);
            // The surgical lamp is a spot, so additional-light shadows stay on for Quest as well as desktop.
            SetBool(so, "m_AdditionalLightShadowsSupported", true);
            SetInt(so, "m_AdditionalLightsRenderingMode", 1);
            SetInt(so, "m_ShadowCascadeCount", cascades);
            SetBool(so, "m_RequireDepthTexture", depth);
            SetBool(so, "m_RequireOpaqueTexture", depth);
            if (!desktop)
            {
                bool post = SetBool(so, "m_SupportsPostProcessing", false)
                    || SetBool(so, "m_RenderPostProcessing", false)
                    || SetBool(so, "m_PostProcessingEnabled", false);
                if (!post)
                    Debug.LogWarning("Guardian: Quest URP asset has no serialized post-processing toggle (m_SupportsPostProcessing / m_RenderPostProcessing / m_PostProcessingEnabled). Post is left at the asset default; the global volume still will not run if the camera flag is off.");
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            Debug.Log("Guardian: URP " + asset.name + " HDR=" + desktop + " MSAA=4 shadows=" + shadowDistance + "m atlas=" + atlas + " cascades=" + cascades + " depth=" + depth);
        }

        private static void ApplyQuality(UniversalRenderPipelineAsset desktop, UniversalRenderPipelineAsset quest)
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
            if (assets == null || assets.Length == 0 || assets[0] == null)
            {
                Debug.LogWarning("Guardian: QualitySettings.asset was not found.");
                return;
            }
            SerializedObject so = new SerializedObject(assets[0]);
            SerializedProperty current = so.FindProperty("m_CurrentQuality");
            if (current != null) current.intValue = 0;
            so.ApplyModifiedPropertiesWithoutUndo();

            SerializedProperty levels = so.FindProperty("m_QualitySettings");
            if (levels == null || !levels.isArray)
            {
                Debug.LogWarning("Guardian: m_QualitySettings was not an array; quality levels were not rewritten.");
                return;
            }
            levels.arraySize = 2;
            WriteLevel(levels.GetArrayElementAtIndex(0), "Desktop", desktop);
            WriteLevel(levels.GetArrayElementAtIndex(1), "Quest", quest);
            so.ApplyModifiedPropertiesWithoutUndo();
            AssignPlatforms(so);
            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("Guardian: quality levels are Desktop (Standalone) and Quest (Android).");
        }

        private static void WriteLevel(SerializedProperty level, string name, UniversalRenderPipelineAsset pipeline)
        {
            SerializedProperty levelName = level.FindPropertyRelative("name");
            if (levelName != null) levelName.stringValue = name;
            SerializedProperty shadows = level.FindPropertyRelative("shadows");
            if (shadows != null) shadows.intValue = 2;
            SerializedProperty pipe = level.FindPropertyRelative("customRenderPipeline");
            if (pipe != null) pipe.objectReferenceValue = pipeline;
            else Debug.LogWarning("Guardian: quality level " + name + " has no customRenderPipeline property.");
        }

        private static void AssignPlatforms(SerializedObject so)
        {
            SerializedProperty map = so.FindProperty("m_PerPlatformDefaultQuality");
            if (map == null)
            {
                Debug.LogWarning("Guardian: m_PerPlatformDefaultQuality was not found.");
                return;
            }
            SerializedProperty directAndroid = map.FindPropertyRelative("Android");
            SerializedProperty directStandalone = map.FindPropertyRelative("Standalone");
            if (directAndroid != null && directAndroid.propertyType == SerializedPropertyType.Integer)
                directAndroid.intValue = 1;
            if (directStandalone != null && directStandalone.propertyType == SerializedPropertyType.Integer)
                directStandalone.intValue = 0;

            SerializedProperty keys = map.FindPropertyRelative("m_Keys");
            SerializedProperty values = map.FindPropertyRelative("m_Values");
            if (keys != null && values != null && keys.isArray && values.isArray)
            {
                int n = Mathf.Min(keys.arraySize, values.arraySize);
                for (int i = 0; i < n; i++)
                {
                    string key = keys.GetArrayElementAtIndex(i).stringValue;
                    SerializedProperty val = values.GetArrayElementAtIndex(i);
                    if (val == null || val.propertyType != SerializedPropertyType.Integer) continue;
                    val.intValue = MobilePlatform(key) ? 1 : 0;
                }
                Debug.Log("Guardian: wrote m_PerPlatformDefaultQuality key/value lists (" + n + " entries).");
                return;
            }
            if (map.isArray)
            {
                for (int i = 0; i < map.arraySize; i++)
                {
                    SerializedProperty element = map.GetArrayElementAtIndex(i);
                    SerializedProperty key = element.FindPropertyRelative("first");
                    if (key == null) key = element.FindPropertyRelative("m_First");
                    SerializedProperty val = element.FindPropertyRelative("second");
                    if (val == null) val = element.FindPropertyRelative("m_Second");
                    if (key == null || val == null || val.propertyType != SerializedPropertyType.Integer) continue;
                    string name = key.propertyType == SerializedPropertyType.String ? key.stringValue : key.displayName;
                    val.intValue = MobilePlatform(name) ? 1 : 0;
                }
            }

            SerializedProperty end = map.GetEndProperty();
            SerializedProperty iter = map.Copy();
            bool enter = true;
            int touched = 0;
            while (iter.Next(enter) && !SerializedProperty.EqualContents(iter, end))
            {
                enter = false;
                if (iter.propertyType != SerializedPropertyType.Integer) continue;
                string path = iter.propertyPath;
                if (path.IndexOf("Android", StringComparison.Ordinal) >= 0 || path.IndexOf("iPhone", StringComparison.Ordinal) >= 0 || path.IndexOf("tvOS", StringComparison.Ordinal) >= 0)
                    iter.intValue = 1;
                else if (iter.intValue > 1 || path.IndexOf("Standalone", StringComparison.Ordinal) >= 0)
                    iter.intValue = 0;
                touched++;
            }
            if (touched == 0)
                Debug.LogWarning("Guardian: m_PerPlatformDefaultQuality had no integer entries. Standalone/Android defaults may still point at removed quality levels. Property type was " + map.propertyType + ".");
            else
                Debug.Log("Guardian: updated " + touched + " per-platform quality defaults (Android/iPhone/tvOS=Quest, others clamped to Desktop).");
        }

        private static bool MobilePlatform(string name)
        {
            return name != null && (name.IndexOf("Android", StringComparison.Ordinal) >= 0
                || name.IndexOf("iPhone", StringComparison.Ordinal) >= 0
                || name.IndexOf("tvOS", StringComparison.Ordinal) >= 0);
        }

        private static void BuildVolumeProfile()
        {
            if (AssetDatabase.LoadAssetAtPath<VolumeProfile>(PostPath) != null)
                AssetDatabase.DeleteAsset(PostPath);
            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, PostPath);
            Tonemapping tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.ACES);
            Bloom bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(1.1f);
            bloom.intensity.Override(0.35f);
            bloom.scatter.Override(0.6f);
            Vignette vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.18f);
            ColorAdjustments color = profile.Add<ColorAdjustments>(true);
            color.contrast.Override(8f);
            color.saturation.Override(-4f);
            EditorUtility.SetDirty(profile);
            Debug.Log("Guardian: wrote " + PostPath + " (ACES, bloom, vignette, color).");
        }

        private static PostProcessData FindPostProcessData()
        {
            string[] guids = AssetDatabase.FindAssets("t:PostProcessData");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                PostProcessData data = AssetDatabase.LoadAssetAtPath<PostProcessData>(path);
                if (data != null)
                {
                    Debug.Log("Guardian: PostProcessData from " + path);
                    return data;
                }
            }
            const string fallback = "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset";
            PostProcessData direct = AssetDatabase.LoadAssetAtPath<PostProcessData>(fallback);
            if (direct == null)
                Debug.LogWarning("Guardian: PostProcessData was not found. Renderer post-processing resources may be null until URP finishes importing.");
            else
                Debug.Log("Guardian: PostProcessData from " + fallback);
            return direct;
        }

        private static void ReloadNulls(UnityEngine.Object target)
        {
            if (target == null) return;
            Type type = typeof(UniversalRenderPipelineAsset).Assembly.GetType("UnityEngine.Rendering.Universal.ResourceReloader");
            if (type == null)
            {
                Debug.LogWarning("Guardian: ResourceReloader type was not found; null URP resources were not reloaded.");
                return;
            }
            const string packagePath = "Packages/com.unity.render-pipelines.universal";
            MethodInfo[] methods = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name != "ReloadAllNullIn") continue;
                ParameterInfo[] parameters = methods[i].GetParameters();
                if (parameters.Length == 2 && parameters[1].ParameterType == typeof(string))
                {
                    methods[i].Invoke(null, new object[] { target, packagePath });
                    Debug.Log("Guardian: ResourceReloader.ReloadAllNullIn(" + target.name + ").");
                    return;
                }
            }
            Debug.LogWarning("Guardian: ResourceReloader.ReloadAllNullIn(Object, string) was not found.");
        }

        private static void SetObject(SerializedObject so, string name, UnityEngine.Object value)
        {
            SerializedProperty prop = so.FindProperty(name);
            if (prop != null && prop.propertyType == SerializedPropertyType.ObjectReference)
                prop.objectReferenceValue = value;
        }

        private static bool SetBool(SerializedObject so, string name, bool value)
        {
            SerializedProperty prop = so.FindProperty(name);
            if (prop == null || prop.propertyType != SerializedPropertyType.Boolean)
            {
                Debug.Log("Guardian: skipped missing bool " + name + " on " + so.targetObject.name);
                return false;
            }
            prop.boolValue = value;
            Debug.Log("Guardian: " + so.targetObject.name + "." + name + " = " + value);
            return true;
        }

        private static void SetInt(SerializedObject so, string name, int value)
        {
            SerializedProperty prop = so.FindProperty(name);
            if (prop == null || (prop.propertyType != SerializedPropertyType.Integer && prop.propertyType != SerializedPropertyType.Enum))
            {
                Debug.Log("Guardian: skipped missing int " + name + " on " + so.targetObject.name);
                return;
            }
            prop.intValue = value;
            Debug.Log("Guardian: " + so.targetObject.name + "." + name + " = " + value);
        }

        private static void SetFloat(SerializedObject so, string name, float value)
        {
            SerializedProperty prop = so.FindProperty(name);
            if (prop == null || prop.propertyType != SerializedPropertyType.Float)
            {
                Debug.Log("Guardian: skipped missing float " + name + " on " + so.targetObject.name);
                return;
            }
            prop.floatValue = value;
            Debug.Log("Guardian: " + so.targetObject.name + "." + name + " = " + value);
        }
    }
}
