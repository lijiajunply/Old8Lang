using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.Value;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.LanguageServer.Services;

/// <summary>成员访问权限、继承兼容性与 AST 表达式类型推断辅助。</summary>
internal static class TypeResolverMemberAccess
{
    /// <summary>
    /// 在类及其继承链/Mixin/接口中按名称查找成员。
    /// </summary>
    internal static (SymbolInfo Member, SymbolInfo DeclaringClass)? FindMember(
        SymbolInfo typeSymbol,
        string memberName,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex = null,
        string? preferredUri = null)
    {
        var visitedTypes = new HashSet<string>(StringComparer.Ordinal);
        return TypeResolverMemberResolution.FindMemberRecursive(typeSymbol, memberName, localSymbols, workspaceIndex, preferredUri, visitedTypes);
    }

    /// <summary>
    /// 计算在 <paramref name="enclosingClass"/> 内访问 <paramref name="targetClass"/> 成员的权限级别。
    /// </summary>
    internal static MemberAccessLevel GetAccessLevel(
        SymbolInfo? enclosingClass,
        SymbolInfo targetClass,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex = null,
        string? preferredUri = null)
    {
        if (enclosingClass == null)
        {
            return MemberAccessLevel.External;
        }

        if (string.Equals(enclosingClass.Name, targetClass.Name, StringComparison.Ordinal))
        {
            return MemberAccessLevel.Private;
        }

        if (IsDerivedFrom(enclosingClass, targetClass.Name, localSymbols, workspaceIndex, preferredUri))
        {
            return MemberAccessLevel.Protected;
        }

        return MemberAccessLevel.External;
    }

    /// <summary>判断某访问修饰符是否在允许级别内可见</summary>
    internal static bool IsMemberAccessible(AccessModifier modifier, MemberAccessLevel accessLevel, bool isInherited)
    {
        return modifier switch
        {
            AccessModifier.Public => true,
            AccessModifier.Protected => accessLevel is MemberAccessLevel.Protected or MemberAccessLevel.Private,
            AccessModifier.Private => accessLevel == MemberAccessLevel.Private && !isInherited,
            _ => true
        };
    }

    /// <summary>判断 <paramref name="derived"/> 是否直接或间接继承/实现/混入 <paramref name="baseName"/>。</summary>
    internal static bool IsDerivedFrom(
        SymbolInfo derived,
        string baseName,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex = null,
        string? preferredUri = null)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        return TypeResolverMemberResolution.IsDerivedFromRecursive(derived, baseName, localSymbols, workspaceIndex, preferredUri, visited);
    }

    /// <summary>
    /// 判断源类型是否可赋值给目标类型（用于语义诊断的类型不匹配检测）。
    /// </summary>
    internal static bool IsAssignableTo(
        string? sourceType,
        string? targetType,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex = null,
        string? preferredUri = null,
        HashSet<string>? genericParameters = null)
    {
        if (string.IsNullOrWhiteSpace(sourceType) || string.IsNullOrWhiteSpace(targetType))
        {
            return true;
        }

        var srcRaw = sourceType.Trim();
        var dstRaw = targetType.Trim();

        if (srcRaw.StartsWith("static ", StringComparison.Ordinal))
        {
            srcRaw = srcRaw.Substring("static ".Length).Trim();
        }
        if (dstRaw.StartsWith("static ", StringComparison.Ordinal))
        {
            dstRaw = dstRaw.Substring("static ".Length).Trim();
        }

        // 泛型参数名（如 T）在静态检查中放行
        var srcNorm = TypeResolver.NormalizeTypeName(srcRaw);
        var dstNorm = TypeResolver.NormalizeTypeName(dstRaw);
        if (TypeResolver.IsDynamicType(srcNorm) || TypeResolver.IsDynamicType(dstNorm))
        {
            return true;
        }

        if (genericParameters != null &&
            (genericParameters.Contains(srcNorm) || genericParameters.Contains(dstNorm)))
        {
            return true;
        }

        // 联合类型目标：A | B —— 任一分支兼容即可
        if (dstRaw.Contains('|'))
        {
            var branches = dstRaw.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return branches.Any(branch =>
                IsAssignableTo(srcRaw, branch, localSymbols, workspaceIndex, preferredUri, genericParameters));
        }

        // 联合类型源：A | B —— 所有分支都兼容目标（保守：只要存在兼容分支也不误报）
        if (srcRaw.Contains('|'))
        {
            var branches = srcRaw.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return branches.Any(branch =>
                IsAssignableTo(branch, dstRaw, localSymbols, workspaceIndex, preferredUri, genericParameters));
        }

        // 交叉类型目标：A & B —— 满足所有分支
        if (dstRaw.Contains('&'))
        {
            var branches = dstRaw.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return branches.All(branch =>
                IsAssignableTo(srcRaw, branch, localSymbols, workspaceIndex, preferredUri, genericParameters));
        }

        // null 可赋给可空类型或非基础值类型的引用/类/集合类型
        if (string.Equals(srcNorm, "null", StringComparison.OrdinalIgnoreCase))
        {
            if (dstRaw.EndsWith('?'))
            {
                return true;
            }

            // Old8Lang 中类、字符串、集合都允许赋 null；纯基础值类型 int/double/bool/char 在非可空时不允许 null
            return !dstNorm.Equals("int", StringComparison.OrdinalIgnoreCase) &&
                   !dstNorm.Equals("double", StringComparison.OrdinalIgnoreCase) &&
                   !dstNorm.Equals("bool", StringComparison.OrdinalIgnoreCase) &&
                   !dstNorm.Equals("char", StringComparison.OrdinalIgnoreCase);
        }

        // 大小写不敏感匹配基础与集合别名（dict/dictionary）
        if (string.Equals(srcNorm, dstNorm, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if ((srcNorm.Equals("dict", StringComparison.OrdinalIgnoreCase) && dstNorm.Equals("dictionary", StringComparison.OrdinalIgnoreCase)) ||
            (srcNorm.Equals("dictionary", StringComparison.OrdinalIgnoreCase) && dstNorm.Equals("dict", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        // 数值宽化：int -> double
        if (srcNorm.Equals("int", StringComparison.OrdinalIgnoreCase) &&
            dstNorm.Equals("double", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 枚举成员底层可当 int 使用
        var srcSym = TypeResolver.ResolveTypeSymbol(srcNorm, localSymbols, workspaceIndex, preferredUri);
        var dstSym = TypeResolver.ResolveTypeSymbol(dstNorm, localSymbols, workspaceIndex, preferredUri);

        if (srcSym is { Kind: SymbolKind.Enum } && dstNorm.Equals("int", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (dstSym is { Kind: SymbolKind.Enum } && srcNorm.Equals("int", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 继承 / 接口 / Mixin 子类型兼容
        if (srcSym != null && IsDerivedFrom(srcSym, dstNorm, localSymbols, workspaceIndex, preferredUri))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// 基于作用域链与 AST 推断表达式类型。
    /// </summary>
    internal static string? InferExpressionType(
        LangExpression? expr,
        SymbolScope? scope,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex = null,
        string? preferredUri = null)
    {
        if (expr == null)
        {
            return null;
        }

        switch (expr)
        {
            case ScalarLiteralExpression scalar:
                return scalar.Kind switch
                {
                    LiteralKind.Int => "int",
                    LiteralKind.Double => "double",
                    LiteralKind.String => "string",
                    LiteralKind.RawString => "string",
                    LiteralKind.Char => "char",
                    LiteralKind.Bool => "bool",
                    LiteralKind.Null => "null",
                    LiteralKind.Void => "void",
                    _ => null
                };

            case IntLangValue:
                return "int";
            case DoubleLangValue:
                return "double";
            case StringLangValue:
            case StringTemplateValue:
                return "string";
            case CharLangValue:
                return "char";
            case BoolLangValue:
                return "bool";
            case NullLangValue:
                return "null";

            case ListLiteralExpression:
            case ListLangValue:
            case ListComprehension:
            case LinqExpression:
                return "list";

            case ArrayLiteralExpression:
            case ArrayLangValue:
            case RangeLiteralExpression:
                return "array";

            case DictionaryLiteralExpression:
            case DictionaryLangValue:
                return "dict";

            case TupleLiteralExpression tupleLiteral:
            {
                if (tupleLiteral.FieldNames is { } names && names.Any(n => n != null))
                {
                    var parts = new List<string>();
                    for (var i = 0; i < tupleLiteral.Elements.Count; i++)
                    {
                        var elementType = InferExpressionType(tupleLiteral.Elements[i], scope, localSymbols, workspaceIndex, preferredUri) ?? "any";
                        var name = i < names.Count ? names[i] : null;
                        parts.Add(name != null ? $"{name}: {elementType}" : elementType);
                    }

                    return $"tuple({string.Join(", ", parts)})";
                }

                return "tuple";
            }

            case TupleLangValue:
                return "tuple";

            case LambdaExpression:
            case FuncLangValue:
                return "function";

            case ThisExpression:
                return scope?.FindEnclosingClass()?.Name;

            case SuperExpression:
                return scope?.FindEnclosingClass()?.BaseClassName;

            case AwaitExpression awaitExpr:
                return SequenceEditorSupport.AwaitResultType(
                    InferExpressionType(awaitExpr.Expression, scope, localSymbols, workspaceIndex, preferredUri));

            case TernaryExpression ternary:
            {
                var trueType = InferExpressionType(ternary.TrueExpression, scope, localSymbols, workspaceIndex, preferredUri);
                var falseType = InferExpressionType(ternary.FalseExpression, scope, localSymbols, workspaceIndex, preferredUri);
                if (string.IsNullOrEmpty(trueType) || trueType == "null") return falseType;
                if (string.IsNullOrEmpty(falseType) || falseType == "null") return trueType;
                return string.Equals(trueType, falseType, StringComparison.OrdinalIgnoreCase) ? trueType : $"{trueType} | {falseType}";
            }

            case GenericInstanceExpression genericInstance:
            {
                if (genericInstance.BaseExpression is LangId baseId)
                {
                    var sym = TypeResolverMemberResolution.ResolveIdentifier(baseId.IdName, scope, localSymbols, workspaceIndex, preferredUri);
                    if (sym is { Kind: SymbolKind.Function })
                    {
                        return TypeResolver.ExtractRawReturnType(sym.Type);
                    }

                    return baseId.IdName;
                }

                break;
            }

            case Instance instance:
                return TypeResolverMemberResolution.ResolveCallableReturnOrClassName(instance.Id.IdName, scope, localSymbols, workspaceIndex, preferredUri);

            case CallExpression call:
                return TypeResolverMemberResolution.ResolveCallableReturnOrClassName(call.Id.IdName, scope, localSymbols, workspaceIndex, preferredUri);

            case FunctionCallExpression funcCall:
            {
                if (funcCall.FunctionExpression is Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot } dotExpr)
                {
                    return InferDotAccessType(dotExpr, scope, localSymbols, workspaceIndex, preferredUri);
                }

                if (funcCall.FunctionExpression is LangId funcId)
                {
                    return TypeResolverMemberResolution.ResolveCallableReturnOrClassName(funcId.IdName, scope, localSymbols, workspaceIndex, preferredUri);
                }

                break;
            }

            case Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot } dotOp:
                return InferDotAccessType(dotOp, scope, localSymbols, workspaceIndex, preferredUri);

            case Operation { Opera: LangTokenType.As } asOp:
                if (asOp.Right is LangId targetTypeId)
                {
                    return targetTypeId.IdName;
                }
                break;

            case Operation op:
                return InferOperationType(op, scope, localSymbols, workspaceIndex, preferredUri);

            case LangId langId:
            {
                var sym = TypeResolverMemberResolution.ResolveIdentifier(langId.IdName, scope, localSymbols, workspaceIndex, preferredUri);
                if (sym == null)
                {
                    return null;
                }

                return sym.Kind switch
                {
                    SymbolKind.Class or SymbolKind.Interface or SymbolKind.Enum => sym.Name,
                    SymbolKind.Function or SymbolKind.Method => "function",
                    SymbolKind.EnumMember => sym.Parent?.Name ?? "int",
                    _ => TypeResolver.ExtractRawReturnType(sym.Type)
                };
            }
        }

        return null;
    }

    private static string? InferDotAccessType(
        Operation dotOp,
        SymbolScope? scope,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex,
        string? preferredUri)
    {
        var memberName = dotOp.Right switch
        {
            LangId id => id.IdName,
            Instance inst => inst.Id.IdName,
            CallExpression call => call.Id.IdName,
            GenericInstanceExpression { BaseExpression: LangId gId } => gId.IdName,
            FunctionCallExpression { FunctionExpression: LangId fId } => fId.IdName,
            _ => null
        };

        if (string.IsNullOrEmpty(memberName))
        {
            return null;
        }

        // 标准库模块（显式别名或普通 import 的隐式模块名）成员类型来自已注册的运行时元数据。
        if (dotOp.Left is LangId moduleId)
        {
            var receiverSymbol = TypeResolverMemberResolution.ResolveIdentifier(moduleId.IdName, scope, localSymbols, workspaceIndex, preferredUri);
            if (receiverSymbol is { Type: "module", ModuleName: { Length: > 0 } moduleName })
            {
                return StandardLibraryMemberCompletionProvider.ResolveModuleMemberTypeName(moduleName, memberName);
            }
        }

        var leftType = InferExpressionType(dotOp.Left, scope, localSymbols, workspaceIndex, preferredUri);
        if (string.IsNullOrEmpty(leftType))
        {
            return null;
        }

        var sequenceMemberType = SequenceEditorSupport.InferMemberType(leftType, memberName);
        if (sequenceMemberType != null)
        {
            return sequenceMemberType;
        }

        var classSymbol = TypeResolver.ResolveTypeSymbol(leftType, localSymbols, workspaceIndex, preferredUri);
        if (classSymbol == null)
        {
            // 常见内置方法返回类型
            return InferBuiltInMemberType(TypeResolver.NormalizeTypeName(leftType), memberName);
        }

        var resolved = FindMember(classSymbol, memberName, localSymbols, workspaceIndex, preferredUri);
        if (resolved == null)
        {
            return null;
        }

        return resolved.Value.Member.Kind == SymbolKind.EnumMember
            ? classSymbol.Name
            : TypeResolver.ExtractRawReturnType(resolved.Value.Member.Type);
    }

    private static string? InferBuiltInMemberType(string receiverType, string memberName)
    {
        return memberName switch
        {
            "ToStr" => "string",
            "ToInt" => "int",
            "ToDouble" => "double",
            "ToBool" => "bool",
            "ToChar" => "char",
            "Count" or "Length" or "IndexOf" => "int",
            "IsEmpty" or "Contains" or "StartsWith" or "EndsWith" or "Any" or "All" or "IsSorted" => "bool",
            "ToList" => "list",
            "ToArray" => "array",
            "ToUpper" or "ToLower" or "Trim" or "Substring" or "Replace" or "Join" when receiverType == "string" => "string",
            _ => null
        };
    }

    private static string? InferOperationType(
        Operation op,
        SymbolScope? scope,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex,
        string? preferredUri)
    {
        switch (op.Opera)
        {
            case LangTokenType.Equals:
            case LangTokenType.NotEquals:
            case LangTokenType.LessThan:
            case LangTokenType.LessThanEquals:
            case LangTokenType.GreaterThan:
            case LangTokenType.GreaterThanEquals:
            case LangTokenType.And:
            case LangTokenType.Or:
            case LangTokenType.Not:
            case LangTokenType.In:
            case LangTokenType.Is:
                return "bool";

            case LangTokenType.NullishCoalescing:
            {
                var left = InferExpressionType(op.Left, scope, localSymbols, workspaceIndex, preferredUri);
                var right = InferExpressionType(op.Right, scope, localSymbols, workspaceIndex, preferredUri);
                if (string.IsNullOrEmpty(left) || left == "null") return right;
                if (string.IsNullOrEmpty(right) || right == "null") return left;

                var leftNorm = TypeResolver.NormalizeTypeName(left);
                var rightNorm = TypeResolver.NormalizeTypeName(right);
                // 两侧同一类型时结果是该类型；类型不相容时结果取决于运行期哪一侧为 null
                return string.Equals(leftNorm, rightNorm, StringComparison.OrdinalIgnoreCase) ? leftNorm : null;
            }

            case LangTokenType.Plus:
            {
                var left = TypeResolver.NormalizeTypeName(InferExpressionType(op.Left, scope, localSymbols, workspaceIndex, preferredUri));
                var right = TypeResolver.NormalizeTypeName(InferExpressionType(op.Right, scope, localSymbols, workspaceIndex, preferredUri));
                if (left == "string" || right == "string") return "string";
                if (left == "double" || right == "double") return "double";
                if (left == "int" && right == "int") return "int";
                if (left == "list" && right == "list") return "list";
                if (left == "array" && right == "array") return "array";
                return null;
            }

            case LangTokenType.Minus:
            case LangTokenType.Star:
            case LangTokenType.Slash:
            case LangTokenType.Percent:
            case LangTokenType.Caret:
            {
                if (op.Left == null && op.Right != null)
                {
                    return TypeResolver.NormalizeTypeName(InferExpressionType(op.Right, scope, localSymbols, workspaceIndex, preferredUri));
                }

                var left = TypeResolver.NormalizeTypeName(InferExpressionType(op.Left, scope, localSymbols, workspaceIndex, preferredUri));
                var right = TypeResolver.NormalizeTypeName(InferExpressionType(op.Right, scope, localSymbols, workspaceIndex, preferredUri));
                if (left == "double" || right == "double") return "double";
                if (left == "int" && right == "int") return "int";
                return null;
            }
        }

        return null;
    }
}
