using System;
using System.Collections.Generic;
using Noraneko.Expressions;
using Noraneko.ECS;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.StateScripts
{
    // Values 2 and 3 were legacy generic categories. Keep later IDs stable in saved graphs.
    public enum StateScriptNodeKind : byte
    {
        Entry = 0, Condition = 1, Assignment = 4, Listener = 5, AttackEvent = 6,
        SwitchSubgraph = 7, RunSubgraph = 8, EndSubgraph = 9, ExecuteSkill = 10, EventListener = 11
    }
    public enum StateScriptGraphKind : byte { Unit, Subgraph }
    public enum StateScriptSide : byte { Common, Client, Server }

    [Serializable]
    public sealed class StateScriptNodeConfig
    {
        public int id;
        public StateScriptNodeKind kind;
        public string label;
        public Vector2 position;
        public string getterId; // Legacy Listener data; converted to condition when a JSON row is read.
        public string setterId;
        public string[] setterParameters = Array.Empty<string>();
        public ExpressionConfig condition;
        public ExpressionConfig value;
        public string subgraphSlot;
        public ExpressionConfig subgraphIdExpression;
        public int skillId;
        public CombatEventType eventType = CombatEventType.Damage;
        public CombatEventRole eventRole = CombatEventRole.Target;
    }

    [Serializable]
    public sealed class StateScriptEdgeConfig
    {
        public int from;
        public string output;
        public int to;
        public string input;
        public List<Vector2> waypoints;
        public bool hasCustomEndAxes;
        public bool startHorizontal;
        public bool endHorizontal;
    }

    [Serializable]
    public sealed class StateScriptGroupConfig
    {
        public int id;
        public string title;
        public StateScriptSide side;
        public Rect bounds;
    }

    public static class StateScriptGroupLayout
    {
        public static bool Contains(StateScriptGroupConfig group, StateScriptNodeConfig node)
        {
            var portCount = node.kind switch
            {
                StateScriptNodeKind.Listener => 7,
                StateScriptNodeKind.EventListener => 3,
                StateScriptNodeKind.RunSubgraph => 5,
                StateScriptNodeKind.Condition => 2,
                _ => 1
            };
            var center = node.position + new Vector2(115f, (76f + portCount * 24f) * 0.5f);
            return group.bounds.Contains(center);
        }
    }

    [Serializable]
    public sealed class StateScriptDataRow : DataRowBase
    {
        public const string AssetName = "Assets/Settings/StateScripts.txt";
        [SerializeField] private int id;
        public string title;
        public StateScriptGraphKind graphKind;
        public string unitGuid;
        public int unitOrder;
        public ExpressionConfig enabledCondition;
        public List<StateScriptNodeConfig> nodes = new();
        public List<StateScriptEdgeConfig> edges = new();
        public List<StateScriptGroupConfig> groups = new();
        public override int Id => id;

        public static bool IsEnabledConditionEmpty(ExpressionConfig condition) =>
            condition == null || condition.rootId <= 0 &&
            (condition.nodes == null || condition.nodes.Length == 0);

        public StateScriptDataRow() { }
        public StateScriptDataRow(int id, string title)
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
            graphKind = row.graphKind;
            unitGuid = row.unitGuid;
            unitOrder = row.unitOrder;
            enabledCondition = row.enabledCondition;
            nodes = row.nodes;
            edges = row.edges;
            groups = row.groups;
            return true;
        }

        public static bool TryParse(string json, out StateScriptDataRow row, out string error)
        {
            row = null;
            try
            {
                row = JsonUtility.FromJson<StateScriptDataRow>(json);
                if (row != null && row.Id > 0 && row.nodes != null && row.edges != null && row.groups != null &&
                    Enum.IsDefined(typeof(StateScriptGraphKind), row.graphKind))
                {
                    if (row.graphKind == StateScriptGraphKind.Subgraph && !string.IsNullOrEmpty(row.unitGuid))
                    {
                        error = "子图不能归属单位；请在独立子图列表中配置。";
                        row = null;
                        return false;
                    }
                    if (!string.IsNullOrEmpty(row.unitGuid) &&
                        (!Guid.TryParseExact(row.unitGuid, "N", out _) || row.unitOrder < 0))
                    {
                        error = "StateScript 的单位标识或图顺序无效。";
                        row = null;
                        return false;
                    }
                    if (!string.IsNullOrEmpty(row.unitGuid))
                        row.unitGuid = row.unitGuid.ToLowerInvariant();
                    if (IsEnabledConditionEmpty(row.enabledCondition)) row.enabledCondition = null;
                    foreach (var node in row.nodes)
                    {
                        if (node == null) continue;
                        if ((byte)node.kind == 3)
                        {
                            node.kind = StateScriptNodeKind.Listener;
                            if (node.condition == null || node.condition.rootId <= 0)
                                node.condition = ExpressionConfig.CreateConstant(ExpressionValue.FromBool(false));
                        }
                        if (node.kind != StateScriptNodeKind.Listener) continue;
                        if (node.condition is { rootId: > 0, nodes: { Length: > 0 } })
                        {
                            node.getterId = string.Empty;
                            continue;
                        }
                        if (string.IsNullOrWhiteSpace(node.getterId)) continue;
                        node.condition = new ExpressionConfig
                        {
                            rootId = 1,
                            nodes = new[]
                            {
                                new ExpressionNodeConfig
                                {
                                    id = 1, kind = ExpressionNodeKind.Getter,
                                    symbolId = node.getterId, sourceSlot = "self"
                                }
                            }
                        };
                        node.getterId = string.Empty;
                    }
                    error = null;
                    return true;
                }
                error = "StateScript 需要有效的 ID、节点、连线和分组。";
                row = null;
                return false;
            }
            catch (ArgumentException ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
