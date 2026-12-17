using System;
using System.Collections.Generic;
using Noraneko.ECS.ComponentAccess;
using Noraneko.Expressions;
using Noraneko.StaticFunctions;
using System.Runtime.InteropServices;
using AOT;
using Unity.Burst;
using Unity.Entities;

namespace Noraneko.BehaviorTrees
{
    public enum BehaviorTreeStatus : byte { Idle, Success, Failure, Running }
    public enum BehaviorActionExit : byte { Success, Failure, Aborted }

    public unsafe struct BehaviorActionCall
    {
        public Entity Entity;
        public float DeltaTime;
        public ExpressionValue* Parameters;
        public int ParameterCount;
    }

    public struct BehaviorActionState
    {
        private byte hasTicked;

        public float Timer;
        public int Step;
        public ExpressionValue Value;

        public bool HasTicked
        {
            get => hasTicked != 0;
            internal set => hasTicked = value ? (byte)1 : (byte)0;
        }
    }

    public readonly struct BehaviorActionParameter
    {
        public readonly string Label;
        public readonly ExpressionValue DefaultValue;

        public BehaviorActionParameter(string label, ExpressionValue defaultValue)
        {
            if (!defaultValue.IsValid) throw new ArgumentException("动作参数的默认值无效。", nameof(defaultValue));
            Label = label;
            DefaultValue = defaultValue;
        }
    }

    [StaticFunctionSet("behavior.action", "BehaviorActions")]
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate BehaviorTreeStatus BehaviorActionTick(ref BehaviorActionCall call, ref BehaviorActionState state);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void BehaviorActionStop(ref BehaviorActionCall call,
        ref BehaviorActionState state, BehaviorActionExit reason);

    public delegate string BehaviorActionValidate(ReadOnlySpan<ExpressionValue> parameters);

    public sealed class BehaviorTreeActionDefinition
    {
        public string Id { get; }
        public string Label { get; }
        public IReadOnlyList<BehaviorActionParameter> Parameters { get; }
        internal BehaviorActionTick Tick { get; }
        internal BehaviorActionStop Stop { get; }
        internal BehaviorActionValidate Validate { get; }

        internal BehaviorTreeActionDefinition(string id, string label, BehaviorActionParameter[] parameters,
            BehaviorActionTick tick, BehaviorActionStop stop, BehaviorActionValidate validate)
        {
            Id = id;
            Label = string.IsNullOrWhiteSpace(label) ? id : label;
            Parameters = Array.AsReadOnly((BehaviorActionParameter[])parameters.Clone());
            Tick = tick;
            Stop = stop;
            Validate = validate;
        }
    }

    public sealed class BehaviorTreeActionRegistry
    {
        private readonly Dictionary<string, BehaviorTreeActionDefinition> actions = new(StringComparer.Ordinal);

        public IEnumerable<BehaviorTreeActionDefinition> Definitions => actions.Values;

        public void Register(string id, string label, BehaviorActionParameter[] parameters, BehaviorActionTick tick,
            BehaviorActionStop stop = null, BehaviorActionValidate validate = null)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("需要动作 ID。", nameof(id));
            if (!IsStatic(tick) || (stop != null && !IsStatic(stop)) || (validate != null && !IsStatic(validate)))
                throw new ArgumentException("行为树动作需要静态回调。", nameof(tick));

            var definition = new BehaviorTreeActionDefinition(id, label, parameters ?? Array.Empty<BehaviorActionParameter>(),
                tick, stop, validate);
            if (!actions.TryAdd(id, definition)) throw new ArgumentException($"动作 {id} 已登记。", nameof(id));
        }

        public bool TryGet(string id, out BehaviorTreeActionDefinition definition) =>
            actions.TryGetValue(id ?? string.Empty, out definition);

        private static bool IsStatic(Delegate callback) =>
            callback != null && callback.Method.IsStatic && callback.GetInvocationList().Length == 1;
    }

    public static class BehaviorTreeBindings
    {
        public const string WaitId = "common.wait";
        public const string SelfSourceSlotId = "self";
        private const string UnitSourceType = "unit";

        public static BehaviorTreeActionRegistry Actions { get; } = CreateActions();
        public static ExpressionRegistry Expressions { get; } = ExpressionRegistry.CreateDefault();
        public static ExpressionSchema Schema { get; } = new(new ExpressionSourceSlot(SelfSourceSlotId, "自己", UnitSourceType));

        static BehaviorTreeBindings() =>
            ComponentAccessRegistry.Default.RegisterGetters(Expressions, UnitSourceType);

        private static BehaviorTreeActionRegistry CreateActions()
        {
            var actions = new BehaviorTreeActionRegistry();
            actions.Register(WaitId, "等待", new[] { new BehaviorActionParameter("秒数", ExpressionValue.FromFloat(1f)) },
                BehaviorActionFunctions.Wait, validate: BehaviorActionFunctions.ValidateWait);
            return actions;
        }
    }

    [BurstCompile]
    [StaticFunction("behavior.action", BehaviorTreeBindings.WaitId, nameof(Wait))]
    public static unsafe class BehaviorActionFunctions
    {
        internal static string ValidateWait(ReadOnlySpan<ExpressionValue> parameters) =>
            parameters[0].Float < 0f ? "等待时间必须大于等于零。" : null;

        [BurstCompile, MonoPInvokeCallback(typeof(BehaviorActionTick))]
        public static BehaviorTreeStatus Wait(ref BehaviorActionCall call, ref BehaviorActionState state)
        {
            if (state.HasTicked) state.Timer += call.DeltaTime;
            return state.Timer >= call.Parameters[0].Float ? BehaviorTreeStatus.Success : BehaviorTreeStatus.Running;
        }
    }
}
