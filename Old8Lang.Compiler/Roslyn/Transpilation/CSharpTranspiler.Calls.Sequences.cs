using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.Runtime;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private bool TryEmitGenericInstanceMember(Operation operation, out string expression)
    {
        expression = string.Empty;
        if (operation.Right is not GenericInstanceExpression generic)
        {
            return false;
        }

        var methodName = generic.BaseExpression is LangId id ? id.IdName : null;
        if (methodName == "OfType")
        {
            if (!generic.IsFunctionCall || generic.TypeArguments.Count != 1 ||
                generic.CallArguments is not { Count: 0 })
            {
                throw new ArgumentError(operation.Position,
                    "OfType<T>() 必须且只能提供一个类型参数且不接受调用实参");
            }

            expression = "global::Old8Lang.Runtime.LazySequenceInstanceRuntime.OfType(" +
                         $"{EmitExpression(operation.Left ?? throw Unsupported("成员访问缺少接收者", operation.Position))}, " +
                         $"{CSharpLiteralEncoder.String(generic.TypeArguments[0])})";
            return true;
        }

        if (methodName is not null && generic.IsFunctionCall)
        {
            var left = EmitExpression(operation.Left ?? throw Unsupported("成员访问缺少接收者", operation.Position));
            expression = "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
                         "global::Old8Lang.Runtime.IlSupport.IlBuiltInBridge.InvokeInstance(" +
                         $"{left}, {CSharpLiteralEncoder.String(methodName)}, " +
                         $"{EmitArguments(generic.CallArguments ?? [])}, " +
                         $"{PositionExpression(generic.Position)}, {_managerExpression}, " +
                         $"{EmitNamedArray(generic.NamedArgs ?? [])}, " +
                         $"{CallerClassNameExpression()}, {CallerClassChainExpression()}))";
            return true;
        }

        return false;
    }

    private void ValidateSequenceReceiverCall(Operation operation)
    {
        if (!IsSequenceReceiverExpression(operation.Left)) return;
        if (operation.Right is not (CallExpression or FunctionCallExpression or Instance)) return;
        var (methodName, arguments, namedArguments, position) = ExtractCall(operation.Right, operation.Position);
        if (LazySequenceCatalog.TryGet(methodName, out var lazy))
        {
            if (methodName is "ToDictionary" or "ToLookup" && arguments.Count == 1 &&
                namedArguments.Count == 0)
            {
                throw new InvalidOperationError(position, $"方法 '{methodName}' 需要提供两个选择器");
            }

            ValidateSequenceDescriptor(methodName, lazy.ParameterNames, lazy.MinParameterCount,
                lazy.MaxParameterCount, arguments, namedArguments, position);
        }
        else if (AsyncSequenceCatalog.TryGet(methodName, out var asyncDescriptor))
        {
            ValidateSequenceDescriptor(methodName, asyncDescriptor.ParameterNames,
                asyncDescriptor.MinParameterCount, asyncDescriptor.MaxParameterCount,
                arguments, namedArguments, position);
        }
    }

    private bool IsSequenceReceiverExpression(LangExpression? expression)
    {
        if (expression is not Operation { Opera: Old8Lang.LangParser.LangTokenType.Dot } dot)
        {
            return false;
        }

        string? methodName = dot.Right switch
        {
            CallExpression call => call.Id.IdName,
            FunctionCallExpression { FunctionExpression: LangId id } => id.IdName,
            Instance instance => instance.Id.IdName,
            GenericInstanceExpression { BaseExpression: LangId id } => id.IdName,
            _ => null
        };
        if (methodName is "AsLazy" or "AsAsync")
        {
            return true;
        }

        return methodName is not null &&
               (LazySequenceCatalog.TryGet(methodName, out _) || AsyncSequenceCatalog.TryGet(methodName, out _)) &&
               IsSequenceReceiverExpression(dot.Left);
    }

    private static void ValidateSequenceDescriptor(string methodName, string[] parameterNames,
        int minCount, int maxCount, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments, SourcePosition position)
    {
        var total = arguments.Count + namedArguments.Count;
        if (arguments.Count > parameterNames.Length || total > maxCount)
        {
            throw new ArgumentError(position,
                $"方法 '{methodName}' 最多接受 {maxCount} 个参数，但提供了 {total} 个");
        }

        var filled = new bool[parameterNames.Length];
        for (var i = 0; i < arguments.Count; i++) filled[i] = true;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var named in namedArguments)
        {
            if (!seen.Add(named.Name))
            {
                throw new ArgumentError(named.Position, $"命名参数 '{named.Name}' 重复");
            }

            var index = Array.IndexOf(parameterNames, named.Name);
            if (index < 0)
            {
                throw new ArgumentError(named.Position,
                    $"方法 '{methodName}' 没有名为 '{named.Name}' 的参数");
            }

            if (filled[index])
            {
                throw new ArgumentError(named.Position,
                    $"参数 '{named.Name}' 已经通过位置参数提供");
            }

            filled[index] = true;
        }

        for (var i = 0; i < minCount; i++)
        {
            if (!filled[i])
            {
                throw new ArgumentError(position,
                    $"方法 '{methodName}' 的必需参数 '{parameterNames[i]}' 未提供");
            }
        }
    }
}
