using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Noraneko.ECS.UnitQuery;
using Noraneko.StaticFunctions;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Properties;
using Unity.Serialization.Json;

namespace Noraneko.Skills
{
    [Serializable, GeneratePropertyBag]
    public abstract class SkillAction
    {
        public int actionId;
        public abstract string ActionType { get; }
        internal abstract SkillActionParameters Compile();
    }

    [StaticFunctionSet("skill.execute", "SkillActions"), UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public unsafe delegate void SkillActionExecute(ref SkillActionParameters parameters, ref SkillActionFrame frame,
        SkillActionRuntime* runtime);

    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class SkillActionTypeAttribute : Attribute
    {
        public readonly string Id;

        public SkillActionTypeAttribute(string id) => Id = id;
    }

    internal sealed class SkillActionHandler
    {
        private static readonly Lazy<Dictionary<string, SkillActionHandler>> Registry = new(Discover);
        private readonly ReadSkillAction read;
        private readonly SkillActionExecute executor;
        private FunctionPointer<SkillActionExecute> pointer;
        public int Index { get; }

        private SkillActionHandler(Type type, int index, SkillActionExecute execute)
        {
            var parser = type.GetMethod("Read", BindingFlags.Public | BindingFlags.Static) ??
                throw new InvalidOperationException($"技能行为 {type.Name} 缺少静态 Read。");
            read = (ReadSkillAction)parser.CreateDelegate(typeof(ReadSkillAction));
            Index = index;
            executor = execute;
        }

        private static Dictionary<string, SkillActionHandler> Discover()
        {
            var handlers = new Dictionary<string, SkillActionHandler>(StringComparer.Ordinal);
            var functions = GeneratedStaticFunctionBindings.SkillActions;
            var types = typeof(SkillAction).Assembly.GetTypes()
                .Where(type => !type.IsAbstract && typeof(SkillAction).IsAssignableFrom(type))
                .Select(type => (type, attribute: type.GetCustomAttribute<SkillActionTypeAttribute>()))
                .Where(item => item.attribute != null)
                .OrderBy(item => item.attribute.Id, StringComparer.Ordinal);
            foreach (var item in types)
            {
                var index = functions.IndexOf(item.attribute.Id);
                var execute = functions.Get(index);
                if (execute.Method.DeclaringType != item.type)
                    throw new InvalidOperationException($"技能行为 {item.attribute.Id} 的 Execute 与声明类型不一致。");
                if (!handlers.TryAdd(item.attribute.Id, new SkillActionHandler(item.type, index, execute)))
                    throw new InvalidOperationException($"技能行为类型重复：{item.attribute.Id}。");
            }
            if (handlers.Count != functions.Count)
                throw new InvalidOperationException("技能行为函数集与技能行为类型数量不一致。");
            return handlers;
        }

        public static SkillActionHandler Find(string id) =>
            Registry.Value.TryGetValue(id, out var handler) ? handler :
                throw new FormatException($"未知技能行为类型：{id}。");

        public static void Populate(DynamicBuffer<SkillHandlerPointer> buffer)
        {
            buffer.ResizeUninitialized(Registry.Value.Count);
            foreach (var handler in Registry.Value.Values)
            {
                if (!handler.pointer.IsCreated)
                    handler.pointer = BurstCompiler.CompileFunctionPointer(handler.executor);
                buffer[handler.Index] = new SkillHandlerPointer { Value = handler.pointer };
            }
        }

        private delegate SkillAction ReadSkillAction(in JsonDeserializationContext<SkillAction> context);

        public SkillAction Read(in JsonDeserializationContext<SkillAction> context) => read(context);
    }

    public struct SkillActionParameters
    {
        public int NextAction;
        public FixedList32Bytes<int> Integers;
        public FixedList32Bytes<float> Scalars;
    }

    public struct SkillActionFrame
    {
        public Entity Caster;
        public Entity Target;
        public ECS.CombatEventContext Event;
        public float3 Position;
        public float3 Direction;
        public UnitIdentityKind CasterKind;
        public int ActionIndex;
    }

    public enum SkillTargetFilter : byte
    {
        Any,
        Enemy,
        Ally
    }

    public struct SkillTargetSnapshot
    {
        public Entity Unit;
        public UnitIdentityKind Kind;
        public float CurrentHealth;
        public float3 Position;
        public float3 Forward;
    }

    // Only blittable pointers cross the Burst function-pointer boundary.
    public unsafe struct SkillActionRuntime
    {
        public UnitQueryRawView Units;
        [NativeDisableUnsafePtrRestriction] public SkillTargetSnapshot* Targets;
        public int TargetCount;
        [NativeDisableUnsafePtrRestriction] public UnsafeList<Entity>* SearchResults;
        [NativeDisableUnsafePtrRestriction] public UnsafeList<SkillActionFrame>* Pending;
        [NativeDisableUnsafePtrRestriction] public UnsafeList<ProjectileSpawnRequest>* Projectiles;
        [NativeDisableUnsafePtrRestriction] public UnsafeList<DamageRequest>* Damage;
        public int LevelInstanceId;
        public int MaxActionsPerCast;
        public byte Overflow;

        public void EnqueueNext(in SkillActionFrame frame)
        {
            if (Pending->Length >= MaxActionsPerCast)
            {
                Overflow = 1;
                return;
            }
            Pending->Add(frame);
        }

        public bool TryGetTarget(Entity unit, out SkillTargetSnapshot snapshot)
        {
            var low = 0;
            var high = TargetCount - 1;
            while (low <= high)
            {
                var middle = low + ((high - low) >> 1);
                var current = Targets[middle];
                if (current.Unit.Index == unit.Index && current.Unit.Version == unit.Version)
                {
                    snapshot = current;
                    return true;
                }
                if (current.Unit.Index < unit.Index ||
                    (current.Unit.Index == unit.Index && current.Unit.Version < unit.Version))
                    low = middle + 1;
                else high = middle - 1;
            }
            snapshot = default;
            return false;
        }
    }
}
