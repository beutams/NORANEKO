using Noraneko.Buffs;
using Noraneko.ECS.Attributes;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.ECS.Buffs
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplaySimulationSystemGroup))]
    [UpdateAfter(typeof(BuffEventReceiveSystem))]
    [RequireMatchingQueriesForUpdate]
    public partial struct BuffMaintenanceSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<BuffStaticData>();
            state.RequireForUpdate<BuffClock>();
            state.RequireForUpdate<ServerGameplaySignalStream>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var clockEntity = SystemAPI.GetSingletonEntity<BuffClock>();
            var clock = state.EntityManager.GetComponentData<BuffClock>(clockEntity);
            clock.Tick++;
            state.EntityManager.SetComponentData(clockEntity, clock);
            var playback = state.World.GetExistingSystemManaged<CombatEventPlaybackSystem>();
            state.Dependency = new Maintain
            {
                Database = SystemAPI.GetSingleton<BuffStaticData>().Database,
                Tick = clock.Tick,
                Health = state.GetComponentLookup<UnitHealthDefense>(true),
                Stream = SystemAPI.GetSingletonEntity<ServerGameplaySignalStream>(),
                Outgoing = playback.CreateCommandBuffer().AsParallelWriter()
            }.ScheduleParallel(state.Dependency);
            playback.AddJobHandleForProducer(state.Dependency);
        }

        [BurstCompile]
        private partial struct Maintain : IJobEntity
        {
            [ReadOnly] public BlobAssetReference<BuffDatabaseBlob> Database;
            public uint Tick;
            [ReadOnly] public ComponentLookup<UnitHealthDefense> Health;
            public Entity Stream;
            public EntityCommandBuffer.ParallelWriter Outgoing;

            private void Execute(Entity entity, [EntityIndexInQuery] int sortKey, DynamicBuffer<BuffInstance> instances,
                DynamicBuffer<BuffStackExpiry> stacks, DynamicBuffer<BuffIntervalState> intervals,
                DynamicBuffer<BuffAttributeContribution> contributions, DynamicBuffer<UnitEventListener> listeners,
                DynamicBuffer<BuffTriggerState> triggers, DynamicBuffer<BuffTriggerRequest> pending)
            {
                if (Health.TryGetComponent(entity, out var health) && health.IsDead != 0)
                {
                    listeners.Clear();
                    pending.Clear();
                    return;
                }
                ref var database = ref Database.Value;
                for (var i = instances.Length - 1; i >= 0; i--)
                {
                    var instance = instances[i];
                    var count = instance.StackCount;
                    for (var j = stacks.Length - 1; j >= 0; j--)
                    {
                        var layer = stacks[j];
                        if (layer.InstanceId != instance.InstanceId || (int)(Tick - layer.ExpiryTick) < 0) continue;
                        stacks.RemoveAt(j);
                        count--;
                        if (!layer.CanTriggerEvent) continue;

                        // Collapse only simultaneous expiry of layers from the same event chain.
                        var removed = 1;
                        for (var k = j - 1; k >= 0; k--)
                        {
                            var other = stacks[k];
                            if (other.InstanceId != layer.InstanceId || !other.CanTriggerEvent ||
                                (int)(Tick - other.ExpiryTick) < 0 || other.ChainId != layer.ChainId ||
                                other.Depth != layer.Depth) continue;
                            stacks.RemoveAt(k);
                            j--;
                            removed++;
                            count--;
                        }
                        var parent = new CombatEventContext { ChainId = layer.ChainId, Depth = layer.Depth };
                        var evt = ServerGameplaySignalUtility.Create(CombatEventType.RemoveBuff,
                            instance.Source, entity, removed, in parent);
                        evt.BuffId = instance.BuffId;
                        evt.StackCount = removed;
                        ServerGameplaySignalUtility.Record(Outgoing, sortKey, Stream, evt);
                    }
                    if (count == 0)
                    {
                        for (var j = intervals.Length - 1; j >= 0; j--)
                            if (intervals[j].InstanceId == instance.InstanceId) intervals.RemoveAt(j);
                        BuffTriggerUtility.Unregister(instance.InstanceId, listeners, triggers);
                        instances.RemoveAt(i);
                    }
                    else
                    {
                        instance.StackCount = count;
                        instances[i] = instance;
                    }
                }

                contributions.Clear();
                foreach (var instance in instances)
                {
                    var definition = database.Buffs[instance.DefinitionIndex];
                    for (var m = definition.ModifyStart; m < definition.ModifyStart + definition.ModifyCount; m++)
                    {
                        var modify = database.Modifies[m];
                        if (modify.Kind != BuffModifyKind.Attribute) continue;
                        contributions.Add(new BuffAttributeContribution
                        {
                            AttributeId = modify.AttributeId, BuffInstanceId = instance.InstanceId,
                            ModifyId = modify.ModifyId, StackCount = instance.StackCount,
                            PercentBonus = modify.PercentBonus, FlatBonus = modify.FlatBonus
                        });
                    }
                }
                for (var i = 1; i < contributions.Length; i++)
                {
                    var item = contributions[i];
                    var j = i - 1;
                    while (j >= 0 && Compare(contributions[j], item) > 0)
                    { contributions[j + 1] = contributions[j]; j--; }
                    contributions[j + 1] = item;
                }

                for (var i = 0; i < intervals.Length; i++)
                {
                    var timer = intervals[i];
                    if ((int)(Tick - timer.NextTick) < 0) continue;
                    for (var j = 0; j < instances.Length; j++)
                    {
                        var instance = instances[j];
                        if (instance.InstanceId != timer.InstanceId) continue;
                        var modify = database.Modifies[timer.ModifyIndex];
                        pending.Add(new BuffTriggerRequest
                        {
                            InstanceId = instance.InstanceId, ModifyIndex = timer.ModifyIndex
                        });
                        timer.NextTick = Tick + (uint)modify.IntervalTicks;
                        intervals[i] = timer;
                        break;
                    }
                }
            }

            private static int Compare(BuffAttributeContribution a, BuffAttributeContribution b)
            {
                if (a.AttributeId != b.AttributeId) return a.AttributeId < b.AttributeId ? -1 : 1;
                if (a.BuffInstanceId != b.BuffInstanceId)
                    return a.BuffInstanceId < b.BuffInstanceId ? -1 : 1;
                return a.ModifyId.CompareTo(b.ModifyId);
            }
        }
    }
}
