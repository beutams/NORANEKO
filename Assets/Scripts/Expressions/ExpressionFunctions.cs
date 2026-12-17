using AOT;
using Unity.Burst;
using Unity.Collections;

namespace Noraneko.Expressions
{
    [BurstCompile]
    public static class ExpressionFunctions
    {
        internal static void RegisterDefaults(ExpressionRegistry registry)
        {
            registry.RegisterFunction("compare.greater", "大于", ExpressionValueKind.Bool, GreaterThan,
                ExpressionValueKind.Float, ExpressionValueKind.Float);
            registry.RegisterFunction("compare.less", "小于", ExpressionValueKind.Bool, LessThan,
                ExpressionValueKind.Float, ExpressionValueKind.Float);
            registry.RegisterFunction("compare.greaterOrEqual", "大于等于", ExpressionValueKind.Bool, GreaterOrEqual,
                ExpressionValueKind.Float, ExpressionValueKind.Float);
            registry.RegisterFunction("compare.lessOrEqual", "小于等于", ExpressionValueKind.Bool, LessOrEqual,
                ExpressionValueKind.Float, ExpressionValueKind.Float);
            registry.RegisterFunction("compare.equal.float", "等于（数值）", ExpressionValueKind.Bool, EqualFloat,
                ExpressionValueKind.Float, ExpressionValueKind.Float);
            registry.RegisterFunction("compare.notEqual.float", "不等于（数值）", ExpressionValueKind.Bool, NotEqualFloat,
                ExpressionValueKind.Float, ExpressionValueKind.Float);
            registry.RegisterFunction("compare.equal.bool", "等于（布尔）", ExpressionValueKind.Bool, EqualBool,
                ExpressionValueKind.Bool, ExpressionValueKind.Bool);
            registry.RegisterFunction("compare.notEqual.bool", "不等于（布尔）", ExpressionValueKind.Bool, NotEqualBool,
                ExpressionValueKind.Bool, ExpressionValueKind.Bool);
            registry.RegisterFunction("compare.equal.string", "等于（字符串）", ExpressionValueKind.Bool, EqualString,
                ExpressionValueKind.String, ExpressionValueKind.String);
            registry.RegisterFunction("compare.notEqual.string", "不等于（字符串）", ExpressionValueKind.Bool, NotEqualString,
                ExpressionValueKind.String, ExpressionValueKind.String);
            registry.RegisterFunction("logic.isTrue", "为真", ExpressionValueKind.Bool, IsTrue,
                ExpressionValueKind.Bool);
            registry.RegisterFunction("logic.isFalse", "为假", ExpressionValueKind.Bool, IsFalse,
                ExpressionValueKind.Bool);
            registry.RegisterFunction("logic.and", "且", ExpressionValueKind.Bool, And,
                ExpressionEvaluationMode.And, ExpressionValueKind.Bool, ExpressionValueKind.Bool);
            registry.RegisterFunction("logic.or", "或", ExpressionValueKind.Bool, Or,
                ExpressionEvaluationMode.Or, ExpressionValueKind.Bool, ExpressionValueKind.Bool);
            registry.RegisterFunction("math.add", "加法", ExpressionValueKind.Float, Add,
                ExpressionValueKind.Float, ExpressionValueKind.Float);
            registry.RegisterFunction("math.subtract", "减法", ExpressionValueKind.Float, Subtract,
                ExpressionValueKind.Float, ExpressionValueKind.Float);
            registry.RegisterFunction("math.multiply", "乘法", ExpressionValueKind.Float, Multiply,
                ExpressionValueKind.Float, ExpressionValueKind.Float);
            registry.RegisterFunction("math.divide", "除法", ExpressionValueKind.Float, Divide,
                ExpressionValueKind.Float, ExpressionValueKind.Float);
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus EqualString(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromBool(arguments[0].String.Equals(arguments[1].String));
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus NotEqualString(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromBool(!arguments[0].String.Equals(arguments[1].String));
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus GreaterThan(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromBool(arguments[0].Float > arguments[1].Float);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus LessThan(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromBool(arguments[0].Float < arguments[1].Float);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus GreaterOrEqual(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromBool(arguments[0].Float >= arguments[1].Float);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus LessOrEqual(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromBool(arguments[0].Float <= arguments[1].Float);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus EqualFloat(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromBool(arguments[0].Float == arguments[1].Float);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus NotEqualFloat(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromBool(arguments[0].Float != arguments[1].Float);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus EqualBool(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromBool(arguments[0].Bool == arguments[1].Bool);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus NotEqualBool(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromBool(arguments[0].Bool != arguments[1].Bool);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus IsTrue(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromBool(arguments[0].Bool);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus IsFalse(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromBool(!arguments[0].Bool);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus And(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromBool(arguments[0].Bool && arguments[1].Bool);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus Or(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromBool(arguments[0].Bool || arguments[1].Bool);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus Add(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromFloat(arguments[0].Float + arguments[1].Float);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus Subtract(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromFloat(arguments[0].Float - arguments[1].Float);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus Multiply(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            result = ExpressionValue.FromFloat(arguments[0].Float * arguments[1].Float);
            return ExpressionStatus.Success;
        }

        [BurstCompile, MonoPInvokeCallback(typeof(ExpressionFunction))]
        private static ExpressionStatus Divide(ref FixedList512Bytes<ExpressionValue> arguments, ref ExpressionValue result)
        {
            var divisor = arguments[1].Float;
            if (divisor == 0f) return ExpressionStatus.DivisionByZero;
            result = ExpressionValue.FromFloat(arguments[0].Float / divisor);
            return ExpressionStatus.Success;
        }
    }
}
