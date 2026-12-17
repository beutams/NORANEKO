using Noraneko.ECS.StateScripts;
using Unity.Burst;
using Unity.Entities;
using Unity.Jobs;
using Unity.NetCode;

namespace Noraneko.Skills
{
    [WorldSystemFilter(WorldSystemFilterFlags.ClientSimulation | WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(PredictedSimulationSystemGroup))]
    [UpdateBefore(typeof(StateScriptSystem))]
    public partial struct SkillUseSystem : ISystem
    {
        public void OnCreate(ref SystemState state) => state.RequireForUpdate<SkillStaticData>();

        public void OnUpdate(ref SystemState state)
        {
            var database = SystemAPI.GetSingleton<SkillStaticData>().Database;
            state.Dependency = new PrepareJob { Database = database }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        private partial struct PrepareJob : IJobEntity
        {
            public BlobAssetReference<SkillDatabaseBlob> Database;

            private void Execute(ref SkillUseContext current, ref DynamicBuffer<SkillUseRequest> requests)
            {
                if (current.Pending != 0) return;
                while (requests.Length > 0)
                {
                    var request = requests[0];
                    requests.RemoveAt(0);
                    if (!SkillDatabase.TryFindSubgraph(ref Database.Value, request.SkillId, out var graphId))
                        continue;
                    current.SkillId = request.SkillId;
                    current.SubgraphId = graphId;
                    current.Target = request.Target;
                    current.Direction = request.Direction;
                    current.Pending = 1;
                    return;
                }
            }
        }
    }
}
