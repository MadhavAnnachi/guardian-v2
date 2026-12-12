using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;
using Guardian.Core;

namespace Guardian.XR.Editor
{
    /// <summary>
    /// Builds GuardianLab from code. Re-running overwrites the scene and the generated assets.
    /// </summary>
    public static class GuardianSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/GuardianLab.unity";

        private static readonly Vector2 Mid = new Vector2(0.5f, 0.5f);
        private static readonly Vector2 Left = new Vector2(0f, 0.5f);
        private static readonly Vector2 Right = new Vector2(1f, 0.5f);

        [MenuItem("Guardian/Build GuardianLab Scene")]
        public static void BuildScene()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogError("Guardian: Build GuardianLab Scene cannot run in Play mode.");
                return;
            }
            if (AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/GuardianURP_Desktop.asset") == null)
                GuardianProjectSetup.ConfigureRendering();
            GuardianProjectSetup.ImportTmpEssentials();

            EnsureFolder("Assets", "Generated");
            EnsureFolder("Assets/Generated", "Meshes");
            EnsureFolder("Assets", "Scenes");
            EnsureFolder("Assets", "Materials");

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
                AssetDatabase.DeleteAsset(ScenePath);
            DeleteLegacyMaterials();

            UiFactory.CreateFonts();
            TextureFactory.BuildAll();
            Materials mats = MakeMaterials();

            var content = new GameObject("ContentRoot");
            BuildEnvironment(content.transform, mats);
            BuildTable(content.transform, mats);
            BuildSite(content.transform, mats, out SiteView site, out TissueDeformer[] tissues);
            var buttons = new List<PanelButton>();
            ConsoleHud hud = BuildHud(content.transform, buttons);
            BuildDock(content.transform, hud, buttons);

            XrRig xrRig = BuildRig(out Camera camera, out PointerVisual pointer);
            DesktopOverlay overlay = BuildOverlay();
            BuildVolume();
            ApplyEnvironment();

            var axis = new GameObject("ProbeAxis");
            axis.transform.SetParent(content.transform, false);
            axis.transform.localPosition = new Vector3(0f, SiteView.SurfaceY, SiteView.SiteZ);
            axis.transform.localRotation = Quaternion.FromToRotation(Vector3.right, Vector3.down);

            var appGo = new GameObject("GuardianApp");
            AudioSource audio = appGo.AddComponent<AudioSource>();
            audio.playOnAwake = false;
            audio.spatialBlend = 0f;
            UiSounds sounds = appGo.AddComponent<UiSounds>();
            ContentAnchor anchor = appGo.AddComponent<ContentAnchor>();
            anchor.contentRoot = content.transform;
            GuardianApp app = appGo.AddComponent<GuardianApp>();
            app.xrRig = xrRig;
            app.hud = hud;
            app.site = site;
            app.desktopOverlay = overlay;
            app.pointer = pointer;
            app.contentAnchor = anchor;
            app.uiSounds = sounds;
            app.benchOrigin = axis.transform;
            app.desktopCamera = camera;
            app.buttons = buttons.ToArray();
            if (pointer != null) pointer.faceCamera = camera.transform;
            if (tissues != null)
            {
                for (int i = 0; i < tissues.Length; i++)
                    if (tissues[i] != null) tissues[i].tipRadius = SiteView.TipRadius;
            }

            BuildEventSystem();

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                Debug.LogError("Guardian: failed to save " + ScenePath);
                return;
            }
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("Guardian: saved " + ScenePath + " and set it as the only build scene.");
        }

        private struct Materials
        {
            public Material Floor, Ring, Anodised, Aluminium, Stainless, Drape, Leg, Towel, TowelHem, Stockinette, Robot, RobotStripe, Wall, Strip, LampFace, Ghost, Contact, Status, Ray, Reticle;
        }

        private static Materials MakeMaterials()
        {
            Materials m;
            m.Floor = MaterialFactory.Lit("Floor", ConsoleTheme.Floor, 0f, 0.35f, null, null, null, Color.black);
            m.Ring = MaterialFactory.Lit("FloorRing", ConsoleTheme.Hex("#062028"), 0f, 0.4f, null, null, null, ConsoleTheme.Accent * 0.25f);
            m.Anodised = MaterialFactory.Lit("Anodised", ConsoleTheme.Anodised, 0.6f, 0.5f, null, null, null, Color.black);
            m.Aluminium = MaterialFactory.Lit("Aluminium", ConsoleTheme.Aluminium, 0.9f, 0.55f, null, null, null, Color.black);
            m.Stainless = MaterialFactory.Lit("Stainless", ConsoleTheme.Stainless, 1f, 0.8f, null, null, null, Color.black);
            m.Drape = MaterialFactory.Lit("Drape", ConsoleTheme.Drape, 0f, 0.18f, null, TextureFactory.Cloth, null, Color.black, true);
            m.Drape.SetTextureScale("_BaseMap", new Vector2(16f, 12f));
            m.Drape.SetFloat("_BumpScale", 0.35f);
            m.Leg = MaterialFactory.Lit("Leg", Color.white, 0f, 0.42f, TextureFactory.LegAlbedo, TextureFactory.LegNormal, null, Color.black);
            m.Leg.SetFloat("_BumpScale", 0.45f);
            m.Towel = MaterialFactory.Lit("Towel", ConsoleTheme.Towel, 0f, 0.1f, null, TextureFactory.Cloth, null, Color.black, true);
            m.Towel.SetTextureScale("_BaseMap", new Vector2(6f, 6f));
            m.Towel.SetFloat("_BumpScale", 0.5f);
            m.TowelHem = MaterialFactory.Lit("TowelHem", ConsoleTheme.Hex("#2C4A58"), 0f, 0.1f, null, TextureFactory.Cloth, null, Color.black, true);
            m.TowelHem.SetTextureScale("_BaseMap", new Vector2(6f, 6f));
            m.TowelHem.SetFloat("_BumpScale", 0.5f);
            m.Stockinette = MaterialFactory.Lit("Stockinette", ConsoleTheme.Stockinette, 0f, 0.1f, null, TextureFactory.Cloth, null, Color.black, true);
            m.Stockinette.SetTextureScale("_BaseMap", new Vector2(6f, 6f));
            m.Stockinette.SetFloat("_BumpScale", 0.4f);
            m.Robot = MaterialFactory.Lit("Robot", ConsoleTheme.RobotWhite, 0f, 0.55f, null, null, null, Color.black);
            m.RobotStripe = MaterialFactory.Lit("RobotStripe", ConsoleTheme.Accent, 0f, 0.45f, null, null, null, ConsoleTheme.Accent * 1.6f);
            m.Wall = MaterialFactory.Lit("Wall", ConsoleTheme.Wall, 0f, 0.2f, null, null, null, Color.black);
            m.Strip = MaterialFactory.Lit("WallStrip", ConsoleTheme.Hex("#062028"), 0f, 0.4f, null, null, null, ConsoleTheme.Accent * 0.45f);
            m.LampFace = MaterialFactory.Lit("LampFace", ConsoleTheme.Lamp, 0f, 0.5f, TextureFactory.Glow, null, TextureFactory.Glow, ConsoleTheme.Lamp * 2f);
            Color ghost = ConsoleTheme.Accent;
            ghost.a = 0.28f;
            m.Ghost = MaterialFactory.Unlit("GhostProbe", ghost, true, null);
            Color contact = ConsoleTheme.Accent;
            contact.a = 0.6f;
            m.Contact = MaterialFactory.Unlit("ContactRing", contact, true, null);
            m.Status = MaterialFactory.Lit("StatusStrip", ConsoleTheme.Tertiary, 0f, 0.4f, null, null, null, ConsoleTheme.Tertiary * 1.4f);
            m.Ray = MaterialFactory.Unlit("PointerRay", Color.white, true, null);
            m.Reticle = MaterialFactory.Unlit("Reticle", ConsoleTheme.Accent, false, null);
            return m;
        }

        private static void BuildEnvironment(Transform content, Materials mats)
        {
            Solid("Floor", MeshFactory.Disc(40f, 128), mats.Floor, content, new Vector3(0f, 0f, 0f), Quaternion.identity, false);
            Solid("FloorRing", MeshFactory.Annulus(0.95f, 0.97f, 96), mats.Ring, content, new Vector3(0f, 0.004f, 0.62f), Quaternion.identity, false);

            Solid("LampHead", MeshFactory.Cylinder(0.21f, 0.06f, 40), mats.Anodised, content, new Vector3(0f, 2.05f, 0.62f), Quaternion.identity, true);
            Solid("LampFace", MeshFactory.Disc(0.17f, 32), mats.LampFace, content, new Vector3(0f, 2.019f, 0.62f), Quaternion.Euler(180f, 0f, 0f), false);
            Solid("LampArm", MeshFactory.Cylinder(0.015f, 1.4f, 12), mats.Anodised, content, new Vector3(0f, 2.75f, 0.62f), Quaternion.identity, true);

            var spotGo = new GameObject("SurgicalLight");
            spotGo.transform.SetParent(content, false);
            spotGo.transform.SetPositionAndRotation(new Vector3(0f, 2.01f, 0.62f), Quaternion.Euler(90f, 0f, 0f));
            Light spot = spotGo.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.color = ConsoleTheme.Spot;
            spot.intensity = 3.4f;
            spot.range = 3f;
            spot.spotAngle = 74f;
            spot.innerSpotAngle = 44f;
            spot.shadows = LightShadows.Soft;
            spot.shadowStrength = 0.85f;

            var fillGo = new GameObject("FillLight");
            fillGo.transform.SetParent(content, false);
            fillGo.transform.rotation = Quaternion.Euler(35f, -140f, 0f);
            Light fill = fillGo.AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.color = ConsoleTheme.FillLight;
            fill.intensity = 0.55f;
            fill.shadows = LightShadows.None;

        }

        private static void BuildTable(Transform content, Materials mats)
        {
            const float cx = -0.12f;
            const float z = 0.62f;
            float top = SiteView.SurfaceY + MeshFactory.PatientLegTableTop;
            const float cushionH = 0.05f;
            Solid("TableTop", SaveMesh(MeshFactory.RoundedBox(new Vector3(1.70f, cushionH, 0.60f), 0.012f, 3), "TableTop"), mats.Anodised, content, new Vector3(cx, top - cushionH * 0.5f, z), Quaternion.identity, true);

            const float plateH = 0.04f;
            float columnBottom = plateH;
            float columnTop = top - cushionH;
            float columnH = columnTop - columnBottom;
            Solid("BasePlate", SaveMesh(MeshFactory.RoundedBox(new Vector3(0.56f, plateH, 0.48f), 0.008f, 2), "BasePlate"), mats.Anodised, content, new Vector3(cx, plateH * 0.5f, z), Quaternion.identity, true);
            Solid("Pedestal", SaveMesh(MeshFactory.RoundedBox(new Vector3(0.18f, columnH, 0.26f), 0.02f, 3), "Pedestal"), mats.Anodised, content, new Vector3(cx, columnBottom + columnH * 0.5f, z), Quaternion.identity, true);
            Solid("SideRail", SaveMesh(MeshFactory.RoundedBox(new Vector3(1.60f, 0.012f, 0.010f), 0.003f, 2), "SideRail"), mats.Aluminium, content, new Vector3(cx, 0.845f, z - 0.305f), Quaternion.identity, true);

            Solid("TorsoDrape", SaveMesh(MeshFactory.TorsoDrape(top), "TorsoDrape"), mats.Drape, content, Vector3.zero, Quaternion.identity, true);
            Solid("DrapedLeg", SaveMesh(MeshFactory.DrapedLeg(top), "DrapedLeg"), mats.Drape, content, Vector3.zero, Quaternion.identity, true);
            Solid("ToeTent", SaveMesh(MeshFactory.RoundedBox(new Vector3(0.10f, 0.13f, 0.11f), 0.045f, 6), "ToeTent"), mats.Drape, content, new Vector3(0.66f, top + 0.07f, 0.80f), Quaternion.identity, true);
        }

        private static void BuildSite(Transform content, Materials mats, out SiteView site, out TissueDeformer[] deformers)
        {
            const float z = SiteView.SiteZ;
            Vector3 legPos = new Vector3(0f, SiteView.SurfaceY, z);

            GameObject leg = Solid("Leg", SaveMesh(MeshFactory.PatientLeg(), "Leg"), mats.Leg, content, legPos, Quaternion.identity, true);
            TissueDeformer legSkin = leg.AddComponent<TissueDeformer>();
            legSkin.tipRadius = SiteView.TipRadius;

            Mesh towelMesh = MeshFactory.SurgicalTowelFrame();
            Mesh hemMesh = MeshFactory.SurgicalTowelHem();
            GameObject towels = Solid("Towels", SaveMesh(CombineTowels(towelMesh, hemMesh), "Towels"), mats.Towel, content, legPos, Quaternion.identity, true);
            towels.GetComponent<MeshRenderer>().sharedMaterials = new[] { mats.Towel, mats.TowelHem };
            TissueDeformer towelSkin = towels.AddComponent<TissueDeformer>();
            towelSkin.tipRadius = SiteView.TipRadius;

            Solid("Foot", SaveMesh(MeshFactory.StockinetteFoot(), "Foot"), mats.Stockinette, content, legPos, Quaternion.identity, true);
            Solid("StockinetteCuff", SaveMesh(MeshFactory.StockinetteCuff(), "StockinetteCuff"), mats.Stockinette, content, legPos, Quaternion.identity, true);

            BuildRobot(content, mats);

            GameObject carriage = Solid("Carriage", SaveMesh(MeshFactory.RoundedBox(new Vector3(0.046f, 0.075f, 0.050f), 0.010f, 3), "Carriage"), mats.Robot, content, new Vector3(0f, 1.335f, z), Quaternion.identity, false);
            GameObject strip = Solid("StatusStrip", SaveMesh(MeshFactory.RoundedBox(new Vector3(0.030f, 0.005f, 0.004f), 0.0015f, 2), "StatusStrip"), mats.Status, carriage.transform, new Vector3(0f, 0.018f, -0.026f), Quaternion.identity, false);
            GameObject probe = Probe("Probe", 0.0045f, SiteView.TipRadius, mats.Stainless, content);
            // Commanded position: a short translucent tip marker, so it never reads as a second instrument.
            GameObject ghost = Probe("GhostProbe", 0.0045f * 1.25f, SiteView.TipRadius * 1.25f, mats.Ghost, content, 0.035f);
            probe.SetActive(false);
            ghost.SetActive(false);

            GameObject ring = Solid("ContactRing", SaveMesh(MeshFactory.Annulus(0.012f, 0.016f, 32), "ContactRing"), mats.Contact, content, new Vector3(0f, SiteView.SurfaceY + 0.0015f, z), Quaternion.identity, false);
            ring.SetActive(false);

            RectTransform tag = Tag(content, out TMP_Text tagText);
            GameObject overlay = OverlayPlate(content);
            RectTransform surfaceLabel = SurfaceCaption(content);

            var siteGo = new GameObject("SurgicalSite");
            siteGo.transform.SetParent(content, false);
            site = siteGo.AddComponent<SiteView>();
            site.probe = probe.transform;
            site.ghost = ghost.transform;
            site.contactRing = ring.transform;
            site.contactRenderer = ring.GetComponent<Renderer>();
            site.statusRenderer = strip.GetComponent<Renderer>();
            deformers = new[] { legSkin, towelSkin };
            site.tissues = deformers;
            site.siteTag = tagText;
            site.siteOverlay = overlay;
            site.billboards = new Transform[] { tag, surfaceLabel };
        }

        private static void BuildRobot(Transform content, Materials mats)
        {
            Vector3 cart = new Vector3(-0.24f, 0.05f, 1.08f);
            Solid("Cart", SaveMesh(MeshFactory.RoundedBox(new Vector3(0.30f, 0.10f, 0.34f), 0.012f, 3), "Cart"), mats.Anodised, content, cart, Quaternion.identity, true);
            Mesh caster = SaveMesh(MeshFactory.Cylinder(0.016f, 0.012f, 12), "Caster");
            float wheelY = 0.016f;
            float xOff = 0.15f + 0.004f;
            float zOff = 0.17f - 0.045f;
            int n = 0;
            for (int ix = 0; ix < 2; ix++)
            for (int iz = 0; iz < 2; iz++)
            {
                n++;
                float sx = ix == 0 ? -1f : 1f;
                float sz = iz == 0 ? -1f : 1f;
                Solid("Caster" + n, caster, mats.Anodised, content, new Vector3(cart.x + sx * xOff, wheelY, cart.z + sz * zOff), Quaternion.Euler(0f, 0f, 90f), true);
            }

            Solid("Column", SaveMesh(MeshFactory.RoundedBox(new Vector3(0.14f, 1.20f, 0.16f), 0.016f, 4), "Column"), mats.Robot, content, new Vector3(-0.24f, 0.70f, 1.08f), Quaternion.identity, false);
            Solid("ColumnStripe", SaveMesh(MeshFactory.Box(new Vector3(0.012f, 1.06f, 0.006f)), "ColumnStripe"), mats.RobotStripe, content, new Vector3(-0.24f, 0.70f, 0.998f), Quaternion.identity, false);
            // Closes the gap between the column top (y = 1.30) and the shoulder (bottom y = 1.325).
            Solid("ColumnNeck", SaveMesh(MeshFactory.Cylinder(0.055f, 0.034f, 20), "ColumnNeck"), mats.Robot, content, new Vector3(-0.24f, 1.312f, 1.08f), Quaternion.identity, false);
            Solid("Shoulder", SaveMesh(MeshFactory.Cylinder(0.07f, 0.09f, 24), "Shoulder"), mats.Robot, content, new Vector3(-0.24f, 1.37f, 1.08f), Quaternion.identity, false);
            Solid("ShoulderRing", SaveMesh(MeshFactory.Cylinder(0.076f, 0.012f, 24), "ShoulderRing"), mats.Anodised, content, new Vector3(-0.24f, 1.37f, 1.08f), Quaternion.identity, false);

            Vector3 shoulder = new Vector3(-0.24f, 1.37f, 1.08f);
            Vector3 elbow = new Vector3(-0.20f, 1.37f, 0.80f);
            Vector3 wrist = new Vector3(0f, 1.37f, 0.60f);
            ArmLink("UpperArm", shoulder, elbow, 0.10f, 0.07f, mats.Robot, content);
            Solid("Elbow", SaveMesh(MeshFactory.Cylinder(0.06f, 0.08f, 20), "Elbow"), mats.Robot, content, elbow, Quaternion.identity, false);
            ArmLink("Forearm", elbow, wrist, 0.08f, 0.06f, mats.Robot, content);
            Solid("Wrist", SaveMesh(MeshFactory.Cylinder(0.045f, 0.07f, 20), "Wrist"), mats.Anodised, content, wrist, Quaternion.identity, false);
        }

        private static void ArmLink(string name, Vector3 from, Vector3 to, float width, float height, Material material, Transform parent)
        {
            Vector3 dir = to - from;
            float length = dir.magnitude;
            float radius = Mathf.Min(0.012f, Mathf.Min(width, height) * 0.35f);
            Quaternion rot = Quaternion.LookRotation(dir.normalized, Vector3.up);
            Solid(name, SaveMesh(MeshFactory.RoundedBox(new Vector3(width, height, length), radius, 3), name), material, parent, (from + to) * 0.5f, rot, false);
        }

        private static Mesh CombineTowels(Mesh towel, Mesh hem)
        {
            if (hem == null || hem.vertexCount == 0) return towel;
            var combined = new Mesh { name = "Towels" };
            if (towel.vertexCount + hem.vertexCount > 65000)
                combined.indexFormat = IndexFormat.UInt32;
            combined.CombineMeshes(new[]
            {
                new CombineInstance { mesh = towel, transform = Matrix4x4.identity },
                new CombineInstance { mesh = hem, transform = Matrix4x4.identity }
            }, false, false);
            Object.DestroyImmediate(towel);
            Object.DestroyImmediate(hem);
            combined.RecalculateBounds();
            return combined;
        }

        private static GameObject Probe(string name, float shaftRadius, float tipRadius, Material material, Transform parent, float shaftLength = 0.40f)
        {
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.localPosition = new Vector3(0f, SiteView.SurfaceY + 0.021f, SiteView.SiteZ);
            Solid("Shaft", SaveMesh(MeshFactory.Cylinder(shaftRadius, shaftLength, 20), name + "Shaft"), material, root.transform, new Vector3(0f, tipRadius + shaftLength * 0.5f, 0f), Quaternion.identity, true);
            Solid("Tip", SaveMesh(MeshFactory.Sphere(tipRadius, 12, 16), name + "Tip"), material, root.transform, new Vector3(0f, tipRadius, 0f), Quaternion.identity, true);
            return root;
        }

        private static RectTransform Tag(Transform content, out TMP_Text text)
        {
            Vector3 pos = new Vector3(-0.17f, 1.08f, 0.72f);
            RectTransform canvas = UiFactory.WorldCanvas(content, "SiteTag", 240f, 32f, pos, YawAway(pos));
            UiFactory.Image(canvas, "Plate", TextureFactory.Rounded, ConsoleTheme.Hex("#0E151D", 0.82f), 0f, 0f, 240f, 32f, true);
            text = UiFactory.Text(canvas, "Label", "NO TELEMETRY", UiFactory.InterSemiBold, 16f, ConsoleTheme.Alert, TextAlignmentOptions.Center, 0f, 0f, 220f, 28f, 2f, false, Mid);
            return canvas;
        }

        private static GameObject OverlayPlate(Transform content)
        {
            Vector3 pos = new Vector3(0f, 1.11f, SiteView.SiteZ - 0.04f);
            RectTransform canvas = UiFactory.WorldCanvas(content, "SiteOverlay", 300f, 96f, pos, YawAway(pos));
            UiFactory.Glass(canvas);
            UiFactory.Text(canvas, "Title", "NO TELEMETRY", UiFactory.InterSemiBold, 18f, ConsoleTheme.Alert, TextAlignmentOptions.Center, 0f, 14f, 260f, 28f, 2f, false, Mid);
            UiFactory.Text(canvas, "Detail", "QNX not connected \u2014 probe hidden", UiFactory.InterMedium, 13f, ConsoleTheme.TextSecondary, TextAlignmentOptions.Center, 0f, -16f, 270f, 24f, 0f, false, Mid);
            return canvas.gameObject;
        }

        private static RectTransform SurfaceCaption(Transform content)
        {
            Vector3 pos = new Vector3(0f, 0.866f, 0.62f - 0.28f);
            RectTransform canvas = UiFactory.WorldCanvas(content, "SurfaceCaption", 420f, 22f, pos, YawAway(pos));
            UiFactory.Text(canvas, "Label", "ANTERIOR THIGH · PRINTED LEG PHANTOM", UiFactory.InterSemiBold, 9f, ConsoleTheme.TextSecondary, TextAlignmentOptions.Center, 0f, 0f, 410f, 18f, 1.5f, false, Mid);
            return canvas;
        }

        private static ConsoleHud BuildHud(Transform content, List<PanelButton> buttons)
        {
            var hudGo = new GameObject("ConsoleHud");
            hudGo.transform.SetParent(content, false);
            ConsoleHud hud = hudGo.AddComponent<ConsoleHud>();
            BuildHeader(content, hud);
            BuildLink(content, hud);
            BuildProbe(content, hud);
            return hud;
        }

        private static void BuildHeader(Transform content, ConsoleHud hud)
        {
            Vector3 pos = new Vector3(0f, 1.50f, 1.06f);
            RectTransform canvas = UiFactory.WorldCanvas(content, "Header", 860f, 88f, pos, FaceEye(pos));
            UiFactory.Glass(canvas);
            UiFactory.Image(canvas, "Mark", TextureFactory.Rounded, ConsoleTheme.Accent, -398f, 0f, 44f, 44f, true);
            UiFactory.Text(canvas, "MarkLetter", "G", UiFactory.InterBold, 24f, ConsoleTheme.Ink, TextAlignmentOptions.Center, -398f, 1f, 44f, 44f, 0f, false, Mid);
            UiFactory.Text(canvas, "Wordmark", "GUARDIAN", UiFactory.InterBold, 22f, ConsoleTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, -364f, 11f, 300f, 28f, 10f, false, Left);
            UiFactory.Text(canvas, "Subtitle", "Remote tissue palpation  \u00B7  safety-supervised teleoperation", UiFactory.InterMedium, 12f, ConsoleTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, -364f, -13f, 360f, 18f, 0.5f, false, Left);
            Image badge = UiFactory.Image(canvas, "SourceBadge", TextureFactory.Rounded, ConsoleTheme.Divider, 110f, 0f, 260f, 40f, true);
            hud.sourceFill = badge;
            hud.sourceText = UiFactory.Text(canvas, "SourceText", "WAITING FOR TELEMETRY", UiFactory.InterSemiBold, 12f, ConsoleTheme.Tertiary, TextAlignmentOptions.Center, 110f, 0f, 250f, 32f, 1.5f, false, Mid);

            Image arm = UiFactory.Image(canvas, "ArmBadge", TextureFactory.Rounded, ConsoleTheme.Divider, 330f, 0f, 168f, 48f, true);
            hud.armFill = arm;
            hud.armDot = UiFactory.Image(canvas, "ArmDot", TextureFactory.Circle, ConsoleTheme.Tertiary, 270f, 0f, 10f, 10f, false);
            hud.armText = UiFactory.Text(canvas, "ArmText", "\u2014", UiFactory.InterSemiBold, 17f, ConsoleTheme.Tertiary, TextAlignmentOptions.Center, 342f, 0f, 130f, 36f, 3f, false, Mid);
        }

        private static void BuildLink(Transform content, ConsoleHud hud)
        {
            Vector3 pos = new Vector3(-0.56f, 1.24f, 0.90f);
            RectTransform canvas = UiFactory.WorldCanvas(content, "LinkPanel", 360f, 430f, pos, FaceEye(pos));
            UiFactory.Glass(canvas);
            Title(canvas, "LINK HEALTH", -162f, 188f);
            hud.infoAgeText = UiFactory.Text(canvas, "InfoAge", "\u2014", UiFactory.MonoSemiBold, 64f, ConsoleTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, -162f, 139f, 230f, 72f, 0f, false, Left);
            UiFactory.Text(canvas, "Ms", "ms", UiFactory.InterMedium, 16f, ConsoleTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, 40f, 118f, 40f, 24f, 0f, false, Left);
            UiFactory.Text(canvas, "InfoCaption", "Information age", UiFactory.InterMedium, 13f, ConsoleTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, -162f, 95f, 220f, 20f, 0f, false, Left);

            RectTransform sparkRt = new GameObject("Sparkline", typeof(RectTransform), typeof(CanvasRenderer)).GetComponent<RectTransform>();
            sparkRt.SetParent(canvas, false);
            UiFactory.Place(sparkRt, 0f, 24f, 324f, 110f, Mid);
            SparklineGraphic spark = sparkRt.gameObject.AddComponent<SparklineGraphic>();
            spark.raycastTarget = false;
            spark.color = Color.white;
            hud.sparkline = spark;
            UiFactory.Text(sparkRt, "FadeGuide", "fade starts", UiFactory.InterMedium, 10f, ConsoleTheme.Caution, TextAlignmentOptions.MidlineRight, 150f, -26f, 120f, 14f, 0f, false, Right);
            UiFactory.Text(sparkRt, "DisarmGuide", "disarm", UiFactory.InterMedium, 10f, ConsoleTheme.Alert, TextAlignmentOptions.MidlineRight, 150f, 37f, 120f, 14f, 0f, false, Right);

            UiFactory.Text(canvas, "AuthorityLabel", "Operator authority", UiFactory.InterMedium, 13f, ConsoleTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, -162f, -47f, 200f, 20f, 0f, false, Left);
            hud.authorityText = UiFactory.Text(canvas, "AuthorityValue", "\u2014", UiFactory.MonoMedium, 14f, ConsoleTheme.TextPrimary, TextAlignmentOptions.MidlineRight, 162f, -47f, 120f, 20f, 0f, false, Right);
            UiFactory.Image(canvas, "AuthorityTrack", TextureFactory.Rounded, ConsoleTheme.Divider, 0f, -66f, 324f, 10f, true);
            Image fill = UiFactory.Image(canvas, "AuthorityFill", TextureFactory.Solid, ConsoleTheme.Divider, -162f, -66f, 8f, 10f, false);
            RectTransform fillRt = fill.rectTransform;
            fillRt.anchorMin = new Vector2(0f, 0.5f);
            fillRt.anchorMax = new Vector2(0f, 0.5f);
            fillRt.pivot = new Vector2(0f, 0.5f);
            // Stretch inside the track instead of the panel. Reparent onto a full-width track created above.
            RectTransform track = canvas.Find("AuthorityTrack") as RectTransform;
            if (track != null)
            {
                fillRt.SetParent(track, false);
                fillRt.anchorMin = new Vector2(0f, 0f);
                fillRt.anchorMax = new Vector2(0f, 1f);
                fillRt.offsetMin = Vector2.zero;
                fillRt.offsetMax = Vector2.zero;
            }
            hud.authorityFill = fill;

            UiFactory.Image(canvas, "Divider", TextureFactory.Solid, ConsoleTheme.Divider, 0f, -82f, 324f, 1f, false);
            hud.linkAgeText = Row(canvas, "Link age", -101f);
            hud.scenarioText = Row(canvas, "Network scenario", -123f);
            hud.supervisorText = Row(canvas, "Supervisor", -145f);
            hud.faultText = Row(canvas, "Fault", -167f);
            hud.sessionText = Row(canvas, "Session", -189f);
        }

        private static void BuildProbe(Transform content, ConsoleHud hud)
        {
            Vector3 pos = new Vector3(0.56f, 1.24f, 0.90f);
            RectTransform canvas = UiFactory.WorldCanvas(content, "ProbePanel", 360f, 430f, pos, FaceEye(pos));
            UiFactory.Glass(canvas);
            Title(canvas, "PROBE", -162f, 188f);

            RectTransform track = UiFactory.Image(canvas, "GaugeTrack", TextureFactory.Rounded, ConsoleTheme.Hex("#16202A"), -134f, -12f, 52f, 300f, true).rectTransform;
            UiFactory.Image(track, "TrackBorder", TextureFactory.Border, ConsoleTheme.PanelBorder, 0f, 0f, 52f, 300f, false);
            Image below = UiFactory.Image(track, "BelowSurface", TextureFactory.Rounded, ConsoleTheme.Hex("#B9564F", 0.32f), 0f, 0f, 52f, 300f, false);
            RectTransform belowRt = below.rectTransform;
            belowRt.anchorMin = new Vector2(0f, 0f);
            belowRt.anchorMax = new Vector2(1f, 0.65f);
            belowRt.offsetMin = Vector2.zero;
            belowRt.offsetMax = Vector2.zero;
            RectTransform tick = UiFactory.Image(track, "SurfaceTick", TextureFactory.Solid, ConsoleTheme.TextSecondary, 0f, 45f, 68f, 1.5f, false).rectTransform;
            tick.anchorMin = tick.anchorMax = Mid;
            UiFactory.Text(track, "Retracted", "RETRACTED", UiFactory.InterSemiBold, 8f, ConsoleTheme.Tertiary, TextAlignmentOptions.Center, 0f, 160f, 80f, 12f, 2f, false, Mid);
            UiFactory.Text(track, "Max", "MAX DEPTH", UiFactory.InterSemiBold, 8f, ConsoleTheme.Tertiary, TextAlignmentOptions.Center, 0f, -160f, 80f, 12f, 2f, false, Mid);
            UiFactory.Text(track, "Surface", "SURFACE", UiFactory.InterSemiBold, 8f, ConsoleTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, 34f, 45f, 60f, 12f, 2f, false, Left);

            RectTransform actual = UiFactory.Image(track, "Actual", TextureFactory.Rounded, Color.white, 0f, 0f, 40f, 6f, false).rectTransform;
            RectTransform commanded = UiFactory.Image(track, "Commanded", TextureFactory.Chevron, ConsoleTheme.Accent, 22f, 0f, 14f, 14f, false).rectTransform;
            var gauge = canvas.gameObject.AddComponent<DepthGauge>();
            gauge.track = track;
            gauge.actualBar = actual;
            gauge.commandedMark = commanded;
            hud.depthGauge = gauge;

            float x = -80f;
            hud.indentationText = Readout(canvas, "Indentation", x, 150f);
            hud.commandedText = Readout(canvas, "Commanded", x, 84f);
            hud.tissueLoadText = Readout(canvas, ConsoleModel.TissueLoadLabel, x, 18f);
            hud.forceSensorText = Readout(canvas, ConsoleModel.ForceSensorLabel, x, -48f);
            hud.dutyText = Readout(canvas, "Motor duty", x, -114f);
        }

        private static void BuildDock(Transform content, ConsoleHud hud, List<PanelButton> buttons)
        {
            var canvas = UiFactory.WorldCanvas(content, "ControlDock", 804f, 150f, new Vector3(0f, 1.00f, 0.29f), Quaternion.Euler(50f, 0f, 0f));
            UiFactory.Glass(canvas);
            UiFactory.Text(canvas, "ScenarioTitle", "NETWORK SCENARIO", UiFactory.InterSemiBold, 11f, ConsoleTheme.TextSecondary, TextAlignmentOptions.Center, 116f, 49f, 380f, 16f, 8f, false, Mid);

            PanelButton arm = UiFactory.Button(canvas, "Arm", "arm", PanelButton.Kind.Arm, "ARM", UiFactory.InterSemiBold, 16f, -314f, 1f, 140f, 64f);
            PanelButton disarm = UiFactory.Button(canvas, "Disarm", "disarm", PanelButton.Kind.Disarm, "DISARM", UiFactory.InterSemiBold, 16f, -162f, 1f, 140f, 64f);
            buttons.Add(arm);
            buttons.Add(disarm);

            string[] labels = { "Nominal", "+100 ms", "+200 ms", "+300 ms", "Dropout" };
            string[] actions = { "preset:healthy", "preset:delay_100ms", "preset:delay_200ms", "preset:delay_300ms", "preset:dropout" };
            var segments = new PanelButton[5];
            float origin = -74f;
            for (int i = 0; i < 5; i++)
            {
                float x = origin + 38f + i * 76f;
                segments[i] = UiFactory.Button(canvas, labels[i], actions[i], PanelButton.Kind.Segment, labels[i], UiFactory.InterMedium, 12f, x, 1f, 76f, 44f);
                buttons.Add(segments[i]);
            }
            hud.segments = segments;

            PanelButton recenter = UiFactory.Button(canvas, "Recenter", "recenter", PanelButton.Kind.Utility, "", UiFactory.InterMedium, 12f, 354f, 1f, 60f, 44f);
            recenter.icon = UiFactory.Image(recenter.GetComponent<RectTransform>(), "Icon", TextureFactory.Recenter, ConsoleTheme.Accent, 0f, 0f, 22f, 22f, false);
            recenter.ApplyImmediate();
            buttons.Add(recenter);

            hud.toastText = UiFactory.Text(canvas, "Toast", "", UiFactory.InterMedium, 13f, ConsoleTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, -366f, -48f, 720f, 20f, 0f, false, Left);
            hud.toastText.color = ConsoleTheme.Hex("#8A9AA8", 0f);
        }

        private static XrRig BuildRig(out Camera camera, out PointerVisual pointer)
        {
            var rig = new GameObject("XR Rig");
            XrRig xr = rig.AddComponent<XrRig>();

            var cameraGo = new GameObject("Main Camera");
            cameraGo.tag = "MainCamera";
            cameraGo.transform.SetParent(rig.transform, false);
            cameraGo.transform.localPosition = new Vector3(0f, 1.60f, -0.46f);
            cameraGo.transform.localRotation = Quaternion.Euler(21f, 0f, 0f);
            camera = cameraGo.AddComponent<Camera>();
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane = 30f;
            camera.fieldOfView = 50f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = ConsoleTheme.Background;
            camera.allowHDR = true;
            camera.allowMSAA = true;
            cameraGo.AddComponent<AudioListener>();
            UniversalAdditionalCameraData extra = cameraGo.AddComponent<UniversalAdditionalCameraData>();
            extra.renderPostProcessing = true;
            xr.head = cameraGo.transform;

            var hand = new GameObject("RightHand");
            hand.transform.SetParent(rig.transform, false);
            hand.transform.localPosition = new Vector3(0.22f, 1.15f, 0.35f);
            Mesh body = SaveMesh(MeshFactory.RoundedBox(new Vector3(0.035f, 0.025f, 0.11f), 0.006f, 3), "ControllerBody");
            Material anodised = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Generated/Anodised.mat");
            Material ringMat = MaterialFactory.Lit("ControllerRing", ConsoleTheme.Hex("#062028"), 0f, 0.45f, null, null, null, ConsoleTheme.Accent * 0.9f);
            Solid("Body", body, anodised, hand.transform, new Vector3(0f, 0f, 0.02f), Quaternion.identity, true);
            Solid("Ring", SaveMesh(MeshFactory.Annulus(0.016f, 0.020f, 24), "ControllerRing"), ringMat, hand.transform, new Vector3(0f, 0f, 0.04f), Quaternion.Euler(90f, 0f, 0f), false);

            LineRenderer line = hand.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.startWidth = 0.002f;
            line.endWidth = 0.0005f;
            line.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Generated/PointerRay.mat");
            line.enabled = false;
            line.shadowCastingMode = ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.numCapVertices = 2;
            Gradient gradient = new Gradient();
            Color cyan = ConsoleTheme.Accent;
            gradient.SetKeys(
                new[] { new GradientColorKey(cyan, 0f), new GradientColorKey(cyan, 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
            line.colorGradient = gradient;

            GameObject reticle = Solid("Reticle", SaveMesh(MeshFactory.Disc(0.004f, 20), "Reticle"), AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/Generated/Reticle.mat"), rig.transform, new Vector3(0f, 0f, 0f), Quaternion.identity, false);
            reticle.SetActive(false);

            pointer = hand.AddComponent<PointerVisual>();
            pointer.line = line;
            pointer.reticle = reticle.transform;
            xr.rightHand = hand.transform;
            return xr;
        }

        private static DesktopOverlay BuildOverlay()
        {
            var root = new GameObject("DesktopOverlay", typeof(RectTransform));
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;
            canvas.additionalShaderChannels = AdditionalCanvasShaderChannels.TexCoord1 | AdditionalCanvasShaderChannels.Normal | AdditionalCanvasShaderChannels.Tangent;
            CanvasScaler scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();
            RectTransform rootRt = root.GetComponent<RectTransform>();

            var bar = new GameObject("HintBar", typeof(RectTransform), typeof(CanvasRenderer));
            RectTransform barRt = bar.GetComponent<RectTransform>();
            barRt.SetParent(rootRt, false);
            barRt.anchorMin = new Vector2(0.5f, 0f);
            barRt.anchorMax = new Vector2(0.5f, 0f);
            barRt.pivot = new Vector2(0.5f, 0f);
            barRt.anchoredPosition = new Vector2(0f, 20f);
            barRt.sizeDelta = new Vector2(1280f, 64f);
            Image barImage = bar.AddComponent<Image>();
            barImage.sprite = TextureFactory.Rounded;
            barImage.type = Image.Type.Sliced;
            barImage.color = ConsoleTheme.Panel;
            barImage.raycastTarget = true;
            Image barBorder = UiFactory.Image(barRt, "Border", TextureFactory.Border, ConsoleTheme.PanelBorder, 0f, 0f, 1280f, 64f, true);
            barBorder.rectTransform.anchorMin = Vector2.zero;
            barBorder.rectTransform.anchorMax = Vector2.one;
            barBorder.rectTransform.offsetMin = Vector2.zero;
            barBorder.rectTransform.offsetMax = Vector2.zero;

            string[] hints = { "Hold SPACE command", "\u2191 \u2193 / scroll  probe depth", "R arm", "X disarm", "0\u20134 scenario", "H latch hold", "F2 bridge" };
            float x = -560f;
            for (int i = 0; i < hints.Length; i++)
            {
                float w = 16f + hints[i].Length * 7.2f;
                Image cap = UiFactory.Image(barRt, "Key" + i, TextureFactory.Rounded, ConsoleTheme.Hex("#10161D"), x + w * 0.5f, 0f, w, 36f, true);
                cap.raycastTarget = true;
                UiFactory.Text(barRt, "KeyLabel" + i, hints[i], UiFactory.InterMedium, 13f, ConsoleTheme.TextSecondary, TextAlignmentOptions.Center, x + w * 0.5f, 0f, w - 8f, 28f, 0f, false, Mid);
                x += w + 8f;
            }

            TMP_Text input = UiFactory.Text(barRt, "Input", "Input 0 %", UiFactory.MonoMedium, 14f, ConsoleTheme.TextPrimary, TextAlignmentOptions.MidlineRight, 470f, 0f, 140f, 28f, 0f, false, Right);
            Image pill = UiFactory.Image(barRt, "Commanding", TextureFactory.Rounded, ConsoleTheme.Accent, 560f, 0f, 150f, 32f, true);
            UiFactory.Text(pill.rectTransform, "CommandingLabel", "COMMANDING", UiFactory.InterSemiBold, 12f, ConsoleTheme.Ink, TextAlignmentOptions.Center, 0f, 0f, 140f, 24f, 1.5f, false, Mid);
            pill.gameObject.SetActive(false);

            GameObject card = BridgeCard(rootRt, out TMP_InputField field, out Button reconnect);
            card.SetActive(false);

            var overlay = root.AddComponent<DesktopOverlay>();
            overlay.root = root;
            overlay.inputText = input;
            overlay.commandingPill = pill.gameObject;
            overlay.bridgeCard = card;
            overlay.urlField = field;
            overlay.reconnectButton = reconnect;
            return overlay;
        }

        private static GameObject BridgeCard(RectTransform parent, out TMP_InputField field, out Button reconnect)
        {
            var card = new GameObject("BridgeCard", typeof(RectTransform), typeof(CanvasRenderer));
            RectTransform rt = card.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-24f, -24f);
            rt.sizeDelta = new Vector2(440f, 132f);
            Image bg = card.AddComponent<Image>();
            bg.sprite = TextureFactory.Rounded;
            bg.type = Image.Type.Sliced;
            bg.color = ConsoleTheme.Panel;
            bg.raycastTarget = true;
            UiFactory.Text(rt, "Title", "BRIDGE", UiFactory.InterSemiBold, 12f, ConsoleTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, -200f, 42f, 160f, 18f, 8f, false, Left);

            var fieldGo = new GameObject("UrlField", typeof(RectTransform), typeof(CanvasRenderer));
            RectTransform fieldRt = fieldGo.GetComponent<RectTransform>();
            fieldRt.SetParent(rt, false);
            UiFactory.Place(fieldRt, -28f, -16f, 280f, 40f, Mid);
            Image fieldBg = fieldGo.AddComponent<Image>();
            fieldBg.sprite = TextureFactory.Rounded;
            fieldBg.type = Image.Type.Sliced;
            fieldBg.color = ConsoleTheme.Hex("#10161D");
            fieldBg.raycastTarget = true;
            TMP_Text value = UiFactory.Text(fieldRt, "Text", "", UiFactory.MonoMedium, 14f, ConsoleTheme.TextPrimary, TextAlignmentOptions.MidlineLeft, -130f, 0f, 250f, 28f, 0f, false, Left);
            value.raycastTarget = false;
            TMP_Text placeholder = UiFactory.Text(fieldRt, "Placeholder", "ws://127.0.0.1:47471", UiFactory.MonoMedium, 14f, ConsoleTheme.Tertiary, TextAlignmentOptions.MidlineLeft, -130f, 0f, 250f, 28f, 0f, false, Left);
            placeholder.fontStyle = FontStyles.Italic;
            placeholder.raycastTarget = false;
            field = fieldGo.AddComponent<TMP_InputField>();
            field.textViewport = value.rectTransform;
            field.textComponent = value;
            field.placeholder = placeholder;
            field.targetGraphic = fieldBg;
            field.caretColor = ConsoleTheme.Accent;
            field.selectionColor = ConsoleTheme.Hex("#3CC8F0", 0.28f);
            field.lineType = TMP_InputField.LineType.SingleLine;

            var buttonGo = new GameObject("Reconnect", typeof(RectTransform), typeof(CanvasRenderer));
            RectTransform buttonRt = buttonGo.GetComponent<RectTransform>();
            buttonRt.SetParent(rt, false);
            UiFactory.Place(buttonRt, 156f, -16f, 120f, 40f, Mid);
            Image buttonImage = buttonGo.AddComponent<Image>();
            buttonImage.sprite = TextureFactory.Rounded;
            buttonImage.type = Image.Type.Sliced;
            buttonImage.color = ConsoleTheme.Divider;
            buttonImage.raycastTarget = true;
            UiFactory.Text(buttonRt, "Label", "Reconnect", UiFactory.InterMedium, 14f, ConsoleTheme.TextPrimary, TextAlignmentOptions.Center, 0f, 0f, 110f, 28f, 0f, false, Mid);
            reconnect = buttonGo.AddComponent<Button>();
            reconnect.targetGraphic = buttonImage;
            return card;
        }

        private static void BuildVolume()
        {
            VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>("Assets/Settings/GuardianPost.asset");
            if (profile == null)
            {
                Debug.LogWarning("Guardian: GuardianPost volume profile is missing. Run Guardian/Configure Project.");
                return;
            }
            var go = new GameObject("Global Volume");
            Volume volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;
        }

        private static void ApplyEnvironment()
        {
            RenderSettings.skybox = null;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Exponential;
            RenderSettings.fogDensity = 0.32f;
            RenderSettings.fogColor = ConsoleTheme.Background;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = ConsoleTheme.Sky;
            RenderSettings.ambientEquatorColor = ConsoleTheme.Equator;
            RenderSettings.ambientGroundColor = ConsoleTheme.Ground;
            RenderSettings.ambientIntensity = 1f;
        }

        private static void BuildEventSystem()
        {
            var go = new GameObject("EventSystem");
            go.AddComponent<EventSystem>();
            InputSystemUIInputModule module = go.AddComponent<InputSystemUIInputModule>();
            MethodInfo assign = typeof(InputSystemUIInputModule).GetMethod("AssignDefaultActions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (assign != null) assign.Invoke(module, null);
            else Debug.Log("Guardian: InputSystemUIInputModule has no AssignDefaultActions; the module default actions are left as added.");
        }

        private static void Title(RectTransform parent, string text, float x, float y)
        {
            UiFactory.Text(parent, "Title", text, UiFactory.InterSemiBold, 13f, ConsoleTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, x, y, 220f, 20f, 8f, false, Left);
        }

        private static TMP_Text Row(RectTransform parent, string caption, float y)
        {
            UiFactory.Text(parent, caption + "Label", caption, UiFactory.InterMedium, 13f, ConsoleTheme.TextSecondary, TextAlignmentOptions.MidlineLeft, -162f, y, 170f, 20f, 0f, false, Left);
            return UiFactory.Text(parent, caption + "Value", "\u2014", UiFactory.MonoMedium, 14f, ConsoleTheme.TextPrimary, TextAlignmentOptions.MidlineRight, 162f, y, 160f, 20f, 0f, false, Right);
        }

        private static TMP_Text Readout(RectTransform parent, string caption, float x, float y)
        {
            UiFactory.Text(parent, caption + "Label", caption, UiFactory.InterMedium, 12f, ConsoleTheme.TextSecondary, TextAlignmentOptions.TopLeft, x, y, 230f, 16f, 0f, true, new Vector2(0f, 1f));
            return UiFactory.Text(parent, caption + "Value", "\u2014", UiFactory.MonoMedium, 18f, ConsoleTheme.TextPrimary, TextAlignmentOptions.TopLeft, x, y - 18f, 230f, 28f, 0f, true, new Vector2(0f, 1f));
        }

        /// <summary>Panel normal points from the nominal eye to the panel (yaw and pitch), so text is square-on in the headset.</summary>
        private static Quaternion FaceEye(Vector3 worldPos)
        {
            Vector3 away = worldPos - new Vector3(0f, 1.57f, -0.18f);
            if (away.sqrMagnitude < 1e-8f) away = Vector3.forward;
            return Quaternion.LookRotation(away.normalized, Vector3.up);
        }

        private static Quaternion YawAway(Vector3 worldPos)
        {
            Vector3 away = worldPos - new Vector3(0f, 1.55f, 0f);
            away.y = 0f;
            if (away.sqrMagnitude < 1e-8f) away = Vector3.forward;
            return Quaternion.LookRotation(away.normalized, Vector3.up);
        }

        private static GameObject Solid(string name, Mesh mesh, Material material, Transform parent, Vector3 localPos, Quaternion localRot, bool cast)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            MeshFilter filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = cast ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            return go;
        }

        private static Mesh SaveMesh(Mesh mesh, string name)
        {
            mesh.name = name;
            string path = "Assets/Generated/Meshes/" + name + ".asset";
            if (AssetDatabase.LoadAssetAtPath<Mesh>(path) != null)
                AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        private static void DeleteLegacyMaterials()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Materials")) return;
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { "Assets/Materials" });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]).Replace('\\', '/');
                if (path.Contains("/Generated/")) continue;
                AssetDatabase.DeleteAsset(path);
            }
        }

        private static void EnsureFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + name))
                AssetDatabase.CreateFolder(parent, name);
        }
    }
}
