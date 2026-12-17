using Noraneko.Buffs;
using Noraneko.ECS.ComponentAccess;
using Noraneko.ECS.Attributes;
using Noraneko.ECS.UnitQuery;
using Noraneko.ECS.Death;
using Unity.Transforms;
using Noraneko.Expressions;
using Noraneko.Skills;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Noraneko.ECS.Buffs
{
    [InternalBufferCapacity(0)]
    public struct BuffTriggerRequest : IBufferElementData
    {
        public int InstanceId;
        public int ModifyIndex;
        public CombatEventContext Event;
    }

    [InternalBufferCapacity(0)]
    public struct BuffTriggerState : IBufferElementData
    {
        public int BuffInstanceId;
        public int ModifyId;
        public uint NextTriggerTick;
        public int TriggerCount;
        public float AccumulatedValue;
    }

    public static class BuffTriggerUtility
    {
        public static void Unregister(int id, DynamicBuffer<UnitEventListener> listeners,
            DynamicBuffer<BuffTriggerState> states)
        {
            EventDispatchUtility.Unregister(listeners, EventListenerType.Buff, id);
            for (var i = states.Length - 1; i >= 0; i--)
                if (states[i].BuffInstanceId == id) states.RemoveAt(i);
        }

        public static int Find(DynamicBuffer<BuffTriggerState> states, int instanceId, int modifyId)
        {
            for (var i = 0; i < states.Length; i++)
            {
                var value = states[i];
                if (value.BuffInstanceId == instanceId && value.ModifyId == modifyId) return i;
            }
            return -1;
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplayPostProcessingSystemGroup), OrderLast = true)]
    [UpdateAfter(typeof(ServerGameplaySignalSystem))]
    public partial struct BuffTriggerSystem : ISystem
    {
        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<BuffStaticData>();
            state.RequireForUpdate<BuffClock>();
            state.RequireForUpdate<BuffTriggerRequest>();
            state.RequireForUpdate<GetSetRegistrySingleton>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var data = SystemAPI.GetSingleton<BuffStaticData>();
            var registry = SystemAPI.GetSingleton<GetSetRegistrySingleton>();
            var playback = state.World.GetExistingSystemManaged<UnitDeathPlaybackSystem>();
            state.Dependency = new TriggerJob
            {
                Tick = SystemAPI.GetSingleton<BuffClock>().Tick,
                Health = state.GetComponentLookup<UnitHealthDefense>(true),
                Identities = state.GetComponentLookup<UnitIdentity>(true),
                Transforms = state.GetComponentLookup<LocalTransform>(true),
                Deferred = playback.CreateCommandBuffer().AsParallelWriter(),
                Database = data.Database,
                Functions = data.Functions,
                Components = NativeComponentExpressionContext.Create(ref state, in registry, 0)
            }.ScheduleParallel(state.Dependency);
            playback.AddJobHandleForProducer(state.Dependency);
        }

        [BurstCompile]
        private partial struct TriggerJob : IJobEntity
        {
            public uint Tick;
            [ReadOnly] public ComponentLookup<UnitHealthDefense> Health;
            [ReadOnly] public ComponentLookup<UnitIdentity> Identities;
            [ReadOnly] public ComponentLookup<LocalTransform> Transforms;
            public EntityCommandBuffer.ParallelWriter Deferred;
            [ReadOnly] public BlobAssetReference<BuffDatabaseBlob> Database;
            [ReadOnly] public NativeArray<FunctionPointer<ExpressionFunction>> Functions;
            [ReadOnly] public NativeComponentExpressionContext Components;

            private void Execute(Entity owner, [ChunkIndexInQuery] int sortKey, DynamicBuffer<BuffTriggerRequest> pending,
                DynamicBuffer<BuffTriggerState> states, DynamicBuffer<SkillCastCommand> commands)
            {
                if (pending.IsEmpty) return;
                var dead = Health.TryGetComponent(owner, out var health) && health.IsDead != 0;
                var sequence = commands.Length;
                ref var database = ref Database.Value;
                foreach (var request in pending)
                {
                    var modify = database.Modifies[request.ModifyIndex];
                    var index = BuffTriggerUtility.Find(states, request.InstanceId, modify.ModifyId);
                    if (index < 0) continue;
                    var trigger = states[index];
                    trigger.AccumulatedValue += request.Event.Amount;
                    states[index] = trigger;
                    if (modify.MaxTriggerCount > 0 && trigger.TriggerCount >= modify.MaxTriggerCount ||
                        trigger.TriggerCount > 0 && (int)(Tick - trigger.NextTriggerTick) < 0) continue;
                    if (modify.Condition >= 0)
                    {
                        var context = new CombatReadContext
                            { Components = Components, Owner = owner, Event = request.Event };
                        var result = ExpressionEvaluator.Evaluate(ref database.Conditions[modify.Condition],
                            Functions, ref context);
                        if (!result.Succeeded || !result.Value.Bool) continue;
                    }
                    if (modify.Probability < 1f)
                    {
                        var seed = math.hash(new uint4(Tick, (uint)request.Event.Sequence,
                            (uint)request.InstanceId, (uint)modify.ModifyId));
                        var roll = (seed >> 8) * (1f / 16777216f);
                        if (roll >= modify.Probability) continue;
                    }

                    // SkillSimulationSystem already ran. These commands are consumed next gameplay tick.
                    if (!dead)
                        commands.Add(new SkillCastCommand
                        {
                            Sequence = sequence++, SkillId = modify.SkillId, Event = request.Event
                        });
                    else
                    {
                        // This request must outlive the caster. Never resurrect it or target a recycled Entity.
                        if (request.Event.EventType == CombatEventType.None ||
                            !Identities.TryGetComponent(owner, out var identity) ||
                            !Transforms.TryGetComponent(owner, out var transform)) continue;
                        var deferred = Deferred.CreateEntity(sortKey);
                        Deferred.AddComponent(sortKey, deferred, new SkillCastRequest
                        {
                            SkillId = modify.SkillId, Sequence = sequence++, Caster = owner, Event = request.Event,
                            DeathSnapshot = new SkillTargetSnapshot
                            {
                                Unit = owner, Kind = identity.Kind, Position = transform.Position,
                                Forward = transform.Forward()
                            }
                        });
                    }
                    trigger.NextTriggerTick = Tick + (uint)modify.CooldownTicks;
                    if (trigger.TriggerCount < int.MaxValue) trigger.TriggerCount++;
                    states[index] = trigger;
                }
                pending.Clear();
            }
        }
    }
}
