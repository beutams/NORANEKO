using System;
using System.Collections.Generic;
using Unity.Collections;

namespace Noraneko.Expressions
{
    public readonly struct ExpressionSourceSlot
    {
        public string Id { get; }
        public string Label { get; }
        public string SourceType { get; }

        public ExpressionSourceSlot(string id, string label, string sourceType)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("需要上下文槽 ID。", nameof(id));
            if (string.IsNullOrWhiteSpace(sourceType)) throw new ArgumentException("需要数据源类型。", nameof(sourceType));
            Id = id;
            Label = string.IsNullOrWhiteSpace(label) ? id : label;
            SourceType = sourceType;
        }
    }

    public sealed class ExpressionSchema
    {
        public static ExpressionSchema Empty { get; } = new();

        private readonly Dictionary<string, int> slotIndices = new(StringComparer.Ordinal);
        public IReadOnlyList<ExpressionSourceSlot> Slots { get; }

        public ExpressionSchema(params ExpressionSourceSlot[] slots)
        {
            if (slots == null) throw new ArgumentNullException(nameof(slots));
            var copy = (ExpressionSourceSlot[])slots.Clone();
            for (var i = 0; i < copy.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(copy[i].Id) || !slotIndices.TryAdd(copy[i].Id, i))
                    throw new ArgumentException("上下文槽 ID 必须非空且唯一。", nameof(slots));
            }
            Slots = Array.AsReadOnly(copy);
        }

        public bool TryGetSlotIndex(string id, out int index)
        {
            index = -1;
            return id != null && slotIndices.TryGetValue(id, out index);
        }
    }

    public readonly struct GetterBinding
    {
        public readonly FixedString128Bytes GetterId;
        public readonly int GetterIndex;
        public readonly int SourceSlot;
        public readonly ExpressionValueKind ReturnType;
        public readonly AccessArguments Parameters;

        internal GetterBinding(FixedString128Bytes getterId, int getterIndex, int sourceSlot,
            ExpressionValueKind returnType, AccessArguments parameters = default)
        {
            GetterId = getterId;
            GetterIndex = getterIndex;
            SourceSlot = sourceSlot;
            ReturnType = returnType;
            Parameters = parameters;
        }
    }

    public interface IExpressionContext
    {
        bool TryRead(in GetterBinding binding, out ExpressionValue value);
    }

    public struct EmptyExpressionContext : IExpressionContext
    {
        public bool TryRead(in GetterBinding binding, out ExpressionValue value)
        {
            value = default;
            return false;
        }
    }
}
