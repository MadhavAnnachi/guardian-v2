using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Guardian.XR.Editor
{
    /// <summary>
    /// Builds GuardianLab from code. Re-running the menu overwrites the scene and its materials.
    /// </summary>
    public static class GuardianSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/GuardianLab.unity";

        private static readonly string[] ButtonLabels =
        {
            "Arm", "Disarm", "Healthy", "100 ms", "200 ms", "300 ms", "Dropout"
        };

        private static readonly string[] ButtonActions =
        {
            "arm", "disarm", "preset:healthy", "preset:delay_100ms",
            "preset:delay_200ms", "preset:delay_300ms", "preset:dropout"
        };

        [MenuItem("Guardian/Build GuardianLab Scene")]
        public static void BuildScene()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogError("Guardian: Build GuardianLab Scene cannot run in Play mode.");
                return;
            }

            EnsureFolder("Assets", "Materials");
            EnsureFolder("Assets", "Scenes");

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
                AssetDatabase.DeleteAsset(ScenePath);

            Shader lit = FindLitShader();
            Material benchMat = MakeMaterial("BenchBase", new Color(0.22f, 0.24f, 0.26f, 1f), lit, false);
            Material wallMat = MakeMaterial("Wall", new Color(0.86f, 0.52f, 0.10f, 1f), lit, false);
            Material ghostMat = MakeMaterial("GhostProbe", new Color(0.85f, 0.92f, 1f, 0.40f), lit, true);
            Material actualMat = MakeMaterial("ActualProbe", new Color(0.45f, 0.45f, 0.45f, 1f), lit, false);
            Material panelMat = MakeMaterial("PanelBackground", new Color(0.07f, 0.08f, 0.09f, 1f), lit, false);
            Material buttonMat = MakeMaterial("Button", new Color(0.18f, 0.22f, 0.28f, 1f), lit, false);
            Material handMat = MakeMaterial("Hand", new Color(0.72f, 0.74f, 0.76f, 1f), lit, false);
            Material rayMat = MakeRayMaterial();

            var lightGo = new GameObject("Directional Light");
            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            light.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            var rigGo = new GameObject("XR Rig");
            XrRig xrRig = rigGo.AddComponent<XrRig>();

            var cameraGo = new GameObject("Main Camera");
            cameraGo.tag = "MainCamera";
            cameraGo.transform.SetParent(rigGo.transform, false);
            // Desktop pose only (XR overrides it with the head pose): standing eye height, a step
            // back and pitched down so the whole panel and the bench fit a 60° view.
            cameraGo.transform.localPosition = new Vector3(0f, 1.6f, -0.3f);
            cameraGo.transform.localRotation = Quaternion.Euler(20f, 0f, 0f);
            Camera camera = cameraGo.AddComponent<Camera>();
            camera.nearClipPlane = 0.01f;
            camera.fieldOfView = 60f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.07f, 0.08f, 0.09f, 1f);
            cameraGo.AddComponent<AudioListener>();

            var handGo = new GameObject("RightHand");
            handGo.transform.SetParent(rigGo.transform, false);
            handGo.transform.localPosition = new Vector3(0.2f, 1.05f, 0.4f);
            GameObject handVisual = Primitive(PrimitiveType.Capsule, "Visual", handGo.transform, handMat, false);
            handVisual.transform.localScale = new Vector3(0.03f, 0.04f, 0.03f);
            LineRenderer handRay = handGo.AddComponent<LineRenderer>();
            handRay.useWorldSpace = true;
            handRay.positionCount = 2;
            handRay.startWidth = 0.003f;
            handRay.endWidth = 0.0015f;
            handRay.sharedMaterial = rayMat;
            handRay.enabled = false;
            handRay.shadowCastingMode = ShadowCastingMode.Off;
            handRay.startColor = new Color(0.25f, 0.85f, 1f, 0.95f);
            handRay.endColor = new Color(0.25f, 0.85f, 1f, 0.15f);
            xrRig.head = cameraGo.transform;
            xrRig.rightHand = handGo.transform;

            var benchGo = new GameObject("Bench");
            benchGo.transform.position = new Vector3(0f, 0.9f, 0.6f);
            BenchView benchView = benchGo.AddComponent<BenchView>();
            GameObject plate = Primitive(PrimitiveType.Cube, "Base", benchGo.transform, benchMat, false);
            plate.transform.localScale = new Vector3(0.8f, 0.04f, 0.2f);

            var originGo = new GameObject("BenchOrigin");
            originGo.transform.SetParent(benchGo.transform, false);
            originGo.transform.localPosition = new Vector3(-0.3f, 0.08f, 0f);

            GameObject wall = Primitive(PrimitiveType.Cube, "Wall", benchGo.transform, wallMat, false);
            wall.transform.localPosition = new Vector3(-0.09f, 0.08f, 0f);
            wall.transform.localScale = new Vector3(0.012f, 0.12f, 0.2f);

            GameObject ghost = Primitive(PrimitiveType.Sphere, "GhostProbe", benchGo.transform, ghostMat, false);
            ghost.transform.localScale = new Vector3(0.05f, 0.05f, 0.05f);
            ghost.transform.localPosition = new Vector3(-0.24f, 0.08f, 0f);
            GameObject actual = Primitive(PrimitiveType.Sphere, "ActualProbe", benchGo.transform, actualMat, false);
            actual.transform.localScale = new Vector3(0.05f, 0.05f, 0.05f);
            actual.transform.localPosition = new Vector3(-0.3f, 0.08f, 0f);

            benchView.benchOrigin = originGo.transform;
            benchView.benchLengthMeters = 0.6f;
            benchView.ghostProbe = ghost.transform;
            benchView.actualProbe = actual.transform;
            benchView.wall = wall.transform;
            benchView.actualRenderer = actual.GetComponent<Renderer>();

            // No rotation: the camera looks down +Z, and both the Quad front face and
            // TextMesh's readable side face -Z, toward the camera. Text sits at -Z so it is
            // in front of the background.
            var panelGo = new GameObject("StatusPanel");
            panelGo.transform.position = new Vector3(0f, 1.5f, 1.1f);
            StatusPanel status = panelGo.AddComponent<StatusPanel>();
            GameObject background = Primitive(PrimitiveType.Quad, "BannerBackground", panelGo.transform, panelMat, false);
            background.transform.localScale = new Vector3(0.76f, 0.46f, 1f);
            status.bannerBackground = background.GetComponent<Renderer>();
            status.banner = AddText(panelGo.transform, "Banner", "WAITING FOR TELEMETRY", 48, 0.0055f, TextAnchor.UpperLeft, new Vector3(-0.35f, 0.21f, -0.012f));
            status.body = AddText(panelGo.transform, "Body", "", 40, 0.0045f, TextAnchor.UpperLeft, new Vector3(-0.35f, 0.15f, -0.012f));

            var buttons = new GameObject("Buttons");
            buttons.transform.SetParent(panelGo.transform, false);
            buttons.transform.localPosition = new Vector3(0f, -0.28f, 0f);
            float pitch = 0.108f;
            for (int i = 0; i < ButtonLabels.Length; i++)
            {
                float x = (i - 3) * pitch;
                CreateButton(buttons.transform, ButtonLabels[i], ButtonActions[i], x, buttonMat);
            }

            var appGo = new GameObject("GuardianApp");
            GuardianApp app = appGo.AddComponent<GuardianApp>();
            app.xrRig = xrRig;
            app.benchView = benchView;
            app.statusPanel = status;
            app.benchOrigin = originGo.transform;
            app.desktopCamera = camera;
            app.handRay = handRay;

            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene, ScenePath);
            if (!saved)
            {
                Debug.LogError("Guardian: failed to save " + ScenePath);
                return;
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("Guardian: saved " + ScenePath + " and set it as the only build scene.");
        }

        private static void CreateButton(Transform parent, string caption, string action, float x, Material material)
        {
            var root = new GameObject(caption);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = new Vector3(x, 0f, 0f);
            BoxCollider collider = root.AddComponent<BoxCollider>();
            collider.size = new Vector3(0.10f, 0.046f, 0.03f);
            GameObject visual = Primitive(PrimitiveType.Cube, "Visual", root.transform, material, false);
            visual.transform.localScale = new Vector3(0.10f, 0.046f, 0.018f);
            PanelButton button = root.AddComponent<PanelButton>();
            button.action = action;
            button.highlight = visual.GetComponent<Renderer>();
            button.label = AddText(root.transform, "Label", caption, 36, 0.0055f, TextAnchor.MiddleCenter, new Vector3(0f, 0f, -0.02f));
        }

        private static TextMesh AddText(Transform parent, string name, string text, int fontSize, float characterSize, TextAnchor anchor, Vector3 localPosition)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = Quaternion.identity;
            TextMesh mesh = go.AddComponent<TextMesh>();
            mesh.text = text;
            mesh.fontSize = fontSize;
            mesh.characterSize = characterSize;
            mesh.anchor = anchor;
            mesh.alignment = anchor == TextAnchor.MiddleCenter ? TextAlignment.Center : TextAlignment.Left;
            mesh.color = Color.white;
            mesh.richText = false;
            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null)
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            return mesh;
        }

        private static GameObject Primitive(PrimitiveType type, string name, Transform parent, Material material, bool keepCollider)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            if (!keepCollider)
            {
                Collider collider = go.GetComponent<Collider>();
                if (collider != null) Object.DestroyImmediate(collider);
            }
            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
            return go;
        }

        private static Shader FindLitShader()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader != null) return shader;
            shader = Shader.Find("Standard");
            if (shader != null) return shader;
            Debug.LogError("Guardian: neither URP/Lit nor Standard was found.");
            return Shader.Find("Sprites/Default");
        }

        private static Material MakeRayMaterial()
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            if (shader == null) shader = FindLitShader();
            return MakeMaterial("Ray", new Color(0.25f, 0.85f, 1f, 0.9f), shader, true);
        }

        private static Material MakeMaterial(string name, Color color, Shader shader, bool transparent)
        {
            string path = "Assets/Materials/" + name + ".mat";
            if (shader == null)
            {
                Debug.LogError("Guardian: no shader for material " + name);
                return null;
            }
            if (AssetDatabase.LoadAssetAtPath<Material>(path) != null)
                AssetDatabase.DeleteAsset(path);
            var material = new Material(shader);
            material.name = name;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            if (transparent) MakeTransparent(material);
            AssetDatabase.CreateAsset(material, path);
            return AssetDatabase.LoadAssetAtPath<Material>(path);
        }

        private static void MakeTransparent(Material material)
        {
            if (material.HasProperty("_Surface"))
            {
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 0f);
                material.SetOverrideTag("RenderType", "Transparent");
                material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                material.SetInt("_ZWrite", 0);
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                material.renderQueue = (int)RenderQueue.Transparent;
                return;
            }
            if (!material.HasProperty("_Mode")) return;
            material.SetFloat("_Mode", 3f);
            material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            material.SetInt("_ZWrite", 0);
            material.DisableKeyword("_ALPHATEST_ON");
            material.EnableKeyword("_ALPHABLEND_ON");
            material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            material.renderQueue = (int)RenderQueue.Transparent;
        }

        private static void EnsureFolder(string parent, string child)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + child))
                AssetDatabase.CreateFolder(parent, child);
        }
    }
}
