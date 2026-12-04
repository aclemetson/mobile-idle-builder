using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MobileIdleBuilder.Editor
{
    /// <summary>
    /// Builds (or rebuilds) and opens the dev showroom scene for the Chemistry real-equipment buildings
    /// (<see cref="ChemBuildingPreview"/>): a camera at the game's angle, a light, RenderingMaterials wired to the game's
    /// opaque/transparent materials, and the preview driver. Press Play to watch the buildings craft, flare and burn.
    /// Not in the build settings, and it has no SaveManager, so it never touches the player's save.
    /// </summary>
    public static class ChemBuildingPreviewMenu
    {
        public const string ScenePath = "Assets/Scenes/Dev/ChemBuildingPreview.unity";
        public const string BiologyScenePath = "Assets/Scenes/Dev/BioBuildingPreview.unity";
        const string OpaquePath = "Assets/Materials/BuildingMaterial.mat";
        const string TransparentPath = "Assets/Materials/TileMaterial.mat";
        const string VolumeProfilePath = "Assets/Settings/SampleSceneProfile.asset";   // GameScene's Global Volume

        [MenuItem("MobileIdleBuilder/Dev/Chem Building Preview Scene")]
        public static void BuildAndOpen()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildScene();
        }

        /// <summary>The same for Biology's living buildings (<see cref="BioBuildingPreview"/>).</summary>
        [MenuItem("MobileIdleBuilder/Dev/Biology Building Preview Scene")]
        public static void BuildAndOpenBiology()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildBiologyScene();
        }

        public static void BuildBiologyScene() => BuildScene<BioBuildingPreview>(BiologyScenePath);

        /// <summary>Replaces the open scene with a freshly built preview scene and saves it to <see cref="ScenePath"/>.
        /// The caller handles unsaved changes in the open scene.</summary>
        public static void BuildScene() => BuildScene<ChemBuildingPreview>(ScenePath);

        static void BuildScene<T>(string path) where T : Component
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            {
                var camGo = new GameObject("Main Camera");
                camGo.tag = "MainCamera";
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.086f, 0.106f, 0.133f);
                cam.fieldOfView = 52f;
                var pivot = new Vector3(0f, 0.4f, -1.6f);
                camGo.transform.position = pivot + new Vector3(0f, 8f, -6f);   // the game's offset (53 degrees)
                camGo.transform.LookAt(pivot);
                EnablePostProcessing(camGo);

                // GameScene's Global Volume (tonemapping, bloom, vignette): without it colours read washed out.
                var volumeGo = new GameObject("Global Volume");
                AddGlobalVolume(volumeGo, AssetDatabase.LoadAssetAtPath<ScriptableObject>(VolumeProfilePath));

                var lightGo = new GameObject("Directional Light");
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

                var matsGo = new GameObject("RenderingMaterials");
                var mats = matsGo.AddComponent<RenderingMaterials>();
                mats.Opaque = AssetDatabase.LoadAssetAtPath<Material>(OpaquePath);
                mats.Transparent = AssetDatabase.LoadAssetAtPath<Material>(TransparentPath);

                new GameObject(typeof(T).Name).AddComponent<T>();

                EditorSceneManager.SaveScene(scene, path);
            }
        }

        // URP types by name: this assembly doesn't reference the render pipeline packages.
        static void EnablePostProcessing(GameObject camGo)
        {
            var t = System.Type.GetType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime");
            if (t == null) { Debug.LogWarning("[ChemBuildingPreview] URP camera data type not found; no post-processing."); return; }
            var data = camGo.GetComponent(t);   // no ??: a missing component can be Unity's fake null in the Editor
            if (data == null) data = camGo.AddComponent(t);
            t.GetProperty("renderPostProcessing")?.SetValue(data, true);
        }

        static void AddGlobalVolume(GameObject go, ScriptableObject profile)
        {
            var t = System.Type.GetType("UnityEngine.Rendering.Volume, Unity.RenderPipelines.Core.Runtime");
            if (t == null || profile == null) { Debug.LogWarning("[ChemBuildingPreview] Volume type or profile not found."); return; }
            var v = go.AddComponent(t);
            t.GetField("isGlobal")?.SetValue(v, true);
            t.GetField("sharedProfile")?.SetValue(v, profile);
        }
    }
}
