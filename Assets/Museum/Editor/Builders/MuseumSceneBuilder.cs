using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace VirtualMuseum.EditorTools
{
    /// <summary>
    /// Повна процедурна збірка сцени віртуального музею:
    /// архітектура (лобі + 2 зали), матеріали, освітлення, камера/XR-риг, експонати, гід, UI, навігація.
    /// Меню: Virtual Museum → Build Museum Scene. Batch: -executeMethod VirtualMuseum.EditorTools.MuseumSceneBuilder.BuildBatch
    /// </summary>
    public static partial class MuseumSceneBuilder
    {
        public const string ScenePath = MuseumAssets.Root + "/Scenes/MuseumScene.unity";
        const string PrefabDir = MuseumAssets.Root + "/Prefabs";
        const string XROriginPrefab = "Assets/VRTemplateAssets/Prefabs/Setup/Complete XR Origin Set Up Hands Variant.prefab";
        const string HandsPermissionsPrefab = "Assets/VRTemplateAssets/Prefabs/Setup/Hands Permissions Manager.prefab";
        const string TeleportAnchorPrefab = "Assets/VRTemplateAssets/Prefabs/Teleport/Teleport Anchor.prefab";
        const string AmbientClipPath = "Assets/Samples/XR Interaction Toolkit/3.5.1/Hands Interaction Demo/DemoAssets/Audio/AmbientBackgroundNoise.mp3";

        public const float WallHeight = 5f;
        const float WallThickness = 0.3f;
        const StaticEditorFlags EnvStatic = StaticEditorFlags.BatchingStatic | StaticEditorFlags.ReflectionProbeStatic |
                                            StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic;

        static Dictionary<string, Material> M => MuseumAssets.M;
        static Quaternion _modelCorrection = Quaternion.identity;
        static readonly List<Exhibit> Exhibits = new List<Exhibit>();
        static readonly List<(Vector3 pos, Vector3 look)> ViewPoints = new List<(Vector3, Vector3)>();

        [MenuItem("Virtual Museum/Build Museum Scene", priority = 0)]
        public static void BuildMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Build();
            EditorUtility.DisplayDialog("Virtual Museum", "Сцену музею зібрано:\n" + ScenePath, "OK");
        }

        [MenuItem("Virtual Museum/Rebuild (regenerate textures and sounds)", priority = 1)]
        public static void RebuildAllMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Build(true);
        }

        /// <summary>Точка входу для batch-режиму.</summary>
        public static void BuildBatch()
        {
            try
            {
                var args = Environment.GetCommandLineArgs();
                Build(args.Contains("-museumForce"));
                if (args.Contains("-museumScreens")) MuseumPreviewRenderer.RenderScreenshots();
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                EditorApplication.Exit(1);
            }
        }

        public static void Build(bool forceAssets = false)
        {
            var t0 = DateTime.Now;
            Log("1/9 Ресурси (текстури, матеріали, звуки, шрифт, дані)…");
            MuseumAssets.CreateAll(forceAssets);
            EnableHdrOnPcQuality();

            var robot = AssetDatabase.LoadAssetAtPath<GameObject>(MuseumAssets.Models + "/Robot/SpaceRobot.fbx");
            if (!robot) throw new Exception("Не знайдено модель робота: " + MuseumAssets.Models + "/Robot/SpaceRobot.fbx");
            _modelCorrection = ComputeModelCorrection(robot);
            Log($"   Корекція орієнтації моделей: {_modelCorrection.eulerAngles}");

            Log("2/9 Анімації гіда та Animator Controller…");
            var controller = GuideAnimationBuilder.Build(robot);

            Log("3/9 Мініатюри 3D-експонатів…");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            MuseumPreviewRenderer.RenderExhibitThumbnails(_modelCorrection);

            Log("4/9 Сцена: архітектура…");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Exhibits.Clear();
            ViewPoints.Clear();
            MeshFactory.Begin(MuseumAssets.Root + "/Meshes/MuseumMeshes.asset");

            var systems = BuildSystems();
            var env = new GameObject("Environment").transform;
            BuildArchitecture(env);
            BuildDecor(env);

            Log("5/9 Експонати…");
            var exhibitsRoot = new GameObject("Exhibits").transform;
            BuildExhibits(exhibitsRoot);
            systems.GetComponent<MuseumRegistry>().exhibits = new List<Exhibit>(Exhibits);

            Log("6/9 UI та гід…");
            var ui = new GameObject("UI").transform;
            BuildInfoPanel(ui);
            var guide = BuildGuide(controller);
            BuildLobbyUI(ui, guide);
            systems.GetComponent<GuideDebugInput>().guide = guide;
            systems.GetComponent<GuideDebugInput>().panel = UnityEngine.Object.FindAnyObjectByType<GuideControlPanel>();
            var voice = systems.GetComponent<Voice.VoiceCommandController>();
            voice.guide = guide;
            voice.statusText = _voiceStatusText;
            voice.idleStatus = VoiceIdleStatus;

            Log("7/9 Освітлення, постобробка, камера…");
            BuildLighting();
            var xr = BuildXR();
            BuildTeleport(xr);

            Log("8/9 Навігаційна сітка…");
            BakeNavMesh(env.gameObject);

            Log("9/9 Збереження та запікання оточення…");
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            BakeEnvironmentLighting();
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddSceneToBuildSettings();
            AssetDatabase.SaveAssets();
            Log($"Готово за {(DateTime.Now - t0).TotalSeconds:0.0} с. Експонатів: {Exhibits.Count}. Сцена: {ScenePath}");
        }

        static void Log(string msg) => Debug.Log("[MuseumBuilder] " + msg);

        // ------------------------------------------------------------------ common helpers

        static GameObject Go(string name, Transform parent, Vector3 localPos, Quaternion? localRot = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot ?? Quaternion.identity;
            return go;
        }

        static GameObject Box(string name, Transform parent, Vector3 localCenter, Vector3 size, Material mat,
            bool collider = true, bool castShadows = true, bool worldUV = true, bool isStatic = true)
        {
            var go = Go(name, parent, localCenter);
            var mf = go.AddComponent<MeshFilter>();
            Vector3 worldCenter = parent ? parent.TransformPoint(localCenter) : localCenter;
            mf.sharedMesh = MeshFactory.Box(size, worldCenter, worldUV);
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            if (collider) go.AddComponent<BoxCollider>().size = size;
            if (isStatic) GameObjectUtility.SetStaticEditorFlags(go, EnvStatic);
            return go;
        }

        static GameObject Cylinder(string name, Transform parent, Vector3 localBase, float radius, float height, Material mat,
            bool collider = true, int segments = 40, bool isStatic = false)
        {
            var go = Go(name, parent, localBase);
            go.AddComponent<MeshFilter>().sharedMesh = MeshFactory.Cylinder(radius, height, segments);
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            if (collider)
            {
                var c = go.AddComponent<CapsuleCollider>();
                c.radius = radius;
                c.height = Mathf.Max(height, radius * 2f);
                c.center = new Vector3(0f, height * 0.5f, 0f);
            }
            if (isStatic) GameObjectUtility.SetStaticEditorFlags(go, EnvStatic);
            return go;
        }

        static GameObject Sphere(string name, Transform parent, Vector3 localPos, float diameter, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = Vector3.one * diameter;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        static Light AddLight(string name, Transform parent, Vector3 localPos, LightType type, Color color, float intensity, float range,
            float spotAngle = 30f, Vector3? lookAtLocal = null, bool shadows = false)
        {
            var go = Go(name, parent, localPos);
            if (lookAtLocal.HasValue)
            {
                Vector3 dir = lookAtLocal.Value - localPos;
                go.transform.localRotation = Quaternion.LookRotation(dir.normalized, Mathf.Abs(dir.normalized.y) > 0.99f ? Vector3.forward : Vector3.up);
            }
            var l = go.AddComponent<Light>();
            l.type = type;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            if (type == LightType.Spot)
            {
                l.spotAngle = spotAngle;
                l.innerSpotAngle = spotAngle * 0.55f;
            }
            l.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            l.lightmapBakeType = LightmapBakeType.Realtime;
            return l;
        }

        static T LoadPrefab<T>(string path) where T : UnityEngine.Object
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!a) Debug.LogWarning("[MuseumBuilder] Не знайдено асет: " + path);
            return a;
        }

        static GameObject InstantiateModel(string path, Transform parent, Material material)
        {
            var prefab = LoadPrefab<GameObject>(path);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = _modelCorrection;
            if (material)
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    r.sharedMaterials = Enumerable.Repeat(material, r.sharedMaterials.Length).ToArray();
            return go;
        }

        /// <summary>Поворот, що розвертає моделі з Blender (передом до -Y) передом до +Z у Unity.</summary>
        static Quaternion ComputeModelCorrection(GameObject robot)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(robot);
            try
            {
                Transform body = null, lens = null;
                foreach (var t in inst.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "Body") body = t;
                    if (t.name == "Lens") lens = t;
                }
                if (!body || !lens) return Quaternion.identity;
                Vector3 f = lens.position - body.position;
                f.y = 0f;
                float yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
                // округлюємо до 90°, бо осі імпорту відрізняються саме на кратні кути
                yaw = Mathf.Round(yaw / 90f) * 90f;
                return Quaternion.Euler(0f, -yaw, 0f);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        static Bounds RendererBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        static void EnableHdrOnPcQuality()
        {
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/Project Configuration/Quality URP Config.asset");
            if (urp && !urp.supportsHDR)
            {
                urp.supportsHDR = true;
                EditorUtility.SetDirty(urp);
                Log("   HDR увімкнено для 'Quality URP Config' (ПК/Standalone)");
            }
        }

        static void AddSceneToBuildSettings()
        {
            var list = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
            list.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        // ------------------------------------------------------------------ systems

        /// <summary>Офлайн-розпізнавання української мови: Whisper + запис мікрофона з VAD + контролер команд.</summary>
        static void AddVoiceRecognition(GameObject go)
        {
            var whisper = go.AddComponent<Whisper.WhisperManager>();
            whisper.ModelPath = WhisperModelDownloader.ModelRelativePath;
            whisper.IsModelPathInStreamingAssets = true;
            whisper.language = "uk";
            whisper.translateToEnglish = false;
            whisper.noContext = true;
            whisper.singleSegment = true;
            // команди короткі: вікно енкодера ~10 с замість стандартних 30 с - у рази швидше на CPU
            whisper.audioCtx = 512;
            var so = new SerializedObject(whisper);
            so.FindProperty("initOnAwake").boolValue = false; // модель вантажить VoiceCommandController, якщо файл є
            so.ApplyModifiedPropertiesWithoutUndo();

            var mic = go.AddComponent<Whisper.Utils.MicrophoneRecord>();
            mic.maxLengthSec = 15;
            mic.loop = false;
            mic.frequency = 16000;
            mic.echo = false;
            mic.useVad = true;
            mic.vadStop = true;
            mic.vadStopTime = 1.2f;
            mic.dropVadPart = true;

            var voice = go.AddComponent<Voice.VoiceCommandController>();
            voice.whisper = whisper;
            voice.microphone = mic;
        }

        static GameObject BuildSystems()
        {
            var go = new GameObject("MuseumSystems");
            var reg = go.AddComponent<MuseumRegistry>();
            reg.museumName = "Віртуальний музей мистецтва та історії";

            var audio = go.AddComponent<FeedbackAudio>();
            var A = MuseumAssets.Audio;
            audio.hover = A.GetValueOrDefault("ui_hover");
            audio.select = A.GetValueOrDefault("ui_select");
            audio.panelOpen = A.GetValueOrDefault("ui_panel_open");
            audio.panelClose = A.GetValueOrDefault("ui_panel_close");
            audio.button = A.GetValueOrDefault("ui_button");
            audio.returnHome = A.GetValueOrDefault("ui_return");

            go.AddComponent<GuideDebugInput>();
            AddVoiceRecognition(go);

            var ambientClip = AssetDatabase.LoadAssetAtPath<AudioClip>(AmbientClipPath);
            if (ambientClip)
            {
                var amb = Go("AmbientRoomTone", go.transform, Vector3.zero).AddComponent<AudioSource>();
                amb.clip = ambientClip;
                amb.loop = true;
                amb.playOnAwake = true;
                amb.volume = 0.12f;
                amb.spatialBlend = 0f;
            }

            new GameObject("XR Interaction Manager").AddComponent<XRInteractionManager>();
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<XRUIInputModule>();
            return go;
        }
    }
}
