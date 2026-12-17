using Noraneko.Configuration;
using Unity.Entities;

namespace Noraneko.ECS.Attributes
{
    [WorldSystemFilter(WorldSystemFilterFlags.ServerSimulation)]
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    public sealed partial class AttributeLimitInitializationSystem : SystemBase
    {
        protected override void OnCreate()
        {
            GlobalConfig.GetMoveSpeedLimits(out var minimum, out var maximum);
            GlobalConfig.GetHealthDefenseLimits(out var maxHealthMinimum, out var maxHealthMaximum,
                out var defenseMinimum, out var defenseMaximum,
                out var regenMinimum, out var regenMaximum);
            GlobalConfig.GetAttackPowerLimits(out var attackPowerMinimum, out var attackPowerMaximum);
            var entity = EntityManager.CreateEntity(typeof(AttributeLimits));
            EntityManager.SetName(entity, "Attribute Limits");
            EntityManager.SetComponentData(entity, new AttributeLimits
            {
                MoveSpeedMin = minimum,
                MoveSpeedMax = maximum,
                MaxHealthMin = maxHealthMinimum,
                MaxHealthMax = maxHealthMaximum,
                DefenseMin = defenseMinimum,
                DefenseMax = defenseMaximum,
                HealthRegenMin = regenMinimum,
                HealthRegenMax = regenMaximum,
                AttackPowerMin = attackPowerMinimum,
                AttackPowerMax = attackPowerMaximum
            });
            Enabled = false;
        }

        protected override void OnUpdate() { }
    }
}
