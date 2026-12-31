using System.Collections;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.TypeSystem;

/// <summary>模块级类型声明的运行期登记与共享校验（透明别名、字面量类型、精化类型与强类型前缀）。</summary>

public static partial class TypeAliasRuntime
{
    private static object? UnwrapScalar(LangValueType value) => value switch
    {
        IntLangValue i => i.Value,
        DoubleLangValue d => d.Value,
        BoolLangValue b => b.Value,
        StringLangValue s => s.Value,
        CharLangValue c => c.Value,
        NullLangValue => null,
        _ => value
    };

    /// <summary>快速判断注解是否可能需要别名/字面量校验，避免热路径上的无谓字符串分配。</summary>
    public static bool MayRequireValidation(string? annotation) => RequiresRuntimeValidation(annotation);

    private static bool RequiresRuntimeValidation(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return false;
        var trimmed = annotation.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[6..].Trim();
        if (trimmed.Equals("const", StringComparison.OrdinalIgnoreCase)) return false;
        if (FunctionTypeCompatibility.IsWholeNullableAnnotation(trimmed))
            trimmed = trimmed[..^1].Trim();
        if (trimmed.Length == 0) return false;
        // 热路径短路：没有登记别名且文本不含内联字面量时，后续联合/嵌套拆分不可能命中。
        if (Aliases.Count == 0 && !CouldContainInlineLiteral(trimmed)) return false;
        if (Aliases.ContainsKey(trimmed)) return true;
        if (CouldContainInlineLiteral(trimmed) && ContainsInlineLiteralPart(trimmed)) return true;

        if (trimmed.Contains('|'))
        {
            var unionParts = TypeTextSplitter.SplitTopLevel(trimmed, '|');
            if (unionParts.Count > 1 &&
                unionParts.Any(part => RequiresRuntimeValidation(part.Trim()))) return true;
        }

        if (trimmed.Contains('&'))
        {
            var intersectionParts = TypeTextSplitter.SplitTopLevel(trimmed, '&');
            if (intersectionParts.Count > 1 &&
                intersectionParts.Any(part => RequiresRuntimeValidation(part.Trim()))) return true;
        }

        var genericStart = trimmed.IndexOf('<');
        if (genericStart > 0 && trimmed.EndsWith('>'))
        {
            var inner = trimmed[(genericStart + 1)..^1];
            if (TypeTextSplitter.SplitTopLevel(inner, ',').Any(part => RequiresRuntimeValidation(part.Trim())))
                return true;
        }

        if (trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[^1] == ']')
            return RequiresRuntimeValidation(trimmed[1..^1].Trim());
        return false;
    }

    private static bool CouldContainInlineLiteral(string text)
    {
        if (text.IndexOf('"') >= 0) return true;
        if (text.Contains("true", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("false", StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var ch in text)
        {
            if (char.IsAsciiDigit(ch)) return true;
        }
        return false;
    }

    public static void ValidateValue(string? annotation, LangValueType value, IOldLangTree node,
        string? contextName = null) =>
        ValidateValueAt(annotation, value, node.Position, contextName);

    public static void ValidateValueAt(string? annotation, LangValueType value, SourcePosition position,
        string? contextName = null)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return;
        var trimmed = annotation.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[6..].Trim();
        if (FunctionTypeCompatibility.IsWholeNullableAnnotation(trimmed))
        {
            trimmed = trimmed[..^1].Trim();
            if (value is NullLangValue) return;
        }

        if (!RequiresRuntimeValidation(trimmed)) return;

        if (trimmed.Contains('|'))
        {
            var unionParts = TypeTextSplitter.SplitTopLevel(trimmed, '|');
            if (unionParts.Count > 1)
            {
                foreach (var rawPart in unionParts)
                {
                    try
                    {
                        ValidateUnionBranch(rawPart.Trim(), value, position, contextName);
                        return;
                    }
                    catch (TypeError)
                    {
                        // 当前联合分支不匹配，继续尝试下一个分支。
                    }
                }

                throw new TypeError(position, trimmed, value.TypeToString(),
                    $"值不符合联合类型 '{annotation.Trim()}'（{contextName ?? "匿名类型"}）");
            }
        }

        if (trimmed.Contains('&'))
        {
            var intersectionParts = TypeTextSplitter.SplitTopLevel(trimmed, '&');
            if (intersectionParts.Count > 1)
            {
                foreach (var rawPart in intersectionParts)
                    ValidateUnionBranch(rawPart.Trim(), value, position, contextName);
                return;
            }
        }

        if (Aliases.TryGetValue(trimmed, out var info))
        {
            ValidateAliasValue(info, value, position, contextName);
            return;
        }

        if (CouldContainInlineLiteral(trimmed) && ContainsInlineLiteralPart(trimmed))
        {
            foreach (var rawPart in SplitTopLevel(trimmed, '|'))
            {
                if (MatchesInlineLiteralPart(rawPart.Trim(), value, UnwrapScalar(value), position))
                    return;
            }

            throw new TypeError(position, trimmed, value.TypeToString(),
                $"值不符合字面量类型 '{annotation.Trim()}' 的取值集合（{contextName ?? "匿名类型"}）");
        }

        if (trimmed.Contains('<') || trimmed.Contains('[') || trimmed.Contains("->", StringComparison.Ordinal))
        {
            ValidateNestedAnnotation(trimmed, value, position, contextName);
            return;
        }

        if (!TypeChecker.IsAssignmentCompatible(trimmed, TypeChecker.GetLangValueType(value)))
            throw new TypeError(position, trimmed, value.TypeToString(),
                $"值不符合类型 '{trimmed}'（{contextName ?? "匿名类型"}）");
    }

    /// <summary>按注解完整校验一个运行期值：覆盖别名/精化/字面量/联合/嵌套容器与基础类型。</summary>
    public static void ValidateConcreteValue(string? annotation, LangValueType value, SourcePosition position,
        string contextName)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return;
        var trimmed = annotation.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[6..].Trim();
        if (FunctionTypeCompatibility.IsWholeNullableAnnotation(trimmed))
        {
            if (value is NullLangValue) return;
            trimmed = trimmed[..^1].Trim();
        }

        ValidateValueAt(trimmed, value, position, contextName);
        if (RequiresRuntimeValidation(trimmed)) return;
        var expanded = ExpandAnnotation(trimmed);
        if (expanded.Contains('<') || expanded.Contains('[') ||
            IsFunctionTypeAnnotation(expanded))
        {
            ValidateNestedAnnotation(expanded, value, position, contextName);
            return;
        }
        if (!TypeChecker.IsAssignmentCompatible(expanded, TypeChecker.GetLangValueType(value)))
        {
            throw new TypeError(position, trimmed, value.TypeToString(),
                $"{contextName} 类型不匹配（期望 {trimmed}）");
        }
    }

    private static void ValidateUnionBranch(string part, LangValueType value, SourcePosition position,
        string? contextName)
    {
        if (!RequiresRuntimeValidation(part))
        {
            if (part.Equals("null", StringComparison.OrdinalIgnoreCase))
            {
                if (value is NullLangValue) return;
                throw new TypeError(position, part, value.TypeToString(), "值不是 null");
            }
            if (FunctionTypeCompatibility.IsArrowAnnotation(part) ||
                part.StartsWith("function<", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("function", StringComparison.OrdinalIgnoreCase) ||
                part.Equals("async_func", StringComparison.OrdinalIgnoreCase))
            {
                if (FunctionTypeCompatibility.MatchesExpected(part, value)) return;
                throw new TypeError(position, part, value.TypeToString(), "函数签名不匹配");
            }
            if (TypeChecker.IsAssignmentCompatible(part, TypeChecker.GetLangValueType(value))) return;
            throw new TypeError(position, part, value.TypeToString(),
                $"值不符合联合分支 '{part}'（{contextName ?? "匿名类型"}）");
        }

        ValidateValueAt(part, value, position, contextName);
    }

    private static void ValidateNestedAnnotation(string annotation, LangValueType value, SourcePosition position,
        string? contextName)
    {
        var text = annotation.Trim();
        if (FunctionTypeCompatibility.IsArrowAnnotation(text) ||
            text.StartsWith("function<", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("async ", StringComparison.OrdinalIgnoreCase))
        {
            if (!FunctionTypeCompatibility.MatchesExpected(text, value))
                throw new TypeError(position, text, value.TypeToString(),
                    $"函数签名不匹配（{contextName ?? "匿名类型"}）");
            return;
        }

        if (text.Length >= 2 && text[0] == '[' && text[^1] == ']')
        {
            var inner = text[1..^1].Trim();
            ValidateContainerElements(inner, value, position, contextName, text);
            return;
        }

        var genericStart = text.IndexOf('<');
        if (genericStart <= 0 || !text.EndsWith('>')) return;
        var baseName = text[..genericStart].Trim().ToLowerInvariant();
        var innerText = text[(genericStart + 1)..^1];
        var args = SplitTopLevel(innerText, ',');
        switch (baseName)
        {
            case "list" or "array" when args.Count == 1:
                ValidateContainerElements(args[0].Trim(), value, position, contextName, text);
                break;
            case "dict" or "dictionary" when args.Count == 2:
                if (value is DictionaryLangValue dictionary)
                {
                    foreach (var (key, itemValue) in dictionary.Value)
                    {
                        ValidateConcreteValue(args[0].Trim(), key, position, contextName ?? "字典键");
                        ValidateConcreteValue(args[1].Trim(), itemValue, position, contextName ?? "字典值");
                    }
                }
                else if (value is not NullLangValue)
                {
                    throw new TypeError(position, text, value.TypeToString(),
                        $"值不是字典类型（{contextName ?? "匿名类型"}）");
                }
                break;
            case "tuple" when args.Count > 0:
                if (value is TupleLangValue tuple)
                {
                    if (tuple.ItemValues.Count != args.Count)
                        throw new TypeError(position, text, value.TypeToString(),
                            $"元组元素数量不匹配：期望 {args.Count}，实际 {tuple.ItemValues.Count}");
                    for (var i = 0; i < tuple.ItemValues.Count; i++)
                        ValidateConcreteValue(args[i].Trim(), tuple.ItemValues[i], position,
                            contextName ?? $"元组元素 {i}");
                }
                else if (value is not NullLangValue)
                {
                    throw new TypeError(position, text, value.TypeToString(),
                        $"值不是元组类型（{contextName ?? "匿名类型"}）");
                }
                break;
        }
    }

    private static void ValidateContainerElements(string innerAnnotation, LangValueType value,
        SourcePosition position, string? contextName, string annotation)
    {
        IEnumerable<LangValueType>? elements = value switch
        {
            ListLangValue list => list.Values,
            ArrayLangValue array => array.RunResult,
            _ => null
        };
        if (elements is null)
            throw new TypeError(position, annotation, value.TypeToString(),
                $"值不是列表/数组类型（{contextName ?? "匿名类型"}）");
        foreach (var element in elements)
            ValidateConcreteValue(innerAnnotation, element, position, contextName ?? "列表元素");
    }

    private static void ValidateAliasValue(AliasInfo info, LangValueType value, SourcePosition position,
        string? contextName)
    {
        var raw = UnwrapScalar(value);
        if (info.IsDistinct)
        {
            if (value is DistinctValueLangValue distinct &&
                string.Equals(distinct.TypeIdentity, info.Identity, StringComparison.Ordinal))
                return;
            throw new TypeError(position, info.Name, value.TypeToString(),
                $"强类型别名 '{info.Name}' 不能与底层值或其他强类型别名互换，请使用显式构造");
        }

        var rawTarget = info.TargetType.Trim();
        if (value is NullLangValue && rawTarget.EndsWith('?'))
            return;

        if (info.Literals.Count == 0 && RequiresRuntimeValidation(rawTarget))
        {
            ValidateValueAt(rawTarget, value, position, contextName);
        }
        else if (info.Literals.Count > 0 || info.BroadTypes.Count > 0)
        {
            if (!MatchesLiteralOrBroad(info, value, raw, position))
                throw new TypeError(position, info.Name, value.TypeToString(),
                    $"值不符合类型 '{info.Name}' 的字面量/基础类型集合");
        }
        else
        {
            var expandedBase = ExpandText(rawTarget,
                new Dictionary<string, string>(StringComparer.Ordinal),
                new HashSet<string>(StringComparer.Ordinal));
            if (IsFunctionTypeAnnotation(rawTarget) || IsFunctionTypeAnnotation(expandedBase))
            {
                if (!FunctionTypeCompatibility.MatchesExpected(expandedBase, value))
                {
                    throw new TypeError(position, info.Name, value.TypeToString(),
                        $"值不符合函数类型别名 '{info.Name}' 的签名 '{expandedBase}'");
                }
            }
            else if (!MatchesExpandedAliasBase(expandedBase, value, position) &&
                     !MatchesGenericClassValue(expandedBase, value))
            {
                throw new TypeError(position, info.Name, value.TypeToString(),
                    $"值不符合类型别名 '{info.Name}' 的底层类型 '{info.TargetType}'");
            }
        }

        if (info.Refinement is not null)
        {
            string? failure = null;
            var satisfied = false;
            try
            {
                satisfied = ComptimeRuntime.EvaluatePredicate(info.Refinement,
                    new Dictionary<string, object?>(StringComparer.Ordinal) { ["value"] = raw },
                    info.Position);
            }
            catch (CompileTimeError error)
            {
                // 谓词算术溢出视为约束不成立，与规约求值一致。
                failure = $"：{error.OriginalMessage}";
            }

            if (!satisfied)
            {
                throw new TypeError(position, info.Name, value.TypeToString(),
                    $"值不满足类型 '{info.Name}' 的精化约束 '{info.Refinement}'（{contextName ?? info.Name}）{failure}");
            }
        }
    }

    private static bool IsFunctionTypeAnnotation(string annotation)
    {
        var text = annotation.Trim();
        if (text.StartsWith("async ", StringComparison.OrdinalIgnoreCase))
            text = text[6..].Trim();
        return text.StartsWith("function<", StringComparison.OrdinalIgnoreCase) ||
               text.StartsWith('(') && text.Contains("->", StringComparison.Ordinal);
    }

    private static bool TypeAliasDeclarationNeedsRuntimeCheck(string annotation) =>
        annotation.Contains('|') || annotation.Contains('&') || annotation.StartsWith('[') ||
        annotation.Contains('<');

    private static bool MatchesLiteralOrBroad(AliasInfo info, LangValueType value, object? raw,
        SourcePosition position)
    {
        foreach (var literal in info.Literals)
        {
            if (literal.Kind switch
            {
                Old8Lang.Syntax.LiteralKind.Int => raw is int i && literal.Value is int expectedInt && i == expectedInt,
                Old8Lang.Syntax.LiteralKind.Bool => raw is bool b && literal.Value is bool expectedBool && b == expectedBool,
                Old8Lang.Syntax.LiteralKind.String => raw is string s && literal.Value is string expectedString && s == expectedString,
                _ => false
            })
                return true;
        }

        if (info.BroadTypes.Count == 0)
            return false;
        return info.BroadTypes.Any(broad =>
        {
            var expanded = ExpandAnnotation(broad);
            if (IsFunctionTypeAnnotation(expanded))
                return FunctionTypeCompatibility.MatchesExpected(expanded, value);
            if (MatchesGenericClassValue(expanded, value))
                return true;
            return MatchesExpandedAliasBase(expanded, value, position);
        });
    }

    private static bool MatchesExpandedAliasBase(string expanded, LangValueType value, SourcePosition position)
    {
        if (expanded.Contains('<') || expanded.Contains('[') || expanded.Contains("->", StringComparison.Ordinal))
        {
            try
            {
                ValidateNestedAnnotation(expanded, value, position, null);
                return true;
            }
            catch (TypeError)
            {
                return false;
            }
        }

        return TypeChecker.IsAssignmentCompatible(expanded, TypeChecker.GetLangValueType(value));
    }

    /// <summary>校验泛型类/联合注解（如 <c>Result&lt;int, string&gt;</c>）与运行期值的类名及类型实参一致。</summary>
    private static bool MatchesGenericClassValue(string annotation, LangValueType value)
    {
        var text = ExpandAnnotation(annotation).Trim();
        if (text.EndsWith('?'))
        {
            if (value is NullLangValue) return true;
            text = text[..^1].Trim();
        }

        var genericStart = text.IndexOf('<');
        if (genericStart <= 0 || !text.EndsWith('>')) return false;
        var expectedName = text[..genericStart].Trim();
        var expectedArgs = SplitTopLevel(text[(genericStart + 1)..^1], ',');
        object? candidate = value;
        if (candidate is NativeAnyLangValue nativeAny &&
            nativeAny.GetNativeObject() is { } nativeObject)
        {
            candidate = nativeObject;
        }
        else if (value is NativeAnyLangValue nativeEmpty &&
                 nativeEmpty.GetNativeObject() is null)
        {
            return false;
        }

        if (!Execution.UnionRuntime.TryGetUnionParts(candidate, out var className, out _, out _,
                out _, out _, out var actualArgs))
            return false;
        if (!Execution.UnionRuntime.MatchesTypeName(expectedName, className)) return false;
        return Execution.UnionRuntime.TypeArgumentsMatch(expectedArgs, actualArgs);
    }
}
