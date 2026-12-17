using System;
using System.Threading;
using System.Threading.Tasks;
using Noraneko.Levels;
using Noraneko.Quests;
using Noraneko.Resource;
using Noraneko.Skills;
using Unity.Collections;
using Unity.Entities;
using UnityGameFramework.Runtime;
using Entity = Unity.Entities.Entity;

namespace Noraneko.ECS.Quests
{
    public enum QuestStatus : byte { Available, Active, Completed }
    public enum QuestNodeStatus : byte { Locked, Active, Completed }
    public enum QuestOperation : byte { Accept, Abandon }

    public struct QuestData : IComponentData
    {
        public int QuestId;
        public QuestStatus Status;
        internal BlobAssetReference<QuestDefinition> Definition;
    }

    public struct QuestNodeProgress : IBufferElementData
    {
        public FixedString64Bytes NodeId;
        public int Progress;
        public int TargetCount;
        public QuestNodeStatus Status;
    }

    internal struct QuestOperationRequest : IBufferElementData
    {
        public int QuestId;
        public QuestOperation Operation;
    }

    internal struct QuestRuntimeVersion : IComponentData
    {
        public int Value;
    }

    internal sealed class QuestInitializationRequest : IComponentData
    {
        public QuestDataRow[] Rows;
        public TaskCompletionSource<bool> Completion;
    }

    internal static class QuestRuntimeUtility
    {
        public static async Task InitializeAsync(World world, CancellationToken cancellation)
        {
            var table = await DataTableLoader<QuestDataRow>.LoadAsync(GameEntry.GetComponent<DataTableComponent>(),
                QuestDataRow.AssetName, cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (!world.IsCreated) throw new InvalidOperationException("任务初始化需要有效的 Server World。");
            var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var manager = world.EntityManager;
            var entity = manager.CreateEntity();
            manager.AddComponentObject(entity, new QuestInitializationRequest { Rows = table.GetAllDataRows(), Completion = result });
            using var registration = cancellation.Register(() => result.TrySetCanceled(cancellation));
            await result.Task;
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    public partial class QuestInitializationSystem : SystemBase
    {
        private EntityQuery loading;
        private EntityQuery quests;
        private bool initialized;
        private int registeredNodes;

        protected override void OnCreate()
        {
            loading = GetEntityQuery(ComponentType.ReadOnly<QuestInitializationRequest>());
            quests = GetEntityQuery(ComponentType.ReadOnly<QuestData>());
            RequireForUpdate(loading);
            EntityManager.CreateEntity(typeof(QuestRuntimeVersion), typeof(QuestOperationRequest));
        }

        protected override void OnUpdate()
        {
            using var requests = loading.ToEntityArray(Allocator.Temp);
            foreach (var entity in requests)
            {
                var request = EntityManager.GetComponentObject<QuestInitializationRequest>(entity);
                EntityManager.DestroyEntity(entity);
                if (request.Completion.Task.IsCompleted) continue;
                try
                {
                    if (!initialized)
                    {
                        foreach (var row in request.Rows) RegisterQuest(row);
                        var version = SystemAPI.GetSingletonRW<QuestRuntimeVersion>();
                        version.ValueRW.Value++;
                        initialized = true;
                    }
                    request.Completion.TrySetResult(true);
                }
                catch (Exception exception)
                {
                    ReleaseQuests();
                    registeredNodes = 0;
                    request.Completion.TrySetException(exception);
                }
            }
        }

        private void RegisterQuest(QuestDataRow row)
        {
            var blob = QuestDatabase.Build(row);
            if (!blob.IsCreated)
            {
                UnityEngine.Debug.LogWarning($"任务 {row.Id} 的图为空、含循环或节点 ID 过长，已作为编辑草稿保留。");
                return;
            }

            var quest = Entity.Null;
            try
            {
                var count = blob.Value.Nodes.Length;
                if (count > QuestDatabase.SnapshotNodeLimit - registeredNodes)
                    throw new InvalidOperationException("任务节点数量超出同步容量。");
                quest = EntityManager.CreateEntity(typeof(QuestData), typeof(QuestNodeProgress));
                EntityManager.SetComponentData(quest, new QuestData { QuestId = row.Id, Definition = blob });
                var progress = EntityManager.GetBuffer<QuestNodeProgress>(quest);
                ref var nodes = ref blob.Value.Nodes;
                progress.ResizeUninitialized(nodes.Length);
                for (var i = 0; i < nodes.Length; i++)
                    progress[i] = new QuestNodeProgress { NodeId = nodes[i].NodeId, TargetCount = nodes[i].TargetCount };
                registeredNodes += count;
            }
            catch
            {
                if (quest != Entity.Null) EntityManager.DestroyEntity(quest);
                blob.Dispose();
                throw;
            }
        }

        private void ReleaseQuests()
        {
            EntityManager.CompleteAllTrackedJobs();
            using var entities = quests.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var definition = EntityManager.GetComponentData<QuestData>(entity).Definition;
                if (definition.IsCreated) definition.Dispose();
                EntityManager.DestroyEntity(entity);
            }
        }

        protected override void OnDestroy()
        {
            ReleaseQuests();
            using var requests = loading.ToEntityArray(Allocator.Temp);
            foreach (var entity in requests)
                EntityManager.GetComponentObject<QuestInitializationRequest>(entity).Completion.TrySetCanceled();
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplaySimulationSystemGroup))]
    [UpdateAfter(typeof(SkillSimulationSystem))]
    public partial class QuestSimulationSystem : SystemBase
    {
        private EntityQuery quests;

        protected override void OnCreate()
        {
            quests = GetEntityQuery(ComponentType.ReadWrite<QuestData>(), ComponentType.ReadWrite<QuestNodeProgress>());
            RequireForUpdate<QuestRuntimeVersion>();
            RequireForUpdate<ServerGameplayEventStream>();
            RequireForUpdate<LevelWorldState>();
        }

        protected override void OnUpdate()
        {
            var stream = SystemAPI.GetSingletonEntity<ServerGameplayEventStream>();
            var kills = ServerGameplayEvents.ReadEnemyKills(EntityManager, stream);
            var commands = SystemAPI.GetSingletonBuffer<QuestOperationRequest>();
            if (commands.Length == 0 && kills.Length == 0) return;

            var changed = false;
            var levelInstance = SystemAPI.GetSingleton<LevelWorldState>().InstanceId;
            using var entities = quests.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var quest = EntityManager.GetComponentData<QuestData>(entity);
                var progress = EntityManager.GetBuffer<QuestNodeProgress>(entity);
                var accepted = false;
                // Apply operations in arrival order. A rejected operation leaves existing progress intact.
                foreach (var command in commands)
                {
                    if (command.QuestId != quest.QuestId) continue;
                    if (command.Operation == QuestOperation.Accept && quest.Status == QuestStatus.Available)
                    {
                        quest.Status = QuestStatus.Active;
                        accepted = changed = true;
                    }
                    else if (command.Operation == QuestOperation.Abandon && quest.Status == QuestStatus.Active)
                    {
                        quest.Status = QuestStatus.Available;
                        accepted = false;
                        changed = true;
                        Reset(progress);
                    }
                }

                if (quest.Status == QuestStatus.Active)
                {
                    if (accepted) changed |= Advance(ref quest, progress, stream);
                    foreach (var kill in kills)
                    {
                        if (quest.Status != QuestStatus.Active) break;
                        if (kill.LevelInstanceId != levelInstance || !CountKill(ref quest, progress, kill)) continue;
                        changed = true;
                        Advance(ref quest, progress, stream);
                    }
                }
                EntityManager.SetComponentData(entity, quest);
            }

            commands.Clear();
            if (changed) SystemAPI.GetSingletonRW<QuestRuntimeVersion>().ValueRW.Value++;
        }

        private static void Reset(DynamicBuffer<QuestNodeProgress> progress)
        {
            for (var i = 0; i < progress.Length; i++)
            {
                var item = progress[i];
                item.Progress = 0;
                item.Status = QuestNodeStatus.Locked;
                progress[i] = item;
            }
        }

        private static bool CountKill(ref QuestData quest, DynamicBuffer<QuestNodeProgress> progress, EnemyKilled kill)
        {
            var changed = false;
            ref var definitions = ref quest.Definition.Value.Nodes;
            for (var i = 0; i < progress.Length; i++)
            {
                var current = progress[i];
                ref var definition = ref definitions[i];
                if (current.Status != QuestNodeStatus.Active || current.TargetCount <= 0 ||
                    (definition.PrefabId > 0 && definition.PrefabId != kill.PrefabId) ||
                    (definition.GroupId > 0 && definition.GroupId != kill.GroupId)) continue;

                current.Progress++;
                progress[i] = current;
                changed = true;
            }
            return changed;
        }

        private bool Advance(ref QuestData quest, DynamicBuffer<QuestNodeProgress> progress, Entity stream)
        {
            ref var graph = ref quest.Definition.Value;
            var changed = false;
            var finished = true;
            for (var index = 0; index < graph.EvaluationOrder.Length; index++)
            {
                var i = graph.EvaluationOrder[index];
                var current = progress[i];
                if (current.Status == QuestNodeStatus.Completed) continue;
                ref var definition = ref graph.Nodes[i];
                if (current.Status == QuestNodeStatus.Locked && IsUnlocked(ref graph, ref definition, progress))
                {
                    current.Status = QuestNodeStatus.Active;
                    changed = true;
                }
                if (current.Status == QuestNodeStatus.Active && current.Progress == current.TargetCount)
                {
                    current.Status = QuestNodeStatus.Completed;
                    ServerGameplayEvents.Publish(EntityManager, stream, new QuestNodeCompleted
                    {
                        QuestId = quest.QuestId, NodeId = current.NodeId
                    });
                    changed = true;
                }
                finished &= current.Status == QuestNodeStatus.Completed;
                progress[i] = current;
            }
            if (finished) quest.Status = QuestStatus.Completed;
            return changed;
        }

        private static bool IsUnlocked(ref QuestDefinition graph, ref QuestNodeDefinition node,
            DynamicBuffer<QuestNodeProgress> progress)
        {
            for (var i = 0; i < node.PrerequisiteCount; i++)
                if (progress[graph.Prerequisites[node.FirstPrerequisite + i]].Status != QuestNodeStatus.Completed)
                    return false;
            return true;
        }
    }
}
