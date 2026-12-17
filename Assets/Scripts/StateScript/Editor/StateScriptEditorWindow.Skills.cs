using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Noraneko.Skills;
using Noraneko.BehaviorTrees.Editor;
using Noraneko.Expressions;
using UnityEditor;
using UnityEngine;

namespace Noraneko.StateScripts.Editor
{
    public sealed partial class StateScriptEditorWindow
    {
        private const string NextSkillIdComment = "# SkillNextId: ";
        [SerializeField] private List<Skill> skills = new();
        [SerializeField] private List<string> skillComments = new();
        [SerializeField] private string skillSourceText;
        [SerializeField] private bool skillSourceExists;
        [SerializeField] private int nextSkillId = 1;
        [SerializeField] private bool skillDirty;
        private int expandedSkillGraphId;
        private int expandedSkillNodeId;

        private void LoadSkills()
        {
            var text = File.Exists(Skill.AssetName) ? File.ReadAllText(Skill.AssetName, Encoding.UTF8) : null;
            var loadedSkills = new List<Skill>();
            var notes = new List<string>();
            var highWater = 1;
            using var reader = new StringReader(text ?? string.Empty);
            while (reader.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                if (line.StartsWith("#", StringComparison.Ordinal))
                {
                    if (line.StartsWith(NextSkillIdComment, StringComparison.Ordinal) &&
                        int.TryParse(line.Substring(NextSkillIdComment.Length), out var parsed) && parsed > 0)
                        highWater = Math.Max(highWater, parsed);
                    else notes.Add(line);
                    continue;
                }
                var skill = new Skill();
                if (!skill.ParseDataRow(line, null)) throw new InvalidDataException("技能配置无法解析。");
                if (loadedSkills.Any(item => item.Id == skill.Id))
                    throw new InvalidDataException($"技能 ID {skill.Id} 重复。");
                loadedSkills.Add(skill);
            }
            skills = loadedSkills;
            skillComments = notes;
            skillSourceText = text;
            skillSourceExists = text != null;
            nextSkillId = Math.Max(highWater, skills.Count == 0 ? 1 : checked(skills.Max(item => item.Id) + 1));
            skillDirty = false;
        }

        private string SerializeSkills() => string.Join("\n", skillComments.Append(NextSkillIdComment + nextSkillId)
            .Concat(skills.OrderBy(item => item.Id).Select(item => item.ToJson()))) + "\n";

        private void ValidateSkills()
        {
            foreach (var skill in skills)
            {
                if (skill.stateScriptGraphId < 0 || skill.stateScriptGraphId > 0 &&
                    !graphs.Any(graph => graph.Id == skill.stateScriptGraphId &&
                                         graph.graphKind == StateScriptGraphKind.Subgraph))
                    throw new InvalidDataException($"技能 {skill.Id} 关联的独立子图无效。");
            }
            foreach (var graph in graphs)
                foreach (var node in graph.nodes.Where(item => item.kind == StateScriptNodeKind.ExecuteSkill))
                    if (!skills.Any(skill => skill.Id == node.skillId))
                        throw new InvalidDataException($"图 {graph.Id} 的执行技能节点 #{node.id} 引用了不存在的技能。");
            using var database = SkillDatabase.Build(skills);
        }

        private void MarkSkillsDirty()
        {
            skillDirty = true;
            MarkDirty();
        }

        private void DrawSkillActions(StateScriptNodeConfig node)
        {
            var options = skills.OrderBy(item => item.Id).ToArray();
            var selected = Array.FindIndex(options, item => item.Id == node.skillId);
            var labels = new[] { "选择技能" }.Concat(options.Select(item => $"#{item.Id} · {item.actions?.Count ?? 0} Actions"))
                .ToArray();
            var next = EditorGUILayout.Popup("技能", selected + 1, labels) - 1;
            if (next != selected) node.skillId = next >= 0 ? options[next].Id : 0;
            if (GUILayout.Button("新建技能并关联此节点"))
            {
                Undo.RecordObject(this, "Create Skill");
                var skill = new Skill
                {
                    skillId = nextSkillId++,
                    stateScriptGraphId = Graph.graphKind == StateScriptGraphKind.Subgraph ? Graph.Id : 0,
                    actions = new List<SkillAction>()
                };
                skills.Add(skill);
                node.skillId = skill.Id;
                MarkSkillsDirty();
            }
            var current = skills.Find(item => item.Id == node.skillId);
            if (current == null) return;
            var expanded = expandedSkillGraphId == Graph.Id && expandedSkillNodeId == node.id;
            var nextExpanded = EditorGUILayout.Foldout(expanded, $"Skill #{current.Id} · SkillAction 配置", true);
            if (nextExpanded != expanded)
            {
                expandedSkillGraphId = nextExpanded ? Graph.Id : 0;
                expandedSkillNodeId = nextExpanded ? node.id : 0;
            }
            if (!nextExpanded) return;

            EditorGUI.indentLevel++;
            EditorGUI.BeginChangeCheck();
            current.stateScriptGraphId = EditorGUILayout.IntField("关联子图 ID", current.stateScriptGraphId);
            if (Graph.graphKind == StateScriptGraphKind.Subgraph &&
                current.stateScriptGraphId != Graph.Id && GUILayout.Button("关联当前子图"))
                current.stateScriptGraphId = Graph.Id;
            current.entryActionId = EditorGUILayout.IntField("入口 Action ID", current.entryActionId);
            if (EditorGUI.EndChangeCheck()) MarkSkillsDirty();
            if (current.actions == null) current.actions = new List<SkillAction>();
            for (var i = 0; i < current.actions.Count; i++)
            {
                var action = current.actions[i];
                if (action == null) continue;
                EditorGUILayout.LabelField($"#{action.actionId} {action.ActionType}", EditorStyles.boldLabel);
                EditorGUI.indentLevel++;
                EditorGUI.BeginChangeCheck();
                action.actionId = EditorGUILayout.IntField("Action ID", action.actionId);
                DrawActionFields(action);
                if (EditorGUI.EndChangeCheck()) MarkSkillsDirty();
                if (GUILayout.Button("删除此 Action"))
                {
                    Undo.RecordObject(this, "Delete Skill Action");
                    current.actions.RemoveAt(i);
                    MarkSkillsDirty();
                    EditorGUI.indentLevel--;
                    break;
                }
                EditorGUI.indentLevel--;
            }
            if (GUILayout.Button("新增 SkillAction")) ShowAddActionMenu(current);
            EditorGUI.indentLevel--;
        }

        private static void DrawActionFields(SkillAction action)
        {
            if (action is DamageSkillAction damage)
            {
                damage.targetSource = (DamageTargetSource)EditorGUILayout.EnumPopup("目标来源", damage.targetSource);
                damage.canTriggerEvent = EditorGUILayout.Toggle("触发战斗事件", damage.canTriggerEvent);
                if (CombatExpressions.Empty(damage.amountExpression))
                {
                    damage.amountExpression = null;
                    damage.amount = EditorGUILayout.FloatField("伤害", damage.amount);
                }
                if (BehaviorTreeExpressionField.Draw(ref damage.amountExpression, null,
                        ExpressionValueKind.Float, "伤害表达式", CombatExpressions.Registry, CombatExpressions.Schema))
                    GUI.changed = true;
                return;
            }
            foreach (var field in action.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance |
                                                             BindingFlags.DeclaredOnly))
            {
                var label = ObjectNames.NicifyVariableName(field.Name);
                if (field.FieldType == typeof(int))
                {
                    var value = (int)field.GetValue(action);
                    field.SetValue(action, field.Name == "targetFilter"
                        ? EditorGUILayout.Popup(label, value, Enum.GetNames(typeof(SkillTargetFilter)))
                        : EditorGUILayout.IntField(label, value));
                }
                else if (field.FieldType == typeof(float))
                    field.SetValue(action, EditorGUILayout.FloatField(label, (float)field.GetValue(action)));
                else if (field.FieldType == typeof(bool))
                    field.SetValue(action, EditorGUILayout.Toggle(label, (bool)field.GetValue(action)));
                else if (field.FieldType == typeof(string))
                    field.SetValue(action, EditorGUILayout.TextField(label, (string)field.GetValue(action) ?? string.Empty));
                else if (field.FieldType.IsEnum)
                    field.SetValue(action, EditorGUILayout.EnumPopup(label, (Enum)field.GetValue(action)));
            }
        }

        private void ShowAddActionMenu(Skill skill)
        {
            var menu = new GenericMenu();
            foreach (var type in TypeCache.GetTypesDerivedFrom<SkillAction>()
                         .Where(type => !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null)
                         .OrderBy(type => type.Name, StringComparer.Ordinal))
            {
                var actionType = type;
                menu.AddItem(new GUIContent(type.Name), false, () =>
                {
                    Undo.RecordObject(this, "Add Skill Action");
                    var action = (SkillAction)Activator.CreateInstance(actionType);
                    action.actionId = skill.actions.Count == 0 ? 1 : checked(skill.actions.Max(item => item.actionId) + 1);
                    skill.actions.Add(action);
                    if (skill.entryActionId <= 0) skill.entryActionId = action.actionId;
                    MarkSkillsDirty();
                });
            }
            menu.ShowAsContext();
        }
    }
}
