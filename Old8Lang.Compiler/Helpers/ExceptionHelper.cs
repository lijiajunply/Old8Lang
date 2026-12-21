using Old8Lang.AST.Expression;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Compiler.Helpers;

public static class ExceptionHelper
{
    public static bool IsMatch(Exception exception, string? exceptionType) =>
        IsMatchWithType(exception, exceptionType, null);

    public static bool IsMatchWithType(Exception exception, string? exceptionType, Type? expectedIdentity)
    {
        if (string.IsNullOrEmpty(exceptionType) || exceptionType == "Exception" || exceptionType == "Old8Exception")
        {
            return true;
        }

        // 反射/委托调用会把语言异常再包一层 TargetInvocationException，
        // 与 catch 变量绑定（ExceptionWrapper.Bind）保持一致，先剥到真实异常。
        while (exception is System.Reflection.TargetInvocationException { InnerException: { } innerException })
        {
            exception = innerException;
        }

        // 语言层 throw 的值按自身类型名参与匹配（与解释器 IsMatch 一致），并沿用共享父类关系。
        if (exception is LangThrownException thrown)
        {
            var payload = thrown.GetNativePayload();
            if (BusinessErrorRuntime.GetState(payload) is not null)
                return BusinessErrorRuntime.MatchesExpectedName(payload, exceptionType, expectedIdentity);

            // 普通类实例按可见声明编译出的类型身份匹配：选择性别名在调用方登记到
            // ClassVar，未导入的原名不登记，因此未声明名字不会因对象类名相同而误命中。
            if (expectedIdentity is not null)
            {
                if (payload is not null && expectedIdentity.IsInstanceOfType(payload))
                    return true;

                if (payload is LangValueType payloadValue &&
                    payloadValue.GetValue() is { } nativePayload &&
                    expectedIdentity.IsInstanceOfType(nativePayload))
                    return true;

                return false;
            }

            var thrownType = thrown.Value.TypeToString();
            return thrownType == exceptionType || LangErrorTypes.IsSameOrSubtype(thrownType, exceptionType);
        }

        if (exception is Old8Exception old8)
        {
            if (string.Equals(old8.ErrorCode, exceptionType, StringComparison.Ordinal))
            {
                return true;
            }

            var languageType = LangErrorRuntime.GetOrCreateBody(old8).TypeName;
            if (languageType == exceptionType || LangErrorTypes.IsSameOrSubtype(languageType, exceptionType))
            {
                return true;
            }
        }

        // CLR 直接抛出的少数异常（如除零）先归一成语言错误，
        // 否则 `catch (ZeroDivisionError e)` 只能在解释器/VM 命中。
        var currentType = ExceptionWrapper.ToLanguageError(exception).GetType();
        while (currentType is not null)
        {
            // Exact match
            if (currentType.Name == exceptionType)
            {
                return true;
            }

            // Full name match
            if (currentType.FullName == exceptionType)
            {
                return true;
            }

            // Namespace match (e.g. "Error.RuntimeError")
            if (currentType.FullName?.EndsWith($".{exceptionType}") == true ||
                currentType.FullName?.Contains($".{exceptionType}.") == true)
            {
                return true;
            }

            // Base type
            currentType = currentType.BaseType;
        }

        return false;
    }
}
