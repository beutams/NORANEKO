using System;
using System.Collections.Generic;
using Noraneko.Expressions;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.BehaviorTrees
{
    public enum BehaviorNodeKind : byte { Sequence, Selector, Condition, Action, Inverter, Assignment }

    [Serializable]
    public sealed class BehaviorTreeNodeConfig
    {
        public int id;
        public BehaviorNodeKind kind;
        public string label;
        public Vector2 position;
        public List<int> children = new();
        public ExpressionConfig condition;
        public string actionId;
        public ExpressionValue[] parameters = Array.Empty<ExpressionValue>();
        public string setterId;
        public string[] setterParameters = Array.Empty<string>();
        public ExpressionConfig assignmentValue;
    }

    [Serializable]
    public sealed class BehaviorTreeDataRow : DataRowBase
    {
        public const string AssetName = "Assets/Settings/BehaviorTrees.txt";

        [SerializeField] private int id;
        public string title;
        public int rootId;
        public List<BehaviorTreeNodeConfig> nodes = new();

        public override int Id => id;

        public BehaviorTreeDataRow() { }

        public BehaviorTreeDataRow(int id, string title)
        {
            if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
            this.id = id;
            this.title = title;
        }

        public override bool ParseDataRow(string dataRowString, object userData)
        {
            if (!TryParse(dataRowString, out var row, out _)) return false;
            id = row.id;
            title = row.title;
            rootId = row.rootId;
            nodes = row.nodes;
            return true;
        }

        public static bool TryParse(string json, out BehaviorTreeDataRow row, out string error)
        {
            row = null;
            try
            {
                var parsed = JsonUtility.FromJson<BehaviorTreeDataRow>(json);
                if (parsed == null || parsed.Id <= 0 || parsed.nodes == null)
                {
                    error = "行为树需要有效的 ID 和节点列表。";
                    return false;
                }

                row = parsed;
                error = null;
                return true;
            }
            catch (ArgumentException exception)
            {
                error = $"行为树 JSON 无法解析。{exception.Message}";
                return false;
            }
        }
    }
}
