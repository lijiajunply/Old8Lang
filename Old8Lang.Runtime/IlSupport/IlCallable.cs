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

    internal static bool TryBind(IlCallArguments call, int index, string name, out object? value)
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

/// <summary>可调用值的静态描述；同一处 lambda 反复创建闭包时共用一份。</summary>
public sealed record IlCallableInfo(
    string Name,
    string[] ParameterNames,
    bool HasParams = false,
    bool HasDefaultParams = false,
    bool IsGeneric = false,
    bool IsAsync = false,
    string[]? ParameterTypes = null,
    string? ReturnType = null,
    string BindingName = "",
    SourcePosition Position = default,
    bool[]? ParameterOptional = null,
    bool IsGenerator = false);

public delegate object? IlEntry0();

public delegate object? IlEntry1(object? a0);

public delegate object? IlEntry2(object? a0, object? a1);

public delegate object? IlEntry3(object? a0, object? a1, object? a2);

public delegate object? IlEntry4(object? a0, object? a1, object? a2, object? a3);

/// <summary>
/// Roslyn 转译产生的可调用值：封装调用入口与参数元数据。入口是接收参数包的通用形式，
/// 或 0~4 个参数的定长形式（<see cref="IlEntry0"/> 等，形参校验由入口自身完成）。
/// </summary>
public sealed class IlCallable
{
    /// <summary>定长入口中“未提供该实参”的标记。</summary>
    internal static readonly object Missing = new();

    private readonly IlCallableInfo _info;

    public IlCallable(string name, string[] parameterNames, bool hasParams, Func<IlCallArguments, object?> invoker,
        bool hasDefaultParams = false, bool isGeneric = false, bool isAsync = false,
        string[]? parameterTypes = null, string? returnType = null, string? declaredFunctionType = null,
        bool[]? parameterOptional = null, bool isGenerator = false)
        : this(new IlCallableInfo(name, parameterNames, hasParams, hasDefaultParams, isGeneric, isAsync,
            parameterTypes, returnType, ParameterOptional: parameterOptional, IsGenerator: isGenerator),
            invoker, declaredFunctionType)
    {
    }

    public IlCallable(IlCallableInfo info, Delegate entryPoint, string? declaredFunctionType = null)
    {
        _info = info;
        EntryPoint = entryPoint;
        DeclaredFunctionType = declaredFunctionType;
    }

    public string Name => _info.Name;
    public string[] ParameterNames => _info.ParameterNames;
    public bool HasParams => _info.HasParams;
    public bool HasDefaultParams => _info.HasDefaultParams;
    public bool IsGeneric => _info.IsGeneric;
    public bool IsAsync => _info.IsAsync;
    public string[]? ParameterTypes => _info.ParameterTypes;
    public string? ReturnType => _info.ReturnType;
    public bool[]? ParameterOptional => _info.ParameterOptional;
    public bool IsGenerator => _info.IsGenerator;
    public int RequiredParameterCount
    {
        get
        {
            if (ParameterOptional is { Length: > 0 } optional)
            {
                var required = 0;
                for (var i = 0; i < ParameterNames.Length; i++)
                {
                    if (i >= optional.Length || !optional[i]) required++;
                }
                return required;
            }
            return HasDefaultParams ? 0 : ParameterNames.Length;
        }
    }
    public string? DeclaredFunctionType { get; }

    /// <summary>编译产物中的入口委托。</summary>
    public Delegate EntryPoint { get; }

    /// <summary>通用调用入口；定长入口在此按名称和位置绑定参数包。</summary>
    public Func<IlCallArguments, object?> Invoker =>
        EntryPoint.GetType() == typeof(Func<IlCallArguments, object?>)
            ? (Func<IlCallArguments, object?>)EntryPoint
            : InvokeFixed;

    public IlCallable WithDeclaredFunctionType(string? functionType)
    {
        if (string.IsNullOrWhiteSpace(functionType) ||
            string.Equals(DeclaredFunctionType, functionType.Trim(), StringComparison.Ordinal))
            return this;
        return new IlCallable(_info, EntryPoint, functionType.Trim());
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
                throw new ArgumentError(position,
                    $"函数 '{Name}' 参数数量不匹配：期望 {declaredShape.Parameters.Count} 个，实际 {positional.Length} 个");
            }

            for (var index = 0; index < positional.Length; index++)
            {
                TypeAliasRuntime.ValidateConcreteValue(declaredShape.Parameters[index],
                    IlValueBridge.Wrap(positional[index]), position,
                    $"回调 '{Name}' 第 {index + 1} 个参数");
            }
        }

        var result = InvokeEntry(positional, named);
        if (hasDeclaredShape && !IsAsync && !declaredShape.IsAsync)
        {
            TypeAliasRuntime.ValidateConcreteValue(declaredShape.ReturnType,
                IlValueBridge.Wrap(result), position, $"回调 '{Name}' 返回值");
        }

        return result;
    }

    private object? InvokeEntry(object?[] positional, KeyValuePair<string, object?>[] named)
    {
        if (named.Length == 0 && positional.Length == ParameterNames.Length)
        {
            switch (EntryPoint)
            {
                case IlEntry0 entry: return entry();
                case IlEntry1 entry: return entry(positional[0]);
                case IlEntry2 entry: return entry(positional[0], positional[1]);
                case IlEntry3 entry: return entry(positional[0], positional[1], positional[2]);
                case IlEntry4 entry: return entry(positional[0], positional[1], positional[2], positional[3]);
            }
        }

        return Invoker(new IlCallArguments(positional, named));
    }

    private object? InvokeFixed(IlCallArguments call)
    {
        var names = ParameterNames;
        IlArgumentBinder.Validate(call, names.Length, names, HasParams, _info.BindingName, _info.Position);
        return EntryPoint switch
        {
            IlEntry0 entry => entry(),
            IlEntry1 entry => entry(Argument(0)),
            IlEntry2 entry => entry(Argument(0), Argument(1)),
            IlEntry3 entry => entry(Argument(0), Argument(1), Argument(2)),
            IlEntry4 entry => entry(Argument(0), Argument(1), Argument(2), Argument(3)),
            _ => throw new InvalidOperationException($"可调用值 '{Name}' 的入口类型无效")
        };

        object? Argument(int index) =>
            IlArgumentBinder.TryBind(call, index, names[index], out var value) ? value : Missing;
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
