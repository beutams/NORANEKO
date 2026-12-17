using System;
using System.Threading;
using System.Threading.Tasks;
using Noraneko.ECS.ComponentAccess;
using Noraneko.ECS.Variables;
using Noraneko.Expressions;
using Noraneko.Gates;
using Noraneko.Resource;
using Noraneko.StateScripts;
using Noraneko.Skills;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.NetCode;
using DataTableComponent = UnityGameFramework.Runtime.DataTableComponent;
using GameEntry = UnityGameFramework.Runtime.GameEntry;

namespace Noraneko.ECS.StateScripts
{
    internal struct StateScriptWorldData : IComponentData
    {
        public NativeStateScriptCatalog Catalog;
    }

    internal static class StateScriptRuntimeSetup
    {
        public static async Task InitializeAsync(World world, StateScriptSide side, CancellationToken cancellation)
        {
            if (world == null || !world.IsCreated) throw new InvalidOperationException("StateScript 需要有效的 World。");
            var table = await DataTableLoader<StateScriptDataRow>.LoadAsync(
                GameEntry.GetComponent<DataTableComponent>(), StateScriptDataRow.AssetName, cancellation);
            cancellation.ThrowIfCancellationRequested();
            var manager = world.EntityManager;
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<StateScriptWorldData>());
            if (!query.IsEmptyIgnoreFilter) return;
            var catalog = new StateScriptCatalog(table.GetAllDataRows(), side).BuildNative(Allocator.Persistent);
            Entity holder = Entity.Null;
            try
            {
                holder = manager.CreateEntity();
                manager.SetName(holder, "StateScript Catalog");
                manager.AddComponentData(holder, new StateScriptWorldData { Catalog = catalog });
            }
            catch
            {
                if (holder != Entity.Null && manager.Exists(holder)) manager.DestroyEntity(holder);
                catalog.Dispose();
                throw;
            }
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation | WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(PredictedSimulationSystemGroup))]
    public partial struct StateScriptSystem : ISystem
    {
        private EntityQuery worldData;

        public void OnCreate(ref SystemState state)
        {
            worldData = state.GetEntityQuery(ComponentType.ReadOnly<StateScriptWorldData>());
            state.RequireForUpdate(worldData);
            state.RequireForUpdate<GetSetRegistrySingleton>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var gate = GameEntry.GetComponent<GateComponent>();
            if (gate != null && !gate.IsOpen(GateChannel.GameplayClock)) return;
            var catalog = worldData.GetSingleton<StateScriptWorldData>().Catalog;
            var registry = SystemAPI.GetSingleton<GetSetRegistrySingleton>();
            var server = (state.WorldUnmanaged.Flags & WorldFlags.GameServer) == WorldFlags.GameServer;
            var commands = server
                ? SystemAPI.GetSingleton<SharedVariableCommandBufferSystem.Singleton>().CreateCommandBuffer(state.WorldUnmanaged)
                : SystemAPI.GetSingleton<EndSimulationEntityCommandBufferSystem.Singleton>().CreateCommandBuffer(state.WorldUnmanaged);
            var context = NativeComponentReadWriteContext.Create(ref state, in registry, 0, commands.AsParallelWriter());
            var job = new TickJob
            {
                Catalog = catalog,
                Components = context,
                DeltaTime = SystemAPI.Time.DeltaTime,
                ExecuteSkillEffects = server
            };
#if UNITY_EDITOR
            job.Timestamp = UnityEngine.Time.realtimeSinceStartupAsDouble;
#endif
            state.Dependency = job.ScheduleParallel(state.Dependency);
        }

        public void OnDestroy(ref SystemState state)
        {
            state.Dependency.Complete();
            if (worldData.IsEmptyIgnoreFilter) return;
            worldData.GetSingleton<StateScriptWorldData>().Catalog.Dispose();
        }

        [BurstCompile]
        [WithAll(typeof(SkillUseContext))]
        private partial struct TickJob : IJobEntity
        {
            private const int MaxPulsesPerTick = 256;
            private const int MaxQueuedPulses = 4096;

            [ReadOnly] public NativeStateScriptCatalog Catalog;
            public NativeComponentReadWriteContext Components;
            public float DeltaTime;
            public bool ExecuteSkillEffects;
#if UNITY_EDITOR
            public double Timestamp;
#endif

            private void Execute(Entity entity, ref StateScriptUnit unit,
                ref DynamicBuffer<StateScriptEntry> entries, ref DynamicBuffer<StateScriptNodeState> states,
                ref DynamicBuffer<StateScriptSwitchRequest> switches, ref DynamicBuffer<StateScriptPulse> pulses,
                ref DynamicBuffer<SkillCastCommand> castCommands, ref DynamicBuffer<UnitEventListener> listeners,
                ref DynamicBuffer<StateScriptEvent> events)
            {
                var context = Components;
                context.Entity = entity;
                if (context.TryGetWritable(out RefRW<Attributes.UnitHealthDefense> health) && health.ValueRO.IsDead != 0)
                {
                    events.Clear();
                    listeners.Clear();
                    return;
                }
                // Use the same writable lookup as skill.use.* to avoid aliasing a second job handle.
                if (!context.TryGetWritable(out RefRW<SkillUseContext> skillRef)) return;
                ref var skill = ref skillRef.ValueRW;
                if (unit.Bound == 0)
                {
                    unit.Bound = 1;
                    if (Catalog.TryGetUnitGraphs(in unit.PrefabGuid, out var range))
                        for (var i = 0; i < range.Count; i++)
                            entries.Add(new StateScriptEntry { GraphId = Catalog.UnitGraphIds[range.Start + i] });
                }

                for (var entryIndex = 0; entryIndex < entries.Length; entryIndex++)
                {
                    var entry = entries[entryIndex];
                    if (entry.IsSubgraph != 0 && entry.Running == 0) continue;
                    if (!EnsureBound(entryIndex, entries, states)) continue;
                    entry = entries[entryIndex];
                    ref var data = ref entry.Graph.Value;
                    var enabled = data.EnabledExpression < 0;
                    if (!enabled)
                    {
                        var evaluated = ExpressionEvaluator.Evaluate(
                            ref data.Expressions[data.EnabledExpression], Catalog.ExpressionFunctions, ref context);
                        enabled = evaluated.Succeeded && evaluated.Value.Kind == ExpressionValueKind.Bool &&
                                  evaluated.Value.Bool;
                    }
                    entry.Paused = enabled && entry.Fault == StateScriptFault.None ? (byte)0 : (byte)1;
                    entries[entryIndex] = entry;
                    if (entry.Paused != 0) continue;

                    if (entry.Started == 0)
                    {
                        entry.Started = 1;
                        entries[entryIndex] = entry;
                        MarkEntryExecuted(states, entry.StateOffset + data.Entry);
                        Emit(ref data, entryIndex, data.Entry, StateScriptPort.Next, pulses);
                    }
                    for (var i = 0; i < data.UpdateOrder.Length; i++)
                    {
                        var nodeIndex = data.UpdateOrder[i];
                        var node = data.Nodes[nodeIndex];
                        if (node.Kind == StateScriptNodeKind.EventListener) continue;
                        var stateIndex = entry.StateOffset + nodeIndex;
                        var runtime = states[stateIndex];
                        if (runtime.Active == 0) continue;
                        runtime.Elapsed += DeltaTime;
                        MarkExecuted(ref runtime);
                        states[stateIndex] = runtime;
                        Emit(ref data, entryIndex, nodeIndex, StateScriptPort.OnUpdate, pulses);
                        if (node.Kind != StateScriptNodeKind.Listener || node.Expression < 0) continue;
                        var evaluated = ExpressionEvaluator.Evaluate(
                            ref data.Expressions[node.Expression], Catalog.ExpressionFunctions, ref context);
                        if (!evaluated.Succeeded || evaluated.Value.Kind != ExpressionValueKind.Bool) continue;
                        var value = evaluated.Value.Bool;
                        Emit(ref data, entryIndex, nodeIndex,
                            value ? StateScriptPort.OnTrue : StateScriptPort.OnFalse, pulses);
                        if (runtime.HasValue != 0 && (runtime.LastValue != 0) != value)
                            Emit(ref data, entryIndex, nodeIndex,
                                value ? StateScriptPort.OnChangeTrue : StateScriptPort.OnChangeFalse, pulses);
                        runtime.LastValue = value ? (byte)1 : (byte)0;
                        runtime.HasValue = 1;
                        runtime.Value = evaluated.Value;
                        states[stateIndex] = runtime;
                    }
                }
                // Requests created by Drain are committed only on a later update.
                PrepareSubgraphs(entries, states, switches, pulses, ref skill);
                Drain(entries, states, switches, pulses, ref skill, castCommands, ref context);
                if (!ExecuteSkillEffects) return;
                // Drain one response at a time so independent hits never share an expression context.
                foreach (var delivery in events)
                {
                    if ((uint)delivery.EntryIndex >= (uint)entries.Length) continue;
                    var owner = entries[delivery.EntryIndex];
                    if (!owner.Graph.IsCreated || owner.Paused != 0 || owner.Fault != StateScriptFault.None ||
                        owner.IsSubgraph != 0 && owner.Running == 0) continue;
                    ref var graph = ref owner.Graph.Value;
                    if ((uint)delivery.NodeIndex >= (uint)graph.Nodes.Length) continue;
                    var offset = owner.StateOffset + delivery.NodeIndex;
                    if (states[offset].Active == 0) continue;
                    MarkEntryExecuted(states, offset);
                    Emit(ref graph, delivery.EntryIndex, delivery.NodeIndex,
                        StateScriptPort.OnEvent, pulses, delivery.Event);
                    Drain(entries, states, switches, pulses, ref skill, castCommands, ref context);
                }
                events.Clear();
                SyncListeners(entries, states, listeners);
            }

            private static void SyncListeners(DynamicBuffer<StateScriptEntry> entries,
                DynamicBuffer<StateScriptNodeState> states, DynamicBuffer<UnitEventListener> listeners)
            {
                for (var i = 0; i < entries.Length; i++)
                {
                    var entry = entries[i];
                    if (!entry.Graph.IsCreated) continue;
                    ref var graph = ref entry.Graph.Value;
                    var running = entry.Paused == 0 && entry.Fault == StateScriptFault.None &&
                                  (entry.IsSubgraph == 0 || entry.Running != 0);
                    for (var j = 0; j < graph.EventListeners.Length; j++)
                    {
                        var index = graph.EventListeners[j];
                        var offset = entry.StateOffset + index;
                        var runtime = states[offset];
                        var active = running && runtime.Active != 0;
                        if (active == (runtime.Registered != 0)) continue;
                        var node = graph.Nodes[index];
                        if (active)
                            EventDispatchUtility.Register(listeners, new UnitEventListener
                            {
                                ListenerType = EventListenerType.StateScript, InstanceId = i,
                                ListenerId = index, EventType = node.EventType, Role = node.EventRole
                            });
                        else EventDispatchUtility.Unregister(listeners, EventListenerType.StateScript, i, index);
                        runtime.Registered = active ? (byte)1 : (byte)0;
                        states[offset] = runtime;
                    }
                }
            }

            private void PrepareSubgraphs(DynamicBuffer<StateScriptEntry> entries,
                DynamicBuffer<StateScriptNodeState> states, DynamicBuffer<StateScriptSwitchRequest> switches,
                DynamicBuffer<StateScriptPulse> pulses, ref SkillUseContext skill)
            {
                var index = 0;
                while (index < switches.Length)
                {
                    var request = switches[index];
                    if (request.CallerEntryIndex < 0 || request.CallerEntryIndex >= entries.Length ||
                        entries[request.CallerEntryIndex].IsSubgraph != 0 &&
                        entries[request.CallerEntryIndex].Running == 0)
                    {
                        switches.RemoveAt(index);
                        continue;
                    }
                    if (entries[request.CallerEntryIndex].Paused != 0)
                    {
                        index++;
                        continue;
                    }
                    var running = FindRunning(entries, in request.Slot);
                    if (running == request.CallerEntryIndex)
                    {
                        SetFault(entries, request.CallerEntryIndex, StateScriptFault.InvalidSubgraph);
                        switches.RemoveAt(index);
                        continue;
                    }
                    if (running >= 0)
                    {
                        index++;
                        continue;
                    }
                    if (!Catalog.TryGetSubgraph(request.GraphId, out _))
                    {
                        if (skill.SubgraphId == request.GraphId) skill.Pending = 0;
                        var unavailableCaller = entries[request.CallerEntryIndex];
                        if (unavailableCaller.Graph.IsCreated)
                            Emit(ref unavailableCaller.Graph.Value, request.CallerEntryIndex, request.CallerNodeIndex,
                                StateScriptPort.OnUnavailable, pulses, request.Event);
                        switches.RemoveAt(index);
                        continue;
                    }
                    var target = -1;
                    for (var i = 0; i < entries.Length; i++)
                    {
                        var item = entries[i];
                        if (item.IsSubgraph == 0 || !item.SubgraphSlot.Equals(request.Slot)) continue;
                        item.Prepared = 0;
                        entries[i] = item;
                        if (item.GraphId == request.GraphId) target = i;
                    }
                    if (target < 0)
                    {
                        target = entries.Length;
                        entries.Add(new StateScriptEntry
                        {
                            GraphId = request.GraphId,
                            IsSubgraph = 1,
                            SubgraphSlot = request.Slot
                        });
                    }
                    if (!EnsureBound(target, entries, states))
                    {
                        SetFault(entries, request.CallerEntryIndex, StateScriptFault.InvalidSubgraph);
                        switches.RemoveAt(index);
                        continue;
                    }
                    var prepared = entries[target];
                    prepared.Prepared = 1;
                    entries[target] = prepared;
                    var caller = entries[request.CallerEntryIndex];
                    if (caller.Fault == StateScriptFault.None && caller.Graph.IsCreated)
                        Emit(ref caller.Graph.Value, request.CallerEntryIndex, request.CallerNodeIndex,
                            StateScriptPort.Next, pulses, request.Event);
                    switches.RemoveAt(index);
                    break; // One slot switch per tick keeps continuation order deterministic.
                }
            }

            private bool EnsureBound(int index, DynamicBuffer<StateScriptEntry> entries,
                DynamicBuffer<StateScriptNodeState> states)
            {
                var entry = entries[index];
                if (entry.BoundGraphId == entry.GraphId && entry.Graph.IsCreated) return true;
                if (!Catalog.TryGet(entry.GraphId, out var graph))
                {
                    SetFault(entries, index, StateScriptFault.MissingGraph);
                    return false;
                }
                entry.Graph = graph;
                entry.BoundGraphId = entry.GraphId;
                entry.StateOffset = states.Length;
                entry.Started = 0;
                entry.Fault = StateScriptFault.None;
                for (var i = 0; i < graph.Value.Nodes.Length; i++)
                    states.Add(new StateScriptNodeState { EntryIndex = index, NodeId = graph.Value.Nodes[i].Id });
                entries[index] = entry;
                return true;
            }

            private void Drain(DynamicBuffer<StateScriptEntry> entries,
                DynamicBuffer<StateScriptNodeState> states, DynamicBuffer<StateScriptSwitchRequest> switches,
                DynamicBuffer<StateScriptPulse> pulses, ref SkillUseContext skill,
                DynamicBuffer<SkillCastCommand> castCommands, ref NativeComponentReadWriteContext context)
            {
                var cursor = 0;
                var deferred = 0;
                while (cursor < pulses.Length && cursor < MaxPulsesPerTick)
                {
                    var pulse = pulses[cursor++];
                    if (pulse.EntryIndex < 0 || pulse.EntryIndex >= entries.Length) continue;
                    var entry = entries[pulse.EntryIndex];
                    if (entry.Fault != StateScriptFault.None ||
                        entry.IsSubgraph != 0 && entry.Running == 0 || !entry.Graph.IsCreated) continue;
                    if (entry.Paused != 0)
                    {
                        pulses[deferred++] = pulse;
                        continue;
                    }
                    ref var graph = ref entry.Graph.Value;
                    if (pulse.TargetNodeIndex < 0 || pulse.TargetNodeIndex >= graph.Nodes.Length) continue;
                    var node = graph.Nodes[pulse.TargetNodeIndex];
                    var stateIndex = entry.StateOffset + pulse.TargetNodeIndex;
                    var runtime = states[stateIndex];
                    MarkExecuted(ref runtime);
                    states[stateIndex] = runtime;
                    var scope = new ScriptEventContext { Components = context, Event = pulse.Event };
                    switch (node.Kind)
                    {
                        case StateScriptNodeKind.Condition:
                            if (node.Expression < 0) break;
                            var condition = ExpressionEvaluator.Evaluate(
                                ref graph.Expressions[node.Expression], Catalog.ExpressionFunctions, ref scope);
                            if (!condition.Succeeded || condition.Value.Kind != ExpressionValueKind.Bool) break;
                            runtime.HasValue = 1;
                            runtime.LastValue = condition.Value.Bool ? (byte)1 : (byte)0;
                            runtime.Value = condition.Value;
                            states[stateIndex] = runtime;
                            Emit(ref graph, pulse.EntryIndex, pulse.TargetNodeIndex,
                                condition.Value.Bool ? StateScriptPort.True : StateScriptPort.False, pulses, pulse.Event);
                            break;
                        case StateScriptNodeKind.Assignment:
                            ref var setter = ref graph.Setters[node.Setter];
                            var operand = new ExpressionValue { kind = setter.ValueType };
                            if (!setter.Parameters.IgnoreValue)
                            {
                                var evaluated = ExpressionEvaluator.Evaluate(
                                    ref graph.Expressions[node.Expression], Catalog.ExpressionFunctions, ref scope);
                                if (!evaluated.Succeeded) break;
                                operand = evaluated.Value;
                            }
                            if (!context.TrySet(setter.Id, operand, in setter.Parameters)) break;
                            runtime.HasValue = setter.Parameters.IgnoreValue ? (byte)0 : (byte)1;
                            runtime.Value = operand;
                            states[stateIndex] = runtime;
                            Emit(ref graph, pulse.EntryIndex, pulse.TargetNodeIndex, StateScriptPort.Next, pulses, pulse.Event);
                            break;
                        case StateScriptNodeKind.EventListener:
                        case StateScriptNodeKind.Listener:
                            if (pulse.Input == StateScriptPort.Start && runtime.Active == 0)
                            {
                                runtime.Active = 1;
                                runtime.Elapsed = 0f;
                                // Child graph values survive End and the next activation.
                                if (entry.IsSubgraph == 0)
                                {
                                    runtime.Step = 0;
                                    runtime.Value = default;
                                    runtime.HasValue = 0;
                                }
                                states[stateIndex] = runtime;
                                Emit(ref graph, pulse.EntryIndex, pulse.TargetNodeIndex, StateScriptPort.OnStart, pulses, pulse.Event);
                            }
                            else if (pulse.Input == StateScriptPort.Stop && runtime.Active != 0)
                            {
                                runtime.Active = 0;
                                runtime.HasValue = 0;
                                states[stateIndex] = runtime;
                                Emit(ref graph, pulse.EntryIndex, pulse.TargetNodeIndex, StateScriptPort.OnStop, pulses, pulse.Event);
                            }
                            break;
                        case StateScriptNodeKind.SwitchSubgraph:
                            var selected = ExpressionEvaluator.Evaluate(
                                ref graph.Expressions[node.Expression], Catalog.ExpressionFunctions, ref scope);
                            if (!selected.Succeeded || selected.Value.Kind != ExpressionValueKind.Int ||
                                selected.Value.Int <= 0 || !Catalog.TryGetSubgraph(selected.Value.Int, out _))
                            {
                                if (skill.SubgraphId > 0) skill.Pending = 0;
                                Emit(ref graph, pulse.EntryIndex, pulse.TargetNodeIndex,
                                    StateScriptPort.OnUnavailable, pulses, pulse.Event);
                                break;
                            }
                            runtime.HasValue = 1;
                            runtime.Value = selected.Value;
                            states[stateIndex] = runtime;
                            switches.Add(new StateScriptSwitchRequest
                            {
                                Event = pulse.Event,
                                CallerEntryIndex = pulse.EntryIndex,
                                CallerNodeIndex = pulse.TargetNodeIndex,
                                GraphId = selected.Value.Int,
                                Slot = node.SubgraphSlot
                            });
                            break;
                        case StateScriptNodeKind.RunSubgraph:
                            if (pulse.Input == StateScriptPort.Start && runtime.Active == 0)
                            {
                                var childIndex = FindPrepared(entries, in node.SubgraphSlot);
                                if (childIndex < 0 || entries[childIndex].Running != 0)
                                {
                                    if (skill.SubgraphId > 0) skill.Pending = 0;
                                    Emit(ref graph, pulse.EntryIndex, pulse.TargetNodeIndex,
                                        StateScriptPort.OnUnavailable, pulses, pulse.Event);
                                    break;
                                }
                                var child = entries[childIndex];
                                child.Running = 1;
                                child.Started = 0;
                                child.Fault = StateScriptFault.None;
                                child.Paused = 0;
                                var childGraph = child.Graph;
                                ref var childData = ref childGraph.Value;
                                if (childData.EnabledExpression >= 0)
                                {
                                    var enabled = ExpressionEvaluator.Evaluate(
                                        ref childData.Expressions[childData.EnabledExpression],
                                        Catalog.ExpressionFunctions, ref context);
                                    if (!enabled.Succeeded || enabled.Value.Kind != ExpressionValueKind.Bool ||
                                        !enabled.Value.Bool) child.Paused = 1;
                                }
                                child.CallerEntryIndex = pulse.EntryIndex;
                                child.CallerNodeIndex = pulse.TargetNodeIndex;
                                entries[childIndex] = child;
                                runtime.Active = 1;
                                runtime.Elapsed = 0f;
                                states[stateIndex] = runtime;
                                Emit(ref graph, pulse.EntryIndex, pulse.TargetNodeIndex, StateScriptPort.OnStart, pulses, pulse.Event);
                                if (child.Paused == 0)
                                {
                                    child.Started = 1;
                                    entries[childIndex] = child;
                                    MarkEntryExecuted(states, child.StateOffset + childData.Entry);
                                    Emit(ref childData, childIndex, childData.Entry,
                                        StateScriptPort.Next, pulses, pulse.Event);
                                }
                            }
                            else if (pulse.Input == StateScriptPort.Stop && runtime.Active != 0)
                            {
                                var runningChild = FindRunning(entries, in node.SubgraphSlot);
                                if (runningChild >= 0 && entries[runningChild].GraphId == skill.SubgraphId)
                                    skill.Pending = 0;
                                StopChild(entries, states, pulse.EntryIndex, pulse.TargetNodeIndex);
                                Emit(ref graph, pulse.EntryIndex, pulse.TargetNodeIndex, StateScriptPort.OnStop, pulses, pulse.Event);
                            }
                            break;
                        case StateScriptNodeKind.EndSubgraph:
                            if (entry.IsSubgraph != 0)
                                EndSubgraph(entries, states, pulse.EntryIndex, pulses, ref skill, pulse.Event);
                            break;
                        case StateScriptNodeKind.ExecuteSkill:
                            if (skill.SkillId != node.SkillId ||
                                entry.IsSubgraph != 0 && skill.SubgraphId != entry.GraphId) break;
                            if (ExecuteSkillEffects)
                                castCommands.Add(new SkillCastCommand
                                {
                                    SkillId = node.SkillId,
                                    Sequence = castCommands.Length,
                                    Event = pulse.Event,
                                    Direction = skill.Direction
                                });
                            Emit(ref graph, pulse.EntryIndex, pulse.TargetNodeIndex, StateScriptPort.Next, pulses, pulse.Event);
                            break;
                    }
                }
                if (cursor < pulses.Length || pulses.Length >= MaxQueuedPulses)
                {
                    for (var i = cursor; i < pulses.Length; i++)
                        if (pulses[i].EntryIndex >= 0 && pulses[i].EntryIndex < entries.Length)
                            SetFault(entries, pulses[i].EntryIndex, StateScriptFault.PulseLimit);
                    pulses.Clear();
                }
                else pulses.ResizeUninitialized(deferred);
            }

            private void EndSubgraph(DynamicBuffer<StateScriptEntry> entries,
                DynamicBuffer<StateScriptNodeState> states, int childIndex,
                DynamicBuffer<StateScriptPulse> pulses, ref SkillUseContext skill, CombatEventContext evt)
            {
                var child = entries[childIndex];
                if (child.Running == 0) return;
                if (skill.SubgraphId == child.GraphId) skill.Pending = 0;
                StopChild(entries, states, child.CallerEntryIndex, child.CallerNodeIndex);
                if (child.CallerEntryIndex < 0 || child.CallerEntryIndex >= entries.Length) return;
                var parent = entries[child.CallerEntryIndex];
                if (parent.Graph.IsCreated)
                    Emit(ref parent.Graph.Value, child.CallerEntryIndex, child.CallerNodeIndex,
                        StateScriptPort.OnEnd, pulses, evt);
            }

            private static void StopChild(DynamicBuffer<StateScriptEntry> entries,
                DynamicBuffer<StateScriptNodeState> states, int callerIndex, int callerNodeIndex)
            {
                if (callerIndex < 0 || callerIndex >= entries.Length) return;
                var parent = entries[callerIndex];
                if (!parent.Graph.IsCreated || callerNodeIndex < 0 ||
                    callerNodeIndex >= parent.Graph.Value.Nodes.Length) return;
                var parentState = states[parent.StateOffset + callerNodeIndex];
                parentState.Active = 0;
                states[parent.StateOffset + callerNodeIndex] = parentState;
                for (var i = 0; i < entries.Length; i++)
                {
                    var child = entries[i];
                    if (child.IsSubgraph == 0 || child.Running == 0 ||
                        child.CallerEntryIndex != callerIndex || child.CallerNodeIndex != callerNodeIndex) continue;
                    StopInstance(entries, states, i);
                }
                // A child can itself run another child. Stop that entire call chain.
                for (var pass = 0; pass < entries.Length; pass++)
                {
                    var changed = false;
                    for (var i = 0; i < entries.Length; i++)
                    {
                        var child = entries[i];
                        if (child.IsSubgraph == 0 || child.Running == 0 || child.CallerEntryIndex < 0 ||
                            child.CallerEntryIndex >= entries.Length ||
                            entries[child.CallerEntryIndex].IsSubgraph == 0 ||
                            entries[child.CallerEntryIndex].Running != 0) continue;
                        StopInstance(entries, states, i);
                        changed = true;
                    }
                    if (!changed) break;
                }
            }

            private static void StopInstance(DynamicBuffer<StateScriptEntry> entries,
                DynamicBuffer<StateScriptNodeState> states, int index)
            {
                var child = entries[index];
                child.Running = 0;
                child.Paused = 1;
                entries[index] = child;
                for (var n = 0; n < child.Graph.Value.Nodes.Length; n++)
                {
                    var stateIndex = child.StateOffset + n;
                    var runtime = states[stateIndex];
                    runtime.Active = 0;
                    states[stateIndex] = runtime;
                }
            }

            private static int FindPrepared(DynamicBuffer<StateScriptEntry> entries, in FixedString64Bytes slot)
            {
                for (var i = 0; i < entries.Length; i++)
                    if (entries[i].IsSubgraph != 0 && entries[i].Prepared != 0 &&
                        entries[i].SubgraphSlot.Equals(slot)) return i;
                return -1;
            }

            private static int FindRunning(DynamicBuffer<StateScriptEntry> entries, in FixedString64Bytes slot)
            {
                for (var i = 0; i < entries.Length; i++)
                    if (entries[i].IsSubgraph != 0 && entries[i].Running != 0 &&
                        entries[i].SubgraphSlot.Equals(slot)) return i;
                return -1;
            }

            private void MarkEntryExecuted(DynamicBuffer<StateScriptNodeState> states, int index)
            {
#if UNITY_EDITOR
                var state = states[index];
                MarkExecuted(ref state);
                states[index] = state;
#endif
            }

            private void MarkExecuted(ref StateScriptNodeState runtime)
            {
#if UNITY_EDITOR
                runtime.LastExecutedRealtime = Timestamp;
                if (runtime.ExecutionCount < uint.MaxValue) runtime.ExecutionCount++;
#endif
            }

            private static void SetFault(DynamicBuffer<StateScriptEntry> entries, int index, StateScriptFault fault)
            {
                var entry = entries[index];
                entry.Fault = fault;
                entry.Paused = 1;
                entries[index] = entry;
            }

            private static void Emit(ref StateScriptGraphBlob graph, int entryIndex, int source,
                StateScriptPort port, DynamicBuffer<StateScriptPulse> pulses, CombatEventContext evt = default)
            {
                var node = graph.Nodes[source];
                for (var i = 0; i < node.EdgeCount && pulses.Length < MaxQueuedPulses; i++)
                {
                    var edge = graph.Edges[node.FirstEdge + i];
                    if (edge.Output != port) continue;
                    pulses.Add(new StateScriptPulse
                    {
                        EntryIndex = entryIndex,
                        TargetNodeIndex = edge.To,
                        Event = evt,
                        Input = edge.Input
                    });
                }
            }
        }
    }
}
