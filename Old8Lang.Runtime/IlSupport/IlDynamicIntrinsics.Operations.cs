using System.Collections;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Runtime.IlSupport;

public static partial class IlDynamicIntrinsics
{
    public static object? Add(object? left, object? right)
    {
        if (TryInvokeBinaryOverload(left, "_add", right, out var result)) return result;
        if (left is int leftInt && right is int rightInt) return RequireIntRange((long)leftInt + rightInt, IntegerAddition);
        return UnwrapResult(IlValueBridge.Wrap(left).Plus(IlValueBridge.Wrap(right)));
    }

    internal const string IntegerAddition = "整数加法";
    internal const string IntegerSubtraction = "整数减法";
    internal const string IntegerMultiplication = "整数乘法";
    internal const string IntegerNegation = "整数取负";
    private const string IntegerDivision = "整数除法";

    internal static OverflowError IntegerOverflow(string operation, SourcePosition position) =>
        new(position, operation);

    /// <summary>int 运算结果超出 32 位范围时报错，不回绕也不提升；位置取当前语句。</summary>
    private static int RequireIntRange(long value, string operation) =>
        value is >= int.MinValue and <= int.MaxValue
            ? (int)value
            : throw IntegerOverflow(operation, IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition());

    public static bool IgnoreAndFalse(object? value) => false;

    public static bool IgnoreAndTrue(object? value) => true;

    public static object? IgnoreAndNull(object? value) => null;

    public static object? ReadGlobal(object? value, bool initialized, string name, SourcePosition position)
    {
        if (!initialized) throw new NameError(position, name);
        return value;
    }

    public static object? ValidateDecoratorSignature(object? callable, int expectedParameterCount,
        string decoratorName, SourcePosition position)
    {
        var resolved = RequireCallable(callable, position, decoratorName);
        var actual = resolved.ParameterNames.Length;
        if (actual != expectedParameterCount)
        {
            throw new ArgumentError(position,
                $"装饰器 '{decoratorName}' 返回的包装函数参数数量不匹配：期望 {expectedParameterCount} 个，实际 {actual} 个");
        }

        return resolved;
    }

    public static object? Sub(object? left, object? right)
    {
        if (TryInvokeBinaryOverload(left, "_sub", right, out var result)) return result;
        if (left is int leftInt && right is int rightInt) return RequireIntRange((long)leftInt - rightInt, IntegerSubtraction);
        return UnwrapResult(IlValueBridge.Wrap(left).Minus(IlValueBridge.Wrap(right)));
    }

    public static object? Mul(object? left, object? right)
    {
        if (TryInvokeBinaryOverload(left, "_mul", right, out var result)) return result;
        if (left is int leftInt && right is int rightInt) return RequireIntRange((long)leftInt * rightInt, IntegerMultiplication);
        return UnwrapResult(IlValueBridge.Wrap(left).Times(IlValueBridge.Wrap(right)));
    }

    public static object? Div(object? left, object? right)
    {
        if (left is int leftInt && right is int rightInt)
        {
            if (rightInt == 0)
                throw new ZeroDivisionError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition());
            return RequireIntRange((long)leftInt / rightInt, IntegerDivision);
        }
        if (left is double leftDouble && right is double rightDouble)
        {
            if (rightDouble == 0)
                throw new ZeroDivisionError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition());
            return leftDouble / rightDouble;
        }
        if (left is double ld && right is int ri)
        {
            if (ri == 0)
                throw new ZeroDivisionError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition());
            return ld / ri;
        }
        if (left is int li && right is double rd)
        {
            if (rd == 0)
                throw new ZeroDivisionError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition());
            return li / rd;
        }
        if (TryInvokeBinaryOverload(left, "_div", right, out var result)) return result;
        if (right is int zeroInt && zeroInt == 0)
        {
            throw new ZeroDivisionError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition());
        }
        if (right is double zeroDouble && zeroDouble == 0)
        {
            throw new ZeroDivisionError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition());
        }
        return UnwrapResult(IlValueBridge.Wrap(left).Divide(IlValueBridge.Wrap(right)));
    }

    public static object? Mod(object? left, object? right)
    {
        if (left is int leftInt && right is int rightInt)
        {
            if (rightInt == 0)
                throw new ZeroDivisionError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition());
            return (int)((long)leftInt % rightInt);
        }
        if (TryInvokeBinaryOverload(left, "_mod", right, out var result)) return result;
        if (IsZeroNumber(right))
            throw new ZeroDivisionError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition());
        return UnwrapResult(IlValueBridge.Wrap(left).Mod(IlValueBridge.Wrap(right)));
    }

    public static object? Pow(object? left, object? right)
    {
        if (TryInvokeBinaryOverload(left, "_pow", right, out var result)) return result;
        if (IsZeroNumber(left) && IsNegativeNumber(right))
            throw new ZeroDivisionError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition());
        if (left is int leftInt && right is int rightInt && rightInt >= 0)
        {
            try { return CheckedIntegerPower.Calculate(leftInt, rightInt); }
            catch (OverflowException) { throw new OverflowError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(), "整数幂运算"); }
        }
        return UnwrapResult(IlValueBridge.Wrap(left).Power(IlValueBridge.Wrap(right)));
    }

    private static bool IsZeroNumber(object? value) => value switch
    {
        int i => i == 0,
        long l => l == 0,
        double d => d == 0.0,
        float f => f == 0.0f,
        EnumLangValue e => e.Value == 0,
        IntLangValue i => i.Value == 0,
        DoubleLangValue d => d.Value == 0.0,
        _ => false
    };

    private static bool IsNegativeNumber(object? value) => value switch
    {
        int i => i < 0,
        long l => l < 0,
        double d => d < 0.0,
        float f => f < 0.0f,
        EnumLangValue e => e.Value < 0,
        IntLangValue i => i.Value < 0,
        DoubleLangValue d => d.Value < 0.0,
        _ => false
    };

    private static bool TryInvokeBinaryOverload(object? left, string methodName, object? right, out object? result)
    {
        result = null;
        if (left is not IlClassInstance instance) return false;
        var call = new IlCallArguments([right], []);
        if (!instance.TryInvokeMethodValue(methodName, call, out var value)) return false;
        result = value;
        return true;
    }

    public static object? Negate(object? value)
    {
        if (value is IlClassInstance instance &&
            instance.TryInvokeMethodValue("_neg", new IlCallArguments([], []), out var negated))
        {
            return negated;
        }

        return IlValueBridge.Wrap(value) switch
        {
            IntLangValue intValue => RequireIntRange(-(long)intValue.Value, IntegerNegation),
            DoubleLangValue doubleValue => -doubleValue.Value,
            AnyLangValue anyValue => UnwrapResult(anyValue.Negate()),
            var other => throw new InvalidOperationError(new SourcePosition(),
                $"一元负号运算符只支持整数和浮点数，实际为 {other.TypeToString()}")
        };
    }

    public static object? Not(object? value)
    {
        if (value is IlClassInstance instance &&
            instance.TryInvokeMethodValue("_not", new IlCallArguments([], []), out var negated))
        {
            return negated;
        }

        return IlValueBridge.Wrap(value) switch
        {
            BoolLangValue boolValue => !boolValue.Value,
            AnyLangValue anyValue => anyValue.LogicalNot().Value,
            var other => throw new InvalidOperationError(new SourcePosition(),
                $"NOT运算符只支持布尔类型，实际为 {other.TypeToString()}")
        };
    }

    public static bool Equal(object? left, object? right)
    {
        if (left is IlClassInstance leftInstance)
        {
            if (right is IlClassInstance &&
                leftInstance.TryInvokeMethodValue("_eq", new IlCallArguments([right], []), out var equalResult))
            {
                return RequireConditionBool(equalResult);
            }

            return right is IlClassInstance && leftInstance.Equals(right);
        }

        if (right is IlClassInstance) return false;
        if (left is int leftInt && right is int rightInt) return leftInt == rightInt;
        if (left is double leftDouble && right is double rightDouble) return leftDouble == rightDouble;
        if (left is int li && right is double rd) return li == rd;
        if (left is double ld && right is int ri) return ld == ri;
        if (left is string leftString && right is string rightString) return string.Equals(leftString, rightString, StringComparison.Ordinal);
        if (left is bool leftBool && right is bool rightBool) return leftBool == rightBool;
        if (left is char leftChar && right is char rightChar) return leftChar == rightChar;
        if (left is null && right is null) return true;
        if (left is null || right is null) return false;
        return IlValueBridge.Wrap(left).Equal(IlValueBridge.Wrap(right));
    }

    public static bool NotEqual(object? left, object? right) => !Equal(left, right);

    public static bool Less(object? left, object? right)
    {
        if (TryComparePrimitive(left, right, static (a, b) => a < b, static (a, b) => a < b, out var primitive))
            return primitive;
        if (TryInvokeCompareOverload(left, "_lt", right, out var result)) return result;
        return IlValueBridge.Wrap(left).Less(IlValueBridge.Wrap(right));
    }

    public static bool Greater(object? left, object? right)
    {
        if (TryComparePrimitive(left, right, static (a, b) => a > b, static (a, b) => a > b, out var primitive))
            return primitive;
        if (TryInvokeCompareOverload(left, "_gt", right, out var result)) return result;
        return IlValueBridge.Wrap(left).Greater(IlValueBridge.Wrap(right));
    }

    public static bool LessEqual(object? left, object? right)
    {
        if (TryComparePrimitive(left, right, static (a, b) => a <= b, static (a, b) => a <= b, out var primitive))
            return primitive;
        if (TryInvokeCompareOverload(left, "_le", right, out var result)) return result;
        return IlValueBridge.Wrap(left).LessEqual(IlValueBridge.Wrap(right));
    }

    public static bool GreaterEqual(object? left, object? right)
    {
        if (TryComparePrimitive(left, right, static (a, b) => a >= b, static (a, b) => a >= b, out var primitive))
            return primitive;
        if (TryInvokeCompareOverload(left, "_ge", right, out var result)) return result;
        return IlValueBridge.Wrap(left).GreaterEqual(IlValueBridge.Wrap(right));
    }

    private static bool TryComparePrimitive(object? left, object? right,
        Func<int, int, bool> intComparison, Func<double, double, bool> doubleComparison, out bool result)
    {
        result = false;
        if (left is int leftInt && right is int rightInt)
        {
            result = intComparison(leftInt, rightInt);
            return true;
        }

        if (left is int li && right is double rd)
        {
            result = doubleComparison(li, rd);
            return true;
        }

        if (left is double ld && right is int ri)
        {
            result = doubleComparison(ld, ri);
            return true;
        }

        if (left is double leftDouble && right is double rightDouble)
        {
            result = doubleComparison(leftDouble, rightDouble);
            return true;
        }

        return false;
    }

    private static bool TryInvokeCompareOverload(object? left, string methodName, object? right, out bool result)
    {
        result = false;
        if (left is not IlClassInstance instance) return false;
        if (!instance.TryInvokeMethodValue(methodName, new IlCallArguments([right], []), out var value)) return false;
        result = RequireConditionBool(value);
        return true;
    }

    public static bool In(object? item, object? collection)
    {
        var wrappedItem = IlValueBridge.Wrap(item);
        switch (collection)
        {
            case ILangList list:
                return list.In(wrappedItem);
            case Array array:
                foreach (var element in array)
                {
                    if (IlValueBridge.Wrap(element).Equal(wrappedItem))
                        return true;
                }
                return false;
            case IList list:
                foreach (var element in list)
                {
                    if (IlValueBridge.Wrap(element).Equal(wrappedItem))
                        return true;
                }
                return false;
            case string text:
                return wrappedItem is StringLangValue sub && text.Contains(sub.Value, StringComparison.Ordinal);
            case IDictionary dictionary:
            {
                var key = IlValueBridge.Unwrap(wrappedItem);
                return key is not null && dictionary.Contains(key);
            }
            default:
                throw new TypeError(new SourcePosition(), "集合类型", collection?.GetType().Name ?? "null",
                    "in 操作符右侧必须是集合类型");
        }
    }

    internal static object? AttachDeclaredFunctionType(object? value, string? annotation)
    {
        if (value is not (IlCallable or IlCallableFuncLangValue)) return value;
        if (string.IsNullOrWhiteSpace(annotation)) return value;
        var trimmed = TypeAliasRuntime.ExpandSignature(annotation);
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["const ".Length..].Trim();
        if (!FunctionTypeCompatibility.IsArrowAnnotation(trimmed) &&
            !trimmed.StartsWith("function<", StringComparison.OrdinalIgnoreCase))
            return value;
        return value switch
        {
            IlCallable callable => callable.WithDeclaredFunctionType(trimmed),
            IlCallableFuncLangValue wrapped => new IlCallableFuncLangValue(
                wrapped.Callable.WithDeclaredFunctionType(trimmed)),
            _ => value
        };
    }

    private static bool ContainsGenericParameterToken(string annotation)
    {
        for (var index = 0; index < annotation.Length; index++)
        {
            if (!char.IsLetter(annotation[index]) && annotation[index] != '_') continue;
            var start = index;
            while (index < annotation.Length &&
                   (char.IsLetterOrDigit(annotation[index]) || annotation[index] == '_'))
            {
                index++;
            }

            var length = index - start;
            if (length == 1 && char.IsUpper(annotation[start]) &&
                !IlTypeIntrinsics.IsKnownUserType(annotation[start..index])) return true;
        }

        return false;
    }

    public static object? ThrowConstAssignment(string variableName, SourcePosition position)
    {
        throw new TypeError(position, "any", "any", $"不能修改 const 变量 '{variableName}'");
    }

    public static object? InvokeCallable(
        object? callable,
        object?[] positional,
        KeyValuePair<string, object?>[] named,
        SourcePosition position)
    {
        switch (callable)
        {
            case IlCallable direct:
                return direct.Invoke(positional, named, position);
            case IlCallableFuncLangValue wrapped:
                return wrapped.Callable.Invoke(positional, named, position);
            case FuncLangValue languageFunction when named.Length == 0:
                List<LangExpression> bridgedArguments =
                    [.. positional.Select(value => (LangExpression)new BridgedArgumentExpression(IlValueBridge.Wrap(value)))];
                return UnwrapResult(languageFunction.Run(RuntimeContexts.CreateIsolated().ToLegacyManager(), bridgedArguments));
            case Delegate function when named.Length == 0:
                return IlValueBridge.InvokeDelegate(function, positional);
            default:
                throw new TypeError(position, "function", callable?.GetType().Name ?? "null", "该值不可调用");
        }
    }

    public static IlCallable RequireCallable(object? value, SourcePosition position, string owner)
    {
        switch (value)
        {
            case IlCallable callable:
                return callable;
            case IlCallableFuncLangValue wrapped:
                return wrapped.Callable;
            case FuncLangValue function:
                return new IlCallable(function.Id?.IdName ?? owner,
                    function.Ids?.Select(static id => id.IdName).ToArray() ?? [],
                    function.Ids?.Any(static id => id.IsParams) ?? false,
                    call => UnwrapResult(function.Run(RuntimeContexts.CreateIsolated().ToLegacyManager(),
                        [.. call.Positional.Select(item =>
                            (LangExpression)new BridgedArgumentExpression(IlValueBridge.Wrap(item)))])),
                    parameterTypes: function.Ids?.Select(static id => id.AssumptionType ?? string.Empty).ToArray(),
                    returnType: function.Id?.AssumptionType,
                    parameterOptional: function.Ids?.Select(static id => id.DefaultValue is not null).ToArray(),
                    isGenerator: function.IsGenerator);
            default:
                throw new TypeError(position, "function", IlTypeIntrinsics.DescribeType(value),
                    $"装饰器 '{owner}' 必须返回函数");
        }
    }

    public static object? InvokeCallableOr(
        object? value,
        IlCallArguments call,
        SourcePosition position,
        Func<IlCallArguments, object?> fallback)
    {
        if (value is IlCallable or IlCallableFuncLangValue or FuncLangValue or Delegate)
        {
            return InvokeCallable(value, call.Positional, call.Named, position);
        }

        return fallback(call);
    }

    public static bool IsType(object? value, string typeName, IRuntimeContext? manager = null) =>
        IfPatternRuntime.IsTypeMatch(value, typeName, manager?.ToLegacyManager());

    public static bool Xor(object? left, object? right) =>
        RequireConditionBool(left) ^ RequireConditionBool(right);

    public static object? AsType(object? value, string typeName, IRuntimeContext? manager = null)
    {
        if (value is IlClassInstance classInstance)
            return classInstance.IsAssignableTo(typeName) ? value : null;
        var target = new TypeLangValue(typeName);
        try
        {
            var converted = IlValueBridge.Wrap(value).Converse(target, manager ?? RuntimeContexts.CreateIsolated());
            return UnwrapResult(converted);
        }
        catch (TypeError)
        {
            return null;
        }
    }

}
