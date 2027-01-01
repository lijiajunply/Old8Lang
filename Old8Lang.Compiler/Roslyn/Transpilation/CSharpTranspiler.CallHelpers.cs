using System.Globalization;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private string EmitLenCall(LangExpression argument, SourcePosition position)
    {
        if (InferLiteralType(argument) is "int" or "double" or "bool" or "char")
        {
            throw new InvalidOperationError(position, $"{argument} 不是列表类型");
        }

        return $"global::Old8Lang.Runtime.IlSupport.IlFastBuiltIns.Len({EmitExpression(argument)})";
    }

    private static void ValidateStaticClassCall(
        string className,
        string methodName,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position)
    {
        var qualified = className + "." + methodName;
        if (namedArguments.Count > 0)
        {
            var placeholder = new object?[arguments.Count];
            var namedPairs = namedArguments.Select(named => (named.Name, (object?)null)).ToList();
            if (!StaticClassNamedArguments.TryReorder(qualified, placeholder, namedPairs, null,
                    out _, out var error))
            {
                throw new ArgumentError(position, error);
            }
        }

        var total = arguments.Count + namedArguments.Count;
        if (className == "Assert")
        {
            var (min, max) = AssertArity(methodName);
            if (total < min || total > max)
            {
                throw new InvalidOperationError(position,
                    $"Assert方法 '{methodName}' 未找到匹配的重载");
            }
        }
        else if (className == "Thread")
        {
            var expected = methodName switch
            {
                "Sleep" or "Delay" or "WhenAll" or "WhenAny" => 1,
                "CurrentThread" => 0,
                _ => -1
            };
            if (expected >= 0 && total != expected)
            {
                throw new InvalidOperationError(position, $"方法 '{methodName}' 不支持该参数组合");
            }
        }
        else if (className == "Task")
        {
            switch (methodName)
            {
                case "Completed" when total != 0:
                    throw new ArgumentError(position,
                        $"Completed 期望 0 个参数，但提供了 {total} 个");
                case "FromResult" or "FromException" when total != 1:
                    throw new ArgumentError(position,
                        $"{methodName} 期望 1 个参数，但提供了 {total} 个");
                case "WhenAll" or "WhenAny" when total != 1:
                    throw new CompilerException(
                        $"IL代码验证失败：Task.{methodName} 参数数量不匹配", position);
                case "WaitAll" or "WaitAny" when total != 1:
                    throw new ArgumentError(position,
                        $"{methodName} 期望 1 个参数，但提供了 {total} 个");
                case "Delay":
                    if (total > 2 || (arguments.Count == 2 && IsScalarLiteral(arguments[1])))
                    {
                        throw new CompilerException("IL代码验证失败：Task.Delay 参数不匹配", position);
                    }

                    break;
                case "Run" or "StartNew":
                    if (total == 0)
                    {
                        throw new CompilerException($"IL代码验证失败：Task.{methodName} 参数不匹配", position);
                    }

                    break;
                case "Delay" or "FromResult" or "FromException" or "WhenAll" or "WhenAny"
                    or "WaitAll" or "WaitAny" or "Completed" or "Retry":
                    break;
                default:
                    throw new InvalidOperationError(position,
                        $"Task 静态方法 '{methodName}' 未在 IL 模式实现",
                        "可用方法：Delay、FromResult、FromException、Run、StartNew、WhenAll、WhenAny、WaitAll、WaitAny、Completed");
            }
        }
    }

    private static bool IsScalarLiteral(LangExpression expression) =>
        expression is ScalarLiteralExpression or ListLiteralExpression or ArrayLiteralExpression;

    private static (int Min, int Max) AssertArity(string methodName) => methodName switch
    {
        "AssertEqual" or "Equal" or "AssertNotEqual" or "NotEqual"
            or "AssertGreater" or "Greater" or "AssertGreaterOrEqual" or "GreaterOrEqual"
            or "AssertLess" or "Less" or "AssertLessOrEqual" or "LessOrEqual"
            or "AssertContains" or "Contains" or "AssertNotContains" or "NotContains"
            or "AssertStartsWith" or "StartsWith" or "AssertEndsWith" or "EndsWith"
            or "AssertMatches" or "Matches" or "AssertContainsItem" or "ContainsItem"
            or "AssertNotContainsItem" or "NotContainsItem"
            or "AssertLength" or "Length" or "AssertInstanceOf" or "InstanceOf"
            or "AssertNotInstanceOf" or "NotInstanceOf" => (2, 3),
        _ => (1, 2)
    };

    private static (string Name, IReadOnlyList<LangExpression> Arguments,
        IReadOnlyList<NamedArgument> NamedArguments, SourcePosition Position) ExtractCall(
        LangExpression? right,
        SourcePosition fallbackPosition)
    {
        switch (right)
        {
            case CallExpression call:
                return (call.Id.IdName, call.Arguments, call.NamedArguments, call.Position);
            case FunctionCallExpression { FunctionExpression: LangId id } call:
                return (id.IdName, call.Arguments, call.NamedArguments, call.Position);
            case Instance instance:
                return (instance.Id.IdName, instance.Ids, instance.NamedArgs, instance.Position);
            case null:
                throw new CompilerException("成员访问缺少成员名", fallbackPosition);
            default:
                throw new CompilerException($"R1 转译器暂不支持成员访问 {right.GetType().Name}", fallbackPosition);
        }
    }

    private string EmitArguments(IReadOnlyList<LangExpression> arguments) => EmitPositionalArray(arguments);

    private string EmitCollectionLiteral(IReadOnlyList<LangExpression> elements, bool asArray)
    {
        if (elements.Any(static element => element is SpreadElementExpression))
        {
            var spreads = new List<string>(elements.Count);
            var isAsync = _inAsyncFunction && elements.Any(ContainsAwait);
            var factories = new List<string>(elements.Count);
            foreach (var element in elements)
            {
                var expression = element is SpreadElementExpression spread
                    ? EmitExpression(spread.Expression)
                    : EmitExpression(element);
                spreads.Add(element is SpreadElementExpression ? "true" : "false");
                factories.Add(isAsync ? $"async () => {expression}" : $"() => {expression}");
            }

            var spreadFlags = $"new bool[] {{ {string.Join(", ", spreads)} }}, {(asArray ? "true" : "false")}";
            if (isAsync)
            {
                return "await global::Old8Lang.Runtime.IlSupport.IlAsyncIntrinsics.BuildCollectionAsync(" +
                       $"new global::System.Func<global::System.Threading.Tasks.Task<object?>>[] {{ " +
                       $"{string.Join(", ", factories)} }}, {spreadFlags})";
            }

            return "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.BuildCollectionLazy(" +
                   $"new global::System.Func<object?>[] {{ {string.Join(", ", factories)} }}, {spreadFlags})";
        }

        return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.BuildCollection(" +
               $"{EmitArguments(elements)}, global::System.Array.Empty<bool>(), {(asArray ? "true" : "false")})";
    }

    private string EmitDictionaryLiteral(DictionaryLiteralExpression dictionary)
    {
        if (dictionary.Items.Any(item => item is DictionarySpreadItem))
            return EmitDictionaryLiteralWithSpreads(dictionary);

        var entries = new List<string>(dictionary.Entries.Count);
        foreach (var entry in dictionary.Entries)
        {
            entries.Add(
                $"new global::System.Collections.Generic.KeyValuePair<object?, object?>({EmitExpression(entry.Key)}, {EmitExpression(entry.Value)})");
        }

        return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.NewDictionary(" +
               $"new global::System.Collections.Generic.KeyValuePair<object?, object?>[] {{ {string.Join(", ", entries)} }})";
    }

    private string EmitStringTemplate(StringTemplateValue template)
    {
        if (template.ExpressionList.Count == 0)
        {
            return "\"\"";
        }

        var parts = new List<string>(template.ExpressionList.Count);
        for (var i = 0; i < template.ExpressionList.Count; i++)
        {
            var spec = i < template.FormatSpecs.Count ? template.FormatSpecs[i] : null;
            var value = EmitExpression(template.ExpressionList[i]);
            parts.Add(spec is { HasFormatting: true }
                ? $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.FormatTemplate({value}, " +
                  $"{(spec.Format is null ? "null" : CSharpLiteralEncoder.String(spec.Format))}, " +
                  $"{(spec.Alignment is null ? "null" : spec.Alignment.Value.ToString(CultureInfo.InvariantCulture))}, " +
                  $"{PositionExpression(spec.Position)})"
                : $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToDisplayString({value})");
        }

        return "global::System.String.Concat(new string?[] { " + string.Join(", ", parts) + " })";
    }

    private string EmitPostfixUpdate(PostfixUpdateExpression postfix)
    {
        var name = postfix.Target.IdName;
        string target;
        StaticType type;
        string? fieldAnnotation = null;
        if (FindLocal(name) is { } local)
        {
            target = local.CSharpName;
            type = SlotType(local);
        }
        else if (_inInstanceMethod && _thisExpression == "this" && _currentClassName is not null &&
                 _classes.TryGetValue(_currentClassName, out var currentClass) &&
                 TryFindMember(currentClass, name, out var field, out _, out var owner) &&
                 field is { IsStatic: false } && CanAccessMember(field.IsPrivate, field.IsProtected, owner))
        {
            target = $"this.{field.CSharpName}";
            type = LayoutOf(owner, field)?.Storage ?? StaticType.Object;
            fieldAnnotation = field.Annotation;
        }
        else if (_plan.TopLevel.TryGetValue(name, out var global))
        {
            target = GlobalFieldName(name);
            type = StaticType.FromClr(global.CSharpType);
        }
        else
        {
            throw Unsupported($"R1 转译器暂不支持对 {name} 使用后缀更新", postfix.Position);
        }

        var direction = postfix.IsIncrement ? "true" : "false";
        var annotation = RuntimeAnnotation(fieldAnnotation ?? TryGetDeclaredAnnotation(postfix.Target));
        return type.Kind switch
        {
            StaticKind.Object =>
                $"{DynamicOps}.PostIncrement(ref {target}, {direction}, {PositionExpression(postfix.Position)}, " +
                $"{CSharpLiteralEncoder.String(annotation ?? string.Empty)})",
            StaticKind.Int when !string.IsNullOrWhiteSpace(annotation) && !IsPlainScalarAnnotation(annotation) =>
                $"{DynamicOps}.PostIncrementInt(ref {target}, {direction}, {PositionExpression(postfix.Position)}, " +
                $"{CSharpLiteralEncoder.String(annotation)})",
            StaticKind.Int =>
                $"{FastOps}.PostIncrementInt(ref {target}, {direction}, {SourceArguments(postfix.Position)})",
            StaticKind.Class =>
                $"{FastOps}.PostIncrementClass(ref {target}, {direction}, {PositionExpression(postfix.Position)})",
            StaticKind.Double => $"{FastOps}.PostIncrementDouble(ref {target}, {direction})",
            _ => $"{DynamicOps}.RejectPostfixUpdate({target}, {PositionExpression(postfix.Position)})"
        };
    }
}
