using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Burst;

namespace Noraneko.Expressions
{
    public enum ExpressionStatus : byte
    {
        InvalidProgram,
        Success,
        MissingData,
        ValueTypeMismatch,
        InvalidValue,
        DivisionByZero
    }

    public readonly struct ExpressionResult
    {
        public readonly ExpressionStatus Status;
        public readonly ExpressionValue Value;
        public readonly int ErrorNodeId;

        public bool Succeeded => Status == ExpressionStatus.Success;

        internal ExpressionResult(ExpressionStatus status, ExpressionValue value = default, int errorNodeId = 0)
        {
            Status = status;
            Value = value;
            ErrorNodeId = errorNodeId;
        }
    }

    public static class ExpressionEvaluator
    {
        public static ExpressionResult Evaluate<TContext>(ExpressionProgram program, ref TContext context)
            where TContext : struct, IExpressionContext =>
            program == null ? default : Evaluate(new ManagedView(program), ref context);

        public static ExpressionResult Evaluate<TContext>(in NativeExpressionProgram program, ref TContext context)
            where TContext : unmanaged, IExpressionContext =>
            program.IsCreated ? EvaluateBlob(in program, ref context) : default;

        private static ExpressionResult EvaluateBlob<TContext>(in NativeExpressionProgram program, ref TContext context)
            where TContext : unmanaged, IExpressionContext
        {
            var blob = program.Blob;
            ref var root = ref blob.Value;
            return Evaluate(ref root, program.Functions, ref context);
        }

        internal static ExpressionResult Evaluate<TContext>(ref ExpressionProgramBlob program,
            NativeArray<FunctionPointer<ExpressionFunction>> functions, ref TContext context)
            where TContext : unmanaged, IExpressionContext =>
            Evaluate(new NativeView(ref program, functions), ref context);

        private static ExpressionResult Evaluate<TProgram, TContext>(TProgram program, ref TContext context)
            where TProgram : struct, IProgramView
            where TContext : struct, IExpressionContext
        {
            Span<ExpressionValue> values = stackalloc ExpressionValue[program.StackSize];
            var count = 0;
            for (var index = 0; index < program.InstructionCount; index++)
            {
                var instruction = program.ReadInstruction(index);
                switch (instruction.Kind)
                {
                    case ExpressionInstructionKind.Constant:
                        values[count++] = program.ReadConstant(instruction.Operand);
                        break;
                    case ExpressionInstructionKind.Getter:
                    {
                        var binding = program.ReadGetter(instruction.Operand);
                        if (!context.TryRead(binding, out var value))
                            return new ExpressionResult(ExpressionStatus.MissingData, errorNodeId: instruction.NodeId);

                        var status = CheckValue(value, binding.ReturnType);
                        if (status != ExpressionStatus.Success)
                            return new ExpressionResult(status, errorNodeId: instruction.NodeId);

                        values[count++] = value;
                        break;
                    }
                    case ExpressionInstructionKind.Call:
                    {
                        var args = new FixedList512Bytes<ExpressionValue>();
                        var end = count;
                        count -= instruction.ParameterCount;
                        for (var i = count; i < end; i++) args.Add(values[i]);

                        var value = default(ExpressionValue);
                        var status = program.Invoke(instruction.Operand, ref args, ref value);
                        if (status == ExpressionStatus.Success) status = CheckValue(value, instruction.ResultType);
                        if (status != ExpressionStatus.Success)
                            return new ExpressionResult(status, errorNodeId: instruction.NodeId);

                        values[count++] = value;
                        break;
                    }
                    case ExpressionInstructionKind.JumpIfFalse:
                    case ExpressionInstructionKind.JumpIfTrue:
                        if (values[count - 1].Bool == (instruction.Kind == ExpressionInstructionKind.JumpIfTrue))
                            index = instruction.Operand - 1;
                        else count--;
                        break;
                    default:
                        return new ExpressionResult(ExpressionStatus.InvalidProgram, errorNodeId: instruction.NodeId);
                }
            }

            return count == 1 ? new ExpressionResult(ExpressionStatus.Success, values[0]) : default;
        }

        private static ExpressionStatus CheckValue(ExpressionValue value, ExpressionValueKind expected)
        {
            if (value.Kind != expected) return ExpressionStatus.ValueTypeMismatch;
            return value.IsValid ? ExpressionStatus.Success : ExpressionStatus.InvalidValue;
        }

        private interface IProgramView
        {
            int InstructionCount { get; }
            int StackSize { get; }
            ExpressionInstruction ReadInstruction(int index);
            ExpressionValue ReadConstant(int index);
            GetterBinding ReadGetter(int index);
            ExpressionStatus Invoke(int index, ref FixedList512Bytes<ExpressionValue> args, ref ExpressionValue result);
        }

        private readonly struct ManagedView : IProgramView
        {
            private readonly ExpressionProgram program;

            public ManagedView(ExpressionProgram program) => this.program = program;

            public int InstructionCount => program.Instructions.Length;
            public int StackSize => program.StackSize;
            public ExpressionInstruction ReadInstruction(int index) => program.Instructions[index];
            public ExpressionValue ReadConstant(int index) => program.Constants[index];
            public GetterBinding ReadGetter(int index) => program.Getters[index];

            public ExpressionStatus Invoke(int index, ref FixedList512Bytes<ExpressionValue> args, ref ExpressionValue result) =>
                program.Functions[index](ref args, ref result);
        }

        private readonly unsafe struct NativeView : IProgramView
        {
            private readonly ExpressionProgramBlob* program;
            private readonly NativeArray<FunctionPointer<ExpressionFunction>> functions;

            public NativeView(ref ExpressionProgramBlob program,
                NativeArray<FunctionPointer<ExpressionFunction>> functions)
            {
                this.program = (ExpressionProgramBlob*)UnsafeUtility.AddressOf(ref program);
                this.functions = functions;
            }

            public int InstructionCount => program->Instructions.Length;
            public int StackSize => program->StackSize;
            public ExpressionInstruction ReadInstruction(int index) => program->Instructions[index];
            public ExpressionValue ReadConstant(int index) => program->Constants[index];
            public GetterBinding ReadGetter(int index) => program->Getters[index];

            public ExpressionStatus Invoke(int index, ref FixedList512Bytes<ExpressionValue> args, ref ExpressionValue result) =>
                functions[program->FunctionOffset + index].Invoke(ref args, ref result);
        }
    }
}
