#if UNITY_EDITOR
using System.IO;
using CSE377.RTS.AI;
using CSE377.RTS.Buildings;
using CSE377.RTS.Combat;
using CSE377.RTS.Core;
using CSE377.RTS.Networking;
using CSE377.RTS.Resources;
using CSE377.RTS.UI;
using CSE377.RTS.Units;
using Photon.Pun;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CSE377.RTS.EditorTools
{
    /// <summary>
    /// Zero-drag-and-drop one-click scene & prefab builder.
    /// Run via Unity top menu: Tools -> CSE377 RTS -> Build Complete RTS Scene
    /// </summary>
    public static class RTSBootstrapBuilder
    {
        private const string PrefabDir = "Assets/Resources/RTSPrefabs";
        private const string ScenePath = "Assets/Scenes/RTSMatch.unity";

        [MenuItem("Tools/CSE377 RTS/Build Complete RTS Scene")]
        public static void BuildCompleteScene()
        {
            Directory.CreateDirectory(PrefabDir);
            Directory.CreateDirectory("Assets/Scenes");

            BuildAllPrefabs();
            CreateMatchScene();
            AddSceneToBuildSettings();

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CSE377 RTS] Complete RTS scene and all 8 networked prefabs built successfully!");
        }

        private static Material CreateSimpleMaterial(string name, Color color)
        {
            string matDir = "Assets/Resources/RTSMaterials";
            Directory.CreateDirectory(matDir);
            string path = $"{matDir}/{name}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) return existing;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = new Material(shader) { color = color };
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        private static void BuildAllPrefabs()
        {
            CreateUnitPrefab(UnitType.Worker, PrimitiveType.Capsule, new Vector3(0.75f, 0.85f, 0.75f));
            CreateUnitPrefab(UnitType.Spearman, PrimitiveType.Cylinder, new Vector3(0.85f, 1.1f, 0.85f));
            CreateUnitPrefab(UnitType.Archer, PrimitiveType.Capsule, new Vector3(0.75f, 1.05f, 0.75f));
            CreateUnitPrefab(UnitType.Cavalry, PrimitiveType.Cube, new Vector3(1.1f, 1.15f, 1.7f));

            CreateBuildingPrefab(BuildingType.TownCenter, new Vector3(4.5f, 3.2f, 4.5f));
            CreateBuildingPrefab(BuildingType.Barracks, new Vector3(3.4f, 2.2f, 3.4f));
            CreateBuildingPrefab(BuildingType.Stable, new Vector3(3.6f, 2.0f, 3.0f));
            CreateBuildingPrefab(BuildingType.House, new Vector3(2.2f, 1.7f, 2.2f));
        }

        private static void CreateUnitPrefab(UnitType type, PrimitiveType shape, Vector3 scale)
        {
            var go = GameObject.CreatePrimitive(shape);
            go.name = $"Unit_{type}";
            go.transform.localScale = scale;
            go.transform.position = new Vector3(0f, scale.y * 0.5f, 0f);

            var pv = go.AddComponent<PhotonView>();
            var unit = go.AddComponent<RTSUnit>();
            unit.unitType = type;
            pv.ObservedComponents = new System.Collections.Generic.List<Component> { unit };
            pv.Synchronization = ViewSynchronization.UnreliableOnChange;

            PrefabUtility.SaveAsPrefabAsset(go, $"{PrefabDir}/Unit_{type}.prefab");
            Object.DestroyImmediate(go);
        }

        private static void CreateBuildingPrefab(BuildingType type, Vector3 scale)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = $"Building_{type}";
            go.transform.localScale = scale;
            go.transform.position = new Vector3(0f, scale.y * 0.5f, 0f);

            var pv = go.AddComponent<PhotonView>();
            var bld = go.AddComponent<RTSBuilding>();
            bld.buildingType = type;
            pv.ObservedComponents = new System.Collections.Generic.List<Component> { bld };
            pv.Synchronization = ViewSynchronization.UnreliableOnChange;

            PrefabUtility.SaveAsPrefabAsset(go, $"{PrefabDir}/Building_{type}.prefab");
            Object.DestroyImmediate(go);
        }

        private static void CreateMatchScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            // Configure Main Camera
            var cam = Camera.main;
            if (cam != null)
            {
                cam.transform.position = new Vector3(-18f, 22f, -32f);
                cam.transform.rotation = Quaternion.Euler(52f, 0f, 0f);
                cam.gameObject.AddComponent<RTSCameraController>();
            }

            // Ground Plane (70x70 battlefield)
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "BattlefieldGround";
            ground.transform.position = Vector3.zero;
            ground.transform.localScale = new Vector3(7f, 1f, 7f);
            ground.GetComponent<Renderer>().sharedMaterial =
                CreateSimpleMaterial("GroundMat", new Color(0.24f, 0.42f, 0.22f));

            // Visual Zone Landmarks (NorthGate, SouthGate, Center)
            CreateZoneMarker("Zone_NorthGate", new Vector3(0f, 0.03f, 12f), new Color(0.6f, 0.52f, 0.36f));
            CreateZoneMarker("Zone_SouthGate", new Vector3(0f, 0.03f, -12f), new Color(0.6f, 0.52f, 0.36f));
            CreateZoneMarker("Zone_Center", new Vector3(0f, 0.03f, 0f), new Color(0.55f, 0.50f, 0.40f));

            // Symmetrical Resource Nodes (Wood, Food, Gold)
            var resRoot = new GameObject("ResourceNodes");
            // Player 1 (SW) resources
            SpawnResourceNode(resRoot.transform, ResourceType.Wood, new Vector3(-24f, 1f, -14f));
            SpawnResourceNode(resRoot.transform, ResourceType.Wood, new Vector3(-25f, 1f, -11f));
            SpawnResourceNode(resRoot.transform, ResourceType.Food, new Vector3(-13f, 0.6f, -22f));
            SpawnResourceNode(resRoot.transform, ResourceType.Gold, new Vector3(-22f, 0.8f, -24f));
            // Player 2 (NE) resources
            SpawnResourceNode(resRoot.transform, ResourceType.Wood, new Vector3(24f, 1f, 14f));
            SpawnResourceNode(resRoot.transform, ResourceType.Wood, new Vector3(25f, 1f, 11f));
            SpawnResourceNode(resRoot.transform, ResourceType.Food, new Vector3(13f, 0.6f, 22f));
            SpawnResourceNode(resRoot.transform, ResourceType.Gold, new Vector3(22f, 0.8f, 24f));
            // Contested Center Gold & Wood
            SpawnResourceNode(resRoot.transform, ResourceType.Gold, new Vector3(-4f, 0.8f, 2f));
            SpawnResourceNode(resRoot.transform, ResourceType.Gold, new Vector3(4f, 0.8f, -2f));
            SpawnResourceNode(resRoot.transform, ResourceType.Food, new Vector3(0f, 0.6f, 6f));
            SpawnResourceNode(resRoot.transform, ResourceType.Food, new Vector3(0f, 0.6f, -6f));

            // Central RTS Controller (PhotonView + all managers)
            var controller = new GameObject("RTSController");
            var pv = controller.AddComponent<PhotonView>();
            pv.ViewID = 1;
            controller.AddComponent<RTSGameManager>();
            controller.AddComponent<PhotonNetworkManager>();
            controller.AddComponent<VisibilityService>();
            controller.AddComponent<RTSSelectionController>();
            controller.AddComponent<RTSHudUI>();
            controller.AddComponent<AiCommanderPanel>();

            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        private static void CreateZoneMarker(string name, Vector3 pos, Color col)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            marker.name = name;
            Object.DestroyImmediate(marker.GetComponent<Collider>());
            marker.transform.position = pos;
            marker.transform.localScale = new Vector3(6f, 0.02f, 6f);
            marker.GetComponent<Renderer>().sharedMaterial = CreateSimpleMaterial($"Mat_{name}", col);
        }

        private static void SpawnResourceNode(Transform parent, ResourceType type, Vector3 pos)
        {
            PrimitiveType shape = type == ResourceType.Wood ? PrimitiveType.Cylinder
                : type == ResourceType.Food ? PrimitiveType.Sphere
                : PrimitiveType.Cube;
            Color col = type == ResourceType.Wood ? new Color(0.15f, 0.35f, 0.12f)
                : type == ResourceType.Food ? new Color(0.75f, 0.25f, 0.35f)
                : new Color(0.95f, 0.78f, 0.15f);

            var go = GameObject.CreatePrimitive(shape);
            go.name = $"Resource_{type}";
            go.transform.SetParent(parent, true);
            go.transform.position = pos;
            go.transform.localScale = type == ResourceType.Wood ? new Vector3(1.2f, 2.0f, 1.2f) : new Vector3(1.4f, 1.2f, 1.4f);
            go.GetComponent<Renderer>().sharedMaterial = CreateSimpleMaterial($"Mat_Res_{type}", col);
            var node = go.AddComponent<ResourceNode>();
            node.resourceType = type;
        }

        private static void AddSceneToBuildSettings()
        {
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };
            ConfigureMultiplayerWindowSettings();
        }

        private static void ConfigureMultiplayerWindowSettings()
        {
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
        }

        [MenuItem("Tools/CSE377 RTS/Build Linux (x86_64)")]
        public static void BuildLinux()
        {
            ConfigureMultiplayerWindowSettings();
            string outDir = "Builds/Linux";
            Directory.CreateDirectory(outDir);
            var opts = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = $"{outDir}/CSE377-RTS.x86_64",
                target = BuildTarget.StandaloneLinux64,
                options = BuildOptions.None
            };
            var report = BuildPipeline.BuildPlayer(opts);
            Debug.Log($"[CSE377 RTS] Linux build finished: {report.summary.result} -> {opts.locationPathName}");
        }

        [MenuItem("Tools/CSE377 RTS/Build Windows (.exe)")]
        public static void BuildWindows()
        {
            ConfigureMultiplayerWindowSettings();
            string outDir = "Builds/Windows";
            Directory.CreateDirectory(outDir);
            var opts = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = $"{outDir}/CSE377-RTS.exe",
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };
            var report = BuildPipeline.BuildPlayer(opts);
            Debug.Log($"[CSE377 RTS] Windows build finished: {report.summary.result} -> {opts.locationPathName}");
        }
    }
}
#endif
