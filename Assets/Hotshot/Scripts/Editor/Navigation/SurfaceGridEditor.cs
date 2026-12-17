using UnityEditor;
using UnityEngine;
using Hotshot.World;

namespace Hotshot.EditorTools
{
    /// <summary>SurfaceGrid's Inspector: the Bake button, and what the last bake produced.</summary>
    [CustomEditor(typeof(SurfaceGrid))]
    public sealed class SurfaceGridEditor : Editor
    {
        private const string Folder = "Assets/Hotshot/Data/Navigation";

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var grid = (SurfaceGrid)target;

            EditorGUILayout.Space();
            if (grid.Data != null && !string.IsNullOrEmpty(grid.Data.BakeInfo))
                EditorGUILayout.HelpBox($"Last bake: {grid.Data.BakeInfo}", MessageType.Info);
            else
                EditorGUILayout.HelpBox("Not baked yet.", MessageType.Warning);

            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                if (GUILayout.Button("Bake", GUILayout.Height(28))) Bake(grid);
        }

        private static void Bake(SurfaceGrid grid)
        {
            SurfaceGridData data = grid.Data;
            if (data == null)
            {
                if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Hotshot/Data", "Navigation");
                string scene = grid.gameObject.scene.name;
                string path = AssetDatabase.GenerateUniqueAssetPath($"{Folder}/{scene} {grid.name}.asset");
                data = ScriptableObject.CreateInstance<SurfaceGridData>();
                AssetDatabase.CreateAsset(data, path);
                Undo.RecordObject(grid, "Assign surface grid");
                grid.Data = data;
                EditorUtility.SetDirty(grid);
            }

            bool ok;
            string error;
            try
            {
                ok = SurfaceGridBaker.Bake(grid, data,
                    (done, doing) => EditorUtility.DisplayCancelableProgressBar("Baking surface grid", doing, done),
                    out error);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            if (!ok)
            {
                Debug.LogError($"[SurfaceGrid] {grid.name}: bake failed. {error}", grid);
                return;
            }
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssetIfDirty(data);
            Debug.Log($"[SurfaceGrid] {grid.name}: {data.BakeInfo}", grid);
            SceneView.RepaintAll();
        }
    }
}
