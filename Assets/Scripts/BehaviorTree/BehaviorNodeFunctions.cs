using System.Runtime.InteropServices;
using AOT;
using Noraneko.StaticFunctions;
using Unity.Burst;
using Unity.Collections;

namespace Noraneko.BehaviorTrees
{
    internal enum BehaviorNodeCommand : byte { EnterChild, EvaluateCondition, ExecuteAction, Complete, ExecuteAssignment }

    internal struct BehaviorNodeCall
    {
        public int ChildCount;
        public int NextChild;
        public byte HasChildResult;
        public BehaviorTreeStatus ChildResult;
    }

    internal struct BehaviorNodeDecision
    {
        public BehaviorNodeCommand Command;
        public int ChildIndex;
        public int NextChild;
        public BehaviorTreeStatus Status;
    }

    [StaticFunctionSet("behavior.node", "BehaviorNodes")]
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void BehaviorNodeRun(ref BehaviorNodeCall call, ref BehaviorNodeDecision decision);

    [BurstCompile]
    [StaticFunction("behavior.node", nameof(BehaviorNodeKind.Sequence), nameof(RunSequence))]
    [StaticFunction("behavior.node", nameof(BehaviorNodeKind.Selector), nameof(RunSelector))]
    [StaticFunction("behavior.node", nameof(BehaviorNodeKind.Condition), nameof(RunCondition))]
    [StaticFunction("behavior.node", nameof(BehaviorNodeKind.Action), nameof(RunAction))]
    [StaticFunction("behavior.node", nameof(BehaviorNodeKind.Assignment), nameof(RunAssignment))]
    [StaticFunction("behavior.node", nameof(BehaviorNodeKind.Inverter), nameof(RunInverter))]
    internal static class BehaviorNodeFunctions
    {
        private static StaticFunctionSet<BehaviorNodeRun> Set => GeneratedStaticFunctionBindings.BehaviorNodes;

        internal static int Bind(BehaviorNodeKind kind) => Set.IndexOf(kind.ToString());

        internal static NativeArray<FunctionPointer<BehaviorNodeRun>> CreateNative(Allocator allocator)
        {
            var functions = new NativeArray<FunctionPointer<BehaviorNodeRun>>(Set.Count, allocator);
            try
            {
                for (var i = 0; i < functions.Length; i++)
                    functions[i] = BurstCompiler.CompileFunctionPointer(Set.Get(i));
                return functions;
            }
            catch
            {
                functions.Dispose();
                throw;
            }
        }

        [BurstCompile, MonoPInvokeCallback(typeof(BehaviorNodeRun))]
        internal static void RunSequence(ref BehaviorNodeCall call, ref BehaviorNodeDecision decision)
        {
            var next = call.NextChild;
            if (call.HasChildResult != 0)
            {
                if (call.ChildResult != BehaviorTreeStatus.Success)
                {
                    decision.Command = BehaviorNodeCommand.Complete;
                    decision.Status = BehaviorTreeStatus.Failure;
                    return;
                }
                next++;
            }
            decision.NextChild = next;
            if (next < call.ChildCount)
            {
                decision.Command = BehaviorNodeCommand.EnterChild;
                decision.ChildIndex = next;
            }
            else
            {
                decision.Command = BehaviorNodeCommand.Complete;
                decision.Status = BehaviorTreeStatus.Success;
            }
        }

        [BurstCompile, MonoPInvokeCallback(typeof(BehaviorNodeRun))]
        internal static void RunSelector(ref BehaviorNodeCall call, ref BehaviorNodeDecision decision)
        {
            var next = call.NextChild;
            if (call.HasChildResult != 0)
            {
                if (call.ChildResult == BehaviorTreeStatus.Success)
                {
                    decision.Command = BehaviorNodeCommand.Complete;
                    decision.Status = BehaviorTreeStatus.Success;
                    return;
                }
                next++;
            }
            decision.NextChild = next;
            if (next < call.ChildCount)
            {
                decision.Command = BehaviorNodeCommand.EnterChild;
                decision.ChildIndex = next;
            }
            else
            {
                decision.Command = BehaviorNodeCommand.Complete;
                decision.Status = BehaviorTreeStatus.Failure;
            }
        }

        [BurstCompile, MonoPInvokeCallback(typeof(BehaviorNodeRun))]
        internal static void RunCondition(ref BehaviorNodeCall call, ref BehaviorNodeDecision decision) =>
            decision.Command = BehaviorNodeCommand.EvaluateCondition;

        [BurstCompile, MonoPInvokeCallback(typeof(BehaviorNodeRun))]
        internal static void RunAction(ref BehaviorNodeCall call, ref BehaviorNodeDecision decision) =>
            decision.Command = BehaviorNodeCommand.ExecuteAction;

        [BurstCompile, MonoPInvokeCallback(typeof(BehaviorNodeRun))]
        internal static void RunAssignment(ref BehaviorNodeCall call, ref BehaviorNodeDecision decision) =>
            decision.Command = BehaviorNodeCommand.ExecuteAssignment;

        [BurstCompile, MonoPInvokeCallback(typeof(BehaviorNodeRun))]
        internal static void RunInverter(ref BehaviorNodeCall call, ref BehaviorNodeDecision decision)
        {
            if (call.HasChildResult == 0)
            {
                decision.Command = BehaviorNodeCommand.EnterChild;
                decision.ChildIndex = 0;
                return;
            }
            decision.Command = BehaviorNodeCommand.Complete;
            decision.Status = call.ChildResult == BehaviorTreeStatus.Success
                ? BehaviorTreeStatus.Failure : BehaviorTreeStatus.Success;
        }
    }
}
