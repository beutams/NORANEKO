using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Noraneko.ECS.Prefabs;
using Noraneko.ECS.UnitQuery;
using Noraneko.Utilities.Editor;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Noraneko.Prefabs.Editor
{
    public sealed class EntityPrefabCollector : AssetPostprocessor
    {
        private const string Root = "Assets/Prefab";
        private const string RefreshMenu = "Maintenance/Refresh Entity Prefab IDs";
        private static EntityPrefabIdMap map;
        private static readonly List<int> UnitIds = new();
        private static readonly List<string> UnitLabels = new();

        [InitializeOnLoadMethod]
        private static void Schedule()
        {
            if (AssetDatabase.IsAssetImportWorkerProcess() || BuildPipeline.isBuildingPlayer) return;
            EditorApplication.delayCall -= Refresh;
            EditorApplication.delayCall += Refresh;
        }

        private static bool IsRelevant(string path) =>
            path == EntityPrefabIdMap.AssetName || path == Root ||
            path.StartsWith(Root + "/", StringComparison.OrdinalIgnoreCase);

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted,
            string[] moved, string[] movedFrom)
        {
            if (imported.Any(IsRelevant) || deleted.Any(IsRelevant) ||
                moved.Any(IsRelevant) || movedFrom.Any(IsRelevant))
                Schedule();
        }

        [MenuItem(RefreshMenu)]
        public static void Refresh()
        {
            try
            {
                Collect(true);
            }
            catch (Exception error)
            {
                map = null;
                UnitIds.Clear();
                UnitLabels.Clear();
                Debug.LogError($"实体预制编号更新失败。{error.Message}");
            }
        }

        internal static void ValidateForBuild() => Collect(false);

        private static void Collect(bool allowWrite)
        {
            var path = EntityPrefabIdMap.AssetName;
            var next = EntityPrefabIdMap.Parse(File.ReadAllText(path));
            var matches = PrefabComponentQuery.Find<EntityPrefabAuthoring>(Root);
            if (next.Reconcile(matches.Select(match => match.Guid)))
            {
                if (!allowWrite)
                    throw new BuildFailedException($"实体预制编号未更新，请执行 {RefreshMenu} 并保存编号表。");

                // Preserve the last complete ledger, including retired ids, on failed writes.
                var temporary = Path.Combine("Temp", $"EntityPrefabIds-{Guid.NewGuid():N}.tmp");
                try
                {
                    File.WriteAllText(temporary, JsonUtility.ToJson(next, true) + "\n");
                    File.Replace(temporary, path, null);
                }
                finally
                {
                    if (File.Exists(temporary)) File.Delete(temporary);
                }
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            }

            map = next;
            UnitIds.Clear();
            UnitLabels.Clear();
            foreach (var match in matches)
            {
                if (!match.Prefab.TryGetComponent<UnitIdentityAuthoring>(out _)) continue;
                var id = map.FindId(match.Guid);
                UnitIds.Add(id);
                UnitLabels.Add($"#{id}  {match.Prefab.name}");
            }
        }

        public static int FindId(string guid) => map?.FindId(guid) ?? 0;

        internal static IReadOnlyList<int> RegisteredUnits => UnitIds;

        internal static GameObject FindPrefab(int id)
        {
            var entry = id > 0 ? map?.entries.Find(item => item.id == id && item.active) : null;
            return entry == null ? null : AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(entry.guid));
        }

        public static int DrawUnitPopup(string label, int current, bool allowAny)
        {
            var labels = new List<string>(UnitIds.Count + 2) { allowAny ? "任意敌人" : "未选择" };
            labels.AddRange(UnitLabels);
            var selected = current == 0 ? 0 : UnitIds.IndexOf(current) + 1;
            if (current != 0 && selected == 0)
            {
                selected = labels.Count;
                labels.Add($"#{current}  未登记或缺少单位身份");
            }
            var choice = EditorGUILayout.Popup(label, selected, labels.ToArray());
            if (choice == 0) return 0;
            return choice > 0 && choice <= UnitIds.Count ? UnitIds[choice - 1] : current;
        }
    }

    [CustomEditor(typeof(EntityPrefabAuthoring))]
    public sealed class EntityPrefabInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            var root = ((EntityPrefabAuthoring)target).gameObject;
            var stage = PrefabStageUtility.GetPrefabStage(root);
            var guid = stage != null && stage.prefabContentsRoot == root
                ? AssetDatabase.AssetPathToGUID(stage.assetPath)
                : EntityPrefabAuthoring.GetPrefabGuid(root);
            var id = EntityPrefabCollector.FindId(guid);
            EditorGUILayout.LabelField("PrefabId", id > 0 ? id.ToString() : "未登记");
        }
    }
}
