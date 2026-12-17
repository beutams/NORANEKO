using System;
using System.Threading;
using System.Threading.Tasks;
using GameFramework.Event;
using UnityEngine;
using UnityGameFramework.Runtime;

namespace Noraneko.Configuration
{
    public static class GlobalConfig
    {
        public const string AssetName = "Assets/Settings/GlobalConfig.txt";
        private const string InitialLevel = "Level.InitialId";
        private const string MoveSpeedMin = "Stat.MoveSpeed.Min";
        private const string MoveSpeedMax = "Stat.MoveSpeed.Max";
        private const string MaxHealthMin = "Stat.MaxHealth.Min";
        private const string MaxHealthMax = "Stat.MaxHealth.Max";
        private const string DefenseMin = "Stat.Defense.Min";
        private const string DefenseMax = "Stat.Defense.Max";
        private const string HealthRegenMin = "Stat.HealthRegen.Min";
        private const string HealthRegenMax = "Stat.HealthRegen.Max";
        private const string AttackPowerMin = "Stat.AttackPower.Min";
        private const string AttackPowerMax = "Stat.AttackPower.Max";

        public static int GetInitialLevel(int fallback) =>
            GameEntry.GetComponent<ConfigComponent>()?.GetInt(InitialLevel, fallback) ?? fallback;

        public static void GetMoveSpeedLimits(out float minimum, out float maximum)
        {
            var config = GameEntry.GetComponent<ConfigComponent>();
            ReadRange(config, MoveSpeedMin, MoveSpeedMax, 0f, out minimum, out maximum);
        }

        public static void GetHealthDefenseLimits(out float maxHealthMinimum, out float maxHealthMaximum,
            out float defenseMinimum, out float defenseMaximum,
            out float regenMinimum, out float regenMaximum)
        {
            var config = GameEntry.GetComponent<ConfigComponent>();
            ReadRange(config, MaxHealthMin, MaxHealthMax, 1f, out maxHealthMinimum, out maxHealthMaximum);
            ReadRange(config, DefenseMin, DefenseMax, 0f, out defenseMinimum, out defenseMaximum);
            ReadRange(config, HealthRegenMin, HealthRegenMax, 0f, out regenMinimum, out regenMaximum);
        }

        public static void GetAttackPowerLimits(out float minimum, out float maximum)
        {
            var config = GameEntry.GetComponent<ConfigComponent>();
            ReadRange(config, AttackPowerMin, AttackPowerMax, 0f, out minimum, out maximum);
        }

        private static void ReadRange(ConfigComponent config, string minimumKey, string maximumKey,
            float allowedMinimum, out float minimum, out float maximum)
        {
            if (config == null || !config.HasConfig(minimumKey) || !config.HasConfig(maximumKey))
                throw new InvalidOperationException($"全局配置缺少 {minimumKey} 或 {maximumKey}。");

            minimum = config.GetFloat(minimumKey);
            maximum = config.GetFloat(maximumKey);
            if (!float.IsFinite(minimum) || !float.IsFinite(maximum) ||
                minimum < allowedMinimum || maximum < minimum)
                throw new InvalidOperationException($"全局属性范围无效：{minimumKey}、{maximumKey}。要求下限 ≥ {allowedMinimum}、上限 ≥ 下限且数值有限。");
        }

        internal static async Task LoadAsync(CancellationToken cancellation)
        {
            var config = GameEntry.GetComponent<ConfigComponent>();
            var events = GameEntry.GetComponent<EventComponent>();
            if (config == null || events == null) throw new InvalidOperationException("全局配置需要 GF Config 和 Event。");
            if (config.HasConfig(InitialLevel) &&
                config.HasConfig(MoveSpeedMin) && config.HasConfig(MoveSpeedMax) &&
                config.HasConfig(MaxHealthMin) && config.HasConfig(MaxHealthMax) &&
                config.HasConfig(DefenseMin) && config.HasConfig(DefenseMax) &&
                config.HasConfig(HealthRegenMin) && config.HasConfig(HealthRegenMax) &&
                config.HasConfig(AttackPowerMin) && config.HasConfig(AttackPowerMax)) return;

            var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Success(object sender, GameEventArgs args)
            {
                if (((LoadConfigSuccessEventArgs)args).ConfigAssetName == AssetName) result.TrySetResult(null);
            }
            void Failure(object sender, GameEventArgs args)
            {
                var failure = (LoadConfigFailureEventArgs)args;
                if (failure.ConfigAssetName == AssetName) result.TrySetResult(failure.ErrorMessage ?? "未知错误");
            }

            events.Subscribe(LoadConfigSuccessEventArgs.EventId, Success);
            events.Subscribe(LoadConfigFailureEventArgs.EventId, Failure);
            try
            {
                config.ReadData(AssetName);
                var deadline = Time.realtimeSinceStartupAsDouble + 30;
                while (!result.Task.IsCompleted)
                {
                    if (Time.realtimeSinceStartupAsDouble >= deadline) throw new TimeoutException("全局配置读取超时。");
                    await Awaitable.NextFrameAsync(cancellation);
                }
                var error = await result.Task;
                if (error != null) throw new InvalidOperationException($"读取全局配置失败：{error}");
            }
            finally
            {
                if (events != null)
                {
                    events.Unsubscribe(LoadConfigSuccessEventArgs.EventId, Success);
                    events.Unsubscribe(LoadConfigFailureEventArgs.EventId, Failure);
                }
            }
        }
    }
}
