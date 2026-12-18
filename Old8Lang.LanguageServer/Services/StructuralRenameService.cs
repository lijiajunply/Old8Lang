using System.Collections;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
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
                shape = CanonicalTupleShape(synthetic.Name);
                fieldName = token.Value;
                return true;
            }
        }

        // 元组字面量标签位置
        foreach (var node in WalkAst(document.Ast!))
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
                        shape = CanonicalTupleShape(inferred);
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
        var currentFieldIndex = FindNamedTupleFieldIndex(targetShape, oldName);
        if (currentFieldIndex < 0)
        {
            reason = "无法定位具名元组字段";
            return false;
        }

        if (FindNamedTupleFieldIndex(targetShape, newName) >= 0)
        {
            reason = $"具名元组中已存在字段 '{newName}'";
            return false;
        }

        var documents = GetRelevantDocuments(currentDocument, currentUri, workspaceIndex);
        foreach (var (fileUri, doc) in documents)
        {
            if (doc.Ast == null || doc.SymbolTable == null)
            {
                continue;
            }

            foreach (var node in WalkAst(doc.Ast))
            {
                var scope = doc.RootScope?.FindInnermostScope(
                    Math.Max(0, GetNodeLine(node) - 1),
                    Math.Max(0, GetNodeColumn(node)));

                if (node is TupleLiteralExpression tupleLiteral &&
                    tupleLiteral.FieldNames is { } names &&
                    names.Any(n => n != null))
                {
                    var inferred = TypeResolver.InferExpressionType(
                        tupleLiteral, scope, doc.SymbolTable, workspaceIndex, fileUri);
                    if (inferred == null ||
                        !string.Equals(CanonicalTupleShape(inferred), targetShape, StringComparison.Ordinal))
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

                        AddPosition(grouped, fileUri, tupleLiteral.FieldNamePositions[i], oldName);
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

                    if (!string.Equals(CanonicalTupleShape(receiverType), targetShape, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    AddPosition(grouped, fileUri, member.Position, oldName);
                }
            }
        }

        return FinalizeGrouped(grouped, currentDocument, currentUri, workspaceIndex, newName, out reason);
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
        foreach (var cls in WalkAst(document.Ast!).OfType<ClassSyntax>().Where(c => c.IsRecord))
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
        var classKey = ClassIdentity(recordClass);

        if (recordClass.Members.TryGetValue(newName, out var existingMember) &&
            !string.Equals(existingMember.Name, oldName, StringComparison.Ordinal))
        {
            reason = $"record '{recordClass.Name}' 已存在成员 '{newName}'";
            return false;
        }

        var documents = GetRelevantDocuments(currentDocument, currentUri, workspaceIndex);
        foreach (var (fileUri, doc) in documents)
        {
            if (doc.Ast == null || doc.SymbolTable == null)
            {
                continue;
            }

            foreach (var node in WalkAst(doc.Ast))
            {
                var scopeLine = Math.Max(0, GetNodeLine(node) - 1);
                var scopeColumn = Math.Max(0, GetNodeColumn(node));
                var scope = doc.RootScope?.FindInnermostScope(scopeLine, scopeColumn);

                switch (node)
                {
                    case ClassSyntax cls when cls.IsRecord &&
                                              (string.Equals(cls.ClassName, recordClass.Name, StringComparison.Ordinal) ||
                                               ResolveClassKey(cls.ClassName, doc, workspaceIndex, fileUri) == classKey):
                    {
                        foreach (var field in cls.RecordFields)
                        {
                            if (string.Equals(field.Name, oldName, StringComparison.Ordinal))
                            {
                                AddPosition(grouped, fileUri, field.Position, oldName);
                            }
                        }

                        break;
                    }

                    case WithExpression withExpr:
                    {
                        var targetType = TypeResolver.InferExpressionType(
                            withExpr.Target, scope, doc.SymbolTable, workspaceIndex, fileUri);
                        var receiverClass = ResolveClassKey(targetType, doc, workspaceIndex, fileUri);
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
                                AddPosition(grouped, fileUri, update.Position, oldName);
                            }
                        }

                        break;
                    }

                    case CallExpression call:
                    {
                        var callClass = ResolveConstructedClassKey(call.Id.IdName, doc, workspaceIndex, fileUri);
                        AddCallStructuralLocations(call.NamedArguments, call.Initializers, callClass, classKey, oldName, fileUri, grouped);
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
                            : ResolveConstructedClassKey(calleeName, doc, workspaceIndex, fileUri);
                        AddCallStructuralLocations(funcCall.NamedArguments, funcCall.Initializers, callClass, classKey, oldName, fileUri, grouped);
                        break;
                    }

                    case GenericInstanceExpression genericCall:
                    {
                        var calleeName = genericCall.BaseExpression is LangId id ? id.IdName : null;
                        var callClass = calleeName == null
                            ? null
                            : ResolveConstructedClassKey(calleeName, doc, workspaceIndex, fileUri);
                        AddCallStructuralLocations(genericCall.NamedArgs, genericCall.Initializers, callClass, classKey, oldName, fileUri, grouped);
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
                        var receiverClass = ResolveClassKey(receiverType, doc, workspaceIndex, fileUri);
                        if (receiverClass == null)
                        {
                            reason = $"无法确定 {fileUri}:{Math.Max(1, member.Position.Line)} 处成员访问的接收者类型";
                            return false;
                        }

                        if (receiverClass == classKey)
                        {
                            AddPosition(grouped, fileUri, member.Position, oldName);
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
                    AddLocation(grouped, location);
                }
            }
        }

        // 同项目内同名标识符但无法解析为其他符号时拒绝，避免漏改造成部分重命名
        var resolverCheck = BindingResolver.ForDocument(currentDocument, workspaceIndex);
        foreach (var (fileUri, doc) in documents)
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

                if (IsNamedArgumentKey(indexed.Tokens, i) || IsWithUpdateKey(indexed.Tokens, i))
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

        return FinalizeGrouped(grouped, currentDocument, currentUri, workspaceIndex, newName, out reason);
    }

    private static void AddCallStructuralLocations(
        IReadOnlyList<NamedArgument>? namedArgs,
        IReadOnlyList<ObjectInitializerMember>? initializers,
        string? callClassKey,
        string targetClassKey,
        string oldName,
        string fileUri,
        Dictionary<string, List<SourceLocation>> grouped)
    {
        if (string.IsNullOrEmpty(callClassKey) ||
            !string.Equals(callClassKey, targetClassKey, StringComparison.Ordinal))
        {
            return;
        }

        if (namedArgs != null)
        {
            foreach (var named in namedArgs)
            {
                if (string.Equals(named.Name, oldName, StringComparison.Ordinal))
                {
                    AddPosition(grouped, fileUri, named.Position, oldName);
                }
            }
        }

        if (initializers != null)
        {
            foreach (var init in initializers)
            {
                if (string.Equals(init.Name, oldName, StringComparison.Ordinal))
                {
                    AddPosition(grouped, fileUri, init.Position, oldName);
                }
            }
        }
    }

    private static bool FinalizeGrouped(
        Dictionary<string, List<SourceLocation>> grouped,
        DocumentParseResult currentDocument,
        string currentUri,
        WorkspaceIndex? workspaceIndex,
        string newName,
        out string reason)
    {
        reason = string.Empty;
        if (grouped.Count == 0 || grouped.Values.All(list => list.Count == 0))
        {
            reason = "没有找到可安全重命名的位置";
            return false;
        }

        // 只读文件或版本已变化时拒绝
        foreach (var (fileUri, locations) in grouped)
        {
            if (locations.Count == 0)
            {
                continue;
            }

            if (TryGetFilePath(fileUri) is { } path)
            {
                try
                {
                    if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
                    {
                        reason = $"文件只读，无法应用重命名：{path}";
                        return false;
                    }
                }
                catch
                {
                    // 忽略路径/属性访问失败，后续编辑协调器会再次校验
                }
            }

            // 编辑协调器会在应用时再次校验文件版本；只读文件已在上方拒绝。
        }

        // 临时快照语法回检：应用编辑后不能引入解析错误
        foreach (var (fileUri, locations) in grouped)
        {
            var text = GetDocumentText(fileUri, currentDocument, workspaceIndex);
            if (text == null)
            {
                continue;
            }

            var edited = ApplyReplacements(text, locations, newName);
            if (edited == null)
            {
                reason = "重命名编辑范围无效";
                return false;
            }

            var parsed = Old8Lang.Semantic.StaticSemanticFrontend.Parse(edited, fileUri, TryGetFilePath(fileUri));
            if (parsed.Error != null)
            {
                reason = $"重命名后会引入语法错误：{parsed.Error.Code} {parsed.Error.Message}";
                return false;
            }
        }

        foreach (var key in grouped.Keys.ToList())
        {
            grouped[key] = grouped[key]
                .GroupBy(l => $"{l.Line}:{l.Column}")
                .Select(g => g.First())
                .OrderBy(l => l.Line)
                .ThenBy(l => l.Column)
                .ToList();
            if (grouped[key].Count == 0)
            {
                grouped.Remove(key);
            }
        }

        if (grouped.Count == 0)
        {
            reason = "没有找到可安全重命名的位置";
            return false;
        }

        return true;
    }

    private static string? GetDocumentText(string fileUri, DocumentParseResult currentDocument, WorkspaceIndex? workspaceIndex)
    {
        if (string.Equals(fileUri, currentDocument.Uri, StringComparison.Ordinal))
        {
            return currentDocument.Text;
        }

        if (workspaceIndex == null)
        {
            return null;
        }

        return workspaceIndex.GetFiles().FirstOrDefault(f => f.Uri == fileUri)?.Text;
    }

    private static string? ApplyReplacements(string text, List<SourceLocation> locations, string newName)
    {
        var lineStarts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') lineStarts.Add(i + 1);
        }

        var spans = new List<(int Start, int End)>();
        foreach (var location in locations)
        {
            if (location.Line < 0 || location.Line >= lineStarts.Count || location.Column < 0)
            {
                return null;
            }

            var start = lineStarts[location.Line] + location.Column;
            var end = start + Math.Max(0, location.EndColumn - location.Column);
            if (start < 0 || end > text.Length || start > end)
            {
                return null;
            }

            spans.Add((start, end));
        }

        spans.Sort((a, b) => b.Start.CompareTo(a.Start));
        var result = text;
        foreach (var (start, end) in spans)
        {
            result = result[..start] + newName + result[end..];
        }

        return result;
    }

    private static List<(string Uri, DocumentParseResult Document)> GetRelevantDocuments(
        DocumentParseResult currentDocument,
        string currentUri,
        WorkspaceIndex? workspaceIndex)
    {
        var result = new List<(string Uri, DocumentParseResult Document)>();
        if (workspaceIndex == null)
        {
            result.Add((currentUri, currentDocument));
            return result;
        }

        var files = workspaceIndex.GetFiles();
        var currentFile = files.FirstOrDefault(f => f.Uri == currentUri);
        var currentProject = currentFile == null ? null : ProjectContextResolver.Resolve(currentFile.FilePath, workspaceIndex.Roots);

        foreach (var file in files)
        {
            var relevant = file.Uri == currentUri;
            if (!relevant && currentFile != null)
            {
                var project = ProjectContextResolver.Resolve(file.FilePath, workspaceIndex.Roots);
                if (!string.IsNullOrEmpty(currentProject?.Key) &&
                    string.Equals(project.Key, currentProject.Key, StringComparison.OrdinalIgnoreCase))
                {
                    relevant = true;
                }
                else if (string.IsNullOrEmpty(currentProject?.Key) &&
                         !string.IsNullOrEmpty(currentFile.FilePath) &&
                         !string.IsNullOrEmpty(file.FilePath) &&
                         string.Equals(Path.GetDirectoryName(file.FilePath), Path.GetDirectoryName(currentFile.FilePath), StringComparison.OrdinalIgnoreCase))
                {
                    relevant = true;
                }
            }

            if (!relevant)
            {
                continue;
            }

            var document = file.Uri == currentUri
                ? currentDocument
                : new DocumentParseResult
                {
                    Uri = file.Uri,
                    Text = file.Text,
                    Version = file.Version,
                    DocumentVersion = file.DocumentVersion,
                    Tokens = file.Tokens,
                    Ast = file.Ast,
                    SymbolTable = file.Symbols,
                    RootScope = file.RootScope,
                    Diagnostics = []
                };
            result.Add((file.Uri, document));
        }

        if (!result.Any(r => r.Uri == currentUri))
        {
            result.Insert(0, (currentUri, currentDocument));
        }

        return result;
    }

    private static string? ResolveClassKey(
        string? typeName,
        DocumentParseResult document,
        WorkspaceIndex? workspaceIndex,
        string fileUri)
    {
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return null;
        }

        var symbol = TypeResolver.ResolveTypeSymbol(typeName, document.SymbolTable, workspaceIndex, fileUri);
        if (symbol == null || symbol.IsSynthetic || symbol.Kind != SymbolKind.Class)
        {
            return null;
        }

        return ClassIdentity(symbol);
    }

    private static string? ResolveConstructedClassKey(
        string calleeName,
        DocumentParseResult document,
        WorkspaceIndex? workspaceIndex,
        string fileUri)
    {
        var symbol = TypeResolver.ResolveTypeSymbol(calleeName, document.SymbolTable, workspaceIndex, fileUri);
        if (symbol is { Kind: SymbolKind.Class, IsSynthetic: false })
        {
            return ClassIdentity(symbol);
        }

        if (document.SymbolTable != null &&
            document.SymbolTable.TryGetValue(calleeName, out var direct) &&
            direct is { Kind: SymbolKind.Class })
        {
            return ClassIdentity(direct);
        }

        return null;
    }

    private static string ClassIdentity(SymbolInfo symbol) =>
        $"{symbol.Location.Uri}|{symbol.Location.Line}:{symbol.Location.Column}|{symbol.Name}";

    private static int FindNamedTupleFieldIndex(string canonicalShape, string fieldName)
    {
        // canonicalShape 形如 tuple(x:int,y:string)
        var inner = canonicalShape["tuple(".Length..^1];
        var parts = SplitTopLevel(inner);
        for (var i = 0; i < parts.Count; i++)
        {
            var colon = parts[i].IndexOf(':');
            if (colon > 0 && string.Equals(parts[i][..colon].Trim(), fieldName, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static List<string> SplitTopLevel(string inner)
    {
        var result = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < inner.Length; i++)
        {
            var c = inner[i];
            if (c is '(' or '<' or '[' or '{') depth++;
            else if (c is ')' or '>' or ']' or '}') depth--;
            else if (c == ',' && depth == 0)
            {
                result.Add(inner[start..i]);
                start = i + 1;
            }
        }

        result.Add(inner[start..]);
        return result;
    }

    private static string CanonicalTupleShape(string raw)
    {
        var text = raw.Trim();
        while (text.EndsWith('?'))
        {
            text = text[..^1].Trim();
        }

        if (text.StartsWith("static ", StringComparison.Ordinal))
        {
            text = text["static ".Length..].Trim();
        }

        if (!text.StartsWith("tuple(", StringComparison.OrdinalIgnoreCase) || !text.EndsWith(')'))
        {
            return text.Replace(" ", string.Empty);
        }

        var inner = text["tuple(".Length..^1];
        var parts = SplitTopLevel(inner)
            .Select(p =>
            {
                var colon = p.IndexOf(':');
                if (colon > 0)
                {
                    return p[..colon].Trim() + ":" + p[(colon + 1)..].Trim();
                }

                return p.Trim();
            });
        return "tuple(" + string.Join(",", parts) + ")";
    }

    private static bool IsNamedArgumentKey(List<LangToken> tokens, int index)
    {
        if (index + 1 >= tokens.Count || tokens[index + 1].Type != LangTokenType.Colon || index == 0)
        {
            return false;
        }

        return tokens[index - 1].Type is LangTokenType.LeftParen or LangTokenType.LeftBrace or LangTokenType.Comma;
    }

    private static bool IsWithUpdateKey(List<LangToken> tokens, int index)
    {
        if (index + 1 >= tokens.Count || tokens[index + 1].Type != LangTokenType.Assignment)
        {
            return false;
        }

        for (var i = index - 1; i >= 0 && i >= index - 8; i--)
        {
            if (tokens[i].Type == LangTokenType.With)
            {
                return true;
            }

            if (tokens[i].Type is LangTokenType.Dot or LangTokenType.Identifier or LangTokenType.RightParen)
            {
                continue;
            }
        }

        return false;
    }

    private static void AddPosition(
        Dictionary<string, List<SourceLocation>> grouped,
        string uri,
        SourcePosition position,
        string name)
    {
        if (position.Line <= 0)
        {
            return;
        }

        var line = position.Line - 1;
        var column = Math.Max(0, position.Column);
        AddLocation(grouped, new SourceLocation
        {
            Uri = uri,
            Line = line,
            Column = column,
            EndLine = line,
            EndColumn = column + name.Length
        });
    }

    private static void AddLocation(
        Dictionary<string, List<SourceLocation>> grouped,
        SourceLocation location)
    {
        if (!grouped.TryGetValue(location.Uri, out var list))
        {
            list = [];
            grouped[location.Uri] = list;
        }

        if (!list.Any(existing => existing.Line == location.Line && existing.Column == location.Column))
        {
            list.Add(location);
        }
    }

    private static int GetNodeLine(object node)
    {
        var position = GetPosition(node);
        return position.Line;
    }

    private static int GetNodeColumn(object node)
    {
        var position = GetPosition(node);
        return position.Column;
    }

    private static SourcePosition GetPosition(object node)
    {
        if (node is LangExpression expr)
        {
            return expr.Position;
        }

        if (node is OldStatement statement)
        {
            return statement.Position;
        }

        if (node is ClassSyntax cls)
        {
            return cls.Position;
        }

        return default;
    }

    private static string? TryGetFilePath(string uri)
    {
        if (!uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            return new Uri(uri).LocalPath;
        }
        catch
        {
            return null;
        }
    }

    private static IEnumerable<object> WalkAst(object root)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<object>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (!visited.Add(current))
            {
                continue;
            }

            if (!IsAstContainer(current))
            {
                continue;
            }

            yield return current;

            foreach (var child in EnumerateChildren(current))
            {
                if (child != null && IsAstContainer(child))
                {
                    stack.Push(child);
                }
            }
        }
    }

    private static bool IsAstContainer(object value)
    {
        var type = value.GetType();
        if (type.IsValueType || type == typeof(string) || type.IsEnum)
        {
            return false;
        }

        var ns = type.Namespace ?? string.Empty;
        return ns.StartsWith("Old8Lang.AST", StringComparison.Ordinal) ||
               ns.StartsWith("Old8Lang.Syntax", StringComparison.Ordinal);
    }

    private static IEnumerable<object?> EnumerateChildren(object node)
    {
        var type = node.GetType();
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        foreach (var field in type.GetFields(flags))
        {
            if (field.FieldType.IsPrimitive || field.FieldType.IsEnum || field.FieldType == typeof(string))
            {
                continue;
            }

            object? value;
            try
            {
                value = field.GetValue(node);
            }
            catch
            {
                continue;
            }

            foreach (var child in ExpandValue(value))
            {
                yield return child;
            }
        }

        foreach (var property in type.GetProperties(flags))
        {
            if (!property.CanRead || property.GetIndexParameters().Length > 0)
            {
                continue;
            }

            var propertyType = property.PropertyType;
            if (propertyType.IsPrimitive || propertyType.IsEnum || propertyType == typeof(string) ||
                propertyType == typeof(SourcePosition) || propertyType == typeof(SourceLocation))
            {
                continue;
            }

            object? value;
            try
            {
                value = property.GetValue(node);
            }
            catch
            {
                continue;
            }

            foreach (var child in ExpandValue(value))
            {
                yield return child;
            }
        }
    }

    private static IEnumerable<object?> ExpandValue(object? value)
    {
        if (value == null)
        {
            yield break;
        }

        if (value is string || value is SourcePosition || value is SourceLocation)
        {
            yield break;
        }

        if (value is IEnumerable enumerable)
        {
            foreach (var item in enumerable)
            {
                if (item != null && IsAstContainer(item))
                {
                    yield return item;
                }
            }

            yield break;
        }

        if (IsAstContainer(value))
        {
            yield return value;
        }
    }
}
