using Noraneko.ECS.Death;
using Noraneko.Skills;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace Noraneko.ECS
{
    public enum CombatEventType : byte { None, Damage, Heal, Kill, AddBuff, RemoveBuff, Move }
    public enum CombatEventRole : byte { Source, Target, Either }

    public struct ServerGameplaySignalStream : IComponentData
    {
        public ulong Sequence;
    }

    // A value copy travels with each queued reaction, including delayed projectile hits.
    [InternalBufferCapacity(0)]
    public struct CombatEventContext : IBufferElementData
    {
        public CombatEventType EventType;
        public Entity Source;
        public Entity Target;
        public ulong Sequence;
        public ulong ChainId;
        public byte Depth;
        public float Amount;
        public float2 Direction;
        public int BuffId;
        public int StackCount;
    }

    public static class ServerGameplaySignalUtility
    {
        public const int MaxDepth = 8;

        public static CombatEventContext Create(CombatEventType type, Entity source, Entity target,
            float amount, in CombatEventContext parent)
        {
            return new CombatEventContext
            {
                EventType = type, Source = source, Target = target, Amount = amount,
                ChainId = parent.ChainId,
                Depth = parent.ChainId == 0 ? (byte)0 : (byte)math.min(255, parent.Depth + 1)
            };
        }

        // Call after settlement with actual health loss. Kill credit is independent of combat reactions.
        public static bool TryCreateDamage(in DamageRequest request, float applied, bool lethal,
            ref UnitDeathSource death, out CombatEventContext evt)
        {
            evt = default;
            if (!math.isfinite(applied) || applied <= 0f) return false;
            if (lethal)
                death = new UnitDeathSource
                {
                    Killer = request.Caster, CanTriggerEvent = request.CanTriggerEvent, Event = request.Event
                };
            if (!request.CanTriggerEvent) return false;
            evt = Create(CombatEventType.Damage, request.Caster, request.Target, applied, in request.Event);
            return true;
        }

        public static bool TryCreateHeal(Entity source, Entity target, float applied, bool canTriggerEvent,
            in CombatEventContext parent, out CombatEventContext evt)
        {
            evt = default;
            if (!canTriggerEvent || !math.isfinite(applied) || applied <= 0f) return false;
            evt = Create(CombatEventType.Heal, source, target, applied, in parent);
            return true;
        }

        public static void Publish(EntityManager manager, in CombatEventContext signal)
        {
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<ServerGameplaySignalStream>());
            if (!query.IsEmptyIgnoreFilter)
                manager.GetBuffer<CombatEventContext>(query.GetSingletonEntity()).Add(signal);
        }

        public static void Record(EntityCommandBuffer.ParallelWriter writer, int sortKey,
            Entity stream, in CombatEventContext signal) => writer.AppendToBuffer(sortKey, stream, signal);
    }

    // Flush ordered parallel writes after death confirmation and before listener dispatch.
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplayPostProcessingSystemGroup), OrderLast = true)]
    [UpdateAfter(typeof(UnitDeathProcessingSystem))]
    public sealed partial class CombatEventPlaybackSystem : EntityCommandBufferSystem { }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplayPostProcessingSystemGroup), OrderLast = true)]
    [UpdateAfter(typeof(CombatEventPlaybackSystem))]
    public partial struct ServerGameplaySignalSystem : ISystem
    {
        private Entity stream;

        public void OnCreate(ref SystemState state)
        {
            stream = state.EntityManager.CreateEntity(typeof(ServerGameplaySignalStream), typeof(CombatEventContext));
            state.EntityManager.SetName(stream, "Server Gameplay Signals");
        }

        public void OnUpdate(ref SystemState state)
        {
            state.Dependency = new DispatchJob
            {
                Stream = stream,
                Counters = state.GetComponentLookup<ServerGameplaySignalStream>(),
                Events = state.GetBufferLookup<CombatEventContext>(),
                Listeners = state.GetBufferLookup<UnitEventListener>(true),
                Buffs = state.GetBufferLookup<Buffs.BuffTriggerRequest>(),
                Scripts = state.GetBufferLookup<StateScripts.StateScriptEvent>()
            }.Schedule(state.Dependency);
        }

        // One ordered scatter avoids races for simultaneous hits on the same unit.
        [BurstCompile]
        private struct DispatchJob : IJob
        {
            public Entity Stream;
            public ComponentLookup<ServerGameplaySignalStream> Counters;
            public BufferLookup<CombatEventContext> Events;
            [ReadOnly] public BufferLookup<UnitEventListener> Listeners;
            public BufferLookup<Buffs.BuffTriggerRequest> Buffs;
            public BufferLookup<StateScripts.StateScriptEvent> Scripts;

            public void Execute()
            {
                var events = Events[Stream];
                var counter = Counters[Stream];
                for (var i = 0; i < events.Length; i++)
                {
                    var evt = events[i];
                    evt.Sequence = ++counter.Sequence;
                    if (evt.EventType == CombatEventType.None || evt.Depth >= ServerGameplaySignalUtility.MaxDepth)
                        continue;
                    if (evt.ChainId == 0) evt.ChainId = evt.Sequence;
                    EventDispatchUtility.Dispatch(evt.Source, in evt, Listeners, Buffs, Scripts);
                    if (evt.Target != evt.Source)
                        EventDispatchUtility.Dispatch(evt.Target, in evt, Listeners, Buffs, Scripts);
                }
                Counters[Stream] = counter;
                events.Clear();
            }
        }
    }
}
