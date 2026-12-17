using System;
using System.Threading;
using System.Threading.Tasks;
using Noraneko.BehaviorTrees;
using Noraneko.ECS.ComponentAccess;
using Noraneko.ECS.Variables;
using Noraneko.Expressions;
using Noraneko.Resource;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using DataTableComponent = UnityGameFramework.Runtime.DataTableComponent;
using GameEntry = UnityGameFramework.Runtime.GameEntry;

namespace Noraneko.ECS.BehaviorTrees
{
    internal struct BehaviorTreeWorldData : IComponentData
    {
        public NativeBehaviorTreeCatalog Catalog;
    }

    internal struct BehaviorTreeEvaluationContext : IBehaviorTreeAssignmentContext
    {
        public NativeComponentReadWriteContext Components;
        [ReadOnly] public DynamicBuffer<BehaviorTreeExpressionValue> ExtraValues;

        public bool TryRead(in GetterBinding binding, out ExpressionValue value)
        {
            if (Components.TryRead(in binding, out value)) return true;
            if (binding.Parameters.TextCount > 0 || binding.Parameters.Scalars.Length > 0) return false;
            for (var i = 0; i < ExtraValues.Length; i++)
            {
                var entry = ExtraValues[i];
                if (entry.SourceSlot != binding.SourceSlot ||
                    !entry.GetterId.Equals(binding.GetterId)) continue;
                value = entry.Value;
                return true;
            }
            value = default;
            return false;
        }

        public bool TrySet(in SetterBinding setter, ExpressionValue value) =>
            Components.TrySet(setter.Id, value, in setter.Parameters);
    }

    internal static class BehaviorTreeRuntimeSetup
    {
        public static async Task InitializeAsync(World world, CancellationToken cancellation)
        {
            var table = await DataTableLoader<BehaviorTreeDataRow>.LoadAsync(GameEntry.GetComponent<DataTableComponent>(),
                BehaviorTreeDataRow.AssetName, cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (!world.IsCreated) throw new InvalidOperationException("行为树初始化需要有效的 Server World。");

            var manager = world.EntityManager;
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<BehaviorTreeWorldData>());
            if (!query.IsEmptyIgnoreFilter) return;

            using var compiled = new BehaviorTreeCatalog(table.GetAllDataRows());
            var catalog = compiled.BuildNative(Allocator.Persistent);
            Entity holder = Entity.Null;
            try
            {
                holder = manager.CreateEntity();
                manager.SetName(holder, "Behavior Tree Catalog");
                manager.AddComponentData(holder, new BehaviorTreeWorldData { Catalog = catalog });
            }
            catch
            {
                if (holder != Entity.Null && manager.Exists(holder)) manager.DestroyEntity(holder);
                catalog.Dispose();
                throw;
            }
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplaySimulationSystemGroup))]
    public partial struct BehaviorTreeSystem : ISystem
    {
        private EntityQuery worldData;

        public void OnCreate(ref SystemState state)
        {
            worldData = state.GetEntityQuery(ComponentType.ReadOnly<BehaviorTreeWorldData>());
            state.RequireForUpdate(worldData);
            state.RequireForUpdate<GetSetRegistrySingleton>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var catalog = worldData.GetSingleton<BehaviorTreeWorldData>().Catalog;
            var registry = SystemAPI.GetSingleton<GetSetRegistrySingleton>();
            var selfSlot = BehaviorTreeBindings.Schema.TryGetSlotIndex(
                BehaviorTreeBindings.SelfSourceSlotId, out var slot) ? slot : -1;
            var variableCommands = SystemAPI.GetSingleton<SharedVariableCommandBufferSystem.Singleton>()
                .CreateCommandBuffer(state.WorldUnmanaged).AsParallelWriter();
            var componentContext = NativeComponentReadWriteContext.Create(ref state, in registry, selfSlot, variableCommands);

            var commands = SystemAPI.GetSingleton<EndSimulationEntityCommandBufferSystem.Singleton>()
                .CreateCommandBuffer(state.WorldUnmanaged).AsParallelWriter();
            var cleanup = new CleanupJob { Catalog = catalog, Commands = commands };
            state.Dependency = cleanup.Schedule(state.Dependency);

            var disabled = new DisabledJob { Catalog = catalog };
            state.Dependency = disabled.Schedule(state.Dependency);

            var tick = new TickJob
            {
                Catalog = catalog,
                Components = componentContext,
                DeadBinding = new GetterBinding(new FixedString128Bytes("health.isDead"),
                    0, selfSlot, ExpressionValueKind.Bool),
                DeltaTime = SystemAPI.Time.DeltaTime
            };
            state.Dependency = tick.Schedule(state.Dependency);
        }

        public void OnDestroy(ref SystemState state)
        {
            state.Dependency.Complete();
            if (worldData.IsEmptyIgnoreFilter) return;
            var catalog = worldData.GetSingleton<BehaviorTreeWorldData>().Catalog;
            catalog.Dispose();
        }

        [BurstCompile]
        [WithNone(typeof(BehaviorTreeAgent))]
        [WithOptions(EntityQueryOptions.IncludeDisabledEntities)]
        private partial struct CleanupJob : IJobEntity
        {
            [ReadOnly] public NativeBehaviorTreeCatalog Catalog;
            public EntityCommandBuffer.ParallelWriter Commands;

            private void Execute(Entity entity, [EntityIndexInQuery] int sortKey,
                in RunningBehaviorTree running, ref DynamicBuffer<BehaviorTreePathFrame> path)
            {
                if (Catalog.TryGet(running.TreeId, out var tree))
                    BehaviorTreeRunner.Abort(in tree, in Catalog, path, entity);
                else path.Clear();
                Commands.RemoveComponent<BehaviorTreePathFrame>(sortKey, entity);
                Commands.RemoveComponent<RunningBehaviorTree>(sortKey, entity);
            }
        }

        [BurstCompile]
        [WithAll(typeof(Disabled))]
        [WithOptions(EntityQueryOptions.IncludeDisabledEntities)]
        private partial struct DisabledJob : IJobEntity
        {
            [ReadOnly] public NativeBehaviorTreeCatalog Catalog;

            private void Execute(Entity entity, ref BehaviorTreeAgent agent, ref RunningBehaviorTree running,
                ref DynamicBuffer<BehaviorTreePathFrame> path)
            {
                if (Catalog.TryGet(running.TreeId, out var tree))
                    BehaviorTreeRunner.Abort(in tree, in Catalog, path, entity);
                else path.Clear();
                running.TreeId = -1;
                agent.Status = BehaviorTreeStatus.Idle;
            }
        }

        [BurstCompile]
        private partial struct TickJob : IJobEntity
        {
            [ReadOnly] public NativeBehaviorTreeCatalog Catalog;
            public NativeComponentReadWriteContext Components;
            public GetterBinding DeadBinding;
            public float DeltaTime;

            private void Execute(Entity entity, ref BehaviorTreeAgent agent, ref RunningBehaviorTree running,
                ref DynamicBuffer<BehaviorTreePathFrame> path, in DynamicBuffer<BehaviorTreeExpressionValue> extraValues)
            {
                var componentContext = Components;
                componentContext.Entity = entity;
                if (componentContext.TryRead(in DeadBinding, out var deathValue) && deathValue.Bool)
                {
                    if (Catalog.TryGet(running.TreeId, out var deadTree))
                        BehaviorTreeRunner.Abort(in deadTree, in Catalog, path, entity);
                    else path.Clear();
                    running.TreeId = -1;
                    agent.Status = BehaviorTreeStatus.Idle;
                    return;
                }

                if (running.TreeId != agent.TreeId || !agent.Active)
                {
                    if (Catalog.TryGet(running.TreeId, out var previous))
                        BehaviorTreeRunner.Abort(in previous, in Catalog, path, entity);
                    else path.Clear();
                    running.TreeId = -1;
                    agent.Status = BehaviorTreeStatus.Idle;
                }
                if (!agent.Active) return;

                if (!Catalog.TryGet(agent.TreeId, out var tree))
                {
                    agent.Status = BehaviorTreeStatus.Failure;
                    return;
                }

                running.TreeId = agent.TreeId;
                var expressions = new BehaviorTreeEvaluationContext
                {
                    Components = componentContext,
                    ExtraValues = extraValues
                };
                agent.Status = BehaviorTreeRunner.Tick(in tree, in Catalog, path,
                    entity, DeltaTime, ref expressions);
            }
        }
    }
}
