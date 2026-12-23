using System.Reflection;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Execution;

/// <summary>把语言层抛出值/宿主异常统一还原为可跨 finally、await using 与 async scope 传播的异常。</summary>
public static class ThrownExceptionRuntime
{
    public static Exception ToException(object? value, SourcePosition position,
        string? nullMessage = null)
    {
        if (value is Exception exception)
            return FromException(exception, position);
        if (value is ExceptionWrapper wrapper)
            return FromException(wrapper.Exception, position);
        if (value is ErrorLangValue error)
            return error.EnsureException(position);
        if (value is LangValueType langValue)
            return new LangThrownException(langValue,
                LangErrorRuntime.CreateRawThrowDiagnostic(langValue, position));
        if (value is null)
            return new InvalidOperationError(position, nullMessage ?? "记录了空异常");

        var display = StructuralPatternRuntime.ToLangValue(value);
        return new LangThrownException(value, display,
            LangErrorRuntime.CreateRawThrowDiagnostic(display, position));
    }

    private static Exception FromException(Exception exception, SourcePosition position)
    {
        while (exception is TargetInvocationException { InnerException: { } inner })
            exception = inner;
        if (exception is Old8Exception or LangThrownException or OperationCanceledException)
            return exception;
        return exception;
    }
}
