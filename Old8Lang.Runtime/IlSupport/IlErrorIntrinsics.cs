using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译后端的错误构造、抛出/重抛、catch 类型匹配与业务异常初始化辅助。
/// </summary>
public static class IlErrorIntrinsics
{
    public static object? Construct(
        string typeName,
        object?[] positional,
        KeyValuePair<string, object?>[] named,
        SourcePosition position)
    {
        var body = LangErrorFactory.Create(typeName, positional, named, position);
        return new ErrorLangValue(body);
    }

    public static Exception Throw(object? value, object? cause, bool hasFrom, SourcePosition position) =>
        throw LangErrorBridge.CreateThrowException(value, cause, hasFrom, position);

    public static Exception Rethrow(SourcePosition position) =>
        throw LangErrorRuntime.CreateRethrowException(position);

    public static bool IsCatchable(Exception exception) =>
        exception is not Old8Lang.Runtime.IlSupport.IlControlSignalException &&
        !LangErrorRuntime.IsInternalControlSignal(exception);

    public static int GetHandlerDepth() => LangErrorBridge.GetHandlerDepth();

    public static void TrimHandlers(int depth) => LangErrorBridge.TrimHandlers(depth);

    public static bool MatchesCatch(
        Exception exception,
        string[] typeNames,
        Type?[]? expectedIdentities)
    {
        if (typeNames.Length == 0) return true;
        for (var index = 0; index < typeNames.Length; index++)
        {
            var expectedIdentity = expectedIdentities is not null && index < expectedIdentities.Length
                ? expectedIdentities[index]
                : null;
            if (MatchesType(exception, typeNames[index], expectedIdentity)) return true;
        }

        return false;
    }

    private static bool MatchesType(Exception exception, string exceptionType, Type? expectedIdentity)
    {
        if (string.IsNullOrEmpty(exceptionType) || exceptionType is "Exception" or "Old8Exception")
            return true;

        while (exception is TargetInvocationException { InnerException: { } inner })
            exception = inner;

        if (exception is Old8Exception old8)
        {
            if (string.Equals(old8.ErrorCode, exceptionType, StringComparison.Ordinal))
                return true;
            var languageType = LangErrorRuntime.GetOrCreateBody(old8).TypeName;
            if (string.Equals(languageType, exceptionType, StringComparison.Ordinal) ||
                LangErrorTypes.IsSameOrSubtype(languageType, exceptionType))
                return true;
        }

        if (exception is LangThrownException thrown)
        {
            var payload = thrown.GetNativePayload();
            if (BusinessErrorRuntime.GetState(payload) is not null)
                return BusinessErrorRuntime.MatchesExpectedName(payload, exceptionType, expectedIdentity);

            if (expectedIdentity is not null)
            {
                if (payload is not null && expectedIdentity.IsInstanceOfType(payload)) return true;
                if (payload is LangValueType payloadValue &&
                    payloadValue.GetValue() is { } nativePayload &&
                    expectedIdentity.IsInstanceOfType(nativePayload))
                    return true;
                return false;
            }

            if (payload is IlClassInstance)
            {
                return false;
            }

            if (payload is LangValueType languageValue)
            {
                var thrownType = languageValue.TypeToString();
                return string.Equals(thrownType, exceptionType, StringComparison.Ordinal) ||
                       LangErrorTypes.IsSameOrSubtype(thrownType, exceptionType);
            }

            if (payload is string) return exceptionType is "String" or "string";
            return payload is not null &&
                   string.Equals(payload.GetType().Name, exceptionType, StringComparison.Ordinal);
        }

        var currentType = ExceptionWrapper.ToLanguageError(exception).GetType();
        while (currentType is not null)
        {
            if (currentType.Name == exceptionType) return true;
            if (currentType.FullName == exceptionType) return true;
            if (currentType.FullName?.EndsWith($".{exceptionType}", StringComparison.Ordinal) == true ||
                currentType.FullName?.Contains($".{exceptionType}.", StringComparison.Ordinal) == true)
                return true;
            currentType = currentType.BaseType;
        }

        return false;
    }

    public static object? BindCatch(Exception exception) => ExceptionWrapper.Bind(exception);

    public static void PushHandler(Exception exception, object? boundValue, SourcePosition position)
    {
        var capture = LangErrorRuntime.CaptureException(exception, position);
        LangErrorRuntime.PushHandler(boundValue, capture);
    }

    public static void PopHandler() => LangErrorRuntime.PopHandler();

    public static CapturedLangError GetCatchCapture(Exception exception, SourcePosition position) =>
        LangErrorRuntime.CaptureException(exception, position);

    public static void PushHandlerValue(object? boundValue, CapturedLangError capture) =>
        LangErrorRuntime.PushHandler(boundValue, capture);

    public static bool IsFilterAccepted(object? value) => CatchFilterRuntime.IsAccepted(value);

    public static void RegisterBusinessError(
        string className,
        Type identity,
        string? parentName,
        Type? parentIdentity,
        bool hasExplicitInit,
        SourcePosition position)
    {
        BusinessErrorRuntime.Register(
            className,
            identity,
            parentName,
            hasExplicitInit,
            position,
            resolveBusinessParent: _ =>
                parentIdentity is not null && BusinessErrorRuntime.TryGetInfo(parentIdentity, out var info)
                    ? info
                    : null);
    }

    public static void BindBusinessInstance(object? instance) =>
        BusinessErrorRuntime.BindBusinessInstance(instance);

    public static void InitializeBusinessDefault(object? instance, IlCallArguments call, SourcePosition position)
    {
        if (instance is null) return;
        var namedNames = call.Named.Select(static pair => pair.Key).ToArray();
        var namedValues = call.Named.Select(static pair => pair.Value).ToArray();
        BusinessErrorRuntime.InitializeDefaultBusiness(instance, call.Positional, namedNames, namedValues,
            position.Line, position.Column, position.FileName);
    }

    public static void InitializeBusinessBaseFromArgs(object? instance, IlCallArguments call, SourcePosition position)
    {
        if (instance is null) return;
        var namedNames = call.Named.Select(static pair => pair.Key).ToArray();
        var namedValues = call.Named.Select(static pair => pair.Value).ToArray();
        BusinessErrorRuntime.InitializeBusinessBaseFromArgs(instance, call.Positional, namedNames, namedValues,
            position.Line, position.Column, position.FileName);
    }

    public static void EnsureBusinessInitialized(object? instance, SourcePosition position)
    {
        if (instance is not null) BusinessErrorRuntime.EnsureInitialized(instance, position);
    }
}
