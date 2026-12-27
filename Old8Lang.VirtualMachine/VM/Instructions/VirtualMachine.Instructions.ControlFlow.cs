using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Error;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>
    /// 执行控制流指令
    /// </summary>
    private void ExecuteControlFlowOperation(Instruction instruction, CallFrame frame)
    {
        switch (instruction.OpCode)
        {
            case OpCode.Jump:
            {
                var jumpTarget = instruction.IntOperand;
                // break/continue 被编译成 Jump：跳出 try/catch 区域前必须派发同级 finally
                var finallyCache = GetJumpFinallyUnwindCache(frame.Function, instruction, frame.IP - 1);
                if (finallyCache.Entries.Length > 0 && JumpLeavesFinallyRegion(finallyCache, jumpTarget))
                {
                    var outcome = ExecuteFinallysForJump(
                        frame, frame.Function, finallyCache, ref jumpTarget, out var pending);
                    if (outcome == JumpUnwindOutcome.Return)
                    {
                        if (pending.HasValue)
                        {
                            Stack.Push(pending.Value);
                        }

                        frame.LeftReturnValue = pending.HasValue;
                        frame.IP = frame.Function.Instructions.Count;
                        return;
                    }

                    if (outcome == JumpUnwindOutcome.Transferred)
                    {
                        // finally 内的 throw 已被本帧 catch 捕获，frame.IP 已指向 catch 块
                        return;
                    }
                }

                frame.IP = jumpTarget;
            }
                break;

            case OpCode.JumpIfFalse:
            {
                if (!ToBool(Stack.Pop()))
                {
                    frame.IP = instruction.IntOperand;
                }
            }
                break;

            case OpCode.JumpIfFalseStrict:
            {
                // if / elif 等语言级条件：非布尔值抛 TYPE_ERROR，不做隐式真值转换
                if (!ToStrictConditionBool(Stack.Pop(), GetPosition(instruction)))
                {
                    frame.IP = instruction.IntOperand;
                }
            }
                break;

            case OpCode.JumpIfTrue:
            {
                if (ToBool(Stack.Pop()))
                {
                    frame.IP = instruction.IntOperand;
                }
            }
                break;

            case OpCode.Call:
            {
                ExecuteCallInstruction(instruction, frame);
            }
                break;

            case OpCode.CallNative:
            {
                var operands = (object[])instruction.Operand!;

                // 检查操作数格式
                if (operands.Length == 2)
                {
                    // 无命名参数: [argCount, funcName]
                    int argCount = (int)operands[0];
                    string funcName = (string)operands[1];

                    // 从栈中弹出参数
                    var args = new object?[argCount];
                    for (int i = argCount - 1; i >= 0; i--)
                    {
                        args[i] = Stack.PopObject();
                    }

                    // 调用原生函数（优先命中单态内联缓存）
                    // 必须无条件压入：原生函数常常没有返回值（如 PrintLine、Sleep），
                    // 但调用方按"一次调用在栈上留下一个值"的约定消费，漏压会导致栈失衡
                    if (instruction.InlineCache is NativeCallInlineCache nativeCache &&
                        nativeCache.ArgCount == argCount)
                    {
                        Stack.PushObject(InvokeGlobalFunction(nativeCache.GlobalFunction, funcName, args, instruction));
                    }
                    else
                    {
                        Stack.PushObject(CallNativeFunction(funcName, args, instruction));
                    }
                }
                else
                {
                    // 有命名参数: [positionalCount, namedCount, funcName, namedArgNames[]]
                    int positionalCount = (int)operands[0];
                    int namedCount = (int)operands[1];
                    string funcName = (string)operands[2];
                    string[] namedArgNames = (string[])operands[3];

                    // 从栈中弹出参数 (位置参数 + 命名参数值)
                    var namedArgValues = new object?[namedCount];
                    for (int i = namedCount - 1; i >= 0; i--)
                    {
                        namedArgValues[i] = Stack.PopObject();
                    }

                    var positionalArgs = new object?[positionalCount];
                    for (int i = positionalCount - 1; i >= 0; i--)
                    {
                        positionalArgs[i] = Stack.PopObject();
                    }

                    // 调用原生函数
                    // 必须无条件压入：原生函数常常没有返回值（如 PrintLine、Sleep），
                    // 但调用方按"一次调用在栈上留下一个值"的约定消费，漏压会导致栈失衡
                    Stack.PushObject(CallNamedNativeFunction(funcName, positionalArgs, namedArgNames, namedArgValues, instruction));
                }
            }
                break;

            case OpCode.CallDynamic:
            {
                ExecuteCallDynamicInstruction(instruction);
            }
                break;

            case OpCode.CallSpread:
            {
                ExecuteCallSpreadInstruction(instruction, frame);
            }
                break;

            case OpCode.Return:
            {
                // 返回值应该已经在栈上
                // 检查返回值类型
                if (!string.IsNullOrEmpty(frame.Function.ReturnType) && frame.Function.ReturnType != "void")
                {
                    var returnValue = Stack.Count > 0 ? Stack.Peek() : VmValue.Null;
                    var checkedValue = CheckReturnValueType(frame.Function, instruction, returnValue,
                        ResolveFrameBytecodeFile(frame));
                    if (Stack.Count > 0 && !checkedValue.Equals(returnValue))
                    {
                        Stack.PopDiscard();
                        Stack.Push(checkedValue);
                    }
                }
                // 待返回值弹出后由 pending 携带，finally 内 return/throw 不会污染共享求值栈
                var pending = new PendingReturnState { HasValue = true, Value = Stack.Pop() };
                if (frame.Function.ExceptionTable.Count > 0 &&
                    !ExecuteFinallyBlocksForReturn(frame, frame.Function, ref pending))
                {
                    // finally 内 throw 已被本帧 catch 捕获，frame.IP 已指向 catch 块
                    return;
                }

                if (pending.HasValue)
                {
                    Stack.Push(pending.Value);
                }

                // 调用者会从栈中获取返回值
                frame.LeftReturnValue = pending.HasValue;
                // 设置 IP 超出指令范围，终止 CallFunction 中的 while 循环
                frame.IP = frame.Function.Instructions.Count;
                return; // 退出当前函数
            }

            case OpCode.ReturnVoid:
            {
                var pending = new PendingReturnState { HasValue = false, Value = VmValue.Null };
                if (frame.Function.ExceptionTable.Count > 0 &&
                    !ExecuteFinallyBlocksForReturn(frame, frame.Function, ref pending))
                {
                    return;
                }

                if (pending.HasValue)
                {
                    Stack.Push(pending.Value);
                }

                // 无返回值：调用方需要一个占位值，由 ExecuteFrame 统一补 VoidLangValue
                frame.LeftReturnValue = pending.HasValue;
                // 设置 IP 超出指令范围，终止 CallFunction 中的 while 循环
                frame.IP = frame.Function.Instructions.Count;
                return; // 退出当前函数
            }

            case OpCode.Break:
                // Break指令在字节码生成阶段已经被转换为Jump指令
                // 这里不应该被执行到
                throw new InvalidOperationError(GetPosition(instruction), "Break指令不应该在运行时被执行");

            case OpCode.Continue:
                // Continue指令在字节码生成阶段已经被转换为Jump指令
                // 这里不应该被执行到
                throw new InvalidOperationError(GetPosition(instruction), "Continue指令不应该在运行时被执行");

            case OpCode.MakeFunction:
            {
                int funcIndex = instruction.IntOperand;
                var definingFile = frame.DefiningFile ?? ResolveFunctionBytecodeFile(frame.Function, frame.ConstantPool);
                // Get function metadata from the defining bytecode file
                if (funcIndex >= 0 && funcIndex < definingFile.Functions.Count)
                {
                    var funcMeta = definingFile.Functions[funcIndex];
                    Stack.PushRef(funcMeta);
                }
                else
                {
                    throw new IndexError(GetPosition(instruction), $"无效的函数索引: {funcIndex}");
                }
            }
                break;

            case OpCode.MakeClosure:
            {
                var definingFile = frame.DefiningFile ?? ResolveFunctionBytecodeFile(frame.Function, frame.ConstantPool);
                var pool = frame.ConstantPool ?? definingFile.ConstantPool;
                if (instruction.InlineCache is MakeClosureTemplateCache template &&
                    template.OwnerId == _globalsOwnerId)
                {
                    var captureOperands = template.LocalCaptureOperands;
                    ClosureEnvironment cachedClosureEnv;
                    if (captureOperands.Length == 0)
                    {
                        cachedClosureEnv = frame.ClosureEnvironment == null
                            ? ClosureEnvironment.Empty
                            : new ClosureEnvironment([], [], null, frame.ClosureEnvironment);
                    }
                    else if (captureOperands.Length == 1)
                    {
                        var singleCell = UpValueCell.Box(ref frame.Locals[captureOperands[0]]);
                        cachedClosureEnv = new ClosureEnvironment(
                            template.LocalCapturedNames,
                            singleCell,
                            frame.ClosureEnvironment);
                    }
                    else
                    {
                        var cells = new UpValueCell[captureOperands.Length];
                        for (int i = 0; i < captureOperands.Length; i++)
                        {
                            cells[i] = UpValueCell.Box(ref frame.Locals[captureOperands[i]]);
                        }

                        cachedClosureEnv = new ClosureEnvironment(
                            template.LocalCapturedNames,
                            cells,
                            template.FrozenIndex,
                            frame.ClosureEnvironment);
                    }

                    var cachedClosure = new ClosureValue(template.Function, cachedClosureEnv, pool);
                    frame.RememberLocalClosure(template.Function, cachedClosure);
                    Stack.PushRef(cachedClosure);
                    break;
                }

                var operands = (object[])instruction.Operand!;
                int funcIndex = (int)operands[0];
                int capturedVarCount = (int)operands[1];

                if (funcIndex < 0 || funcIndex >= definingFile.Functions.Count)
                {
                    throw new IndexError(GetPosition(instruction), $"无效的函数索引: {funcIndex}");
                }

                var funcMeta = definingFile.Functions[funcIndex];
                var localCaptureCount = 0;

                for (var i = 0; i < capturedVarCount; i++)
                {
                    var baseIndex = 2 + i * 3;
                    if ((int)operands[baseIndex] == 0)
                    {
                        localCaptureCount++;
                    }
                }

                var localCapturedNames = localCaptureCount == 0 ? [] : new string[localCaptureCount];
                var localCaptureOperands = localCaptureCount == 0 ? [] : new int[localCaptureCount];
                var localCapturedCells = localCaptureCount == 0 ? [] : new UpValueCell[localCaptureCount];
                var localCaptureIndex = 0;

                for (var i = 0; i < capturedVarCount; i++)
                {
                    var baseIndex = 2 + i * 3;
                    var captureKind = (int)operands[baseIndex];
                    var captureOperand = (int)operands[baseIndex + 1];
                    var captureName = (string)operands[baseIndex + 2];

                    switch (captureKind)
                    {
                        case 0:
                            localCapturedNames[localCaptureIndex] = captureName;
                            localCaptureOperands[localCaptureIndex] = captureOperand;
                            localCapturedCells[localCaptureIndex] =
                                UpValueCell.Box(ref frame.Locals[captureOperand]);
                            localCaptureIndex++;
                            break;
                        case 1:
                            break;
                        case 2:
                            break;
                        default:
                            throw new InvalidOperationError(GetPosition(instruction), $"未知的闭包捕获类型: {captureKind}");
                    }
                }

                var sharedFrozen = ClosureEnvironment.BuildSharedFrozenIndex(localCapturedNames);
                instruction.InlineCache = new MakeClosureTemplateCache(
                    funcMeta,
                    localCapturedNames,
                    localCaptureOperands,
                    sharedFrozen,
                    _globalsOwnerId);

                ClosureEnvironment closureEnvironment = localCaptureCount == 0
                    ? (frame.ClosureEnvironment == null
                        ? ClosureEnvironment.Empty
                        : new ClosureEnvironment([], [], null, frame.ClosureEnvironment))
                    : new ClosureEnvironment(
                        localCapturedNames,
                        localCapturedCells,
                        sharedFrozen,
                        frame.ClosureEnvironment);
                var closure = new ClosureValue(funcMeta, closureEnvironment, pool);
                frame.RememberLocalClosure(funcMeta, closure);
                Stack.PushRef(closure);
            }
                break;
        }
    }
}
