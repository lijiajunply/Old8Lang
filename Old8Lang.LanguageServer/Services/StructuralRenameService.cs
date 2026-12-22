using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LangParser;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 第三阶段新增符号位置的结构化重命名规划：复用既有 BindingResolver、SymbolFinder、
/// TypeResolver 与符号身份，仅补充 record 字段/with/对象初始化器/命名参数和具名元组标签位置。
/// </summary>
public static class StructuralRenameService
{
    public enum PlanStatus
    {
        NotApplicable,
        Planned,
        Rejected
    }

    public static PlanStatus TryPlan(
        DocumentParseResult document,
        int line,
        int column,
        string uri,
        string newName,
        WorkspaceIndex? workspaceIndex,
        out Dictionary<string, List<SourceLocation>> grouped,
        out string reason)
    {
        grouped = new Dictionary<string, List<SourceLocation>>(StringComparer.Ordinal);
        reason = string.Empty;

        if (document.Ast == null || document.Tokens == null || document.SymbolTable == null)
        {
            return PlanStatus.NotApplicable;
        }

        var tokenMatch = document.TokenIndex.FindTokenAtPosition(line, column);
        if (tokenMatch is not { } match || match.Token.Type != LangTokenType.Identifier)
        {
            return PlanStatus.NotApplicable;
        }

        var (token, tokenIndex) = match;

        // 1. 具名元组字段标签或成员访问
        if (TryDetectNamedTupleTarget(document, line, column, token, tokenIndex, out var tupleShape, out var tupleField))
        {
            if (string.Equals(tupleField, newName, StringComparison.Ordinal))
            {
                reason = "新名称与原字段名相同";
                return PlanStatus.Rejected;
            }

            if (PlanNamedTupleRename(document, uri, workspaceIndex, tupleShape, tupleField, newName, grouped, out reason))
            {
                return PlanStatus.Planned;
            }

            return PlanStatus.Rejected;
        }

        // 2. record 字段（声明或成员引用）
        if (TryDetectRecordField(document, line, column, workspaceIndex, out var recordClass, out var fieldName))
        {
            if (string.Equals(fieldName, newName, StringComparison.Ordinal))
            {
                reason = "新名称与原字段名相同";
                return PlanStatus.Rejected;
            }

            if (PlanRecordFieldRename(document, uri, workspaceIndex, recordClass, fieldName, newName, grouped, out reason))
            {
                return PlanStatus.Planned;
            }

            return PlanStatus.Rejected;
        }

        return PlanStatus.NotApplicable;
    }

    private static bool TryDetectNamedTupleTarget(
        DocumentParseResult document,
        int line,
        int column,
        LangToken token,
        int tokenIndex,
        out string shape,
        out string fieldName)
    {
        shape = string.Empty;
        fieldName = string.Empty;

        // 成员访问 obj.field：由既有 MemberChainAnalyzer 判定合成元组类型
        if (tokenIndex > 0 && document.Tokens![tokenIndex - 1].Type is LangTokenType.Dot or LangTokenType.QuestionDot)
        {
            var chain = new MemberChainAnalyzer(document, new Position(line, column));
            var result = chain.AnalyzeChainAtDotIndex(tokenIndex - 1);
            if (result?.TargetType is { IsSynthetic: true } synthetic &&
                synthetic.Name.StartsWith("tuple(", StringComparison.OrdinalIgnoreCase) &&
                synthetic.Members.ContainsKey(token.Value))
            {
                shape = StructuralRenameLocationHelpers.CanonicalTupleShape(synthetic.Name);
                fieldName = token.Value;
                return true;
            }
        }

        // 元组字面量标签位置
        foreach (var node in StructuralRenameLocationHelpers.WalkAst(document.Ast!))
        {
            if (node is not TupleLiteralExpression tupleLiteral ||
                tupleLiteral.FieldNames == null ||
                tupleLiteral.FieldNamePositions.Count == 0)
            {
                continue;
            }

            for (var i = 0; i < tupleLiteral.FieldNames.Count && i < tupleLiteral.FieldNamePositions.Count; i++)
            {
                var name = tupleLiteral.FieldNames[i];
                if (name == null)
                {
                    continue;
                }

                var pos = tupleLiteral.FieldNamePositions[i];
                var posLine = Math.Max(0, pos.Line - 1);
                if (posLine == line && column >= pos.Column && column <= pos.Column + name.Length)
                {
                    var inferred = TypeResolver.InferExpressionType(
                        tupleLiteral,
                        document.RootScope?.FindInnermostScope(posLine, pos.Column),
                        document.SymbolTable,
                        workspaceIndex: null,
                        document.Uri);
                    if (inferred != null && inferred.StartsWith("tuple(", StringComparison.OrdinalIgnoreCase))
                    {
                        shape = StructuralRenameLocationHelpers.CanonicalTupleShape(inferred);
                        fieldName = name;
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static bool PlanNamedTupleRename(
        DocumentParseResult currentDocument,
        string currentUri,
        WorkspaceIndex? workspaceIndex,
        string targetShape,
        string oldName,
        string newName,
        Dictionary<string, List<SourceLocation>> grouped,
        out string reason)
    {
        reason = string.Empty;

        // 元组是结构类型：按字段形状比较，避免误改不同形状的同名字段
        var currentFieldIndex = StructuralRenameLocationHelpers.FindNamedTupleFieldIndex(targetShape, oldName);
        if (currentFieldIndex < 0)
        {
            reason = "无法定位具名元组字段";
            return false;
        }

        if (StructuralRenameLocationHelpers.FindNamedTupleFieldIndex(targetShape, newName) >= 0)
        {
            reason = $"具名元组中已存在字段 '{newName}'";
            return false;
        }

        var documents = StructuralRenameLocationHelpers.GetRelevantDocuments(currentDocument, currentUri, workspaceIndex);
        foreach (var (fileUri, doc) in documents)
        {
            if (doc.Ast == null || doc.SymbolTable == null)
            {
                continue;
            }

            foreach (var node in StructuralRenameLocationHelpers.WalkAst(doc.Ast))
            {
                var scope = doc.RootScope?.FindInnermostScope(
                    Math.Max(0, StructuralRenameLocationHelpers.GetNodeLine(node) - 1),
                    Math.Max(0, StructuralRenameLocationHelpers.GetNodeColumn(node)));

                if (node is TupleLiteralExpression tupleLiteral &&
                    tupleLiteral.FieldNames is { } names &&
                    names.Any(n => n != null))
                {
                    var inferred = TypeResolver.InferExpressionType(
                        tupleLiteral, scope, doc.SymbolTable, workspaceIndex, fileUri);
                    if (inferred == null ||
                        !string.Equals(StructuralRenameLocationHelpers.CanonicalTupleShape(inferred), targetShape, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    for (var i = 0; i < names.Count; i++)
                    {
                        if (!string.Equals(names[i], oldName, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (i >= tupleLiteral.FieldNamePositions.Count)
                        {
                            reason = "具名元组字段缺少源码位置";
                            return false;
                        }

                        StructuralRenameLocationHelpers.AddPosition(grouped, fileUri, tupleLiteral.FieldNamePositions[i], oldName);
                    }
                }
                else if (node is Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot, Right: LangId member } dot)
                {
                    if (!string.Equals(member.IdName, oldName, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var receiverType = TypeResolver.InferExpressionType(
                        dot.Left, scope, doc.SymbolTable, workspaceIndex, fileUri);
                    if (string.IsNullOrEmpty(receiverType))
                    {
                        reason = $"无法确定 {fileUri}:{member.Position.Line} 处成员访问的接收者类型";
                        return false;
                    }

                    if (!string.Equals(StructuralRenameLocationHelpers.CanonicalTupleShape(receiverType), targetShape, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    StructuralRenameLocationHelpers.AddPosition(grouped, fileUri, member.Position, oldName);
                }
            }
        }

        return StructuralRenameLocationHelpers.FinalizeGrouped(grouped, currentDocument, currentUri, workspaceIndex, newName, out reason);
    }

    private static bool TryDetectRecordField(
        DocumentParseResult document,
        int line,
        int column,
        WorkspaceIndex? workspaceIndex,
        out SymbolInfo recordClass,
        out string fieldName)
    {
        recordClass = null!;
        fieldName = string.Empty;

        // 声明处：record 的字段列表
        foreach (var cls in StructuralRenameLocationHelpers.WalkAst(document.Ast!).OfType<ClassSyntax>().Where(c => c.IsRecord))
        {
            foreach (var field in cls.RecordFields)
            {
                var posLine = Math.Max(0, field.Position.Line - 1);
                if (posLine == line &&
                    column >= field.Position.Column &&
                    column <= field.Position.Column + field.Name.Length &&
                    document.SymbolTable!.TryGetValue(cls.ClassName, out var declaredClass) &&
                    declaredClass is { Kind: SymbolKind.Class })
                {
                    recordClass = declaredClass;
                    fieldName = field.Name;
                    return true;
                }
            }
        }

        // 成员/构造引用处：解析到的符号归属于 record 类
        var symbol = SymbolFinder.FindSymbolAtPosition(document, line, column, workspaceIndex);
        if (symbol == null)
        {
            return false;
        }

        var candidateClass = symbol.Parent;
        if (symbol.Kind == SymbolKind.Parameter &&
            symbol.Parent is { Kind: SymbolKind.Method, Name: "init" })
        {
            candidateClass = symbol.Parent.Parent;
        }

        if (candidateClass == null ||
            !document.SymbolTable!.TryGetValue(candidateClass.Name, out var classSym) ||
            classSym is not { Kind: SymbolKind.Class, IsRecord: true } ||
            !classSym.Members.TryGetValue(symbol.Name, out var member) ||
            !member.IsRecordField)
        {
            return false;
        }

        recordClass = classSym;
        fieldName = symbol.Name;
        return true;
    }

    private static bool PlanRecordFieldRename(
        DocumentParseResult currentDocument,
        string currentUri,
        WorkspaceIndex? workspaceIndex,
        SymbolInfo recordClass,
        string oldName,
        string newName,
        Dictionary<string, List<SourceLocation>> grouped,
        out string reason)
    {
        reason = string.Empty;
        var classKey = StructuralRenameLocationHelpers.ClassIdentity(recordClass);

        if (recordClass.Members.TryGetValue(newName, out var existingMember) &&
            !string.Equals(existingMember.Name, oldName, StringComparison.Ordinal))
        {
            reason = $"record '{recordClass.Name}' 已存在成员 '{newName}'";
            return false;
        }

        var documents = StructuralRenameLocationHelpers.GetRelevantDocuments(currentDocument, currentUri, workspaceIndex);
        foreach (var (fileUri, doc) in documents)
        {
            if (doc.Ast == null || doc.SymbolTable == null)
            {
                continue;
            }

            foreach (var node in StructuralRenameLocationHelpers.WalkAst(doc.Ast))
            {
                var scopeLine = Math.Max(0, StructuralRenameLocationHelpers.GetNodeLine(node) - 1);
                var scopeColumn = Math.Max(0, StructuralRenameLocationHelpers.GetNodeColumn(node));
                var scope = doc.RootScope?.FindInnermostScope(scopeLine, scopeColumn);

                switch (node)
                {
                    case ClassSyntax cls when cls.IsRecord &&
                                              (string.Equals(cls.ClassName, recordClass.Name, StringComparison.Ordinal) ||
                                               StructuralRenameLocationHelpers.ResolveClassKey(cls.ClassName, doc, workspaceIndex, fileUri) == classKey):
                    {
                        foreach (var field in cls.RecordFields)
                        {
                            if (string.Equals(field.Name, oldName, StringComparison.Ordinal))
                            {
                                StructuralRenameLocationHelpers.AddPosition(grouped, fileUri, field.Position, oldName);
                            }
                        }

                        break;
                    }

                    case WithExpression withExpr:
                    {
                        var targetType = TypeResolver.InferExpressionType(
                            withExpr.Target, scope, doc.SymbolTable, workspaceIndex, fileUri);
                        var receiverClass = StructuralRenameLocationHelpers.ResolveClassKey(targetType, doc, workspaceIndex, fileUri);
                        if (receiverClass == null && withExpr.Updates.Any(u => u.Name == oldName))
                        {
                            reason = $"无法确定 {fileUri} 中 with 表达式的目标类型";
                            return false;
                        }

                        if (receiverClass != null && receiverClass != classKey)
                        {
                            break;
                        }

                        foreach (var update in withExpr.Updates)
                        {
                            if (string.Equals(update.Name, oldName, StringComparison.Ordinal))
                            {
                                StructuralRenameLocationHelpers.AddPosition(grouped, fileUri, update.Position, oldName);
                            }
                        }

                        break;
                    }

                    case CallExpression call:
                    {
                        var callClass = StructuralRenameLocationHelpers.ResolveConstructedClassKey(call.Id.IdName, doc, workspaceIndex, fileUri);
                        StructuralRenameLocationHelpers.AddCallStructuralLocations(call.NamedArguments, call.Initializers, callClass, classKey, oldName, fileUri, grouped);
                        break;
                    }

                    case FunctionCallExpression funcCall:
                    {
                        var calleeName = funcCall.FunctionExpression switch
                        {
                            LangId id => id.IdName,
                            Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot, Right: LangId id } => id.IdName,
                            _ => null
                        };
                        var callClass = calleeName == null
                            ? null
                            : StructuralRenameLocationHelpers.ResolveConstructedClassKey(calleeName, doc, workspaceIndex, fileUri);
                        StructuralRenameLocationHelpers.AddCallStructuralLocations(funcCall.NamedArguments, funcCall.Initializers, callClass, classKey, oldName, fileUri, grouped);
                        break;
                    }

                    case GenericInstanceExpression genericCall:
                    {
                        var calleeName = genericCall.BaseExpression is LangId id ? id.IdName : null;
                        var callClass = calleeName == null
                            ? null
                            : StructuralRenameLocationHelpers.ResolveConstructedClassKey(calleeName, doc, workspaceIndex, fileUri);
                        StructuralRenameLocationHelpers.AddCallStructuralLocations(genericCall.NamedArgs, genericCall.Initializers, callClass, classKey, oldName, fileUri, grouped);
                        break;
                    }

                    case Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot, Right: LangId member } dot:
                    {
                        if (!string.Equals(member.IdName, oldName, StringComparison.Ordinal))
                        {
                            break;
                        }

                        var receiverType = TypeResolver.InferExpressionType(
                            dot.Left, scope, doc.SymbolTable, workspaceIndex, fileUri);
                        var receiverClass = StructuralRenameLocationHelpers.ResolveClassKey(receiverType, doc, workspaceIndex, fileUri);
                        if (receiverClass == null)
                        {
                            reason = $"无法确定 {fileUri}:{Math.Max(1, member.Position.Line)} 处成员访问的接收者类型";
                            return false;
                        }

                        if (receiverClass == classKey)
                        {
                            StructuralRenameLocationHelpers.AddPosition(grouped, fileUri, member.Position, oldName);
                        }

                        break;
                    }
                }
            }
        }

        // 复用 BindingResolver 补充声明与普通成员引用（含跨文件）
        if (currentDocument.SymbolTable!.TryGetValue(recordClass.Name, out var localClass) &&
            localClass.Members.TryGetValue(oldName, out var fieldSymbol))
        {
            var resolver = BindingResolver.ForDocument(currentDocument, workspaceIndex);
            var classFile = resolver.FindFileByUri(recordClass.Location.Uri) ?? resolver.FindFileByUri(currentUri);
            var targetBinding = new BindingResult
            {
                Symbol = fieldSymbol,
                DefinitionFile = classFile,
                Kind = BindingKind.Member
            };
            var relevantUris = documents.Select(d => d.Uri).ToHashSet(StringComparer.Ordinal);
            foreach (var location in resolver.FindReferences(targetBinding, includeDeclaration: true))
            {
                if (relevantUris.Contains(location.Uri))
                {
                    StructuralRenameLocationHelpers.AddLocation(grouped, location);
                }
            }
        }

        // 同项目内同名标识符但无法解析为其他符号时拒绝，避免漏改造成部分重命名
        var resolverCheck = BindingResolver.ForDocument(currentDocument, workspaceIndex);
        foreach (var (fileUri, _) in documents)
        {
            var indexed = resolverCheck.FindFileByUri(fileUri);
            if (indexed == null)
            {
                continue;
            }

            for (var i = 0; i < indexed.Tokens.Count; i++)
            {
                var candidate = indexed.Tokens[i];
                if (candidate.Type != LangTokenType.Identifier ||
                    !string.Equals(candidate.Value, oldName, StringComparison.Ordinal))
                {
                    continue;
                }

                var candidateLine = Math.Max(0, candidate.Line - 1);
                var candidateLocation = $"{fileUri}|{candidateLine}:{candidate.Column}";
                if (grouped.Values.Any(list => list.Any(l => $"{l.Uri}|{l.Line}:{l.Column}" == candidateLocation)))
                {
                    continue;
                }

                if (StructuralRenameLocationHelpers.IsNamedArgumentKey(indexed.Tokens, i) || StructuralRenameLocationHelpers.IsWithUpdateKey(indexed.Tokens, i))
                {
                    continue;
                }

                var binding = resolverCheck.ResolveToken(indexed, i);
                if (binding == null)
                {
                    reason = $"无法解析 {fileUri}:{candidate.Line}:{candidate.Column} 处对 '{oldName}' 的绑定";
                    return false;
                }
            }
        }

        return StructuralRenameLocationHelpers.FinalizeGrouped(grouped, currentDocument, currentUri, workspaceIndex, newName, out reason);
    }
}

