using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.TypeSystem;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>Roslyn 转译函数调用参数包：保留位置参数与命名参数，由被调函数统一绑定。</summary>
public sealed class IlCallArguments
{
    public IlCallArguments(object?[] positional, KeyValuePair<string, object?>[] named)
    {
        Positional = positional;
        Named = named;
    }

    public object?[] Positional { get; }
    public KeyValuePair<string, object?>[] Named { get; }
}

/// <summary>转译函数参数绑定辅助：不执行 AST，仅按位置/名称绑定已求值的原生值。</summary>
public static class IlArgumentBinder
{
    public static void Validate(IlCallArguments call, int parameterCount, string[] parameterNames,
        bool hasParams, string functionName, SourcePosition position)
    {
        if (!hasParams && call.Positional.Length > parameterCount)
        {
            throw new ArgumentError(position,
                $"函数 '{functionName}' 期望最多 {parameterCount} 个参数，但实际提供了 {call.Positional.Length} 个参数");
        }

        var seenNamed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var named in call.Named)
        {
            if (!parameterNames.Contains(named.Key, StringComparer.Ordinal))
            {
                throw new ArgumentError(position, $"函数 '{functionName}' 没有名为 '{named.Key}' 的参数");
            }

            if (hasParams && parameterNames.Length > 0 &&
                string.Equals(named.Key, parameterNames[^1], StringComparison.Ordinal))
            {
                throw new ArgumentError(position,
                    $"函数 '{functionName}' 不支持对 params 参数 '{named.Key}' 使用命名参数");
            }

            if (!seenNamed.Add(named.Key))
            {
                throw new ArgumentError(position, $"命名参数 '{named.Key}' 重复指定");
            }
        }

        for (var index = 0; index < Math.Min(call.Positional.Length, parameterNames.Length); index++)
        {
            if (seenNamed.Contains(parameterNames[index]))
            {
                throw new ArgumentError(position,
                    $"参数 '{parameterNames[index]}' 已经通过位置参数提供");
            }
        }
    }

    public static object? BindRequired(IlCallArguments call, int index, string name,
        string functionName, SourcePosition position)
    {
        if (TryBind(call, index, name, out var value))
        {
            return value;
        }

        throw new ArgumentError(position,
            $"函数 '{functionName}' 的参数 '{name}' 缺少实参且没有默认值");
    }

    public static object? BindOptional(IlCallArguments call, int index, string name,
        string functionName, SourcePosition position, Func<object?> defaultValue)
    {
        return TryBind(call, index, name, out var value) ? value : defaultValue();
    }

    public static object?[] BindParams(IlCallArguments call, int index, string name,
        string functionName, SourcePosition position)
    {
        if (call.Positional.Length > index)
        {
            var result = new object?[call.Positional.Length - index];
            Array.Copy(call.Positional, index, result, 0, result.Length);
            return result;
        }

        foreach (var named in call.Named)
        {
            if (named.Key == name)
            {
                return named.Value switch
                {
                    null => [],
                    object?[] array => array,
                    System.Collections.IList list => [.. list.Cast<object?>()],
                    var single => [single]
                };
            }
        }

        return [];
    }

    private static bool TryBind(IlCallArguments call, int index, string name, out object? value)
    {
        value = null;
        if (call.Positional.Length > index)
        {
            value = call.Positional[index];
            return true;
        }

        foreach (var named in call.Named)
        {
            if (named.Key == name)
            {
                value = named.Value;
                return true;
            }
        }

        return false;
    }
}

/// <summary>Roslyn 转译产生的可调用值：封装调用入口与参数元数据。</summary>
public sealed class IlCallable
{
    public IlCallable(string name, string[] parameterNames, bool hasParams, Func<IlCallArguments, object?> invoker,
        bool hasDefaultParams = false, bool isGeneric = false, bool isAsync = false,
        string[]? parameterTypes = null, string? returnType = null, string? declaredFunctionType = null)
    {
        Name = name;
        ParameterNames = parameterNames;
        HasParams = hasParams;
        Invoker = invoker;
        HasDefaultParams = hasDefaultParams;
        IsGeneric = isGeneric;
        IsAsync = isAsync;
        ParameterTypes = parameterTypes;
        ReturnType = returnType;
        DeclaredFunctionType = declaredFunctionType;
    }

    public string Name { get; }
    public string[] ParameterNames { get; }
    public bool HasParams { get; }
    public bool HasDefaultParams { get; }
    public bool IsGeneric { get; }
    public bool IsAsync { get; }
    public string[]? ParameterTypes { get; }
    public string? ReturnType { get; }
    public string? DeclaredFunctionType { get; }
    public Func<IlCallArguments, object?> Invoker { get; }

    public IlCallable WithDeclaredFunctionType(string? functionType)
    {
        if (string.IsNullOrWhiteSpace(functionType) ||
            string.Equals(DeclaredFunctionType, functionType.Trim(), StringComparison.Ordinal))
            return this;
        return new IlCallable(Name, ParameterNames, HasParams, Invoker, HasDefaultParams, IsGeneric, IsAsync,
            ParameterTypes, ReturnType, functionType.Trim());
    }

    public object? Invoke(object?[] positional, KeyValuePair<string, object?>[] named, SourcePosition position)
    {
        FunctionTypeCompatibility.Shape declaredShape = default;
        var hasDeclaredShape = !string.IsNullOrWhiteSpace(DeclaredFunctionType) &&
                               FunctionTypeCompatibility.TryParseShape(DeclaredFunctionType, out declaredShape);
        if (hasDeclaredShape && !IsAsync && !declaredShape.IsAsync && named.Length == 0)
        {
            if (positional.Length != declaredShape.Parameters.Count)
            {
                throw new TypeError(position, DeclaredFunctionType!, $"function/{positional.Length}",
                    $"回调 '{Name}' 参数数量不匹配");
            }

            for (var index = 0; index < positional.Length; index++)
            {
                TypeAliasRuntime.ValidateConcreteValue(declaredShape.Parameters[index],
                    IlValueBridge.Wrap(positional[index]), position,
                    $"回调 '{Name}' 第 {index + 1} 个参数");
            }
        }

        var result = Invoker(new IlCallArguments(positional, named));
        if (hasDeclaredShape && !IsAsync && !declaredShape.IsAsync)
        {
            TypeAliasRuntime.ValidateConcreteValue(declaredShape.ReturnType,
                IlValueBridge.Wrap(result), position, $"回调 '{Name}' 返回值");
        }

        return result;
    }
}

/// <summary>把 <see cref="IlCallable"/> 包装为语言函数值，供列表高阶方法等 Runtime 路径回调。</summary>
internal sealed class IlCallableFuncLangValue : FuncLangValue
{
    public IlCallableFuncLangValue(IlCallable callable)
        : base(null, [.. callable.ParameterNames.Select(static name => new LangId(name))],
            new BlockStatement([]), position: default, isLambda: true)
    {
        Callable = callable;
    }

    public IlCallable Callable { get; }

    public override TResult Accept<TResult>(IVisitor<TResult> visitor)
    {
        if (typeof(TResult) == typeof(LangValueType))
        {
            return (TResult)(object)this;
        }

        return base.Accept(visitor);
    }

    public override LangValueType Run(VariateManager manager, List<LangExpression> positionalArgs, object? obj = null)
    {
        var args = positionalArgs.Select(argument => Evaluate(argument, manager)).ToArray();
        return IlValueBridge.Wrap(Callable.Invoke(args, [], Position));
    }

    public override LangValueType Run(VariateManager manager, List<LangExpression> positionalArgs,
        List<NamedArgument>? namedArgs, SourcePosition callPosition, object? obj = null)
    {
        var args = positionalArgs.Select(argument => Evaluate(argument, manager)).ToArray();
        var named = namedArgs is null
            ? []
            : namedArgs.Select(namedArg => new KeyValuePair<string, object?>(
                namedArg.Name, Evaluate(namedArg.Value, manager))).ToArray();
        return IlValueBridge.Wrap(Callable.Invoke(args, named, callPosition));
    }

    private static object? Evaluate(LangExpression expression, VariateManager manager)
    {
        var value = expression is LangValueType langValue
            ? langValue
            : expression.Accept(RuntimeVisitors.CreateInterpreter(manager));
        return IlValueBridge.Unwrap(value);
    }
}
