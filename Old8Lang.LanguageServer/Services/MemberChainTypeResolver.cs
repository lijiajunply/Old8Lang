using Old8Lang.Semantic;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>成员链分析的类型解析辅助：把符号类型、语义证据与序列类型解析为目标类型符号。</summary>
internal sealed class MemberChainTypeResolver(
    Dictionary<string, SymbolInfo> symbolTable,
    WorkspaceIndex? workspaceIndex,
    string? documentUri,
    StaticSemanticResult? semanticResult)
{
    internal SymbolInfo? GetSymbolType(SymbolInfo symbol)
    {
        if (TypeResolver.IsTypeDeclaration(symbol))
        {
            return symbol;
        }

        // 无类型 catch 绑定的是原始动态载荷，不能按 Exception 承诺错误成员；先 Exception.Wrap 再访问。
        if (symbol.Kind == SymbolKind.Variable &&
            !symbol.HasExplicitTypeAnnotation &&
            string.Equals(TypeResolver.NormalizeTypeName(symbol.Type),
                BuiltInErrorSupport.ExceptionTypeName, StringComparison.Ordinal))
        {
            return null;
        }

        if (!string.IsNullOrEmpty(symbol.Type) && !TypeResolver.IsDynamicType(symbol.Type))
        {
            var resolved = ResolveTypeSymbolOrSequence(symbol.Type);
            if (resolved != null)
            {
                return resolved;
            }
        }

        var evidenceType = TryResolveSemanticEvidenceType(symbol);
        if (evidenceType != null)
        {
            return evidenceType;
        }

        if (!string.IsNullOrEmpty(symbol.Type) && TypeResolver.IsDynamicType(symbol.Type))
        {
            var resolved = ResolveTypeSymbolOrSequence(symbol.Type);
            if (resolved != null)
            {
                return resolved;
            }
        }

        // 已声明的值（动态类型变量、未注解参数、无法解析返回类型的普通赋值等）
        // 至少拥有所有 LangValueType 共有的实例方法；这些方法由运行时注册表提供，
        // 不退回全局函数、关键字或片段。显式类型注解无法解析时仍保持空集合。
        if (symbol.Kind is SymbolKind.Variable or SymbolKind.Parameter or SymbolKind.Field or SymbolKind.Property &&
            (TypeResolver.IsDynamicType(symbol.Type) || !symbol.HasExplicitTypeAnnotation))
        {
            return BuiltInTypeMemberCompletionProvider.BuildAnyValueSymbol();
        }

        return null;
    }

    /// <summary>
    /// 未注解的 Lambda 参数或流推断变量复用第三阶段只读语义证据中的高置信类型。
    /// </summary>
    private SymbolInfo? TryResolveSemanticEvidenceType(SymbolInfo symbol)
    {
        if (semanticResult is null || semanticResult.Evidence.Count == 0)
        {
            return null;
        }

        if (symbol.Kind is not (SymbolKind.Parameter or SymbolKind.Variable))
        {
            return null;
        }

        var line = symbol.Location.Line + 1;
        var column = symbol.Location.Column;
        foreach (var evidence in semanticResult.Evidence)
        {
            if (!evidence.IsKnown ||
                evidence.Line != line ||
                evidence.Column != column ||
                !string.Equals(evidence.Name, symbol.Name, StringComparison.Ordinal) ||
                evidence.Kind is not ("lambda-parameter" or "parameter" or "identifier"))
            {
                continue;
            }

            if (evidence.TypeName is "unknown" or "dynamic" or "any" or "object" or "obj" or "void" or "null")
            {
                continue;
            }

            return ResolveTypeSymbolOrSequence(evidence.TypeName);
        }

        return null;
    }

    /// <summary>解析类型名；若为编辑器支持的序列接收者类型则回退到共享签名目录生成的合成类型。</summary>
    internal SymbolInfo? ResolveTypeSymbolOrSequence(string? typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return null;
        }

        return TypeResolver.ResolveTypeSymbol(typeName, symbolTable, workspaceIndex, documentUri)
               ?? ResolveSequenceType(typeName);
    }

    internal SymbolInfo? ResolveSequenceType(string? typeName)
    {
        return SequenceEditorSupport.TryResolveTypeSymbol(typeName, out var symbol) ? symbol : null;
    }
}
