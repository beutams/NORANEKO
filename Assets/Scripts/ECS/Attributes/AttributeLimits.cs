using Unity.Entities;

namespace Noraneko.ECS.Attributes
{
    public struct AttributeLimits : IComponentData
    {
        public float MoveSpeedMin;
        public float MoveSpeedMax;
        public float MaxHealthMin;
        public float MaxHealthMax;
        public float DefenseMin;
        public float DefenseMax;
        public float HealthRegenMin;
        public float HealthRegenMax;
        public float AttackPowerMin;
        public float AttackPowerMax;
    }
}
