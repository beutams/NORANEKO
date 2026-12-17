using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace Noraneko.Expressions
{
    internal enum ExpressionInstructionKind : byte { Constant, Getter, Call, JumpIfFalse, JumpIfTrue }

    internal struct ExpressionInstruction
    {
        public ExpressionInstructionKind Kind;
        public int Operand;
        public int NodeId;
        public byte ParameterCount;
        public ExpressionValueKind ResultType;
    }

    internal struct ExpressionProgramBlob
    {
        public BlobArray<ExpressionInstruction> Instructions;
        public BlobArray<ExpressionValue> Constants;
        public BlobArray<GetterBinding> Getters;
        public int StackSize;
        public int FunctionOffset;
    }

    public sealed class ExpressionProgram
    {
        internal readonly ExpressionInstruction[] Instructions;
        internal readonly ExpressionValue[] Constants;
        internal readonly GetterBinding[] Getters;
        internal readonly ExpressionFunction[] Functions;
        internal readonly int StackSize;

        public ExpressionValueKind ResultType { get; }

        internal ExpressionProgram(ExpressionInstruction[] instructions, ExpressionValue[] constants, GetterBinding[] getters,
            ExpressionFunction[] functions, int stackSize, ExpressionValueKind resultType)
        {
            Instructions = instructions;
            Constants = constants;
            Getters = getters;
            Functions = functions;
            StackSize = stackSize;
            ResultType = resultType;
        }

        public NativeExpressionProgram CreateNative(Allocator allocator)
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<ExpressionProgramBlob>();
            builder.Construct(ref root.Instructions, Instructions);
            builder.Construct(ref root.Constants, Constants);
            builder.Construct(ref root.Getters, Getters);
            root.StackSize = StackSize;
            root.FunctionOffset = 0;

            var blob = builder.CreateBlobAssetReference<ExpressionProgramBlob>(allocator);
            var functions = default(NativeArray<FunctionPointer<ExpressionFunction>>);
            try
            {
                functions = new NativeArray<FunctionPointer<ExpressionFunction>>(Functions.Length, allocator,
                    NativeArrayOptions.UninitializedMemory);
                for (var i = 0; i < functions.Length; i++)
                    functions[i] = BurstCompiler.CompileFunctionPointer(Functions[i]);

                return new NativeExpressionProgram(blob, functions);
            }
            catch
            {
                if (functions.IsCreated) functions.Dispose();
                blob.Dispose();
                throw;
            }
        }
    }

    // The caller owns this handle and releases it after all jobs using it finish.
    public struct NativeExpressionProgram : IDisposable
    {
        internal BlobAssetReference<ExpressionProgramBlob> Blob;
        [ReadOnly] internal NativeArray<FunctionPointer<ExpressionFunction>> Functions;

        public bool IsCreated => Blob.IsCreated;

        internal NativeExpressionProgram(BlobAssetReference<ExpressionProgramBlob> blob,
            NativeArray<FunctionPointer<ExpressionFunction>> functions)
        {
            Blob = blob;
            Functions = functions;
        }

        public void Dispose()
        {
            if (Functions.IsCreated) Functions.Dispose();
            if (Blob.IsCreated) Blob.Dispose();
            this = default;
        }
    }
}
