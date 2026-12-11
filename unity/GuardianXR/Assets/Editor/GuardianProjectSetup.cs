using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.MetaQuestSupport;

namespace Guardian.XR.Editor
{
    /// <summary>
    /// Quest + desktop player and XR settings. Desktop gets no loader so it runs flat.
    /// Missing packages are logged and skipped; this menu does not throw for them.
    /// </summary>
    public static partial class GuardianProjectSetup
    {
        private const string SettingsPath = "Assets/XR/XRGeneralSettingsPerBuildTarget.asset";
        private const string OpenXrLoader = "UnityEngine.XR.OpenXR.OpenXRLoader";

        private static readonly string[] QuestFeatureNames =
        {
            "MetaQuestFeature",
            "OculusTouchControllerProfile",
            "MetaQuestTouchPlusControllerProfile"
        };

        [MenuItem("Guardian/Configure Project (Quest + Desktop)")]
        public static void Configure()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogError("Guardian: Configure Project cannot run in Play mode.");
                return;
            }

            PlayerSettings.companyName = "Guardian";
            PlayerSettings.productName = "GuardianXR";
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.guardian.guardianxr");
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)32;
            PlayerSettings.Android.forceInternetPermission = true;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[]
            {
                GraphicsDeviceType.Vulkan,
                GraphicsDeviceType.OpenGLES3
            });
            SetActiveInputSystemOnly();
            Debug.Log("Guardian: player settings set (IL2CPP, ARM64, min SDK 32, Linear, Vulkan+GLES3, Internet, Input System only).");

            try
            {
                ConfigureXr();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("Guardian: XR configuration failed (package missing or not imported yet): " + ex.Message);
            }

            try
            {
                ConfigureRendering();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("Guardian: rendering configuration failed: " + ex.Message);
            }
            try
            {
                ImportTmpEssentials();
            }
            catch (Exception ex)
            {
                Debug.LogWarning("Guardian: TMP essentials import failed: " + ex.Message);
            }

            AssetDatabase.SaveAssets();
            Debug.Log("Guardian: Configure Project finished.");
        }

        private static void SetActiveInputSystemOnly()
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
            if (assets == null || assets.Length == 0 || assets[0] == null)
            {
                Debug.LogWarning("Guardian: ProjectSettings.asset was not found; active input handling was not changed.");
                return;
            }
            var so = new SerializedObject(assets[0]);
            SerializedProperty prop = so.FindProperty("activeInputHandler");
            if (prop == null)
            {
                Debug.LogWarning("Guardian: activeInputHandler property was not found.");
                return;
            }
            // 1 = Input System only. "Both" is unsupported on Android (Unity build warning).
            prop.intValue = 1;
            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("Guardian: active input handling set to Input System only.");
        }

        private static void ConfigureXr()
        {
            XRGeneralSettingsPerBuildTarget per = LoadOrCreateSettings();
            if (per == null)
            {
                Debug.LogWarning("Guardian: XR general settings asset was not created.");
                return;
            }

            if (!per.HasSettingsForBuildTarget(BuildTargetGroup.Android))
                per.CreateDefaultSettingsForBuildTarget(BuildTargetGroup.Android);
            if (!per.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android))
                per.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);

            XRGeneralSettings android = per.SettingsForBuildTarget(BuildTargetGroup.Android);
            if (android == null)
            {
                Debug.LogWarning("Guardian: Android XR settings are missing.");
                return;
            }
            android.InitManagerOnStart = true;
            EditorUtility.SetDirty(android);

            XRManagerSettings manager = android.Manager;
            if (manager == null)
            {
                Debug.LogWarning("Guardian: Android XR manager is missing; OpenXR loader was not assigned.");
            }
            else
            {
                bool assigned = false;
                try
                {
                    assigned = XRPackageMetadataStore.AssignLoader(manager, OpenXrLoader, BuildTargetGroup.Android);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("Guardian: AssignLoader(OpenXR, Android) threw: " + ex.Message);
                }
                if (assigned) Debug.Log("Guardian: OpenXR loader assigned for Android.");
                else Debug.LogWarning("Guardian: OpenXR loader was not assigned. Is com.unity.xr.openxr installed?");
            }

            EnsureStandaloneHasNoOpenXr(per);
            EnableQuestFeatures();
            EditorUtility.SetDirty(per);
        }

        private static XRGeneralSettingsPerBuildTarget LoadOrCreateSettings()
        {
            XRGeneralSettingsPerBuildTarget per = null;
            EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out per);
            if (per == null)
                per = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(SettingsPath);
            if (per != null)
            {
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, per, true);
                return per;
            }
            if (!AssetDatabase.IsValidFolder("Assets/XR"))
                AssetDatabase.CreateFolder("Assets", "XR");
            per = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            AssetDatabase.CreateAsset(per, SettingsPath);
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, per, true);
            AssetDatabase.SaveAssets();
            Debug.Log("Guardian: created " + SettingsPath);
            return per;
        }

        private static void EnsureStandaloneHasNoOpenXr(XRGeneralSettingsPerBuildTarget per)
        {
            if (!XRPackageMetadataStore.IsLoaderAssigned(OpenXrLoader, BuildTargetGroup.Standalone))
            {
                Debug.Log("Guardian: Standalone has no OpenXR loader; desktop runs flat.");
                return;
            }
            XRGeneralSettings standalone = per.SettingsForBuildTarget(BuildTargetGroup.Standalone);
            XRManagerSettings manager = standalone != null ? standalone.Manager : null;
            if (manager != null && XRPackageMetadataStore.RemoveLoader(manager, OpenXrLoader, BuildTargetGroup.Standalone))
                Debug.Log("Guardian: removed the OpenXR loader from Standalone so desktop runs flat.");
            else
                Debug.LogWarning("Guardian: Standalone still has an OpenXR loader. Remove it so desktop does not require a headset.");
        }

        private static void EnableQuestFeatures()
        {
            try
            {
                // OpenXR only creates the per-platform feature objects on refresh.
                FeatureHelpers.RefreshFeatures(BuildTargetGroup.Android);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("Guardian: OpenXR feature refresh failed: " + ex.Message);
            }
            OpenXRSettings settings = null;
            try
            {
                settings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            }
            catch (Exception ex)
            {
                Debug.LogWarning("Guardian: OpenXR Android settings could not be read: " + ex.Message);
                return;
            }
            if (settings == null)
            {
                Debug.LogWarning("Guardian: OpenXR Android settings are not available yet. Run Guardian/Configure Project again after the packages finish importing.");
                return;
            }

            var found = new bool[QuestFeatureNames.Length];
            System.Collections.IEnumerable features = null;
            try { features = settings.GetFeatures(); }
            catch (Exception ex)
            {
                Debug.LogWarning("Guardian: OpenXR GetFeatures failed: " + ex.Message);
            }
            if (features != null)
            {
                foreach (OpenXRFeature feature in features)
                {
                    if (feature == null) continue;
                    string name = feature.GetType().Name;
                    for (int w = 0; w < QuestFeatureNames.Length; w++)
                    {
                        if (name != QuestFeatureNames[w]) continue;
                        try
                        {
                            feature.enabled = true;
                            var quest = feature as MetaQuestFeature;
                            if (quest != null)
                            {
                                // The bridge socket needs INTERNET. Do not let Quest support strip it.
                                quest.ForceRemoveInternetPermission = false;
                            }
                            EditorUtility.SetDirty(feature);
                            found[w] = true;
                            Debug.Log("Guardian: enabled OpenXR feature " + name);
                        }
                        catch (Exception ex)
                        {
                            Debug.LogWarning("Guardian: could not enable " + name + ": " + ex.Message);
                        }
                    }
                }
            }
            EditorUtility.SetDirty(settings);
            for (int w = 0; w < QuestFeatureNames.Length; w++)
            {
                if (!found[w])
                    Debug.LogWarning("Guardian: OpenXR feature not found: " + QuestFeatureNames[w] + ". It will be missing until the package that provides it is imported.");
            }
        }
    }
}
