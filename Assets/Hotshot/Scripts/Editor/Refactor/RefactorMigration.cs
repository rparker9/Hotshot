using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using Hotshot.Vehicles;

namespace Hotshot.EditorTools
{
    /// <summary>
    /// One-off migrations for the consolidation refactor (claude/refactor-consolidation-plan.md). Each step merges
    /// components; this copies every Inspector value from the old component onto the one it merged into (same field
    /// names unless renamed below), then removes the old component and saves the prefab.
    ///
    /// Safe to run twice: an old component that's already gone is reported and skipped. A field that can't be
    /// copied (missing on the new component, or a different type) is reported, never silently dropped.
    /// Scene overrides on the old components can't follow automatically: they're listed, to re-enter by hand.
    /// </summary>
    public static class RefactorMigration
    {
        private const string VehiclePrefab = "Assets/Hotshot/Prefabs/Vehicle.prefab";
        private const string ScenesFolder = "Assets/Hotshot/Scenes";

        [MenuItem("Hotshot/Refactor/Step 3: Merge Vehicle Components")]
        private static void Step3()
        {
            var log = new StringBuilder("[RefactorMigration] Step 3, " + VehiclePrefab + "\n");

            // Scene overrides first, while the old components still exist to look them up.
            ReportSceneOverrides<VehicleSteering>(log, HandlingRenames);
            ReportSceneOverrides<VehicleEngine>(log, HandlingRenames);
            ReportSceneOverrides<VehicleBrakes>(log, HandlingRenames);
            ReportSceneOverrides<VehicleDrift>(log, HandlingRenames);
            ReportSceneOverrides<VehicleDeformer>(log, null);
            ReportSceneOverrides<VehicleDamageMarks>(log, null);

            GameObject root = PrefabUtility.LoadPrefabContents(VehiclePrefab);
            if (root == null)
            {
                Debug.LogError($"[RefactorMigration] Couldn't open {VehiclePrefab}.");
                return;
            }

            bool ok = true;
            bool saved = false;
            try
            {
                RemoveMissingScripts(root, log);
                if (root.GetComponent<VehicleHandling>() == null) root.AddComponent<VehicleHandling>();
                ok &= Merge<VehicleSteering, VehicleHandling>(root, log, HandlingRenames);
                ok &= Merge<VehicleEngine, VehicleHandling>(root, log, HandlingRenames);
                ok &= Merge<VehicleBrakes, VehicleHandling>(root, log, HandlingRenames);
                ok &= Merge<VehicleDrift, VehicleHandling>(root, log, HandlingRenames);
                ok &= Merge<VehicleDeformer, VehicleDamage>(root, log);
                ok &= Merge<VehicleDamageMarks, VehicleDamage>(root, log);
                PrefabUtility.SaveAsPrefabAsset(root, VehiclePrefab, out saved);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            Finish(log, ok, saved, "the six old script files");
        }

        /// <summary>Fields renamed when the handling modules merged (old name -> new name).</summary>
        private static readonly Dictionary<string, string> HandlingRenames = new()
        {
            ["power"] = "enginePower",
            ["response"] = "brakeResponse",
            ["releaseResponse"] = "brakeReleaseResponse",
            ["minSpeed"] = "driftMinSpeed",
            ["sideThreshold"] = "driftSideThreshold",
            ["endSpeed"] = "driftEndSpeed",
            ["brakeEnds"] = "driftBrakeEnds",
            ["slipAngle"] = "driftSlipAngle",
            ["slideDrag"] = "driftSlideDrag",
        };

        // ============================================================
        // SHARED
        // ============================================================

        private static void Finish(StringBuilder log, bool ok, bool saved, string oldScripts)
        {
            if (!saved)
            {
                log.Append("FAILED: the prefab was NOT saved (see Unity's error above), so nothing changed. Fix that and run again.");
                Debug.LogError(log.ToString());
                return;
            }
            log.Append(ok ? $"Saved. Now delete {oldScripts} (see the step's notes)."
                          : $"Saved, with problems above: check those fields by hand before deleting {oldScripts}.");
            if (ok) Debug.Log(log.ToString());
            else Debug.LogWarning(log.ToString());
        }

        /// <summary>
        /// Unity won't save a prefab with a Missing Script (a component whose script file is gone). Their data can't
        /// be read anyway, so remove them, and say where each one was.
        /// </summary>
        private static void RemoveMissingScripts(GameObject root, StringBuilder log)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                int removed = GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
                if (removed > 0)
                    log.AppendLine($"  Removed {removed} Missing Script component(s) from '{PathOf(t, root.transform)}'.");
            }
        }

        private static string PathOf(Transform t, Transform root)
        {
            string path = t.name;
            while (t != root && t.parent != null) { t = t.parent; path = t.name + "/" + path; }
            return path;
        }

        /// <summary>
        /// Scenes can override a prefab component's values. Those overrides point at the old component, so they're
        /// lost when it goes. Find them in the scene files and list them, under their new names.
        /// </summary>
        private static void ReportSceneOverrides<TOld>(StringBuilder log, Dictionary<string, string> renames) where TOld : Component
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(VehiclePrefab);
            var old = prefab != null ? prefab.GetComponent<TOld>() : null;
            if (old == null || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(old, out string guid, out long id)) return;

            var target = new Regex(@"target: \{fileID: " + id + @", guid: " + guid + @"[^}]*\}\s*\n\s*propertyPath: (\S+)\s*\n\s*value: ([^\n]*)\n\s*objectReference: ([^\n]*)");
            foreach (string scene in AssetDatabase.FindAssets("t:Scene", new[] { ScenesFolder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(scene);
                foreach (Match m in target.Matches(File.ReadAllText(path)))
                {
                    string field = m.Groups[1].Value;
                    string top = field.Split('.')[0];
                    if (renames != null && renames.TryGetValue(top, out string renamed)) field = renamed + field.Substring(top.Length);
                    string value = m.Groups[2].Value.Trim();
                    if (value.Length == 0) value = m.Groups[3].Value.Trim();
                    log.AppendLine($"  SCENE OVERRIDE to re-enter by hand: {Path.GetFileName(path)}, Vehicle, " +
                                   $"{typeof(TOld).Name}.{m.Groups[1].Value} -> now '{field}' = {value}");
                }
            }
        }

        /// <summary>One field's value; arrays element by element (boxedValue doesn't take arrays).</summary>
        private static void CopyValue(SerializedProperty from, SerializedProperty to)
        {
            if (from.isArray && from.propertyType != SerializedPropertyType.String)
            {
                to.arraySize = from.arraySize;
                for (int i = 0; i < from.arraySize; i++)
                    CopyValue(from.GetArrayElementAtIndex(i), to.GetArrayElementAtIndex(i));
                return;
            }
            to.boxedValue = from.boxedValue;
        }

        /// <summary>Copy every saved field of TOld (on the prefab root) onto TNew, then remove TOld.</summary>
        private static bool Merge<TOld, TNew>(GameObject root, StringBuilder log, Dictionary<string, string> renames = null)
            where TOld : Component where TNew : Component
        {
            string pair = $"{typeof(TOld).Name} -> {typeof(TNew).Name}";
            var old = root.GetComponent<TOld>();
            if (old == null)
            {
                log.AppendLine($"  {pair}: no {typeof(TOld).Name} on the prefab (already merged?), skipped.");
                return true;
            }
            var target = root.GetComponent<TNew>();
            if (target == null)
            {
                log.AppendLine($"  {pair}: ERROR, no {typeof(TNew).Name} on the prefab root. Nothing copied, old kept.");
                return false;
            }

            var from = new SerializedObject(old);
            var to = new SerializedObject(target);
            bool ok = true;
            int copied = 0;

            SerializedProperty prop = from.GetIterator();
            bool enterChildren = true;
            while (prop.NextVisible(enterChildren))
            {
                enterChildren = false;   // top-level fields only; each copies whole (structs, curves, arrays)
                if (prop.name == "m_Script") continue;

                string name = renames != null && renames.TryGetValue(prop.name, out string renamed) ? renamed : prop.name;
                SerializedProperty dst = to.FindProperty(name);
                if (dst == null)
                {
                    log.AppendLine($"  {pair}: ERROR, {typeof(TNew).Name} has no field '{name}'. Value not copied.");
                    ok = false;
                    continue;
                }
                if (dst.propertyType != prop.propertyType || dst.type != prop.type)
                {
                    log.AppendLine($"  {pair}: ERROR, '{name}' is {prop.type} on the old component but {dst.type} on the new one.");
                    ok = false;
                    continue;
                }

                CopyValue(prop, dst);
                copied++;
            }

            to.ApplyModifiedPropertiesWithoutUndo();
            if (ok) Object.DestroyImmediate(old, true);
            log.AppendLine(ok ? $"  {pair}: copied {copied} fields, removed {typeof(TOld).Name}."
                              : $"  {pair}: copied {copied} fields; {typeof(TOld).Name} KEPT because of the errors above.");
            return ok;
        }
    }
}
