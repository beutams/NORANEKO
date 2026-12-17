using System;
using Noraneko.Expressions;
using Unity.Burst;
using Noraneko.Skills;
using System.Threading;
using System.Threading.Tasks;
using Noraneko.Buffs;
using Noraneko.Resource;
using Unity.Collections;
using Unity.Entities;
using UnityGameFramework.Runtime;
using Entity = Unity.Entities.Entity;
using GameEntry = UnityGameFramework.Runtime.GameEntry;

namespace Noraneko.ECS.Buffs
{
    internal sealed class BuffInitializationRequest : IComponentData
    {
        public Buff[] Rows;
        public TaskCompletionSource<bool> Completion;
    }

    public static class BuffRuntimeSetup
    {
        public static async Task InitializeAsync(World world, CancellationToken cancellation)
        {
            var table = await DataTableLoader<Buff>.LoadAsync(GameEntry.GetComponent<DataTableComponent>(),
                Buff.AssetName, cancellation);
            cancellation.ThrowIfCancellationRequested();
            if (!world.IsCreated) throw new InvalidOperationException("Buff 初始化需要有效的 Server World。");
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entity = world.EntityManager.CreateEntity();
            world.EntityManager.AddComponentObject(entity, new BuffInitializationRequest
            {
                Rows = table.GetAllDataRows(), Completion = completion
            });
            using var registration = cancellation.Register(() => completion.TrySetCanceled(cancellation));
            await completion.Task;
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    public partial class BuffInitializationSystem : SystemBase
    {
        private EntityQuery requests;
        private NativeArray<FunctionPointer<ExpressionFunction>> ownedFunctions;
        private BlobAssetReference<BuffDatabaseBlob> ownedDatabase;

        protected override void OnCreate()
        {
            requests = GetEntityQuery(ComponentType.ReadOnly<BuffInitializationRequest>());
            RequireForUpdate(requests);
        }

        protected override void OnUpdate()
        {
            using var entities = requests.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var request = EntityManager.GetComponentObject<BuffInitializationRequest>(entity);
                EntityManager.DestroyEntity(entity);
                if (request.Completion.Task.IsCompleted) continue;
                try
                {
                    if (!ownedDatabase.IsCreated)
                    {
                        var expressions = new CombatExpressionBuilder();
                        var skills = SystemAPI.GetSingleton<SkillStaticData>().Database;
                        var database = BuffDatabase.Build(request.Rows, ref skills.Value, expressions);
                        var singleton = Entity.Null;
                        try
                        {
                            singleton = EntityManager.CreateEntity(typeof(BuffStaticData));
                            ownedFunctions = expressions.BuildFunctions();
                            EntityManager.SetComponentData(singleton, new BuffStaticData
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
                catch (Exception exception) { request.Completion.TrySetException(exception); }
            }
        }

        protected override void OnDestroy()
        {
            EntityManager.CompleteAllTrackedJobs();
            if (ownedDatabase.IsCreated) ownedDatabase.Dispose();
            if (ownedFunctions.IsCreated) ownedFunctions.Dispose();
            using var entities = requests.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
                EntityManager.GetComponentObject<BuffInitializationRequest>(entity).Completion.TrySetCanceled();
        }
    }
}
