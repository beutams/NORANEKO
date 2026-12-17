using System;
using System.Collections.Generic;
using Noraneko.ECS;
using Noraneko.ECS.ComponentAccess;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace Noraneko.Expressions
{
    public static class CombatExpressions
    {
        public static readonly ExpressionRegistry Registry = ExpressionRegistry.CreateDefault();
        public static readonly ExpressionSchema Schema = new(
            new ExpressionSourceSlot("self", "Self", "unit"),
            new ExpressionSourceSlot("event", "Event", "combat"),
            new ExpressionSourceSlot("event.source", "Event.Source", "unit"),
            new ExpressionSourceSlot("event.target", "Event.Target", "unit"));

        // SS writes its own components in parallel, so it may only read self and the event snapshot.
        public static readonly ExpressionSchema ScriptSchema = new(Schema.Slots[0], Schema.Slots[1]);

        static CombatExpressions()
        {
            foreach (var getter in Enum.GetValues(typeof(CombatGetter)))
            {
                var id = getter.ToString();
                Registry.RegisterGetter(id, id, "combat",
                    getter is CombatGetter.GetEventBuffId or CombatGetter.GetEventBuffStack
                        ? ExpressionValueKind.Int : ExpressionValueKind.Float);
            }
            ComponentAccessRegistry.Default.RegisterGetters(Registry, "unit");
        }

        public static bool Empty(ExpressionConfig config) => config == null ||
            (config.rootId == 0 && (config.nodes == null || config.nodes.Length == 0));
    }

    internal enum CombatGetter
    {
        GetEventAmount, GetEventDamage, GetEventHeal, GetEventMoveDistance, GetEventBuffId, GetEventBuffStack
    }

    internal static class CombatEventGetter
    {
        internal static bool Read(in CombatEventContext evt, int index, out ExpressionValue value)
        {
            value = default;
            if (evt.EventType == CombatEventType.None) return false;
            switch ((CombatGetter)index)
            {
                case CombatGetter.GetEventAmount:
                case CombatGetter.GetEventDamage when evt.EventType == CombatEventType.Damage:
                case CombatGetter.GetEventHeal when evt.EventType == CombatEventType.Heal:
                case CombatGetter.GetEventMoveDistance when evt.EventType == CombatEventType.Move:
                    value = ExpressionValue.FromFloat(evt.Amount);
                    return true;
                case CombatGetter.GetEventBuffId:
                case CombatGetter.GetEventBuffStack:
                    if (evt.EventType != CombatEventType.AddBuff && evt.EventType != CombatEventType.RemoveBuff)
                        return false;
                    value = ExpressionValue.FromInt(index == (int)CombatGetter.GetEventBuffId ? evt.BuffId : evt.StackCount);
                    return true;
                default: return false;
            }
        }
    }

    internal struct CombatReadContext : IExpressionContext
    {
        public NativeComponentExpressionContext Components;
        public CombatEventContext Event;
        public Entity Owner;

        public bool TryRead(in GetterBinding binding, out ExpressionValue value)
        {
            if (binding.SourceSlot == 1) return CombatEventGetter.Read(in Event, binding.GetterIndex, out value);
            Components.Entity = binding.SourceSlot == 2 ? Event.Source :
                binding.SourceSlot == 3 ? Event.Target : Owner;
            Components.SourceSlot = binding.SourceSlot;
            return Components.TryRead(in binding, out value);
        }
    }

    internal struct ScriptEventContext : IExpressionContext
    {
        public NativeComponentReadWriteContext Components;
        public CombatEventContext Event;

        public bool TryRead(in GetterBinding binding, out ExpressionValue value) =>
            binding.SourceSlot == 1 ? CombatEventGetter.Read(in Event, binding.GetterIndex, out value) :
            Components.TryRead(in binding, out value);
    }

    // Instructions live inside their owner's Blob. Function pointers live only for this World.
    public sealed class CombatExpressionBuilder
    {
        private readonly List<ExpressionProgram> programs = new();

        internal int Append(ExpressionConfig config, ExpressionValueKind kind)
        {
            if (CombatExpressions.Empty(config)) return -1;
            programs.Add(ExpressionCompiler.Compile(config, CombatExpressions.Registry, CombatExpressions.Schema, kind));
            return programs.Count - 1;
        }

        internal void Write(BlobBuilder builder, ref BlobArray<ExpressionProgramBlob> array)
        {
            var output = builder.Allocate(ref array, programs.Count);
            var offset = 0;
            for (var i = 0; i < programs.Count; i++)
            {
                var program = programs[i];
                ref var target = ref output[i];
                builder.Construct(ref target.Instructions, program.Instructions);
                builder.Construct(ref target.Getters, program.Getters);
                builder.Construct(ref target.Constants, program.Constants);
                target.StackSize = program.StackSize;
                target.FunctionOffset = offset;
                offset += program.Functions.Length;
            }
        }

        internal NativeArray<FunctionPointer<ExpressionFunction>> BuildFunctions()
        {
            var functions = new List<FunctionPointer<ExpressionFunction>>();
            foreach (var program in programs)
                foreach (var fn in program.Functions)
                    functions.Add(BurstCompiler.CompileFunctionPointer(fn));
            return new NativeArray<FunctionPointer<ExpressionFunction>>(functions.ToArray(), Allocator.Persistent);
        }
    }
}
