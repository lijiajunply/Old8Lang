using Old8Lang.AST;
using Old8Lang.LanguageServer.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 成员访问权限上下文
/// </summary>
public enum MemberAccessLevel
{
    /// <summary>类外部（只能访问 public）</summary>
    External,
    /// <summary>子类内部（可访问 public 与 protected）</summary>
    Protected,
    /// <summary>本类内部（可访问 public、protected、private）</summary>
    Private
}

/// <summary>
/// 成员解析结果（含声明该成员的类，用于区分继承成员与自身成员）
/// </summary>
public sealed record ResolvedMember(SymbolInfo Member, SymbolInfo DeclaringClass);

/// <summary>
/// 统一的类型与成员解析服务：负责类型名归一化、继承/Mixin/接口成员聚合、访问权限判断、
/// 赋值兼容性检查以及 AST 表达式类型推断。
/// </summary>
public static class TypeResolver
{
    private static readonly HashSet<string> DynamicTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "any", "var", "object", ""
    };

    private static readonly HashSet<string> PrimitiveTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "int", "double", "string", "bool", "char", "void", "null"
    };

    private static readonly HashSet<string> BuiltInCollectionTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "list", "array", "dict", "dictionary", "tuple", "function", "task", "module"
    };

    /// <summary>
    /// 归一化类型名：去除前导 <c>static </c>、可空后缀 <c>?</c> 和泛型参数 <c>&lt;...&gt;</c>。
    /// </summary>
    public static string NormalizeTypeName(string? rawType)
    {
        if (string.IsNullOrWhiteSpace(rawType))
        {
            return string.Empty;
        }

        var trimmed = rawType.Trim();
        if (trimmed.StartsWith("static ", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring("static ".Length).Trim();
        }

        // 如果传入的是函数/方法签名，先提取返回类型（推荐 :Type 与旧式 -> Type 均支持）
        var extractedReturnType = ExtractSignatureReturnType(trimmed);
        if (extractedReturnType != null)
        {
            trimmed = extractedReturnType.Trim();
        }

        // 剥离尾部可空标记
        while (trimmed.EndsWith('?'))
        {
            trimmed = trimmed.Substring(0, trimmed.Length - 1).Trim();
        }

        // 剥离泛型实参，例如 Box<int> -> Box, list<string> -> list
        var genericIndex = trimmed.IndexOf('<');
        if (genericIndex > 0)
        {
            trimmed = trimmed.Substring(0, genericIndex).Trim();
        }

        return trimmed;
    }

    /// <summary>
    /// 从方法/函数签名中提取原始返回类型（保留可空与联合类型以便类型检查）。
    /// </summary>
    public static string? ExtractRawReturnType(string? signature)
    {
        if (string.IsNullOrWhiteSpace(signature))
        {
            return null;
        }

        var extractedReturnType = ExtractSignatureReturnType(signature);
        if (extractedReturnType != null)
        {
            return extractedReturnType.Trim();
        }

        var trimmed = signature.Trim();
        if (trimmed.StartsWith("static ", StringComparison.Ordinal))
        {
            trimmed = trimmed.Substring("static ".Length).Trim();
        }

        return trimmed;
    }

    private static string? ExtractSignatureReturnType(string signature)
    {
        var arrowIndex = signature.LastIndexOf("->", StringComparison.Ordinal);
        if (arrowIndex >= 0)
        {
            return signature.Substring(arrowIndex + 2);
        }

        if (!signature.Contains("func ", StringComparison.Ordinal) &&
            !signature.Contains("func(", StringComparison.Ordinal))
        {
            return null;
        }

        var rightParen = signature.LastIndexOf(')');
        if (rightParen >= 0 && rightParen + 1 < signature.Length && signature[rightParen + 1] == ':')
        {
            return signature.Substring(rightParen + 2);
        }

        return null;
    }

    /// <summary>提取返回类型（与 <see cref="ExtractRawReturnType"/> 等价）</summary>
    public static string? ExtractReturnType(string? signature) => ExtractRawReturnType(signature);

    /// <summary>判断是否为动态/未定型类型</summary>
    public static bool IsDynamicType(string? typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return true;
        }

        return DynamicTypes.Contains(NormalizeTypeName(typeName));
    }

    /// <summary>判断是否为语言内置类型</summary>
    public static bool IsBuiltInType(string? typeName)
    {
        var normalized = NormalizeTypeName(typeName);
        return PrimitiveTypes.Contains(normalized) ||
               BuiltInCollectionTypes.Contains(normalized) ||
               DynamicTypes.Contains(normalized);
    }

    /// <summary>
    /// 按类型名查找类/接口/枚举符号（优先当前文档符号表，其次工作区索引）。
    /// </summary>
    public static SymbolInfo? ResolveTypeSymbol(
        string? typeName,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex = null,
        string? preferredUri = null)
    {
        var tupleSymbol = TryResolveNamedTupleTypeSymbol(typeName, preferredUri);
        if (tupleSymbol != null)
        {
            return tupleSymbol;
        }

        var normalized = NormalizeTypeName(typeName);
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        if (localSymbols != null &&
            localSymbols.TryGetValue(normalized, out var localSymbol) &&
            IsTypeDeclaration(localSymbol))
        {
            return localSymbol;
        }

        if (workspaceIndex != null &&
            workspaceIndex.TryResolveSymbol(normalized, preferredUri, out var workspaceSymbol, out _) &&
            workspaceSymbol != null &&
            IsTypeDeclaration(workspaceSymbol))
        {
            return workspaceSymbol;
        }

        var unionSymbol = TryResolveUnionTypeSymbol(normalized, localSymbols, workspaceIndex, preferredUri);
        if (unionSymbol != null)
        {
            return unionSymbol;
        }

        if (SequenceEditorSupport.IsSequenceTypeName(normalized))
        {
            return SequenceEditorSupport.TryResolveTypeSymbol(typeName, out var sequenceSymbol)
                ? sequenceSymbol
                : null;
        }

        if (BuiltInTypeMemberCompletionProvider.TryResolveTypeSymbol(normalized, out var builtInSymbol))
        {
            return builtInSymbol;
        }

        if (StandardLibraryMemberCompletionProvider.TryResolveTypeSymbol(normalized, out var standardLibrarySymbol))
        {
            return standardLibrarySymbol;
        }

        return BuiltInErrorSupport.TryGetTypeSymbol(normalized);
    }

    /// <summary>
    /// 解析具名元组类型表达式 <c>tuple(x: int, y: string)</c> 并合成带字段成员的元组符号。
    /// 未命名字段仍可用 <c>ItemN</c> 访问；普通 <c>tuple</c> 不合成成员。
    /// </summary>
    private static SymbolInfo? TryResolveNamedTupleTypeSymbol(string? rawType, string? preferredUri)
    {
        if (string.IsNullOrWhiteSpace(rawType))
        {
            return null;
        }

        var text = rawType.Trim();
        if (text.StartsWith("static ", StringComparison.Ordinal))
        {
            text = text["static ".Length..].Trim();
        }
        while (text.EndsWith('?'))
        {
            text = text[..^1].Trim();
        }

        if (!text.StartsWith("tuple(", StringComparison.OrdinalIgnoreCase) || !text.EndsWith(')'))
        {
            return null;
        }

        var inner = text["tuple(".Length..^1].Trim();
        if (inner.Length == 0)
        {
            return null;
        }

        var parts = SplitTopLevelTypeList(inner);
        if (parts.Count == 0)
        {
            return null;
        }

        var fields = new List<(string? Name, string Type)>();
        var hasNamedField = false;
        foreach (var part in parts)
        {
            var colon = FindTopLevelColon(part);
            if (colon > 0)
            {
                var name = part[..colon].Trim();
                var type = part[(colon + 1)..].Trim();
                if (IsIdentifier(name) && !string.IsNullOrEmpty(type))
                {
                    fields.Add((name, type));
                    hasNamedField = true;
                    continue;
                }
            }

            fields.Add((null, part.Trim()));
        }

        if (!hasNamedField)
        {
            return null;
        }

        var uri = preferredUri ?? string.Empty;
        var tupleSymbol = new SymbolInfo
        {
            Name = text,
            Kind = SymbolKind.Class,
            Location = new SourceLocation { Uri = uri, Line = 0, Column = 0 },
            IsSynthetic = true
        };

        for (var i = 0; i < fields.Count; i++)
        {
            var (name, type) = fields[i];
            AddTupleMember(tupleSymbol, name ?? $"Item{i + 1}", type, uri, preferredUri != null);
        }

        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i].Name != null)
            {
                AddTupleMember(tupleSymbol, $"Item{i + 1}", fields[i].Type, uri, preferredUri != null);
            }
        }

        if (!tupleSymbol.Members.ContainsKey("Length"))
        {
            AddTupleMember(tupleSymbol, "Length", "int", uri, preferredUri != null);
        }

        return tupleSymbol;
    }

    private static void AddTupleMember(SymbolInfo tupleSymbol, string name, string type, string uri, bool synthetic)
    {
        _ = synthetic;
        if (tupleSymbol.Members.ContainsKey(name))
        {
            return;
        }

        tupleSymbol.Members[name] = new SymbolInfo
        {
            Name = name,
            Kind = SymbolKind.Property,
            Type = type,
            Location = new SourceLocation { Uri = uri, Line = 0, Column = 0 },
            Parent = tupleSymbol,
            IsRecordField = true,
            IsSynthetic = true
        };
    }

    private static List<string> SplitTopLevelTypeList(string text)
    {
        var result = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '(' or '<' or '[' or '{') depth++;
            else if (c is ')' or '>' or ']' or '}') depth--;
            else if (c == ',' && depth == 0)
            {
                var piece = text[start..i].Trim();
                if (piece.Length > 0) result.Add(piece);
                start = i + 1;
            }
        }

        var tail = text[start..].Trim();
        if (tail.Length > 0) result.Add(tail);
        return result;
    }

    private static int FindTopLevelColon(string text)
    {
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '(' or '<' or '[' or '{') depth++;
            else if (c is ')' or '>' or ']' or '}') depth--;
            else if (c == ':' && depth == 0) return i;
        }

        return -1;
    }

    private static bool IsIdentifier(string text)
    {
        if (string.IsNullOrEmpty(text) || !(char.IsLetter(text[0]) || text[0] == '_'))
        {
            return false;
        }

        for (var i = 1; i < text.Length; i++)
        {
            if (!(char.IsLetterOrDigit(text[i]) || text[i] == '_')) return false;
        }

        return true;
    }

    /// <summary>
    /// 联合类型 <c>A | B</c> 的成员是各分支可见成员的交集，供补全与成员诊断共用。
    /// 任一分量无法解析为类型声明时返回 null。
    /// </summary>
    private static SymbolInfo? TryResolveUnionTypeSymbol(
        string typeName,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex,
        string? preferredUri)
    {
        if (!typeName.Contains('|', StringComparison.Ordinal))
        {
            return null;
        }

        var branchNames = typeName.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (branchNames.Length < 2)
        {
            return null;
        }

        var branches = new List<SymbolInfo>(branchNames.Length);
        foreach (var branchName in branchNames)
        {
            var branch = ResolveTypeSymbol(branchName, localSymbols, workspaceIndex, preferredUri);
            if (branch == null)
            {
                return null;
            }

            branches.Add(branch);
        }

        var common = new Dictionary<string, SymbolInfo>(StringComparer.Ordinal);
        foreach (var member in GetAllMembers(branches[0], localSymbols, workspaceIndex,
                     accessLevel: MemberAccessLevel.External, preferredUri: preferredUri))
        {
            common[member.Name] = member;
        }

        foreach (var branch in branches.Skip(1))
        {
            var available = GetAllMembers(branch, localSymbols, workspaceIndex,
                    accessLevel: MemberAccessLevel.External, preferredUri: preferredUri)
                .ToList();
            foreach (var key in common.Keys.ToList())
            {
                if (!available.Any(member => IsUnionMemberCompatible(common[key], member)))
                {
                    common.Remove(key);
                }
            }
        }

        return new SymbolInfo
        {
            Name = typeName,
            Kind = SymbolKind.Class,
            Location = new SourceLocation { Uri = BuiltInErrorSupport.SyntheticUri, Line = 0, Column = 0 },
            Members = common
        };
    }

    private static bool IsUnionMemberCompatible(SymbolInfo first, SymbolInfo second)
    {
        if (!string.Equals(first.Name, second.Name, StringComparison.Ordinal) ||
            first.Kind != second.Kind ||
            first.IsStatic != second.IsStatic)
        {
            return false;
        }

        if (first.Kind is SymbolKind.Method or SymbolKind.Function)
        {
            if (first.Parameters.Count != second.Parameters.Count)
            {
                return false;
            }

            for (var i = 0; i < first.Parameters.Count; i++)
            {
                if (!string.Equals(
                        NormalizeTypeName(first.Parameters[i].Type),
                        NormalizeTypeName(second.Parameters[i].Type),
                        StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        if (first.Kind is SymbolKind.Field or SymbolKind.Property or SymbolKind.Constant &&
            !string.Equals(
                NormalizeTypeName(first.Type),
                NormalizeTypeName(second.Type),
                StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    /// <summary>判断符号是否为类/接口/枚举类型声明</summary>
    public static bool IsTypeDeclaration(SymbolInfo symbol) =>
        symbol.Kind is SymbolKind.Class or SymbolKind.Interface or SymbolKind.Enum;

    /// <summary>判断符号是否为类型声明（类/接口/枚举）</summary>
    public static bool IsTypeSymbol(SymbolInfo symbol) => IsTypeDeclaration(symbol);

    /// <summary>
    /// 收集类的全部成员（包含基类继承链、Mixin、接口成员；派生类成员覆盖基类同名成员）。
    /// </summary>
    public static List<SymbolInfo> GetAllMembers(
        SymbolInfo typeSymbol,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex = null,
        bool staticOnly = false,
        MemberAccessLevel? accessLevel = null,
        string? preferredUri = null)
    {
        var result = new List<SymbolInfo>();
        var seenMembers = new HashSet<string>(StringComparer.Ordinal);
        var visitedTypes = new HashSet<string>(StringComparer.Ordinal);

        TypeResolverMemberResolution.CollectMembersRecursive(
            typeSymbol,
            isDirectType: true,
            localSymbols,
            workspaceIndex,
            preferredUri,
            staticOnly,
            accessLevel,
            seenMembers,
            visitedTypes,
            result);

        return result;
    }

    /// <summary>在类及其继承链/Mixin/接口中按名称查找成员。</summary>
    public static (SymbolInfo Member, SymbolInfo DeclaringClass)? FindMember(
        SymbolInfo typeSymbol,
        string memberName,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex = null,
        string? preferredUri = null) =>
        TypeResolverMemberAccess.FindMember(typeSymbol, memberName, localSymbols, workspaceIndex, preferredUri);

    /// <summary>计算在 <paramref name="enclosingClass"/> 内访问 <paramref name="targetClass"/> 成员的权限级别。</summary>
    public static MemberAccessLevel GetAccessLevel(
        SymbolInfo? enclosingClass,
        SymbolInfo targetClass,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex = null,
        string? preferredUri = null) =>
        TypeResolverMemberAccess.GetAccessLevel(enclosingClass, targetClass, localSymbols, workspaceIndex, preferredUri);

    /// <summary>判断某访问修饰符是否在允许级别内可见</summary>
    public static bool IsMemberAccessible(AccessModifier modifier, MemberAccessLevel accessLevel, bool isInherited) =>
        TypeResolverMemberAccess.IsMemberAccessible(modifier, accessLevel, isInherited);

    /// <summary>判断 <paramref name="derived"/> 是否直接或间接继承/实现/混入 <paramref name="baseName"/>。</summary>
    public static bool IsDerivedFrom(
        SymbolInfo derived,
        string baseName,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex = null,
        string? preferredUri = null) =>
        TypeResolverMemberAccess.IsDerivedFrom(derived, baseName, localSymbols, workspaceIndex, preferredUri);

    /// <summary>判断源类型是否可赋值给目标类型（用于语义诊断的类型不匹配检测）。</summary>
    public static bool IsAssignableTo(
        string? sourceType,
        string? targetType,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex = null,
        string? preferredUri = null,
        HashSet<string>? genericParameters = null) =>
        TypeResolverMemberAccess.IsAssignableTo(
            sourceType, targetType, localSymbols, workspaceIndex, preferredUri, genericParameters);

    /// <summary>基于作用域链与 AST 推断表达式类型。</summary>
    public static string? InferExpressionType(
        LangExpression? expr,
        SymbolScope? scope,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex = null,
        string? preferredUri = null) =>
        TypeResolverMemberAccess.InferExpressionType(expr, scope, localSymbols, workspaceIndex, preferredUri);
}

