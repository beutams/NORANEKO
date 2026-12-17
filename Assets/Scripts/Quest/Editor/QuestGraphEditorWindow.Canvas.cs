using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Noraneko.Quests.Editor
{
    public sealed partial class QuestGraphEditorWindow
    {
        protected override IReadOnlyList<QuestNodeConfig> GraphNodes => CurrentQuest?.Nodes;
        protected override QuestNodeConfig SelectedNode
        {
            get => CurrentQuest?.FindNode(selectedNodeId);
            set => selectedNodeId = value?.id;
        }

        protected override Vector2 NodePosition(QuestNodeConfig node) => node.position;
        protected override void MoveNode(QuestNodeConfig node, Vector2 delta) => node.position += delta;

        protected override (string Title, string Subtitle) NodeLabels(QuestNodeConfig node)
        {
            var title = NodeLabel(node);
            return (title, title == "基础节点" ? string.Empty : "基础节点");
        }

        protected override bool HasPort(QuestNodeConfig node, bool output) =>
            output ? node.HasOutputPort(QuestNodeConfig.BasicOutputPort) : node.HasInputPort(QuestNodeConfig.BasicInputPort);

        protected override void HandleGraphCanvasInput(Rect bounds)
        {
            if (CurrentQuest != null && HandlePaletteDrop(bounds, id => id == QuestNodeConfig.BasicType,
                    (_, position) => AddNode(position))) return;
            base.HandleGraphCanvasInput(bounds);
        }

        protected override void DrawGraphCanvas(Rect bounds)
        {
            if (GraphNodes is { Count: 0 })
                GUI.Label(bounds, "右键添加节点，或从任务列表上方拖入节点类型", EditorStyles.centeredGreyMiniLabel);
            else base.DrawGraphCanvas(bounds);
        }

        protected override void BuildNodeMenu(GenericMenu menu, Vector2 position)
        {
            var quest = CurrentQuest;
            menu.AddItem(new GUIContent("添加节点/基础节点"), false, () =>
            {
                if (CurrentQuest == quest) AddNode(position);
            });
        }

        private void AddNode(Vector2 position)
        {
            SelectNode(CurrentQuest.AddBasicNode(position));
            MarkDirty();
        }

        protected override bool TryConnect(QuestNodeConfig source, QuestNodeConfig target, out int edge)
        {
            var quest = CurrentQuest;
            edge = quest.Edges.Count;
            if (quest.TryAddEdge(new QuestGraphEdge
                {
                    fromNodeId = source.id,
                    fromPortId = QuestNodeConfig.BasicOutputPort,
                    toNodeId = target.id,
                    toPortId = QuestNodeConfig.BasicInputPort
                })) return true;

            status = "这两个端口已连接或不支持该连线。";
            return false;
        }

        protected override void DeleteSelection()
        {
            var quest = CurrentQuest;
            if (SelectedEdge is int index) quest.RemoveEdgeAt(index);
            else if (!quest.RemoveNode(selectedNodeId)) return;
            SelectNode(null);
            MarkDirty();
        }

        protected override IEnumerable<GraphConnection<int>> Connections()
        {
            var quest = CurrentQuest;
            for (var i = 0; i < quest.Edges.Count; i++)
            {
                var edge = quest.Edges[i];
                var source = quest.FindNode(edge.fromNodeId);
                var target = quest.FindNode(edge.toNodeId);
                if (source != null && target != null)
                    yield return CreateNodeConnection(i, Card(source), Card(target));
            }
        }
    }
}
