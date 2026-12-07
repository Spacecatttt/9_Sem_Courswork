using System;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;

namespace VirtualMuseum.EditorTools
{
    /// <summary>Освітлення, постобробка, камера (XR Origin), телепортація та навігаційна сітка.</summary>
    public static partial class MuseumSceneBuilder
    {
        public static readonly Vector3 StartPosition = new Vector3(0f, 0f, -6.8f);

        static void BuildLighting()
        {
            var root = new GameObject("Lighting").transform;

            // «Денне світло» крізь світлові ліхтарі стелі: основне джерело з м'якими тінями
            var sun = AddLight("Skylight_Directional", root, new Vector3(0f, 12f, 0f), LightType.Directional, new Color(1f, 0.96f, 0.9f), 0.65f, 0f, 0f, null, true);
            sun.transform.rotation = Quaternion.Euler(68f, 155f, 0f);
            sun.shadowStrength = 0.65f;
            sun.shadowNormalBias = 0.4f;
            RenderSettings.sun = sun;

            var warm = new Color(1f, 0.9f, 0.78f);
            var fills = new GameObject("FillLights").transform;
            fills.SetParent(root, false);
            AddLight("Fill_Art_S", fills, new Vector3(-5.5f, 4.2f, 1.8f), LightType.Point, warm, 2.0f, 11f);
            AddLight("Fill_Art_N", fills, new Vector3(-5.5f, 4.2f, 7.4f), LightType.Point, warm, 2.0f, 11f);
            AddLight("Fill_Knight_S", fills, new Vector3(5.5f, 4.2f, 1.8f), LightType.Point, new Color(1f, 0.84f, 0.68f), 1.7f, 11f);
            AddLight("Fill_Knight_N", fills, new Vector3(5.5f, 4.2f, 7.4f), LightType.Point, new Color(1f, 0.84f, 0.68f), 1.7f, 11f);
            AddLight("Fill_Lobby_W", fills, new Vector3(-6f, 4.2f, -4.5f), LightType.Point, warm, 1.9f, 10f);
            AddLight("Fill_Lobby_E", fills, new Vector3(6f, 4.2f, -4.5f), LightType.Point, warm, 1.9f, 10f);
            AddLight("Fill_Lobby_C", fills, new Vector3(0f, 4.2f, -3.6f), LightType.Point, warm, 1.2f, 8f);
            // підсвічування табло привітання
            AddLight("Spot_WelcomeBoard", fills, new Vector3(0f, 4.6f, -3.4f), LightType.Spot, new Color(1f, 0.93f, 0.82f), 6f, 6.5f, 55f, new Vector3(0f, 2.5f, -1.2f));

            // відбиття: коробкові проби з паралаксом для кожного приміщення
            var probes = new GameObject("ReflectionProbes").transform;
            probes.SetParent(root, false);
            Probe(probes, "Probe_Lobby", new Vector3(0f, 1.8f, -4.5f), new Vector3(22f, 5f, 7f));
            Probe(probes, "Probe_ArtHall", new Vector3(-5.5f, 1.8f, 4.5f), new Vector3(11f, 5f, 11f));
            Probe(probes, "Probe_KnightHall", new Vector3(5.5f, 1.8f, 4.5f), new Vector3(11f, 5f, 11f));

            // навколишнє освітлення (трикольоровий градієнт: стеля / стіни / підлога)
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.72f, 0.7f, 0.66f);
            RenderSettings.ambientEquatorColor = new Color(0.52f, 0.49f, 0.45f);
            RenderSettings.ambientGroundColor = new Color(0.34f, 0.31f, 0.28f);
            RenderSettings.ambientIntensity = 1f;
            RenderSettings.skybox = null;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Skybox;
            RenderSettings.reflectionIntensity = 1f;
            RenderSettings.fog = false;

            string lsPath = MuseumAssets.SettingsDir + "/MuseumLightingSettings.lighting";
            AssetDatabase.DeleteAsset(lsPath);
            var ls = new LightingSettings
            {
                name = "MuseumLightingSettings",
                bakedGI = false,
                realtimeGI = false
            };
            AssetDatabase.CreateAsset(ls, lsPath);
            Lightmapping.lightingSettings = ls;

            var vol = new GameObject("PostProcessVolume").AddComponent<Volume>();
            vol.transform.SetParent(root, false);
            vol.isGlobal = true;
            vol.priority = 1f;
            vol.sharedProfile = MuseumAssets.Volume;
        }

        static void Probe(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var go = Go(name, parent, center);
            var p = go.AddComponent<ReflectionProbe>();
            p.mode = ReflectionProbeMode.Baked;
            p.boxProjection = true;
            p.size = size;
            p.center = new Vector3(0f, WallHeight * 0.5f - center.y, 0f);
            p.resolution = 256;
            p.hdr = true;
            p.importance = 1;
            p.blendDistance = 0.5f;
            p.intensity = 1f;
        }

        static void BakeEnvironmentLighting()
        {
            try
            {
                if (!Lightmapping.Bake()) Debug.LogWarning("[MuseumBuilder] Lightmapping.Bake() повернув false - проби відбиття можуть бути незапечені.");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[MuseumBuilder] Не вдалося запекти оточення: " + e.Message);
            }
        }

        // ------------------------------------------------------------------ XR / camera

        static GameObject BuildXR()
        {
            var prefab = LoadPrefab<GameObject>(XROriginPrefab);
            var xr = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            xr.transform.SetPositionAndRotation(StartPosition, Quaternion.identity);
            var mod = xr.AddComponent<NavMeshModifier>();
            mod.ignoreFromBuild = true;
            var xrOrigin = xr.GetComponentInChildren<Unity.XR.CoreUtils.XROrigin>(true);
            if (xrOrigin) xrOrigin.gameObject.AddComponent<HeadCollisionGuard>();

            var cam = xr.GetComponentInChildren<Camera>(true);
            if (cam)
            {
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 60f;
                cam.allowHDR = true;
                cam.allowMSAA = true;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.04f, 0.04f, 0.05f, 1f);
                var data = cam.GetUniversalAdditionalCameraData();
                data.renderPostProcessing = true;
                data.dithering = true;
                data.renderShadows = true;
                data.antialiasing = AntialiasingMode.None; // у VR використовується MSAA 4x з налаштувань URP
                data.stopNaN = false;
                PrefabUtility.RecordPrefabInstancePropertyModifications(cam);
                PrefabUtility.RecordPrefabInstancePropertyModifications(data);
            }
            else Debug.LogWarning("[MuseumBuilder] У XR Origin не знайдено камеру");

            var perm = LoadPrefab<GameObject>(HandsPermissionsPrefab);
            if (perm) PrefabUtility.InstantiatePrefab(perm);
            return xr;
        }

        static void BuildTeleport(GameObject xr)
        {
            var root = new GameObject("Teleportation").transform;
            var floor = Go("TeleportFloor", root, new Vector3(0f, -0.05f, (ZMin + ZMax) * 0.5f));
            floor.AddComponent<BoxCollider>().size = new Vector3(XMax - XMin, 0.1f, ZMax - ZMin);
            var area = floor.AddComponent<TeleportationArea>();
            area.interactionLayers = InteractionLayerMask.GetMask("Teleport");

            var anchorPrefab = LoadPrefab<GameObject>(TeleportAnchorPrefab);
            if (!anchorPrefab) return;
            var anchors = Go("TeleportAnchors", root, Vector3.zero).transform;
            int i = 0;
            foreach (var (pos, look) in ViewPoints)
            {
                var a = (GameObject)PrefabUtility.InstantiatePrefab(anchorPrefab, anchors);
                a.name = $"Anchor_{i++:00}_{Exhibits[Mathf.Min(i - 1, Exhibits.Count - 1)].data.id}";
                a.transform.position = new Vector3(pos.x, 0f, pos.z);
                var d = look - pos;
                d.y = 0f;
                if (d.sqrMagnitude > 1e-3f) a.transform.rotation = Quaternion.LookRotation(d.normalized);
            }
            var lobby = (GameObject)PrefabUtility.InstantiatePrefab(anchorPrefab, anchors);
            lobby.name = "Anchor_Lobby";
            lobby.transform.SetPositionAndRotation(new Vector3(0f, 0f, -5.2f), Quaternion.identity);
        }

        // ------------------------------------------------------------------ navmesh

        static void BakeNavMesh(GameObject env)
        {
            var go = new GameObject("NavMesh");
            var surface = go.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.All;
            surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
            surface.layerMask = ~LayerMask.GetMask("UI");
            surface.BuildNavMesh();
            string path = MuseumAssets.Root + "/Scenes/MuseumScene_NavMesh.asset";
            AssetDatabase.DeleteAsset(path);
            if (surface.navMeshData)
            {
                AssetDatabase.CreateAsset(surface.navMeshData, path);
                var tri = NavMesh.CalculateTriangulation();
                Log($"   NavMesh: {tri.vertices.Length} вершин, {tri.indices.Length / 3} трикутників");
            }
            else Debug.LogWarning("[MuseumBuilder] NavMesh не побудовано");
        }
    }
}
