using System;
using Noraneko.Expressions;
using Unity.Burst;
using Unity.Collections;
using System.Threading;
using System.Threading.Tasks;
using Noraneko.Resource;
using Unity.Entities;
using UnityGameFramework.Runtime;
using Entity = Unity.Entities.Entity;
using GameEntry = UnityGameFramework.Runtime.GameEntry;

namespace Noraneko.Skills
{
    internal sealed class SkillInitializationRequest : IComponentData
    {
        public Skill[] Rows;
        public TaskCompletionSource<bool> Completion;
    }

    internal static class SkillRuntimeSetup
    {
        public static async Task InitializeAsync(World world, CancellationToken cancellation)
        {
            var table = await DataTableLoader<Skill>.LoadAsync(GameEntry.GetComponent<DataTableComponent>(),
                Skill.AssetName, cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (!world.IsCreated) throw new InvalidOperationException("技能初始化需要有效的 World。");

            var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var manager = world.EntityManager;
            var request = manager.CreateEntity();
            manager.AddComponentObject(request, new SkillInitializationRequest { Rows = table.GetAllDataRows(), Completion = result });
            using var registration = cancellation.Register(() => result.TrySetCanceled(cancellation));
            await result.Task;
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation | WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    public partial class SkillInitializationSystem : SystemBase
    {
        private EntityQuery requests;
        private NativeArray<FunctionPointer<ExpressionFunction>> ownedFunctions;
        private BlobAssetReference<SkillDatabaseBlob> ownedDatabase;

        protected override void OnCreate()
        {
            requests = GetEntityQuery(ComponentType.ReadOnly<SkillInitializationRequest>());
            RequireForUpdate(requests);
        }

        protected override void OnUpdate()
        {
            using var entities = requests.ToEntityArray(Unity.Collections.Allocator.Temp);
            foreach (var entity in entities)
            {
                var request = EntityManager.GetComponentObject<SkillInitializationRequest>(entity);
                EntityManager.DestroyEntity(entity);
                if (request.Completion.Task.IsCompleted) continue;
                try
                {
                    if (!ownedDatabase.IsCreated)
                    {
                        var expressions = new CombatExpressionBuilder();
                        var database = SkillDatabase.Build(request.Rows, expressions);
                        var singleton = Entity.Null;
                        try
                        {
                            singleton = EntityManager.CreateEntity(typeof(SkillStaticData), typeof(SkillHandlerPointer));
                            if ((World.Flags & WorldFlags.GameServer) != 0)
                                SkillActionHandler.Populate(EntityManager.GetBuffer<SkillHandlerPointer>(singleton));
                            ownedFunctions = expressions.BuildFunctions();
                            EntityManager.SetComponentData(singleton, new SkillStaticData
                                { Database = database, Functions = ownedFunctions });
                            ownedDatabase = database;
                        }
                        catch
                        {
                            if (singleton != Entity.Null) EntityManager.DestroyEntity(singleton);
                            if (ownedFunctions.IsCreated) ownedFunctions.Dispose();
                            database.Dispose();
                            throw;
                        }
                    }
                    request.Completion.TrySetResult(true);
                }
                catch (Exception exception)
                {
                    request.Completion.TrySetException(exception);
                }
            }
        }

        protected override void OnDestroy()
        {
            EntityManager.CompleteAllTrackedJobs();
            if (ownedDatabase.IsCreated) ownedDatabase.Dispose();
            if (ownedFunctions.IsCreated) ownedFunctions.Dispose();
            using var entities = requests.ToEntityArray(Unity.Collections.Allocator.Temp);
            foreach (var entity in entities)
                EntityManager.GetComponentObject<SkillInitializationRequest>(entity).Completion.TrySetCanceled();
        }
    }
}
