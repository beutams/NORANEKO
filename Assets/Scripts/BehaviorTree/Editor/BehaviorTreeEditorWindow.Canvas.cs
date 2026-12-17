using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Noraneko.BehaviorTrees.Editor
{
    public sealed partial class BehaviorTreeEditorWindow
    {
        protected override IReadOnlyList<BehaviorTreeNodeConfig> GraphNodes => Tree?.nodes;
        protected override BehaviorTreeNodeConfig SelectedNode
        {
            get => FindNode(nodeId);
            set => nodeId = value?.id ?? 0;
        }

        protected override Vector2 NodePosition(BehaviorTreeNodeConfig node) => node.position;
        protected override void MoveNode(BehaviorTreeNodeConfig node, Vector2 delta) => node.position += delta;

        protected override (string Title, string Subtitle) NodeLabels(BehaviorTreeNodeConfig node)
        {
            var kind = Kinds[(int)node.kind];
            return (node.label ?? kind, node.id == Tree.rootId ? $"{kind} · 根节点" : kind);
        }

        protected override bool HasPort(BehaviorTreeNodeConfig node, bool output) =>
            output ? CanHaveChildren(node) : node.id != Tree.rootId;

        protected override void BuildNodeMenu(GenericMenu menu, Vector2 position)
        {
            var tree = Tree;
            for (var index = 0; index < Kinds.Length; index++)
            {
                var kind = (BehaviorNodeKind)index;
                menu.AddItem(new GUIContent($"添加节点/{Kinds[index]}"), false, () =>
                {
                    if (Tree == tree) AddNode(kind, position);
                });
            }
        }

        protected override bool TryConnect(BehaviorTreeNodeConfig source, BehaviorTreeNodeConfig target,
            out (int From, int To) edge)
        {
            edge = (source.id, target.id);
            if (Connect(source, target)) return true;
            status = "无法连接。请检查父节点、循环引用和反转节点的子节点数量。";
            return false;
        }

        protected override IEnumerable<GraphConnection<(int From, int To)>> Connections()
        {
            foreach (var node in Tree.nodes)
            {
                foreach (var id in node.children)
                {
                    var child = FindNode(id);
                    if (child != null) yield return CreateNodeConnection((node.id, id), Card(node), Card(child));
                }
            }
        }
    }
}
