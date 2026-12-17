using System;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Properties;

namespace Noraneko.Expressions
{
    public enum ExpressionNodeKind : byte { Constant, Getter, Call }
    public enum ExpressionValueKind : byte { Invalid, Float, Bool, Int, Float2, Float3, Float4, String }

    [Serializable, GeneratePropertyBag]
    public struct ExpressionValue
    {
        public ExpressionValueKind kind;
        public float number;
        public int integer;
        public float4 vector;
        [NonSerialized] private FixedString64Bytes text;
        public FixedString64Bytes String => text;

        public static ExpressionValue FromString(FixedString64Bytes value) =>
            new() { kind = ExpressionValueKind.String, text = value };

        public ExpressionValueKind Kind => kind;
        public float Float => number;
        public bool Bool => number != 0f;
        public int Int => integer;
        public float2 Float2 => vector.xy;
        public float3 Float3 => vector.xyz;
        public float4 Float4 => vector;

        public static ExpressionValue FromFloat(float value) =>
            new() { kind = ExpressionValueKind.Float, number = value };

        public static ExpressionValue FromBool(bool value) =>
            new() { kind = ExpressionValueKind.Bool, number = value ? 1f : 0f };

        public static ExpressionValue FromInt(int value) =>
            new() { kind = ExpressionValueKind.Int, integer = value };

        public static ExpressionValue FromFloat2(float2 value) =>
            new() { kind = ExpressionValueKind.Float2, vector = new float4(value.x, value.y, 0f, 0f) };

        public static ExpressionValue FromFloat3(float3 value) =>
            new() { kind = ExpressionValueKind.Float3, vector = new float4(value.x, value.y, value.z, 0f) };

        public static ExpressionValue FromFloat4(float4 value) =>
            new() { kind = ExpressionValueKind.Float4, vector = value };

        internal bool IsValid => Kind switch
        {
            ExpressionValueKind.String => true,
            ExpressionValueKind.Float => math.isfinite(number),
            ExpressionValueKind.Bool => number == 0f || number == 1f,
            ExpressionValueKind.Int => true,
            ExpressionValueKind.Float2 => math.all(math.isfinite(vector.xy)),
            ExpressionValueKind.Float3 => math.all(math.isfinite(vector.xyz)),
            ExpressionValueKind.Float4 => math.all(math.isfinite(vector)),
            _ => false
        };
    }

    [Serializable, GeneratePropertyBag]
    public sealed class ExpressionConfig
    {
        public int rootId;
        public ExpressionNodeConfig[] nodes = Array.Empty<ExpressionNodeConfig>();

        public static ExpressionConfig CreateConstant(ExpressionValue value) => new()
        {
            rootId = 1,
            nodes = new[] { new ExpressionNodeConfig { id = 1, kind = ExpressionNodeKind.Constant, constant = value,
                stringConstant = value.Kind == ExpressionValueKind.String ? value.String.ToString() : null } }
        };
    }

    [Serializable, GeneratePropertyBag]
    public sealed class ExpressionNodeConfig
    {
        public int id;
        public ExpressionNodeKind kind;
        public ExpressionValue constant;
        public string stringConstant;
        public string symbolId;
        public string sourceSlot;
        public string[] accessParameters = Array.Empty<string>();
        public int[] arguments = Array.Empty<int>();
    }
}
