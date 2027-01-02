using System.Globalization;
using System.Reflection;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Runtime.IlSupport;

// ReSharper disable CheckNamespace
namespace Old8Lang.AST.Expression.Value;

public partial class FuncLangValue
{
    /// <summary>原生方法缺省实参占位：保持槽位位置，由调用核心填入反射默认值。</summary>
    private sealed class NativeDefaultArgumentValue(int parameterIndex) : LangValueType
    {
        public int ParameterIndex { get; } = parameterIndex;

        public override object? GetValue() => this;

        public override TResult Accept<TResult>(Old8Lang.AST.Visitor.IVisitor<TResult> visitor) =>
            throw new NotSupportedException("默认参数占位值不参与表达式访问");
    }

    private static int FindParamArrayIndex(ParameterInfo[] parameters)
    {
        for (var i = parameters.Length - 1; i >= 0; i--)
        {
            if (parameters[i].GetCustomAttribute<ParamArrayAttribute>() is not null)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 面向已求值实参的原生方法直调入口：不触发任何 <c>CreateInterpreter</c>，供 VM 字节码分派与模块原生方法使用。
    /// </summary>
    /// <param name="positionalArgs">已求值的位置实参。</param>
    /// <param name="namedArgs">已求值的命名实参（可选）。</param>
    /// <param name="callPosition">调用点位置。</param>
    /// <param name="obj">实例方法接收者（可选）。</param>
    /// <param name="standardLibraries">调用期间可见的标准库目录；缺省使用当前原生上下文或进程默认目录。</param>
    public LangValueType InvokeNativeEvaluated(
        IReadOnlyList<LangValueType> positionalArgs,
        IReadOnlyList<(string Name, LangValueType Value)>? namedArgs,
        SourcePosition callPosition,
        AnyLangValue? obj = null,
        StandardLibraryCatalog? standardLibraries = null,
        IRuntimeContext? runtimeContext = null)
    {
        ArgumentNullException.ThrowIfNull(positionalArgs);
        if (Method is null)
        {
            throw new InvalidOperationError(callPosition, "方法引用为空");
        }

        IReadOnlyList<LangValueType> values = positionalArgs;
        if (namedArgs is { Count: > 0 })
        {
            var positionalExpressions = new List<LangExpression>(positionalArgs.Count);
            foreach (var argument in positionalArgs)
            {
                positionalExpressions.Add(argument);
            }

            var namedExpressions = new List<NamedArgument>(namedArgs.Count);
            foreach (var (name, value) in namedArgs)
            {
                namedExpressions.Add(new NamedArgument(name, value, callPosition));
            }

            var reordered = ReorderNativeMethodArguments(positionalExpressions, namedExpressions, callPosition, obj);
            var reorderedValues = new List<LangValueType>(reordered.Count);
            foreach (var expression in reordered)
            {
                reorderedValues.Add((LangValueType)expression);
            }

            values = reorderedValues;
        }

        var manager = runtimeContext is not null
            ? runtimeContext.ToLegacyManager()
            : new VariateManager
            {
                StandardLibraries = standardLibraries
                    ?? NativeCallContext.Current?.StandardLibraries
                    ?? StandardLibraryRegistry.DefaultCatalog
            };
        return InvokeNativeMethod(manager, values, callPosition, obj);
    }

    /// <summary>
    /// 原生方法的统一调用实现：校验实参、转换类型、反射/委托调用并还原为语言值。
    /// 实例接收者通过 <paramref name="obj"/> 传给反射委托，不占方法形参槽位。
    /// </summary>
    internal LangValueType InvokeNativeMethod(
        VariateManager variateManagerFunc,
        IReadOnlyList<LangValueType> values,
        SourcePosition callPosition,
        object? obj)
    {
        var method = Method ?? throw new InvalidOperationError(callPosition, "方法引用为空");
        var errorPosition = callPosition.Line > 0 ? callPosition : Position;
        var methodParams = method.GetParameters();
        var paramArrayIndex = FindParamArrayIndex(methodParams);
        var fixedParamCount = paramArrayIndex >= 0 ? paramArrayIndex : methodParams.Length;
        var actualParams = values.Count;

        if (actualParams > fixedParamCount && paramArrayIndex < 0)
        {
            throw new ArgumentError(errorPosition,
                $"方法 '{method.Name}' 期望最多 {methodParams.Length} 个参数，但实际提供了 {actualParams} 个参数");
        }

        for (var i = actualParams; i < fixedParamCount; i++)
        {
            if (!methodParams[i].HasDefaultValue)
            {
                throw new ArgumentError(errorPosition,
                    $"方法 '{method.Name}' 的参数 '{methodParams[i].Name}' 缺少实参且没有默认值");
            }
        }

        var expressionValues = new List<LangExpression>(values.Count);
        foreach (var value in values)
        {
            if (value is NativeDefaultArgumentValue marker &&
                marker.ParameterIndex >= 0 && marker.ParameterIndex < methodParams.Length &&
                methodParams[marker.ParameterIndex].HasDefaultValue)
            {
                expressionValues.Add(LangValueType.ObjToValue(
                    methodParams[marker.ParameterIndex].DefaultValue, errorPosition));
            }
            else
            {
                expressionValues.Add(value);
            }
        }

        object? invoke;
        var callStackPushed = false;
        try
        {
            var finalParams = new object?[methodParams.Length];
            for (var p = 0; p < methodParams.Length; p++)
            {
                if (paramArrayIndex >= 0 && p == paramArrayIndex)
                {
                    finalParams[p] = BuildParamsArray(values, p, methodParams[p].ParameterType, errorPosition);
                    continue;
                }

                if (p < values.Count)
                {
                    var value = values[p];
                    if (value is NativeDefaultArgumentValue)
                    {
                        finalParams[p] = methodParams[p].HasDefaultValue
                            ? methodParams[p].DefaultValue
                            : DefaultValueFor(methodParams[p].ParameterType);
                        continue;
                    }

                    finalParams[p] = ConvertNativeValue(value, methodParams[p].ParameterType, errorPosition);
                }
                else if (methodParams[p].HasDefaultValue)
                {
                    finalParams[p] = methodParams[p].DefaultValue;
                }
                else
                {
                    throw new ArgumentError(errorPosition,
                        $"方法 '{method.Name}' 的参数 '{methodParams[p].Name}' 缺少实参且没有默认值");
                }
            }

            Old8Exception.PushCallStack(method.Name ?? "Unknown", errorPosition, isInternal: true);
            callStackPushed = true;
            using var nativeCallScope = VariateManager.PushNativeCallManager(variateManagerFunc);
            invoke = MethodInvokerCache.Invoke(method, obj, finalParams);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw HostExceptionBridge.Translate(ex.InnerException, errorPosition);
        }
        catch (Old8Exception)
        {
            throw;
        }
        catch (LangThrownException)
        {
            throw;
        }
        catch (ArgumentException ex)
        {
            throw new ArgumentError(errorPosition,
                $"调用原生方法 '{method.Name}' 失败：{ex.Message}");
        }
        catch (InvalidCastException ex)
        {
            throw new ArgumentError(errorPosition,
                $"调用原生方法 '{method.Name}' 失败：实参类型不匹配（{ex.Message}）");
        }
        catch (OverflowException ex)
        {
            throw new ArgumentError(errorPosition,
                $"调用原生方法 '{method.Name}' 失败：实参数值超出范围（{ex.Message}）");
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            throw HostExceptionBridge.Translate(ex, errorPosition);
        }
        finally
        {
            if (callStackPushed)
            {
                Old8Exception.PopCallStack();
            }
        }

        if (invoke is null)
            return method.ReturnType == typeof(void)
                ? VoidLangValue.Instance
                : NullLangValue.Instance;

        var manager = new VariateManager { StandardLibraries = variateManagerFunc.StandardLibraries };
        var convertedValue = HostTaskBridge.ConvertResult(invoke, errorPosition);
        manager.Init(new Dictionary<string, LangValueType> { { "base", convertedValue } });
        manager.IsClass = false;
        manager.Result = convertedValue;
        _func?.Run(manager, expressionValues);
        return manager.Result;
    }

    private static object? UnwrapNativeArgument(LangValueType value) =>
        value is FuncLangValue or AsyncFuncLangValue or AnyLangValue ? value : value.GetValue();

    private static object? DefaultValueFor(Type type) =>
        type.IsValueType && Nullable.GetUnderlyingType(type) is null ? Activator.CreateInstance(type) : null;

    private object BuildParamsArray(IReadOnlyList<LangValueType> values, int paramIndex, Type arrayType,
        SourcePosition errorPosition)
    {
        var elementType = arrayType.GetElementType() ?? typeof(object);
        var count = values.Count - paramIndex;
        if (count <= 0)
        {
            return Array.CreateInstance(elementType, 0);
        }

        if (count == 1 && values[paramIndex] is not NativeDefaultArgumentValue)
        {
            var single = UnwrapNativeArgument(values[paramIndex]);
            if (single is List<object?> list)
            {
                return ConvertListToArray(list, arrayType, elementType, errorPosition);
            }

            if (arrayType.IsInstanceOfType(single))
            {
                return single;
            }
        }

        var result = Array.CreateInstance(elementType, count);
        for (var i = 0; i < count; i++)
        {
            var raw = UnwrapNativeArgument(values[paramIndex + i]);
            result.SetValue(ConvertNativeRaw(raw, elementType, errorPosition), i);
        }

        return result;
    }

    private object? ConvertNativeValue(LangValueType value, Type targetType, SourcePosition errorPosition)
    {
        var raw = UnwrapNativeArgument(value);
        if (targetType == typeof(object))
        {
            return raw;
        }

        if (targetType.IsArray && raw is List<object?> list)
        {
            return ConvertListToArray(list, targetType, targetType.GetElementType()!, errorPosition);
        }

        return ConvertNativeRaw(raw, targetType, errorPosition);
    }

    private Array ConvertListToArray(List<object?> list, Type arrayType, Type elementType,
        SourcePosition errorPosition)
    {
        var array = Array.CreateInstance(elementType, list.Count);
        for (var j = 0; j < list.Count; j++)
        {
            array.SetValue(ConvertNativeRaw(list[j], elementType, errorPosition), j);
        }

        return array;
    }

    private object? ConvertNativeRaw(object? raw, Type targetType, SourcePosition errorPosition)
    {
        if (raw is null)
        {
            if (!targetType.IsValueType || Nullable.GetUnderlyingType(targetType) is not null)
            {
                return null;
            }

            throw new InvalidCastException($"无法将 null 转换为类型 '{targetType.Name}'");
        }

        if (targetType.IsInstanceOfType(raw))
        {
            return raw;
        }

        var underlyingType = Nullable.GetUnderlyingType(targetType) ?? targetType;
        if (underlyingType.IsEnum)
        {
            return raw is string text
                ? Enum.Parse(underlyingType, text)
                : Enum.ToObject(underlyingType, Convert.ToInt64(raw, CultureInfo.InvariantCulture));
        }

        return ConvertArgument(raw, underlyingType, errorPosition);
    }
}
