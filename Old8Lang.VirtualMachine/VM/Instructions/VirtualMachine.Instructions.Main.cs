using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Error;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;
public partial class VirtualMachine
{
    /// <summary>
    /// 从指令获取源代码位置信息
    /// </summary>
    private static SourcePosition GetPosition(Instruction instruction)
    {
        return new SourcePosition(
            instruction.LineNumber ?? 0,
            instruction.ColumnNumber ?? 0,
            fileName: instruction.SourceFile
        );
    }

    /// <summary>
    /// 执行单条指令
    /// </summary>
    private void ExecuteInstruction(Instruction instruction, CallFrame frame)
    {
        switch (instruction.OpCode)
        {
            case OpCode.LoadConst:
            case OpCode.LoadLocal:
            case OpCode.StoreLocal:
            case OpCode.LoadGlobal:
            case OpCode.StoreGlobal:
            case OpCode.RefreshLocalBinding:
                ExecuteStackOperation(instruction, frame);
                return;
            case OpCode.Call:
            case OpCode.CallSpread:
            case OpCode.Jump:
            case OpCode.JumpIfFalse:
            case OpCode.JumpIfFalseStrict:
                ExecuteControlFlowOperation(instruction, frame);
                return;
            case OpCode.Add:
            case OpCode.Less:
                ExecuteHotOperation(instruction);
                return;
        }

        switch (instruction.OpCode)
        {
            case OpCode.CoverageHit:
                ((Testing.Coverage.CoverageLine)instruction.Operand!).Hit();
                return;

            // === 栈操作 ===
            case OpCode.Nop:
            case OpCode.LoadConst:
            case OpCode.LoadLocal:
            case OpCode.StoreLocal:
            case OpCode.LoadGlobal:
            case OpCode.StoreGlobal:
            case OpCode.Pop:
            case OpCode.Dup:
            case OpCode.LoadNull:
            case OpCode.LoadTrue:
            case OpCode.LoadFalse:
            case OpCode.Swap:
            case OpCode.IsNull:
            case OpCode.LoadAnnotationCleared:
            case OpCode.MarkAnnotationCleared:
            case OpCode.MarkAnnotationActive:
            case OpCode.RefreshLocalBinding:
            case OpCode.EnsureNotDeleted:
            case OpCode.DeleteLocal:
            case OpCode.DeleteGlobal:
                ExecuteStackOperation(instruction, frame);
                break;

            // === 算术运算 ===
            case OpCode.Add:
            case OpCode.Sub:
            case OpCode.Mul:
            case OpCode.Div:
            case OpCode.Mod:
            case OpCode.Pow:
            case OpCode.Neg:
                try
                {
                    ExecuteArithmeticOperation(instruction);
                }
                catch (DivideByZeroException)
                {
                    // 整数除/模零在 C# 侧是原生异常（无位置信息），换成语言错误并带上源码位置
                    // （与解释器的 ZERO_DIVISION_ERROR 一致）
                    throw new ZeroDivisionError(GetPosition(instruction));
                }

                break;

            // === 比较运算 ===
            case OpCode.Equal:
            case OpCode.NotEqual:
            case OpCode.Greater:
            case OpCode.Less:
            case OpCode.GreaterEqual:
            case OpCode.LessEqual:
            case OpCode.In:
                ExecuteComparisonOperation(instruction);
                break;

            // === 逻辑运算 ===
            case OpCode.And:
            case OpCode.Or:
            case OpCode.Not:
                ExecuteLogicalOperation(instruction);
                break;

            // === 控制流 ===
            case OpCode.Jump:
            case OpCode.JumpIfFalse:
            case OpCode.JumpIfFalseStrict:
            case OpCode.JumpIfTrue:
            case OpCode.Call:
            case OpCode.CallNative:
            case OpCode.CallDynamic:
            case OpCode.CallSpread:
            case OpCode.Return:
            case OpCode.ReturnVoid:
            case OpCode.Break:
            case OpCode.Continue:
            case OpCode.MakeFunction:
            case OpCode.MakeClosure:
                ExecuteControlFlowOperation(instruction, frame);
                break;

            // === 容器操作 ===
            case OpCode.NewArray:
            case OpCode.NewList:
            case OpCode.NewTuple:
            case OpCode.NewDict:
            case OpCode.ArrayLength:
            case OpCode.GetIndex:
            case OpCode.SetIndex:
            case OpCode.NewRange:
                ExecuteContainerOperation(instruction);
                break;

            // === 迭代器操作 ===
            case OpCode.GetIterator:
            case OpCode.IteratorMoveNext:
            case OpCode.IteratorCurrent:
            case OpCode.Slice:
            case OpCode.NewGroupDict:
            case OpCode.AddToGroup:
            case OpCode.GroupDictToList:
                ExecuteIteratorOperation(instruction);
                break;

            // === 类型操作 ===
            case OpCode.Cast:
            case OpCode.IsType:
            case OpCode.AssertType:
            case OpCode.TypeOf:
            case OpCode.DefineEnum:
            case OpCode.DefineInterface:
            case OpCode.DefineMixin:
            case OpCode.ApplyMixin:
            case OpCode.CheckInterface:
                ExecuteTypeOperation(instruction, frame);
                break;

            // === 并发原语 ===
            case OpCode.MutexCreate:
            case OpCode.MutexLock:
            case OpCode.MutexUnlock:
            case OpCode.MutexDispose:
            case OpCode.ChannelCreate:
            case OpCode.ChannelSend:
            case OpCode.ChannelReceive:
            case OpCode.ChannelClose:
            case OpCode.ChannelTrySend:
            case OpCode.ChannelTryReceive:
            case OpCode.ChannelIsClosed:
            case OpCode.SemaphoreCreate:
            case OpCode.SemaphoreAcquire:
            case OpCode.SemaphoreRelease:
                ExecuteConcurrencyOperation(instruction);
                break;

            // === Thread 支持 ===
            case OpCode.ThreadCreate:
            case OpCode.ThreadStart:
            case OpCode.ThreadJoin:
            case OpCode.ThreadIsAlive:
            case OpCode.ThreadDispose:
                ExecuteThreadOperation(instruction);
                break;

            // === 异步支持 ===
            case OpCode.NewTask:
            case OpCode.CallAsync:
            case OpCode.Await:
            case OpCode.AwaitUncancellable:
            case OpCode.NewAsyncGenerator:
            case OpCode.CallAsyncGenerator:
            case OpCode.AwaitYield:
            case OpCode.Yield:
                ExecuteAsyncOperation(instruction, frame);
                break;

            // === 异常处理 ===
            case OpCode.Throw:
            case OpCode.ThrowError:
            case OpCode.TryBegin:
            case OpCode.TryEnd:
            case OpCode.CatchBegin:
            case OpCode.CatchEnd:
            case OpCode.FinallyBegin:
            case OpCode.FinallyEnd:
            case OpCode.GetField:
            case OpCode.SetField:
            case OpCode.GetSuperField:
            case OpCode.SetSuperField:
            case OpCode.NewObject:
            case OpCode.CallMethod:
            case OpCode.LoadSuper:
            case OpCode.LoadThis:
            case OpCode.CallSuperMethod:
                ExecuteExceptionOperation(instruction, frame);
                break;

            // === 模块操作 ===
            case OpCode.LoadModule:
            case OpCode.ImportSymbol:
            case OpCode.ImportSymbolAs:
            case OpCode.ImportAll:
            case OpCode.GetModuleSymbol:
            case OpCode.DslExecute:
            case OpCode.DebugPrint:
                ExecuteModuleOperation(instruction);
                break;

            // === Defer 支持 ===
            case OpCode.Defer:
            case OpCode.DeferClosure:
            case OpCode.ExecuteDefers:
            case OpCode.LoadExtern:
            case OpCode.CallExtern:
            case OpCode.DisposeResource:
            case OpCode.ImportNative:
                ExecuteDeferOperation(instruction, frame);
                break;

            // === 超级指令与热点特化指令 ===
            case OpCode.IncLocal:
            case OpCode.DecLocal:
            case OpCode.AddLocalConst:
            case OpCode.SubLocalConst:
            case OpCode.AddLocals:
            case OpCode.SubLocals:
            case OpCode.MulLocals:
            case OpCode.BranchIfNotEqual:
            case OpCode.BranchIfEqual:
            case OpCode.BranchIfGreaterEqual:
            case OpCode.BranchIfGreater:
            case OpCode.BranchIfLessEqual:
            case OpCode.BranchIfLess:
            case OpCode.LoadLocalAddStore:
            case OpCode.AddLocalConstStore:
                ExecuteSuperinstruction(instruction, frame);
                break;

            default:
                throw new InvalidOperationError(GetPosition(instruction), 
                    $"未知的指令: {instruction.OpCode}");
        }
    }

    private void ExecuteSuperinstruction(Instruction instruction, CallFrame frame)
    {
        var stack = Stack;
        var locals = frame.Locals;
        var constantPool = frame.ConstantPool ?? _bytecodeFile.ConstantPool;

        switch (instruction.OpCode)
        {
            case OpCode.IncLocal:
            {
                int localIdx = instruction.IntOperand;
                var cur = locals[localIdx];
                if (cur.Kind == VmValueKind.Int && cur.AsInt != int.MaxValue)
                    locals[localIdx] = VmValue.FromInt(cur.AsInt + 1);
                else if (cur.Kind == VmValueKind.UpValue)
                    cur.AsUpValue.Value = Add(cur.AsUpValue.Value, VmValue.FromInt(1), instruction);
                else
                    locals[localIdx] = Add(cur, VmValue.FromInt(1), instruction);
                break;
            }
            case OpCode.DecLocal:
            {
                int localIdx = instruction.IntOperand;
                var cur = locals[localIdx];
                if (cur.Kind == VmValueKind.Int && cur.AsInt != int.MinValue)
                    locals[localIdx] = VmValue.FromInt(cur.AsInt - 1);
                else if (cur.Kind == VmValueKind.UpValue)
                    cur.AsUpValue.Value = Sub(cur.AsUpValue.Value, VmValue.FromInt(1), instruction);
                else
                    locals[localIdx] = Sub(cur, VmValue.FromInt(1), instruction);
                break;
            }
            case OpCode.AddLocalConst:
            {
                int packed = instruction.IntOperand;
                var lv = locals[(packed >> 16) & 0xFFFF];
                if (lv.Kind == VmValueKind.UpValue) lv = lv.AsUpValue.Value;
                stack.Push(Add(lv, constantPool.GetConstantValue(packed & 0xFFFF), instruction));
                break;
            }
            case OpCode.SubLocalConst:
            {
                int packed = instruction.IntOperand;
                var lv = locals[(packed >> 16) & 0xFFFF];
                if (lv.Kind == VmValueKind.UpValue) lv = lv.AsUpValue.Value;
                stack.Push(Sub(lv, constantPool.GetConstantValue(packed & 0xFFFF), instruction));
                break;
            }
            case OpCode.AddLocals:
            {
                int packed = instruction.IntOperand;
                var la = locals[(packed >> 16) & 0xFFFF];
                if (la.Kind == VmValueKind.UpValue) la = la.AsUpValue.Value;
                var lb = locals[packed & 0xFFFF];
                if (lb.Kind == VmValueKind.UpValue) lb = lb.AsUpValue.Value;
                stack.Push(Add(la, lb, instruction));
                break;
            }
            case OpCode.SubLocals:
            {
                int packed = instruction.IntOperand;
                var la = locals[(packed >> 16) & 0xFFFF];
                if (la.Kind == VmValueKind.UpValue) la = la.AsUpValue.Value;
                var lb = locals[packed & 0xFFFF];
                if (lb.Kind == VmValueKind.UpValue) lb = lb.AsUpValue.Value;
                stack.Push(Sub(la, lb, instruction));
                break;
            }
            case OpCode.MulLocals:
            {
                int packed = instruction.IntOperand;
                var la = locals[(packed >> 16) & 0xFFFF];
                if (la.Kind == VmValueKind.UpValue) la = la.AsUpValue.Value;
                var lb = locals[packed & 0xFFFF];
                if (lb.Kind == VmValueKind.UpValue) lb = lb.AsUpValue.Value;
                stack.Push(Mul(la, lb, instruction));
                break;
            }
            case OpCode.LoadLocalAddStore:
            {
                int packed = instruction.IntOperand;
                int dst = (packed >> 16) & 0xFFFF;
                int src = packed & 0xFFFF;
                var dstVal = locals[dst];
                var srcVal = locals[src];
                if (srcVal.Kind == VmValueKind.UpValue) srcVal = srcVal.AsUpValue.Value;
                if (dstVal.Kind == VmValueKind.UpValue)
                    dstVal.AsUpValue.Value = Add(dstVal.AsUpValue.Value, srcVal, instruction);
                else
                    locals[dst] = Add(dstVal, srcVal, instruction);
                break;
            }
            case OpCode.AddLocalConstStore:
            {
                int packed = instruction.IntOperand;
                int dst = (packed >> 16) & 0xFFFF;
                var cv = constantPool.GetConstantValue(packed & 0xFFFF);
                var dstVal = locals[dst];
                if (dstVal.Kind == VmValueKind.UpValue)
                    dstVal.AsUpValue.Value = Add(dstVal.AsUpValue.Value, cv, instruction);
                else
                    locals[dst] = Add(dstVal, cv, instruction);
                break;
            }
            case OpCode.BranchIfNotEqual:
            {
                var b = stack.Pop();
                var a = stack.Pop();
                if (!Equals(a, b)) frame.IP = instruction.IntOperand;
                break;
            }
            case OpCode.BranchIfEqual:
            {
                var b = stack.Pop();
                var a = stack.Pop();
                if (Equals(a, b)) frame.IP = instruction.IntOperand;
                break;
            }
            case OpCode.BranchIfGreaterEqual:
            {
                var b = stack.Pop();
                var a = stack.Pop();
                if (!Less(a, b)) frame.IP = instruction.IntOperand;
                break;
            }
            case OpCode.BranchIfGreater:
            {
                var b = stack.Pop();
                var a = stack.Pop();
                if (!LessEqual(a, b)) frame.IP = instruction.IntOperand;
                break;
            }
            case OpCode.BranchIfLessEqual:
            {
                var b = stack.Pop();
                var a = stack.Pop();
                if (!Greater(a, b)) frame.IP = instruction.IntOperand;
                break;
            }
            case OpCode.BranchIfLess:
            {
                var b = stack.Pop();
                var a = stack.Pop();
                if (!GreaterEqual(a, b)) frame.IP = instruction.IntOperand;
                break;
            }
        }
    }

    private void ExecuteHotOperation(Instruction instruction)
    {
        switch (instruction.OpCode)
        {
            case OpCode.Add:
                ExecuteArithmeticOperation(instruction);
                return;
            case OpCode.Less:
                ExecuteComparisonOperation(instruction);
                return;
        }
    }

    private VmValue ResolveGlobalVmValue(ClosureEnvironment closureEnv, string varName, Instruction instruction)
    {
        if (closureEnv.TryGetLocalIndex(varName, out var closureLocalIndex))
        {
            return closureEnv.GetLocalVmValue(closureLocalIndex);
        }

        if (closureEnv.TryGetVmValue(varName, out var closureValue))
        {
            return closureValue;
        }

        if (TryGetGlobalVmValue(varName, out var globalResolvedValue))
        {
            return globalResolvedValue;
        }

        throw new NameError(GetPosition(instruction), varName);
    }

    /// <summary>
    /// 解析 <c>LoadGlobal</c> 要读取的槽位；名字不存在时与旧行为一致地抛 <see cref="NameError"/>。
    /// </summary>
    private GlobalSlot ResolveGlobalSlot(string varName, Instruction instruction)
    {
        if (_globals.TryGetValue(varName, out var slot))
        {
            return slot;
        }

        throw new NameError(GetPosition(instruction), varName);
    }

    // === 辅助方法 ===

    private static readonly System.Buffers.SearchValues<char> ComplexTypeChars =
        System.Buffers.SearchValues.Create("&|?< ");

    /// <summary>
    /// 类型化值快速类型匹配（零装箱处理基础类型，复杂/泛型/自定义类型回落到 <see cref="CheckTypeMatch(string, object?)"/>）。
    /// </summary>
    private bool CheckTypeMatch(string typeName, VmValue val) =>
        CheckTypeMatchInContext(typeName, val, null, null);
}

