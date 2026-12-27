using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Syntax;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

public partial class SemanticAnalyzer
{
    private bool IsStaticTypeReference(LangId id, SymbolScope scope)
    {
        var line = Math.Max(0, id.Position.Line - 1);
        var col = Math.Max(0, id.Position.Column);
        var sym = scope.Resolve(id.IdName, line, col);
        if (sym != null)
        {
            return TypeResolver.IsTypeSymbol(sym);
        }

        if (_importedSymbols.TryGetValue(id.IdName, out var imported))
        {
            return TypeResolver.IsTypeSymbol(imported);
        }

        if (_bindingResolver != null && _currentIndexedFile != null)
        {
            var binding = _bindingResolver.ResolveAt(
                _currentIndexedFile,
                Math.Max(0, id.Position.Line - 1),
                Math.Max(0, id.Position.Column));
            if (binding != null)
            {
                return TypeResolver.IsTypeSymbol(binding.Symbol);
            }
        }

        return false;
    }

    private static SymbolScope? FindChildScopeForOwner(SymbolScope parent, ScopeKind kind, SymbolInfo? owner)
    {
        if (owner == null)
        {
            return null;
        }

        return parent.Children.FirstOrDefault(c => c.Kind == kind && ReferenceEquals(c.OwnerSymbol, owner));
    }

    private static SymbolScope FindChildScopeAt(SymbolScope parent, SourcePosition pos, ScopeKind? preferredKind = null)
    {
        if (pos.Line <= 0)
        {
            return parent;
        }

        var line = pos.Line - 1;
        var col = Math.Max(0, pos.Column);

        if (preferredKind.HasValue)
        {
            var exact = parent.Children.FirstOrDefault(c =>
                c.Kind == preferredKind.Value && c.ContainsPosition(line, col));
            if (exact != null)
            {
                return exact;
            }
        }

        var matched = parent.Children.FirstOrDefault(c => c.ContainsPosition(line, col));
        return matched ?? parent;
    }

    private static HashSet<string> ExtendGenerics(HashSet<string> current, IEnumerable<string>? additional)
    {
        if (additional == null)
        {
            return current;
        }

        var list = additional as IList<string> ?? [.. additional];
        if (list.Count == 0)
        {
            return current;
        }

        var next = new HashSet<string>(current, StringComparer.Ordinal);
        foreach (var g in list)
        {
            next.Add(g);
        }

        return next;
    }

    private static bool IsSyntheticNullInitializer(SourcePosition idPosition, LangExpression valueExpr)
    {
        return valueExpr is ScalarLiteralExpression { Kind: LiteralKind.Null } &&
               valueExpr.Position.Line == idPosition.Line &&
               valueExpr.Position.Column == idPosition.Column;
    }

    internal static bool IsStandardOrBuiltinModule(string moduleName)
    {
        return BuiltInRuntimeNamespaces.Contains(moduleName) ||
               StandardLibraryRegistry.GetLibraryInfo(moduleName) != null;
    }

    private static bool LooksLikeLocalFileImport(string moduleName)
    {
        return moduleName.StartsWith("./", StringComparison.Ordinal) ||
               moduleName.StartsWith("../", StringComparison.Ordinal) ||
               moduleName.EndsWith(".old8", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetExistingDocumentDirectory(string uri, out string filePath)
    {
        filePath = string.Empty;
        try
        {
            if (!uri.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var path = DocumentUriPaths.ToFilePath(uri);
            var dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return false;
            }

            filePath = path;
            return true;
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return false;
        }
    }

    /// <summary>
    /// 在单个词法块内按直线顺序跟踪 `del`，只对求值顺序可证明的删除后读取报告诊断：
    /// 读取必须发生在删除之后，且此前不存在可能恢复该绑定的调用；任何可能调用用户代码
    /// 或改变控制流的语句都会终止跟踪。嵌套块与分支各自独立分析，不做跨块推断。
    /// </summary>
    private void CheckProvableDeletedReads(IReadOnlyList<OldStatement> statements, SymbolScope scope)
    {
        var deleted = new HashSet<string>(StringComparer.Ordinal);

        foreach (var statement in statements)
        {
            switch (statement)
            {
                case DelStatement del:
                    if (ResolvesToDeletableBinding(del.Id.IdName, scope, del.Position))
                    {
                        deleted.Add(del.Id.IdName);
                    }
                    break;

                case SetStatement { LeftExpression: null } set:
                {
                    var mayHaveInvoked = ScanDeletedReads(set.Value, deleted);
                    if (set.Id is not null)
                    {
                        deleted.Remove(set.Id.IdName);
                    }
                    if (mayHaveInvoked)
                    {
                        deleted.Clear();
                    }
                    break;
                }

                case SetStatement:
                    // 成员/索引赋值的 setter 可能改变任意绑定，求值顺序也无法静态证明
                    deleted.Clear();
                    break;

                case FuncRunStatement run when run.Expression is not null:
                    ScanDeletedReads(run.Expression, deleted);
                    deleted.Clear();
                    break;

                case ThrowStatement throwStmt:
                    if (throwStmt.Expression is not null)
                    {
                        ScanDeletedReads(throwStmt.Expression, deleted);
                    }

                    if (throwStmt.CauseExpression is not null)
                    {
                        ScanDeletedReads(throwStmt.CauseExpression, deleted);
                    }
                    deleted.Clear();
                    break;

                case YieldStatement yieldStmt:
                    ScanDeletedReads(yieldStmt.YieldExpression, deleted);
                    deleted.Clear();
                    break;

                case ReturnStatement returnStmt:
                    ScanDeletedReads(returnStmt.Expression, deleted);
                    deleted.Clear();
                    break;

                default:
                    deleted.Clear();
                    break;
            }
        }
    }

    private static bool ResolvesToDeletableBinding(string name, SymbolScope scope, SourcePosition position)
    {
        var symbol = scope.Resolve(
            name,
            Math.Max(0, position.Line - 1),
            Math.Max(0, position.Column - 1));
        return symbol is { Kind: SymbolKind.Variable or SymbolKind.Parameter };
    }

    /// <summary>
    /// 按求值顺序扫描表达式，对已删除绑定的读取报告诊断。
    /// 返回值表示求值过程中是否可能调用了用户代码；一旦可能调用，同层后续表达式不再可证明。
    /// </summary>
    private bool ScanDeletedReads(LangExpression? expression, HashSet<string> deleted)
    {
        if (expression is null || deleted.Count == 0)
        {
            return false;
        }

        switch (expression)
        {
            case LangId id:
                if (deleted.Contains(id.IdName))
                {
                    AddDiagnostic(
                        DiagnosticSeverity.Error,
                        $"变量 '{id.IdName}' 已删除，不能再读取",
                        id.Position);
                }
                return false;

            case Operation operation:
                return ScanOperation(operation, deleted);

            case CallExpression call:
                _ = ScanDeletedReads(call.Id, deleted);
                _ = ScanArguments(call.Arguments, call.NamedArguments, deleted);
                return true;

            case Instance instance:
                _ = ScanArguments(instance.Ids, instance.NamedArgs, deleted);
                return true;

            case GenericInstanceExpression generic:
                if (ScanDeletedReads(generic.BaseExpression, deleted))
                {
                    return true;
                }
                if (generic.CallArguments is not null)
                {
                    _ = ScanArguments(generic.CallArguments, null, deleted);
                }
                return true;

            case AwaitExpression awaitExpr:
                _ = ScanDeletedReads(awaitExpr.Expression, deleted);
                return true;

            case FunctionCallExpression:
            case MatchExpression:
            case ListComprehension:
            case AsyncStreamExpression:
                // 被调表达式、模式守卫与迭代器实现都会调用用户代码，无法证明后续读取
                return true;

            case LambdaExpression:
                return false;

            case ListLiteralExpression list:
                return ScanSequence(list.Elements, deleted);

            case ArrayLiteralExpression array:
                return ScanSequence(array.Elements, deleted);

            case TupleLiteralExpression tuple:
                return ScanSequence(tuple.Elements, deleted);

            case SpreadElementExpression spread:
                return ScanDeletedReads(spread.Expression, deleted);

            case DictionaryLiteralExpression dictionary:
                foreach (var entry in dictionary.Entries)
                {
                    if (ScanDeletedReads(entry.Key, deleted) ||
                        ScanDeletedReads(entry.Value, deleted))
                    {
                        return true;
                    }
                }
                return false;

            case RangeLiteralExpression range:
                return ScanDeletedReads(range.Start, deleted) ||
                       ScanDeletedReads(range.End, deleted) ||
                       ScanDeletedReads(range.Step, deleted);

            case StringTemplateValue template:
                return ScanSequence(template.ExpressionList, deleted);

            case TernaryExpression ternary:
                if (ScanDeletedReads(ternary.Condition, deleted))
                {
                    return true;
                }
                // 条件分支只会执行一个，分支内的读取不可证明；只判断分支是否可能调用
                return MayInvokeUserCode(ternary.TrueExpression) ||
                       MayInvokeUserCode(ternary.FalseExpression);

            case IndexExpression index:
                _ = ScanDeletedReads(index.Target, deleted);
                _ = ScanDeletedReads(index.Key, deleted);
                return true;

            case NestedIndexExpression nestedIndex:
                _ = ScanDeletedReads(nestedIndex.Target, deleted);
                _ = ScanDeletedReads(nestedIndex.Index, deleted);
                return true;

            case SliceExpression slice:
                _ = ScanDeletedReads(slice.Id, deleted);
                _ = ScanDeletedReads(slice.Start, deleted);
                _ = ScanDeletedReads(slice.End, deleted);
                _ = ScanDeletedReads(slice.Step, deleted);
                return true;

            case NestedSliceExpression nestedSlice:
                _ = ScanDeletedReads(nestedSlice.Target, deleted);
                _ = ScanDeletedReads(nestedSlice.Start, deleted);
                _ = ScanDeletedReads(nestedSlice.End, deleted);
                _ = ScanDeletedReads(nestedSlice.Step, deleted);
                return true;

            default:
                return true;
        }
    }

    private bool ScanOperation(Operation operation, HashSet<string> deleted)
    {
        switch (operation.Opera)
        {
            case LangTokenType.Dot:
            case LangTokenType.QuestionDot:
                _ = ScanDeletedReads(operation.Left, deleted);
                return true;

            case LangTokenType.As:
            case LangTokenType.Is:
                return ScanDeletedReads(operation.Left, deleted);

            case LangTokenType.And:
            case LangTokenType.Or:
            case LangTokenType.NullishCoalescing:
                if (ScanDeletedReads(operation.Left, deleted))
                {
                    return true;
                }
                return MayInvokeUserCode(operation.Right);

            default:
                return ScanDeletedReads(operation.Left, deleted) ||
                       ScanDeletedReads(operation.Right, deleted);
        }
    }

    private bool ScanSequence(IReadOnlyList<LangExpression> expressions, HashSet<string> deleted)
    {
        foreach (var expression in expressions)
        {
            if (ScanDeletedReads(expression, deleted))
            {
                return true;
            }
        }
        return false;
    }

    private bool ScanArguments(
        IReadOnlyList<LangExpression>? positional,
        IReadOnlyList<NamedArgument>? named,
        HashSet<string> deleted)
    {
        if (positional is not null)
        {
            foreach (var argument in positional)
            {
                if (ScanDeletedReads(argument, deleted))
                {
                    return true;
                }
            }
        }

        if (named is not null)
        {
            foreach (var argument in named)
            {
                if (ScanDeletedReads(argument.Value, deleted))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool MayInvokeUserCode(LangExpression? expression) => expression switch
    {
        null => false,
        LangId => false,
        LambdaExpression => false,
        CallExpression or Instance or GenericInstanceExpression or FunctionCallExpression
            or AwaitExpression or MatchExpression or ListComprehension or AsyncStreamExpression => true,
        Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot } => true,
        Operation { Opera: LangTokenType.As or LangTokenType.Is } operation =>
            MayInvokeUserCode(operation.Left),
        Operation operation =>
            MayInvokeUserCode(operation.Left) || MayInvokeUserCode(operation.Right),
        ListLiteralExpression list => list.Elements.Any(MayInvokeUserCode),
        ArrayLiteralExpression array => array.Elements.Any(MayInvokeUserCode),
        SpreadElementExpression spread => MayInvokeUserCode(spread.Expression),
        TupleLiteralExpression tuple => tuple.Elements.Any(MayInvokeUserCode),
        DictionaryLiteralExpression dictionary => dictionary.Entries.Any(
            entry => MayInvokeUserCode(entry.Key) || MayInvokeUserCode(entry.Value)),
        RangeLiteralExpression range =>
            MayInvokeUserCode(range.Start) || MayInvokeUserCode(range.End) || MayInvokeUserCode(range.Step),
        IndexExpression index => MayInvokeUserCode(index.Key),
        NestedIndexExpression nestedIndex =>
            MayInvokeUserCode(nestedIndex.Target) || MayInvokeUserCode(nestedIndex.Index),
        SliceExpression slice =>
            MayInvokeUserCode(slice.Start) || MayInvokeUserCode(slice.End) || MayInvokeUserCode(slice.Step),
        NestedSliceExpression nestedSlice =>
            MayInvokeUserCode(nestedSlice.Target) || MayInvokeUserCode(nestedSlice.Start)
            || MayInvokeUserCode(nestedSlice.End) || MayInvokeUserCode(nestedSlice.Step),
        StringTemplateValue template => template.ExpressionList.Any(MayInvokeUserCode),
        TernaryExpression ternary =>
            MayInvokeUserCode(ternary.Condition) || MayInvokeUserCode(ternary.TrueExpression)
            || MayInvokeUserCode(ternary.FalseExpression),
        _ => true,
    };

    private void AddDiagnostic(
        DiagnosticSeverity severity,
        string message,
        SourcePosition position,
        string? code = null)
    {
        _diagnostics.Add(new DiagnosticInfo
        {
            Severity = severity,
            Message = message,
            Line = Math.Max(1, position.Line),
            Column = Math.Max(0, position.Column),
            Source = DiagnosticSource,
            Code = code
        });
    }
} 
