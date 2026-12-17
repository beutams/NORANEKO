using System;
using System.Globalization;
using Unity.Collections;
using Unity.Mathematics;

namespace Noraneko.Expressions
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class IgnoreAssignmentValueAttribute : Attribute { }

    // The compiler packs static call arguments once. No managed strings or enum parsing in jobs.
    public struct AccessArguments
    {
        internal FixedString64Bytes Text0;
        internal FixedString64Bytes Text1;
        internal FixedList32Bytes<int> Scalars;
        internal byte TextCount;
        public bool IgnoreValue;
    }

    public readonly struct AccessParameter
    {
        public readonly string Name;
        public readonly Type Type;
        public readonly string IgnoreValueWhen;

        public AccessParameter(string name, Type type, string ignoreValueWhen = null)
        {
            Name = name;
            Type = type;
            IgnoreValueWhen = ignoreValueWhen;
        }

        public string Default => Type.IsEnum ? Enum.GetNames(Type)[0] :
            Type == typeof(bool) ? "False" : Type == typeof(FixedString64Bytes) ? string.Empty : "0";

        public static bool TryBind(AccessParameter[] parameters, string[] inputs,
            out AccessArguments result, out string error)
        {
            result = default;
            error = null;
            if ((inputs?.Length ?? 0) > parameters.Length)
            {
                error = "参数数量与当前函数签名不匹配。";
                return false;
            }
            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                var text = i < (inputs?.Length ?? 0) ? inputs[i] : parameter.Default;
                var type = parameter.Type;
                if (type == typeof(FixedString64Bytes))
                {
                    FixedString64Bytes key = default;
                    if (string.IsNullOrEmpty(text) || key.CopyFrom(text) != CopyError.None)
                    {
                        error = $"{parameter.Name} 不能为空或超过 {FixedString64Bytes.UTF8MaxLengthInBytes} 个 UTF-8 字节。";
                        return false;
                    }
                    if (result.TextCount++ == 0) result.Text0 = key;
                    else result.Text1 = key;
                    continue;
                }

                int bits;
                if (type.IsEnum && text != null && Enum.IsDefined(type, text))
                {
                    bits = Convert.ToInt32(Enum.Parse(type, text));
                    if (text == parameter.IgnoreValueWhen) result.IgnoreValue = true;
                }
                else if (type == typeof(bool) && bool.TryParse(text, out var flag)) bits = flag ? 1 : 0;
                else if (type == typeof(float) && float.TryParse(text, NumberStyles.Float,
                             CultureInfo.InvariantCulture, out var number) && math.isfinite(number))
                    bits = math.asint(number);
                else if (type == typeof(int) && int.TryParse(text, NumberStyles.Integer,
                             CultureInfo.InvariantCulture, out var integer)) bits = integer;
                else
                {
                    error = $"{parameter.Name} 需要有效的 {type.Name} 参数。";
                    return false;
                }
                result.Scalars.Add(bits);
            }
            return true;
        }
    }
}
