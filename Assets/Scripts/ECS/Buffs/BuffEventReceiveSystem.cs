using Noraneko.Buffs;
using Noraneko.ECS.Attributes;
using Noraneko.Skills;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Entity = Unity.Entities.Entity;

namespace Noraneko.ECS.Buffs
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplaySimulationSystemGroup))]
    [UpdateBefore(typeof(BuffMaintenanceSystem))]
    public partial struct BuffEventReceiveSystem : ISystem
    {
        private EntityQuery requests;

        public void OnCreate(ref SystemState state)
        {
            state.EntityManager.CreateEntity(typeof(BuffClock));
            requests = state.GetEntityQuery(ComponentType.ReadOnly<BuffOperationRequest>());
            state.RequireForUpdate<BuffStaticData>();
            state.RequireForUpdate<ServerGameplaySignalStream>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            var clockEntity = SystemAPI.GetSingletonEntity<BuffClock>();
            var clock = manager.GetComponentData<BuffClock>(clockEntity);
            var staticData = SystemAPI.GetSingleton<BuffStaticData>();
            ref var database = ref staticData.Database.Value;
            var stream = SystemAPI.GetSingletonEntity<ServerGameplaySignalStream>();

            using (var entities = requests.ToEntityArray(Allocator.Temp))
            {
                foreach (var requestEntity in entities)
                {
                    var request = manager.GetComponentData<BuffOperationRequest>(requestEntity);
                    if (manager.Exists(request.Target) && (!manager.HasComponent<UnitHealthDefense>(request.Target) ||
                        manager.GetComponentData<UnitHealthDefense>(request.Target).IsDead == 0))
                    {
                        if (request.Kind == BuffOperationKind.Add)
                            Add(manager, request, ref database, ref clock, stream);
                        else
                            Remove(manager, request, stream);
                    }
                    manager.DestroyEntity(requestEntity);
                }
            }
            manager.SetComponentData(clockEntity, clock);
        }

        private static void Report(EntityManager manager, Entity stream, in BuffOperationRequest request,
            CombatEventType type, int count)
        {
            if (count <= 0 || !request.CanTriggerEvent) return;
            var evt = ServerGameplaySignalUtility.Create(type, request.Source, request.Target, count, in request.Event);
            evt.BuffId = request.BuffId;
            evt.StackCount = count;
            manager.GetBuffer<CombatEventContext>(stream).Add(evt);
        }

        private static void EnsureBuffers(EntityManager manager, Entity target)
        {
            if (manager.HasComponent<BuffInstance>(target)) return;
            var types = new FixedList128Bytes<ComponentType>
            {
                ComponentType.ReadWrite<BuffInstance>(), ComponentType.ReadWrite<BuffStackExpiry>(),
                ComponentType.ReadWrite<BuffIntervalState>(), ComponentType.ReadWrite<BuffAttributeContribution>(),
                ComponentType.ReadWrite<BuffTriggerState>(), ComponentType.ReadWrite<BuffTriggerRequest>()
            };
            if (!manager.HasComponent<UnitEventListener>(target)) types.Add(ComponentType.ReadWrite<UnitEventListener>());
            if (!manager.HasComponent<SkillCastCommand>(target)) types.Add(ComponentType.ReadWrite<SkillCastCommand>());
            manager.AddComponent(target, new ComponentTypeSet(in types));
        }

        private static void Add(EntityManager manager, BuffOperationRequest request,
            ref BuffDatabaseBlob database, ref BuffClock clock, Entity stream)
        {
            var index = BuffDatabase.Find(ref database, request.BuffId);
            if (index < 0 || request.Stacks <= 0) return;
            EnsureBuffers(manager, request.Target);
            var definition = database.Buffs[index];
            var instances = manager.GetBuffer<BuffInstance>(request.Target);
            var stacks = manager.GetBuffer<BuffStackExpiry>(request.Target);
            var intervals = manager.GetBuffer<BuffIntervalState>(request.Target);
            var found = BuffStateUtility.Find(instances, request.BuffId, request.Source);

            if (definition.StackRule == BuffStackRule.Replace && found >= 0)
            {
                var previous = instances[found];
                RemoveInstance(manager, request.Target, instances, stacks, intervals, found);
                Report(manager, stream, in request, CombatEventType.RemoveBuff, previous.StackCount);
                found = -1;
            }
            if (found < 0)
            {
                var instanceId = ++clock.NextInstanceId;
                instances.Add(new BuffInstance
                {
                    InstanceId = instanceId, BuffId = request.BuffId,
                    DefinitionIndex = index, Source = request.Source
                });
                found = instances.Length - 1;
                var listeners = manager.GetBuffer<UnitEventListener>(request.Target);
                var triggers = manager.GetBuffer<BuffTriggerState>(request.Target);
                // Earlier operations in this batch predate the listener, including the replaced Buff's removal.
                var registeredAfter = manager.GetComponentData<ServerGameplaySignalStream>(stream).Sequence +
                                      (ulong)manager.GetBuffer<CombatEventContext>(stream).Length;
                for (var m = definition.ModifyStart; m < definition.ModifyStart + definition.ModifyCount; m++)
                {
                    var modify = database.Modifies[m];
                    if (modify.Kind == BuffModifyKind.Attribute) continue;
                    triggers.Add(new BuffTriggerState { BuffInstanceId = instanceId, ModifyId = modify.ModifyId });
                    if (modify.Kind == BuffModifyKind.IntervalEvent)
                        intervals.Add(new BuffIntervalState
                        {
                            InstanceId = instanceId, ModifyIndex = m,
                            NextTick = clock.Tick + (uint)modify.IntervalTicks
                        });
                    else
                        EventDispatchUtility.Register(listeners, new UnitEventListener
                        {
                            EventType = modify.EventType, Role = modify.Role, ListenerType = EventListenerType.Buff,
                            InstanceId = instanceId, ListenerId = m, RegisteredAfter = registeredAfter
                        });
                }
            }
            var instance = instances[found];
            if (definition.StackRule == BuffStackRule.Refresh)
            {
                for (var i = 0; i < stacks.Length; i++)
                    if (stacks[i].InstanceId == instance.InstanceId)
                    { var layer = stacks[i]; layer.ExpiryTick = clock.Tick + (uint)definition.DurationTicks + 1; stacks[i] = layer; }
            }
            var amount = math.min(request.Stacks, definition.MaxStacks - instance.StackCount);
            for (var i = 0; i < amount; i++)
                stacks.Add(new BuffStackExpiry
                {
                    InstanceId = instance.InstanceId,
                    CanTriggerEvent = request.CanTriggerEvent,
                    ChainId = request.Event.ChainId, Depth = request.Event.Depth,
                    ExpiryTick = clock.Tick + (uint)definition.DurationTicks + 1
                });
            instance.StackCount += amount;
            instances[found] = instance;
            Report(manager, stream, in request, CombatEventType.AddBuff, amount);
        }

        private static void Remove(EntityManager manager, BuffOperationRequest request, Entity stream)
        {
            if (!manager.HasComponent<BuffInstance>(request.Target)) return;
            var instances = manager.GetBuffer<BuffInstance>(request.Target);
            var stacks = manager.GetBuffer<BuffStackExpiry>(request.Target);
            var intervals = manager.GetBuffer<BuffIntervalState>(request.Target);
            for (var i = instances.Length - 1; i >= 0; i--)
            {
                var instance = instances[i];
                if (instance.BuffId != request.BuffId ||
                    (request.Source != Entity.Null && instance.Source != request.Source)) continue;
                if (request.Kind == BuffOperationKind.Remove)
                {
                    RemoveInstance(manager, request.Target, instances, stacks, intervals, i);
                    Report(manager, stream, in request, CombatEventType.RemoveBuff, instance.StackCount);
                    continue;
                }
                var before = instance.StackCount;
                var remaining = math.max(0, request.Stacks);
                while (remaining-- > 0 && instance.StackCount > 0)
                {
                    var earliest = -1;
                    for (var j = 0; j < stacks.Length; j++)
                        if (stacks[j].InstanceId == instance.InstanceId &&
                            (earliest < 0 || stacks[j].ExpiryTick < stacks[earliest].ExpiryTick)) earliest = j;
                    if (earliest < 0) break;
                    stacks.RemoveAt(earliest);
                    instance.StackCount--;
                }
                Report(manager, stream, in request, CombatEventType.RemoveBuff, before - instance.StackCount);
                if (instance.StackCount == 0) RemoveInstance(manager, request.Target, instances, stacks, intervals, i);
                else instances[i] = instance;
            }
        }

        private static void RemoveInstance(EntityManager manager, Entity owner, DynamicBuffer<BuffInstance> instances,
            DynamicBuffer<BuffStackExpiry> stacks, DynamicBuffer<BuffIntervalState> intervals, int index)
        {
            var id = instances[index].InstanceId;
            BuffTriggerUtility.Unregister(id, manager.GetBuffer<UnitEventListener>(owner),
                manager.GetBuffer<BuffTriggerState>(owner));
            for (var i = stacks.Length - 1; i >= 0; i--)
                if (stacks[i].InstanceId == id) stacks.RemoveAt(i);
            for (var i = intervals.Length - 1; i >= 0; i--)
                if (intervals[i].InstanceId == id) intervals.RemoveAt(i);
            instances.RemoveAt(index);
        }
    }
}
