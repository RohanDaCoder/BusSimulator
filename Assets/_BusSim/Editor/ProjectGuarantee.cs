using UnityEditor;
using UnityEngine;

namespace BusSim.EditorTools
{
    /// <summary>
    /// Enforces the project settings that the CI build and the runtime code
    /// rely on (company/product name, Mono backend matching the default
    /// game-ci Windows image, and the single scene in Build Settings) so a
    /// fresh clone always opens and builds correctly. Runs once on import and
    /// on demand from Tools > Bus Simulator > Validate Project.
    /// </summary>
    [InitializeOnLoad]
    public static class ProjectGuarantee
    {
        private const string ScenePath = "Assets/_BusSim/Scenes/Main.unity";
        private const string Company = "RohanDaCoder";
        private const string Product = "Bus Simulator Indonesia - Windows Port";

        static ProjectGuarantee()
        {
            Ensure();
        }

        [MenuItem("Tools/Bus Simulator/Validate Project")]
        public static void EnsureFromMenu()
        {
            Ensure();
            Debug.Log("[ProjectGuarantee] Manual validation finished.");
        }

        private static void Ensure()
        {
            bool changed = false;

            if (PlayerSettings.companyName != Company)
            {
                PlayerSettings.companyName = Company;
                changed = true;
            }
            if (PlayerSettings.productName != Product)
            {
                PlayerSettings.productName = Product;
                changed = true;
            }
            if (PlayerSettings.GetScriptingBackend(BuildTargetGroup.Standalone) != ScriptingImplementation.Mono2x)
            {
                // Mono matches the default game-ci StandaloneWindows64 docker image.
                // See docs/CI_BUILD.md for switching to IL2CPP (the original game's
                // backend) together with a windows-il2cpp customImage.
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);
                changed = true;
            }

            SceneAsset scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
            if (scene != null &&
                (EditorBuildSettings.scenes.Length != 1 || EditorBuildSettings.scenes[0].path != ScenePath))
            {
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
                changed = true;
            }

            if (changed) Debug.Log("[ProjectGuarantee] Settings ensured (company/product/backend/scene).");
        }
    }
}
