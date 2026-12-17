using System.Collections.Generic;
using Noraneko.ECS;
using Noraneko.ECS.ComponentAccess;
using Noraneko.Expressions;
using Noraneko.ECS.Attributes;
using Noraneko.ECS.UnitQuery;
using Noraneko.Levels;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;

namespace Noraneko.Skills
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(GameplaySimulationSystemGroup))]
    [UpdateAfter(typeof(UnitSpatialIndexSystem))]
    public partial struct SkillSimulationSystem : ISystem
    {
        private EntityQuery casts;
        private EntityQuery targets;
        private Entity requestStream;

        public void OnCreate(ref SystemState state)
        {
            casts = state.GetEntityQuery(ComponentType.ReadOnly<SkillCastRequest>());
            targets = state.GetEntityQuery(ComponentType.ReadOnly<UnitIdentity>(),
                ComponentType.ReadOnly<UnitHealthDefense>(),
                ComponentType.ReadOnly<LocalTransform>());
            requestStream = state.EntityManager.CreateEntity(typeof(SkillEffectRequestStream),
                typeof(ProjectileSpawnRequest), typeof(DamageRequest));
            state.EntityManager.SetName(requestStream, "Skill Effect Requests");
            state.RequireForUpdate<SkillStaticData>();
            state.RequireForUpdate<GetSetRegistrySingleton>();
            state.RequireForUpdate<LevelWorldState>();
            state.RequireForUpdate<UnitSpatialIndex>();
        }

        public void OnUpdate(ref SystemState state)
        {
            using var legacyRequests = casts.ToComponentDataArray<SkillCastRequest>(Allocator.TempJob);
            if (legacyRequests.Length > 0) state.EntityManager.DestroyEntity(casts);
            var projectiles = state.EntityManager.GetBuffer<ProjectileSpawnRequest>(requestStream);
            var damage = state.EntityManager.GetBuffer<DamageRequest>(requestStream);
            projectiles.Clear();
            damage.Clear();

            using var queued = new NativeQueue<SkillCastRequest>(Allocator.TempJob);
            var gatherCommands = new GatherCastCommandsJob
            {
                Writer = queued.AsParallelWriter()
            }.ScheduleParallel(state.Dependency);
            gatherCommands.Complete();
            using var requests = new NativeList<SkillCastRequest>(legacyRequests.Length + queued.Count,
                Allocator.TempJob);
            requests.AddRange(legacyRequests);
            while (queued.TryDequeue(out var command)) requests.Add(command);
            if (requests.Length == 0) return;
            requests.AsArray().Sort(new CastRequestComparer());

            using var targetData = new NativeList<SkillTargetSnapshot>(targets.CalculateEntityCount(), Allocator.TempJob);
            using var searchResults = new NativeList<Entity>(16, Allocator.TempJob);
            using var pending = new NativeList<SkillActionFrame>(16, Allocator.TempJob);
            using var projectileOutput = new NativeList<ProjectileSpawnRequest>(16, Allocator.TempJob);
            using var damageOutput = new NativeList<DamageRequest>(16, Allocator.TempJob);

            var index = SystemAPI.GetSingleton<UnitSpatialIndex>();
            var unitView = UnitQueryUtility.CreateView(in index,
                SystemAPI.GetSingletonBuffer<UnitQuadNode>(true),
                SystemAPI.GetSingletonBuffer<UnitSpatialEntry>(true));
            var handlers = SystemAPI.GetSingletonBuffer<SkillHandlerPointer>(true).AsNativeArray();
            var data = SystemAPI.GetSingleton<SkillStaticData>();
            var registry = SystemAPI.GetSingleton<GetSetRegistrySingleton>();
            var database = data.Database;
            var budget = SystemAPI.TryGetSingleton<SkillDispatchBudget>(out var configured)
                ? math.max(1, configured.MaxActionsPerCast) : 1024;
            var levelId = SystemAPI.GetSingleton<LevelWorldState>().InstanceId;

            var gatherHandle = new GatherTargetsJob
            {
                Writer = targetData.AsParallelWriter()
            }.ScheduleParallel(targets, state.Dependency);
            var executeHandle = new ExecuteSkillsJob
            {
                Requests = requests.AsArray(),
                Database = database,
                Functions = data.Functions,
                Components = NativeComponentExpressionContext.Create(ref state, in registry, 0),
                Handlers = handlers,
                UnitView = unitView,
                Targets = targetData,
                SearchResults = searchResults,
                Pending = pending,
                Projectiles = projectileOutput,
                Damage = damageOutput,
                ProjectileBuffer = projectiles,
                DamageBuffer = damage,
                LevelInstanceId = levelId,
                MaxActionsPerCast = budget
            }.Schedule(gatherHandle);

            // Both buffers must be ready for any later system in this gameplay tick.
            executeHandle.Complete();
            state.Dependency = executeHandle;
        }

        [BurstCompile]
        private partial struct GatherCastCommandsJob : IJobEntity
        {
            public NativeQueue<SkillCastRequest>.ParallelWriter Writer;

            private void Execute(Entity entity, ref DynamicBuffer<SkillCastCommand> commands)
            {
                for (var i = 0; i < commands.Length; i++)
                {
                    var command = commands[i];
                    Writer.Enqueue(new SkillCastRequest
                    {
                        SkillId = command.SkillId,
                        Sequence = command.Sequence,
                        Caster = entity,
                        Event = command.Event,
                        Direction = command.Direction
                    });
                }
                commands.Clear();
            }
        }

        private struct CastRequestComparer : IComparer<SkillCastRequest>
        {
            public int Compare(SkillCastRequest left, SkillCastRequest right)
            {
                var value = left.Caster.Index.CompareTo(right.Caster.Index);
                if (value != 0) return value;
                value = left.Caster.Version.CompareTo(right.Caster.Version);
                if (value != 0) return value;
                value = left.Sequence.CompareTo(right.Sequence);
                if (value != 0) return value;
                value = left.SkillId.CompareTo(right.SkillId);
                if (value != 0) return value;
                value = left.Event.Sequence.CompareTo(right.Event.Sequence);
                if (value != 0) return value;
                value = left.Direction.x.CompareTo(right.Direction.x);
                if (value != 0) return value;
                value = left.Direction.y.CompareTo(right.Direction.y);
                return value != 0 ? value : left.Direction.z.CompareTo(right.Direction.z);
            }
        }

        public void OnDestroy(ref SystemState state)
        {
            state.Dependency.Complete();
            if (state.EntityManager.Exists(requestStream))
                state.EntityManager.DestroyEntity(requestStream);
        }

        [BurstCompile]
        private partial struct GatherTargetsJob : IJobEntity
        {
            public NativeList<SkillTargetSnapshot>.ParallelWriter Writer;

            private void Execute(Entity entity, in UnitIdentity identity, in UnitHealthDefense health,
                in LocalTransform transform)
            {
                if (health.IsDead != 0 || health.CurrentHealth <= 0f) return;
                Writer.AddNoResize(new SkillTargetSnapshot
                {
                    Unit = entity,
                    Kind = identity.Kind,
                    CurrentHealth = health.CurrentHealth,
                    Position = transform.Position,
                    Forward = transform.Forward()
                });
            }
        }

        private struct TargetComparer : IComparer<SkillTargetSnapshot>
        {
            public int Compare(SkillTargetSnapshot left, SkillTargetSnapshot right)
            {
                if (left.Unit.Index < right.Unit.Index) return -1;
                if (left.Unit.Index > right.Unit.Index) return 1;
                if (left.Unit.Version < right.Unit.Version) return -1;
                if (left.Unit.Version > right.Unit.Version) return 1;
                return 0;
            }
        }

        [BurstCompile]
        private unsafe struct ExecuteSkillsJob : IJob
        {
            [ReadOnly] public NativeArray<SkillCastRequest> Requests;
            [ReadOnly] public NativeArray<FunctionPointer<ExpressionFunction>> Functions;
            [ReadOnly] public NativeComponentExpressionContext Components;
            [ReadOnly] public BlobAssetReference<SkillDatabaseBlob> Database;
            [ReadOnly] public NativeArray<SkillHandlerPointer> Handlers;
            [ReadOnly] public UnitQueryView UnitView;
            public NativeList<SkillTargetSnapshot> Targets;
            public NativeList<Entity> SearchResults;
            public NativeList<SkillActionFrame> Pending;
            public NativeList<ProjectileSpawnRequest> Projectiles;
            public NativeList<DamageRequest> Damage;
            public DynamicBuffer<ProjectileSpawnRequest> ProjectileBuffer;
            public DynamicBuffer<DamageRequest> DamageBuffer;
            public int LevelInstanceId;
            public int MaxActionsPerCast;

            public void Execute()
            {
                Targets.AsArray().Sort(new TargetComparer());
                var targetArray = Targets.AsArray();
                var targetPointer = targetArray.Length == 0 ? null :
                    (SkillTargetSnapshot*)NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(targetArray);
                var targetMap = new SkillActionRuntime
                {
                    Units = UnitQueryUtility.CreateRawView(in UnitView),
                    Targets = targetPointer,
                    TargetCount = targetArray.Length,
                    SearchResults = SearchResults.GetUnsafeList(),
                    Pending = Pending.GetUnsafeList(),
                    Projectiles = Projectiles.GetUnsafeList(),
                    Damage = Damage.GetUnsafeList(),
                    LevelInstanceId = LevelInstanceId,
                    MaxActionsPerCast = MaxActionsPerCast
                };

                for (var i = 0; i < Requests.Length; i++)
                {
                    var request = Requests[i];
                    if (!SkillDatabase.TryFind(ref Database.Value, request.SkillId, out var entryAction)) continue;
                    if (!targetMap.TryGetTarget(request.Caster, out var caster) || caster.CurrentHealth <= 0)
                    {
                        if (request.Caster == Entity.Null || request.DeathSnapshot.Unit != request.Caster) continue;
                        caster = request.DeathSnapshot;
                    }

                    var direction = math.all(math.isfinite(request.Direction))
                        ? request.Direction : float3.zero;

                    Pending.Clear();
                    targetMap.Overflow = 0;
                    var projectileStart = Projectiles.Length;
                    var damageStart = Damage.Length;
                    Pending.Add(new SkillActionFrame
                    {
                        ActionIndex = entryAction,
                        Caster = request.Caster,
                        Event = request.Event,
                        CasterKind = caster.Kind,
                        Position = caster.Position,
                        Direction = math.normalizesafe(direction, caster.Forward)
                    });

                    var cursor = 0;
                    var executed = 0;
                    while (cursor < Pending.Length && targetMap.Overflow == 0)
                    {
                        if (++executed > MaxActionsPerCast)
                        {
                            targetMap.Overflow = 1;
                            break;
                        }

                        var frame = Pending[cursor++];
                        if (frame.ActionIndex < 0 || frame.ActionIndex >= Database.Value.Actions.Length)
                            continue;
                        var action = Database.Value.Actions[frame.ActionIndex];
                        if (action.HandlerId < 0 || action.HandlerId >= Handlers.Length)
                            continue;
                        var parameters = action.Parameters;
                        if (action.AmountExpression >= 0)
                        {
                            var context = new CombatReadContext
                                { Owner = frame.Caster, Event = frame.Event, Components = Components };
                            var value = ExpressionEvaluator.Evaluate(ref Database.Value.Expressions[action.AmountExpression],
                                Functions, ref context);
                            if (!value.Succeeded || value.Value.Float <= 0f) continue;
                            parameters.Scalars[0] = value.Value.Float;
                        }
                        Handlers[action.HandlerId].Value.Invoke(ref parameters, ref frame, &targetMap);
                    }

                    if (targetMap.Overflow != 0)
                    {
                        Projectiles.ResizeUninitialized(projectileStart);
                        Damage.ResizeUninitialized(damageStart);
                    }
                }

                for (var i = 0; i < Projectiles.Length; i++)
                    ProjectileBuffer.Add(Projectiles[i]);
                for (var i = 0; i < Damage.Length; i++)
                    DamageBuffer.Add(Damage[i]);
            }
        }
    }
}
