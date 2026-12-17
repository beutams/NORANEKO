using Noraneko.ECS.ComponentAccess;
using Noraneko.Units;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Noraneko.ECS.Attributes
{
    public enum UnitDeathPolicy : byte
    {
        Destroy,
        Keep
    }

    public struct UnitHealthDefense : IComponentData
    {
        public float CurrentHealth;
        public byte InitializeFullHealth;
        public byte IsDead;
        public UnitDeathPolicy DeathPolicy;

        public float BaseMaxHealth;
        public float MaxHealthPercentMultiplier;
        public float MaxHealthFlatBonus;
        public float FinalMaxHealth;

        public float BaseDefense;
        public float DefensePercentMultiplier;
        public float DefenseFlatBonus;
        public float FinalDefense;

        public float BaseRegenPerSecond;
        public float RegenPercentMultiplier;
        public float RegenFlatBonus;
        public float FinalRegenPerSecond;
    }

    [DisallowMultipleComponent]
    [AddComponentMenu("Noraneko/Authoring/" + nameof(UnitHealthDefenseAuthoring))]
    [UnitConfig("生命防御组件")]
    public sealed class UnitHealthDefenseAuthoring : MonoBehaviour
    {
        [UnitConfig("基础生命上限"), SerializeField, Min(0f)] private float baseMaxHealth = 100f;
        [UnitConfig("基础防御"), SerializeField, Min(0f)] private float baseDefense;
        [UnitConfig("基础每秒生命恢复"), SerializeField, Min(0f)] private float baseRegenPerSecond;
        [UnitConfig("死亡策略"), SerializeField] private UnitDeathPolicy deathPolicy = UnitDeathPolicy.Destroy;

        [ComponentGet("health.current", "当前生命")]
        public static float GetCurrentHealth(in UnitHealthDefense health) => health.CurrentHealth;

        [ComponentSet("health.current", "当前生命")]
        public static bool SetCurrentHealth(ref UnitHealthDefense health, float value)
        {
            if (!math.isfinite(value) || (health.IsDead != 0 && value > 0f)) return false;
            health.CurrentHealth = math.clamp(value, 0f, math.max(0f, health.FinalMaxHealth));
            health.InitializeFullHealth = 0;
            return true;
        }

        [ComponentGet("health.isDead", "已确认死亡")]
        public static bool GetIsDead(in UnitHealthDefense health) => health.IsDead != 0;

        [ComponentGet("health.maximum", "生命上限")]
        public static float GetMaxHealth(in UnitHealthDefense health) => health.FinalMaxHealth;

        [ComponentGet("health.regeneration", "每秒生命回复")]
        public static float GetHealthRegeneration(in UnitHealthDefense health) => health.FinalRegenPerSecond;

        [ComponentGet("defense.value", "最终防御")]
        public static float GetDefense(in UnitHealthDefense health) => health.FinalDefense;

        private sealed class Baker : Baker<UnitHealthDefenseAuthoring>
        {
            public override void Bake(UnitHealthDefenseAuthoring authoring)
            {
                if (!IsValid(authoring.baseMaxHealth) || !IsValid(authoring.baseDefense) ||
                    !IsValid(authoring.baseRegenPerSecond))
                {
                    Debug.LogError("生命上限、防御和每秒回复的基础值必须为非负有限数值。", authoring);
                    return;
                }

                var initialMaxHealth = math.max(1f, authoring.baseMaxHealth);

                AddComponent<Death.UnitDeathSource>(GetEntity(TransformUsageFlags.Dynamic));
                AddComponent(GetEntity(TransformUsageFlags.Dynamic), new UnitHealthDefense
                {
                    CurrentHealth = initialMaxHealth,
                    InitializeFullHealth = 1,
                    DeathPolicy = authoring.deathPolicy,
                    BaseMaxHealth = authoring.baseMaxHealth,
                    MaxHealthPercentMultiplier = 1f,
                    MaxHealthFlatBonus = 0f,
                    FinalMaxHealth = initialMaxHealth,
                    BaseDefense = authoring.baseDefense,
                    DefensePercentMultiplier = 1f,
                    DefenseFlatBonus = 0f,
                    BaseRegenPerSecond = authoring.baseRegenPerSecond,
                    RegenPercentMultiplier = 1f,
                    RegenFlatBonus = 0f
                });
            }

            private static bool IsValid(float baseValue) => math.isfinite(baseValue) && baseValue >= 0f;
        }
    }
}
