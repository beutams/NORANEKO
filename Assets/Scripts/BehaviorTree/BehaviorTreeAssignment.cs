using Noraneko.ECS.ComponentAccess;
using Noraneko.Expressions;
using Unity.Burst;
using Unity.Collections;

namespace Noraneko.BehaviorTrees
{
    internal interface IBehaviorTreeAssignmentContext : IExpressionContext
    {
        bool TrySet(in SetterBinding setter, ExpressionValue value);
    }

    public static class BehaviorTreeAssignment
    {
        internal static bool TryCompile(string setterId, string[] parameters, ExpressionConfig value,
            ExpressionRegistry expressions, ExpressionSchema schema,
            out ExpressionProgram program, out SetterBinding setter,
            out ExpressionDiagnostic diagnostic)
        {
            program = null;
            if (!SetterBinding.TryBind(setterId, parameters, out setter, out var error))
            {
                diagnostic = new ExpressionDiagnostic(0, error);
                return false;
            }

            diagnostic = default;
            return setter.Parameters.IgnoreValue || ExpressionCompiler.TryCompile(
                value, expressions, schema, setter.ValueType, out program, out diagnostic);
        }

        internal static BehaviorTreeStatus Execute<TContext>(ref BehaviorTreeAssignmentBlob assignment,
            NativeArray<FunctionPointer<ExpressionFunction>> functions, ref TContext context)
            where TContext : unmanaged, IBehaviorTreeAssignmentContext
        {
            ref var setter = ref assignment.Setter;
            var operand = new ExpressionValue { kind = setter.ValueType };
            if (!setter.Parameters.IgnoreValue)
            {
                var result = ExpressionEvaluator.Evaluate(ref assignment.Expression, functions, ref context);
                if (!result.Succeeded) return BehaviorTreeStatus.Failure;
                operand = result.Value;
            }
            return context.TrySet(in setter, operand)
                ? BehaviorTreeStatus.Success : BehaviorTreeStatus.Failure;
        }
    }
}
