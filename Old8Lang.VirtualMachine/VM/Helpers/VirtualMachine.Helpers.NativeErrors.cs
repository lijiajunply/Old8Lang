using System.Reflection;
using System.Runtime.ExceptionServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Runtime;
using Old8Lang.Runtime.IlSupport;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 虚拟机 - 原生调用边界：宿主异常在这里转换为语言错误，错误码和消息与解释器、IL 一致。
/// </summary>
public partial class VirtualMachine
{
    /// <summary>执行内置全局函数，宿主异常带上调用位置转换为语言错误。</summary>
    private object? InvokeGlobalFunction(IGlobalFunction function, string name, object?[] args, Instruction? instruction)
    {
        try
        {
            return function.ExecuteInVM(args);
        }
        catch (InvalidOperationError error) when (error.Position.Line <= 0 && instruction is not null)
        {
            throw new InvalidOperationError(GetPosition(instruction), error.OriginalMessage);
        }
        catch (Exception exception) when (IsHostFailure(exception))
        {
            var position = instruction is null ? default : GetPosition(instruction);
            throw exception switch
            {
                OperationCanceledException => new OperationCancelledError(position, name, exception),
                // 参数个数在执行前检查，与解释器一样报参数错误，不与执行中的失败混同。
                ArgumentException when args.Length < function.MinParameterCount ||
                                       function.MaxParameterCount != -1 && args.Length > function.MaxParameterCount =>
                    new ArgumentError(position, exception.Message),
                _ => GlobalFunctionIlBoundary.WrapHostException(
                    exception, name, position.Line, position.Column, position.FileName)
            };
        }
    }

    /// <summary>调用静态类方法，宿主报告的非法实参转换为带调用位置的参数错误；任务状态类异常不在此转换。</summary>
    private bool TryInvokeStaticClassMethod(string name, object?[] args, Instruction? instruction, out object? result)
    {
        var position = instruction is null ? default : GetPosition(instruction);
        try
        {
            return TryInvokeStaticClassMethod(name, args, position, out result);
        }
        catch (ArgumentException exception)
        {
            throw HostExceptionBridge.Translate(exception, position);
        }
    }

    /// <summary>
    /// 转换反射调用宿主方法时的异常。参数类异常与解释器、IL 一样经 <see cref="HostExceptionBridge"/> 归类；
    /// 整数除零留给指令循环转换。不需要转换的异常原样抛出，保留调用栈。
    /// </summary>
    private Exception TranslateHostMethodFailure(Exception exception, SourcePosition position)
    {
        if (exception is DivideByZeroException || !IsHostFailure(exception))
            ExceptionDispatchInfo.Capture(exception).Throw();

        return exception switch
        {
            HostArgumentException => new ArgumentError(position, exception.Message),
            ArgumentException or FormatException or IndexOutOfRangeException or NullReferenceException =>
                HostExceptionBridge.Translate(exception, position),
            _ => new InvalidOperationError(position, exception.Message, exception)
        };
    }

    /// <summary>
    /// 是否为需要转换的宿主异常。语言错误、语言抛出值、内部控制信号、脚本取消和进程级故障必须原样传播。
    /// </summary>
    private bool IsHostFailure(Exception exception) =>
        exception is not (Old8Exception or ILanguageThrow or OutOfMemoryException or StackOverflowException
            or AccessViolationException or TargetInvocationException { InnerException: Old8Exception or ILanguageThrow }) &&
        !LangErrorRuntime.IsInternalControlSignal(exception) &&
        !(exception is OperationCanceledException && StructuredCancellationToken.IsCancellationRequested);

    private static bool IsLanguageErrorValue(object? value) =>
        value is ErrorLangValue or Old8Exception || value is not null && BusinessErrorRuntime.GetState(value) is not null;
}
