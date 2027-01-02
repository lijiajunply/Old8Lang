using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Interpreter;

namespace Old8Lang.Execution;

/// <summary>
/// 结构模式的字节码/常量池编码。
/// 以 <see cref="object"/>[] 树描述模式（常量池本身支持嵌套数组的序列化），
/// VM 与其它无法直接携带语法节点的执行路径解码后复用 <see cref="StructuralPatternRuntime"/> 的匹配语义。
/// </summary>
public static class StructuralPatternDescriptor
{
    private static readonly ConditionalWeakTable<object, StructuralPattern> DecodedPatterns = new();

    /// <summary>把语法树中的结构模式编码为可放入常量池的 object[] 树。</summary>
    public static object?[] Encode(StructuralPattern pattern)
    {
        return pattern switch
        {
            StructuralWildcardPattern => ["w"],
            StructuralBindingPattern binding => ["b", binding.Name],
            StructuralObjectPattern objectPattern =>
            [
                "o",
                objectPattern.Fields
                    .Select(field => (object?)new object?[] { field.MemberName, Encode(field.Target) })
                    .ToArray()
            ],
            StructuralListPattern listPattern =>
            [
                "l",
                listPattern.Elements.Select(element => (object?)Encode(element)).ToArray(),
                listPattern.Rest is null ? null : Encode(listPattern.Rest)
            ],
            StructuralRestPattern rest => ["r", rest.Name, rest.IsDiscard],
            StructuralLiteralPattern literal => ["v", literal.LiteralValue],
            StructuralUnionPattern unionPattern =>
            [
                "u",
                unionPattern.TypeName,
                unionPattern.TagName,
                unionPattern.PayloadPatterns.Select(element => (object?)Encode(element)).ToArray(),
                unionPattern.TypeArguments.ToArray(),
                unionPattern.DeclarationIdentity
            ],
            StructuralTypePattern typePattern => ["t", typePattern.TypeName, typePattern.BindingName],
            StructuralTuplePattern tuplePattern =>
            [
                "p",
                tuplePattern.Elements.Select(element => (object?)Encode(element)).ToArray()
            ],
            StructuralRangePattern rangePattern =>
            [
                "g",
                rangePattern.Start,
                rangePattern.End,
                rangePattern.IncludeStart,
                rangePattern.IncludeEnd
            ],
            StructuralOrPattern orPattern =>
            [
                "|",
                orPattern.Alternatives.Select(alternative => (object?)Encode(alternative)).ToArray()
            ],
            _ => throw new InvalidOperationException($"无法编码结构模式 {pattern.GetType().Name}")
        };
    }

    /// <summary>解码并缓存常用模式；常量池中的同一模式每次求值都复用同一实例。</summary>
    public static StructuralPattern Decode(object?[] descriptor)
    {
        return DecodedPatterns.GetValue(descriptor, key => DecodeCore((object?[])key));
    }

    private static StructuralPattern DecodeCore(object?[] descriptor)
    {
        var kind = descriptor[0] as string
                   ?? throw new InvalidOperationException("结构模式描述缺少类型标记");
        switch (kind)
        {
            case "w":
                return new StructuralWildcardPattern();

            case "b":
                return new StructuralBindingPattern(RequireText(descriptor, 1));

            case "o":
            {
                var fields = (object?[])(descriptor[1]
                                          ?? throw new InvalidOperationException("对象模式描述缺少字段表"));
                return new StructuralObjectPattern([.. fields.Select(field =>
                {
                    var pair = (object?[])field!;
                    return new StructuralObjectField(
                        (string)pair[0]!,
                        Decode((object?[])pair[1]!));
                })]);
            }

            case "l":
            {
                var elements = (object?[])(descriptor[1]
                                            ?? throw new InvalidOperationException("列表模式描述缺少元素表"));
                var rest = descriptor[2] is object?[] restDescriptor
                    ? (StructuralRestPattern)Decode(restDescriptor)
                    : null;
                return new StructuralListPattern(
                    [.. elements.Select(element => Decode((object?[])element!))],
                    rest);
            }

            case "r":
                return new StructuralRestPattern(
                    RequireText(descriptor, 1),
                    descriptor[2] is true);

            case "v":
                return new StructuralLiteralPattern(descriptor[1]);

            case "u":
            {
                var payload = (object?[])(descriptor[3]
                                          ?? throw new InvalidOperationException("union 模式描述缺少负载表"));
                var typeArguments = descriptor.Length > 4 && descriptor[4] is object?[] args
                    ? args.Select(arg => arg?.ToString() ?? "").ToArray()
                    : null;
                var identity = descriptor.Length > 5 ? descriptor[5] as string : null;
                return new StructuralUnionPattern(
                    RequireText(descriptor, 1),
                    RequireText(descriptor, 2),
                    [.. payload.Select(element => Decode((object?[])element!))],
                    typeArguments,
                    identity);
            }

            case "t":
                return new StructuralTypePattern(
                    RequireText(descriptor, 1),
                    descriptor.Length > 2 ? descriptor[2] as string : null);

            case "p":
            {
                var elements = (object?[])(descriptor[1]
                                            ?? throw new InvalidOperationException("元组模式描述缺少元素表"));
                return new StructuralTuplePattern(
                    [.. elements.Select(element => Decode((object?[])element!))]);
            }

            case "g":
                return new StructuralRangePattern(
                    descriptor[1], descriptor[2],
                    descriptor.Length <= 3 || descriptor[3] is not false,
                    descriptor.Length <= 4 || descriptor[4] is not false);

            case "|":
            {
                var alternatives = (object?[])(descriptor[1]
                                                ?? throw new InvalidOperationException("or 模式描述缺少分支表"));
                return new StructuralOrPattern(
                    [.. alternatives.Select(alternative => Decode((object?[])alternative!))]);
            }

            default:
                throw new InvalidOperationException($"未知的结构模式描述标记 '{kind}'");
        }
    }

    private static string RequireText(object?[] descriptor, int index)
    {
        return descriptor[index] as string
               ?? throw new InvalidOperationException("结构模式描述缺少名称");
    }

    /// <summary>
    /// 按描述符匹配，并按绑定收集顺序返回原始绑定数组；不匹配返回 null。
    /// </summary>
    public static object?[]? TryMatch(
        object?[] descriptor,
        object? value,
        Func<string, UnionPatternResolution?>? resolveUnionType = null,
        VariateManager? manager = null)
    {
        var pattern = Decode(descriptor);
        var bindings = StructuralPatternRuntime.TryMatch(pattern, value, resolveUnionType, manager);
        if (bindings is null)
            return null;

        var names = StructuralPatternRuntime.CollectBindingNames(pattern);
        var result = new object?[names.Length];
        for (var index = 0; index < names.Length; index++)
        {
            result[index] = bindings.TryGetValue(names[index], out var boundValue) ? boundValue : null;
        }

        return result;
    }
}
