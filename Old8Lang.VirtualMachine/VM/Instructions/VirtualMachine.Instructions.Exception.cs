using System.Collections;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.InstanceMethods.Core;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>
    /// 执行异常处理指令
    /// </summary>
    private void ExecuteExceptionOperation(Instruction instruction, CallFrame frame)
    {
        switch (instruction.OpCode)
        {
            case OpCode.Throw:
            {
                var exceptionValue = Stack.Pop();

                // 抛出点位置在分发侧登记，覆盖内联快速路径与慢路径
                NoteThrowPosition(exceptionValue, instruction);

                // 异常断点：在 throw 点、按 caught/uncaught 分类决定是否暂停。
                MaybePauseOnException(exceptionValue, frame, instruction);

                // 快速路径：当前帧存在匹配的 catch 块时直接跳转，跳过 new VmException + .NET 栈回溯
                if (TryHandleExceptionInline(exceptionValue, frame, frame.Function))
                    return;
                // 慢路径：当前帧无匹配处理器，通过 C# 异常机制跨帧传播
                throw new VmException(exceptionValue.ToObject());
            }

            case OpCode.ThrowError:
            {
                // 操作数: [错误类别, 消息]。直接抛结构化语言异常（非 VmException），
                // 未捕获时宿主按 Old8Exception 分类；本帧 catch 由外层 HandleException 处理。
                var operands = (object[])instruction.Operand!;
                var category = (string)operands[0];
                var message = (string)operands[1];
                throw VmExceptionAndSuperValidationHelper.CreateStructuredError(category, message, GetPosition(instruction));
            }

            case OpCode.TryBegin:
            {
                // TryBegin操作：开始try块
                // 操作数: [catchOffset, finallyOffset]
                var operands = (int[])instruction.Operand!;
                int catchOffset = operands[0];
                int finallyOffset = operands.Length > 1 ? operands[1] : -1;

                // 创建异常处理器并压入栈
                var handler = new ExceptionHandler
                {
                    CatchIP = catchOffset,
                    FinallyIP = finallyOffset,
                    EndIP = -1, // 将在TryEnd时设置
                    InFinally = false
                };
                ExceptionHandlers.Push(handler);
            }
                break;

            case OpCode.TryEnd:
            {
                // TryEnd操作：结束try块
                // 如果没有异常，跳过catch块，执行finally块（如果有）
                if (ExceptionHandlers.Count > 0)
                {
                    var handler = ExceptionHandlers.Peek();

                    // 如果有finally块，跳转到finally
                    if (handler.FinallyIP >= 0)
                    {
                        frame.IP = handler.FinallyIP;
                    }
                    // 否则跳过整个try-catch块
                    else if (handler.EndIP >= 0)
                    {
                        frame.IP = handler.EndIP;
                    }
                }
            }
                break;

            case OpCode.CatchBegin:
            {
                // CatchBegin操作：开始catch块
                // 异常对象应该已经在栈上
                // 这里不需要做特殊处理，只是标记进入catch块
            }
                break;

            case OpCode.CatchEnd:
            {
                // CatchEnd操作：结束catch块
                // 跳转到finally块（如果有）或结束
                if (ExceptionHandlers.Count > 0)
                {
                    var handler = ExceptionHandlers.Peek();

                    // 如果有finally块，跳转到finally
                    if (handler.FinallyIP >= 0)
                    {
                        frame.IP = handler.FinallyIP;
                    }
                    // 否则跳到结束
                    else if (handler.EndIP >= 0)
                    {
                        frame.IP = handler.EndIP;
                    }
                }
            }
                break;

            case OpCode.FinallyBegin:
            {
                // FinallyBegin操作：开始finally块
                if (ExceptionHandlers.Count > 0)
                {
                    var handler = ExceptionHandlers.Peek();
                    handler.InFinally = true;
                }
            }
                break;

            case OpCode.FinallyEnd:
            {
                // FinallyEnd操作：结束finally块
                // 弹出异常处理器
                if (ExceptionHandlers.Count > 0)
                {
                    ExceptionHandlers.Pop();
                }
            }
                break;

            case OpCode.GetField:
                ExecuteGetFieldInstruction(instruction, frame);
                break;

            case OpCode.SetField:
            case OpCode.GetSuperField:
            case OpCode.SetSuperField:
            case OpCode.NewObject:
                ExecuteObjectFieldWriteOrNewInstruction(instruction, frame);
                break;

            case OpCode.CallMethod:
                ExecuteCallMethodInstruction(instruction, frame);
                break;

            case OpCode.LoadSuper:
            case OpCode.LoadThis:
            case OpCode.CallSuperMethod:
                ExecuteSuperAccessInstruction(instruction, frame);
                break;
        }
    }

    /// <summary>
    /// 登记语言 throw 的抛出点。内联 catch、跨帧慢路径与任务收尾都按载荷读取该位置；
    /// null 与基础类型也必须登记，否则 WhenAll 子项记录拿不到 throw 行号。
    /// </summary>
    private void NoteThrowPosition(VmValue exceptionValue, Instruction instruction)
    {
        var payload = exceptionValue.Kind == VmValueKind.Object
            ? exceptionValue.ObjectRef
            : exceptionValue.ToObject();
        LangErrorBridge.NoteVmThrowPosition(payload, GetPosition(instruction));
    }

}
