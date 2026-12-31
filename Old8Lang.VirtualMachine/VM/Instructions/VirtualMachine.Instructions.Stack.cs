using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using System.Runtime.CompilerServices;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>
    /// 执行栈操作指令
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void ExecuteStackOperation(Instruction instruction, CallFrame frame)
    {
        switch (instruction.OpCode)
        {
            case OpCode.Nop:
                // 无操作
                break;

            case OpCode.LoadConst:
            {
                // 优先使用调用帧的常量池（用于模块导入的函数）
                var constantPool = frame.ConstantPool ?? _bytecodeFile.ConstantPool;
                Stack.Push(constantPool.GetConstantValue(instruction.IntOperand));
            }
                break;

            case OpCode.LoadLocal:
            {
                // 被闭包按引用捕获的局部变量槽位里放的是共享单元，读取时解引用
                var localValue = frame.Locals[instruction.IntOperand];
                Stack.Push(localValue.Kind == VmValueKind.UpValue ? localValue.AsUpValue.Value : localValue);
            }
                break;

            case OpCode.StoreLocal:
            {
                int localIndex = instruction.IntOperand;
                var localValue = Stack.Pop();
                // 已装箱的槽位要写进共享单元，而不是把盒子本身替换掉，
                // 否则闭包持有的盒子会与外层脱离，写回失效
                if (frame.Locals[localIndex].Kind == VmValueKind.UpValue)
                {
                    frame.Locals[localIndex].AsUpValue.Value = localValue;
                }
                else
                {
                    frame.Locals[localIndex] = localValue;
                }
            }
                break;

            case OpCode.RefreshLocalBinding:
            {
                // 循环变量每轮迭代换一个新的共享单元：已经装箱时换成新盒子，
                // 此前创建的闭包继续持有旧盒子（各自保留当轮的值）；未装箱则无事发生。
                int localIndex = instruction.IntOperand;
                if (frame.Locals[localIndex].Kind == VmValueKind.UpValue)
                {
                    frame.Locals[localIndex] = VmValue.FromUpValue(new UpValueCell(frame.Locals[localIndex].AsUpValue.Value));
                }
            }
                break;

            case OpCode.LoadGlobal:
            {
                string varName = (string)instruction.Operand!;
                if (frame.ClosureEnvironment is { IsEmpty: false } closureEnv)
                {
                    Stack.Push(ResolveGlobalVmValue(closureEnv, varName, instruction));
                    break;
                }

                var slot = instruction.CachedGlobalSlot;
                if (slot == null || slot.Owner != _globalsOwnerId)
                {
                    if (!_globals.ContainsKey(varName) &&
                        TryResolveDefiningFileClass(frame, varName, out var localClass))
                    {
                        Stack.PushObject(localClass);
                        break;
                    }

                    slot = ResolveGlobalSlot(varName, instruction);
                    instruction.CachedGlobalSlot = slot;
                }

                Stack.Push(slot.GetValue());
            }
                break;

            case OpCode.StoreGlobal:
            {
                string varName = (string)instruction.Operand!;
                var globalValue = Stack.Pop();
                // 被闭包捕获的名字写进共享单元；否则写全局表
                if (frame.ClosureEnvironment is null or { IsEmpty: true })
                {
                    var slot = instruction.CachedGlobalSlot;
                    if (slot == null || slot.Owner != _globalsOwnerId)
                    {
                        slot = GetOrCreateGlobalSlot(varName);
                        instruction.CachedGlobalSlot = slot;
                    }

                    slot.SetValue(globalValue);
                    slot.LastStoreLine = instruction.LineNumber ?? 0;
                    slot.LastStoreColumn = instruction.ColumnNumber ?? 0;
                    slot.LastStoreFromNested = !IsMainExecutionFrame(frame);
                    // 本文件重新赋值后，原先的模块导入别名不再成立
                    ClearImportedGlobalAlias(varName);
                }
                else if (!frame.ClosureEnvironment.TrySetVmValue(varName, globalValue))
                {
                    SetGlobalVmValueAt(varName, globalValue, instruction, !IsMainExecutionFrame(frame));
                }
            }
                break;

            case OpCode.Pop:
                Stack.PopDiscard();
                break;

            case OpCode.Dup:
                Stack.Dup();
                break;

            case OpCode.LoadNull:
                Stack.PushNull();
                break;

            case OpCode.LoadTrue:
                Stack.PushBool(true);
                break;

            case OpCode.LoadFalse:
                Stack.PushBool(false);
                break;

            case OpCode.Swap:
                Stack.Swap();
                break;

            case OpCode.IsNull:
            {
                // 语言 null 身份判定：按表示判断，不经过 Equal/_eq 重载
                var value = Stack.Pop();
                Stack.PushBool(value.IsNull ||
                               (value.Kind == VmValueKind.Object && value.AsObject is NullLangValue));
            }
                break;

            case OpCode.LoadAnnotationCleared:
            {
                Stack.PushBool(IsAnnotationCleared(frame, instruction));
            }
                break;

            case OpCode.MarkAnnotationCleared:
            {
                if (instruction.Operand is int clearedLocalIndex)
                {
                    (frame.ClearedAnnotationLocals ??= new HashSet<int>()).Add(clearedLocalIndex);
                    // 已被闭包捕获的槽位存共享单元：清除标记写进单元，闭包才能一起看到
                    if (frame.Locals[clearedLocalIndex].Kind == VmValueKind.UpValue)
                    {
                        frame.Locals[clearedLocalIndex].AsUpValue.AnnotationCleared = true;
                    }
                }
                else
                {
                    var name = (string)instruction.Operand!;
                    if (frame.ClosureEnvironment is { } closureEnv && closureEnv.HasCapturedBinding(name))
                    {
                        closureEnv.MarkAnnotationCleared(name);
                    }
                    else
                    {
                        _globalsState.ClearedAnnotations[name] = 0;
                    }
                }
            }
                break;

            case OpCode.MarkAnnotationActive:
            {
                if (instruction.Operand is int activeLocalIndex)
                {
                    frame.ClearedAnnotationLocals?.Remove(activeLocalIndex);
                    if (frame.Locals[activeLocalIndex].Kind == VmValueKind.UpValue)
                    {
                        frame.Locals[activeLocalIndex].AsUpValue.AnnotationCleared = false;
                    }
                }
                else
                {
                    var name = (string)instruction.Operand!;
                    if (frame.ClosureEnvironment is { } closureEnv && closureEnv.HasCapturedBinding(name))
                    {
                        closureEnv.MarkAnnotationActive(name);
                    }
                    else
                    {
                        _globalsState.ClearedAnnotations.TryRemove(name, out _);
                    }
                }
            }
                break;

            case OpCode.EnsureNotDeleted:
            {
                // 变量可能被 `del` 过：读取后立刻校验不是删除标记
                var guarded = Stack.Peek();
                if (IsDeletedVmValue(guarded))
                {
                    throw new VariableDeletedError(GetPosition(instruction), (string)instruction.Operand!);
                }
            }
                break;

            case OpCode.DeleteLocal:
            {
                int localIndex = instruction.IntOperand;
                var slot = frame.Locals[localIndex];
                // 被闭包捕获的槽位存共享单元，删除要写进单元，闭包与外层都能观察到
                var current = slot.Kind == VmValueKind.UpValue ? slot.AsUpValue.Value : slot;
                if (IsDeletedVmValue(current))
                {
                    throw new VariableDeletedError(
                        GetPosition(instruction), ResolveLocalName(frame, localIndex));
                }

                var sentinel = VmValue.FromObject(DeletedLangValue.Instance);
                if (slot.Kind == VmValueKind.UpValue)
                {
                    slot.AsUpValue.Value = sentinel;
                }
                else
                {
                    frame.Locals[localIndex] = sentinel;
                }
            }
                break;

            case OpCode.DeleteGlobal:
            {
                // 捕获变量经共享单元删除，其余写全局表（与 StoreGlobal 的解析顺序一致）
                string varName = (string)instruction.Operand!;
                var sentinel = VmValue.FromObject(DeletedLangValue.Instance);

                if (frame.ClosureEnvironment is { IsEmpty: false } closureEnv &&
                    closureEnv.TryGetVmValue(varName, out var capturedValue))
                {
                    if (IsDeletedVmValue(capturedValue))
                    {
                        throw new VariableDeletedError(GetPosition(instruction), varName);
                    }

                    closureEnv.TrySetVmValue(varName, sentinel);
                    break;
                }

                if (!TryGetGlobalVmValue(varName, out var globalValue))
                {
                    throw new NameError(GetPosition(instruction), varName);
                }

                if (IsDeletedVmValue(globalValue))
                {
                    throw new VariableDeletedError(GetPosition(instruction), varName);
                }

                SetGlobalVmValueAt(varName, sentinel, instruction, !IsMainExecutionFrame(frame));
            }
                break;
        }
    }

    /// <summary>
    /// 判断类型化值是否为删除标记。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsDeletedVmValue(VmValue value)
    {
        return value.Kind == VmValueKind.Object &&
               ReferenceEquals(value.AsObject, DeletedLangValue.Instance);
    }

    /// <summary>
    /// 绑定注解是否已在运行期被 `del` 清除：整数操作数是当前帧局部槽位；
    /// 字符串操作数先按闭包捕获绑定解析（归属环境各自隔离），未捕获时才是全局绑定。
    /// </summary>
    private bool IsAnnotationCleared(CallFrame frame, Instruction instruction)
    {
        if (instruction.Operand is int localIndex)
        {
            if (frame.ClearedAnnotationLocals?.Contains(localIndex) == true)
            {
                return true;
            }

            // 被闭包捕获的槽位：清除标记记在共享单元上（外层 del 后闭包写回也要放行）
            var slot = frame.Locals[localIndex];
            return slot.Kind == VmValueKind.UpValue && slot.AsUpValue.AnnotationCleared;
        }

        var name = (string)instruction.Operand!;
        if (frame.ClosureEnvironment is { } closureEnv && closureEnv.HasCapturedBinding(name))
        {
            return closureEnv.IsAnnotationCleared(name);
        }

        return _globalsState.ClearedAnnotations.ContainsKey(name);
    }

    /// <summary>
    /// 解析局部槽位对应的变量名（运行期调试信息缺失时退回参数表或占位名）。
    /// </summary>
    private static string ResolveLocalName(CallFrame frame, int index)
    {
        if (frame.Function.LocalVariableNames.TryGetValue(index, out var name))
        {
            return name;
        }

        var parameters = frame.Function.Parameters;
        return index >= 0 && index < parameters.Count ? parameters[index] : $"<local{index}>";
    }
}
