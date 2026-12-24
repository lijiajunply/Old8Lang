using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private string EmitLambdaExpression(LambdaExpression lambda)
    {
        var csharpName = "__lambda_" + _localCounter++;
        var decl = new FunctionDecl("lambda", csharpName, lambda.Parameters, lambda.Body,
            lambda.IsAsync, true, true, lambda.Position);
        if (_pendingFunctions.Count == 0)
        {
            throw new InvalidOperationException("lambda 表达式缺少可挂载的局部函数作用域");
        }

        _pendingFunctions.Peek().Add(decl);
        _definiteAtCreation[lambda.Body] = new HashSet<string>(_definiteTopLevel, StringComparer.Ordinal);
        return EmitFunctionValueReference(decl);
    }

    private string EmitCallArguments(
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position)
    {
        _ = position;
        var positional = EmitPositionalArray(arguments);
        var named = EmitNamedArray(namedArguments);
        return $"new global::Old8Lang.Runtime.IlSupport.IlCallArguments({positional}, {named})";
    }

    private string EmitPositionalArray(IReadOnlyList<LangExpression> arguments)
    {
        if (arguments.Count == 0) return "global::System.Array.Empty<object?>()";
        if (arguments.Any(static argument => argument is SpreadElementExpression))
        {
            var values = new List<string>(arguments.Count);
            var spreads = new List<string>(arguments.Count);
            foreach (var argument in arguments)
            {
                if (argument is SpreadElementExpression spread)
                {
                    values.Add(EmitExpression(spread.Expression));
                    spreads.Add("true");
                }
                else
                {
                    values.Add(EmitExpression(argument));
                    spreads.Add("false");
                }
            }

            return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.BuildPositionalArguments(" +
                   $"new object?[] {{ {string.Join(", ", values)} }}, " +
                   $"new bool[] {{ {string.Join(", ", spreads)} }})";
        }

        return $"new object?[] {{ {string.Join(", ", arguments.Select(EmitExpression))} }}";
    }

    private string EmitNamedArray(IReadOnlyList<NamedArgument> namedArguments)
    {
        if (namedArguments.Count == 0)
        {
            return "global::System.Array.Empty<global::System.Collections.Generic.KeyValuePair<string, object?>>()";
        }

        var entries = namedArguments.Select(named =>
            $"new global::System.Collections.Generic.KeyValuePair<string, object?>(" +
            $"{CSharpLiteralEncoder.String(named.Name)}, {EmitExpression(named.Value)})");
        return $"new global::System.Collections.Generic.KeyValuePair<string, object?>[] {{ {string.Join(", ", entries)} }}";
    }

    private string EmitCallableInvocation(
        string callableExpression,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position)
    {
        return "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
               "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.InvokeCallable(" +
               $"{callableExpression}, {EmitPositionalArray(arguments)}, {EmitNamedArray(namedArguments)}, " +
               $"{PositionExpression(position)}))";
    }

    private void ValidateDirectCall(
        FunctionDecl decl,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position)
    {
        if (arguments.Any(static argument => argument is SpreadElementExpression))
        {
            return;
        }

        var positionalCount = arguments.Count;
        var parameterCount = decl.Parameters.Count;
        var hasParams = decl.Parameters.Any(static parameter => parameter.IsParams);
        if (!hasParams && positionalCount > parameterCount)
        {
            throw new ArgumentError(position,
                $"{decl.Name} 函数参数数量不匹配：最多 {parameterCount} 个，实际 {positionalCount} 个");
        }

        var parameterNames = decl.Parameters.Select(static parameter => parameter.IdName)
            .ToHashSet(StringComparer.Ordinal);
        var namedNames = new HashSet<string>(StringComparer.Ordinal);
        var paramsName = decl.Parameters.LastOrDefault(static parameter => parameter.IsParams)?.IdName;
        foreach (var named in namedArguments)
        {
            if (!parameterNames.Contains(named.Name))
            {
                throw new ArgumentError(position, $"{decl.Name} 没有名为 '{named.Name}' 的参数");
            }

            if (paramsName is not null && string.Equals(named.Name, paramsName, StringComparison.Ordinal))
            {
                throw new ArgumentError(position,
                    $"函数 '{decl.Name}' 不支持对 params 参数 '{named.Name}' 使用命名参数");
            }

            if (!namedNames.Add(named.Name))
            {
                throw new ArgumentError(position, $"命名参数 '{named.Name}' 重复指定");
            }
        }

        for (var index = 0; index < parameterCount; index++)
        {
            var parameter = decl.Parameters[index];
            if (index < positionalCount && namedNames.Contains(parameter.IdName))
            {
                throw new ArgumentError(position,
                    $"参数 '{parameter.IdName}' 已经通过位置参数提供");
            }

            var provided = index < positionalCount || namedNames.Contains(parameter.IdName);
            if (!provided && !HasRealDefaultValue(parameter) && !parameter.IsParams)
            {
                throw new ArgumentError(position,
                    $"函数 '{decl.Name}' 的必需参数 '{parameter.IdName}' 未提供值");
            }
        }
    }

}
