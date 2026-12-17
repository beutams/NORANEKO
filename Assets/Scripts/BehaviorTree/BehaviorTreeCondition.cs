using Noraneko.Expressions;
using Unity.Burst;
using Unity.Collections;

namespace Noraneko.BehaviorTrees
{
    public static class BehaviorTreeCondition
    {
        public const ExpressionValueKind ResultType = ExpressionValueKind.Bool;

        public static ExpressionConfig CreateDefault() =>
            ExpressionConfig.CreateConstant(ExpressionValue.FromBool(true));

        internal static bool TryCompile(ExpressionConfig condition, ExpressionRegistry registry, ExpressionSchema schema,
            out ExpressionProgram program, out ExpressionDiagnostic diagnostic) =>
            ExpressionCompiler.TryCompile(condition, registry, schema, ResultType, out program, out diagnostic);

        internal static BehaviorTreeStatus Evaluate<TContext>(ref ExpressionProgramBlob program,
            NativeArray<FunctionPointer<ExpressionFunction>> functions, ref TContext context)
            where TContext : unmanaged, IExpressionContext
        {
            var result = ExpressionEvaluator.Evaluate(ref program, functions, ref context);
            return result.Succeeded && result.Value.Bool ? BehaviorTreeStatus.Success : BehaviorTreeStatus.Failure;
        }
    }
}
