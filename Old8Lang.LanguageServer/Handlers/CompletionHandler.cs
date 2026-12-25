using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Old8Lang.LanguageServer.Dsl;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Tooling.Protocol;
using Old8Lang.LangParser;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// 自动补全处理器
/// </summary>
public class CompletionHandler(
    DocumentManager documentManager,
    WorkspaceIndex? workspaceIndex = null,
    DslEditorService? dsl = null) : ICompletionHandler
{
    public CompletionRegistrationOptions GetRegistrationOptions(
        CompletionCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new CompletionRegistrationOptions
        {
            DocumentSelector = TextDocumentSelector.ForLanguage("old8lang"),
            TriggerCharacters = new[] { ".", "<" },
            ResolveProvider = false
        };
    }

    /// <summary>光标在 DSL 正文内时返回所在的块</summary>
    internal static (DslRegion Region, DslHostPointDto Point)? FindDslPosition(Models.DocumentParseResult? document, Position position)
    {
        foreach (var region in document is null ? [] : DslRegion.Find(document))
        {
            if (region.ToBody(position.Line, position.Character) is { } point)
            {
                return (region, point);
            }
        }

        return null;
    }

    /// <summary>DSL 正文内只提供插件的补全，不混入 Old8Lang 的关键字和符号</summary>
    private static async Task<CompletionList> CompleteDslAsync(
        DslEditorService dsl, string uri, DslRegion region, DslHostPointDto point, CancellationToken cancellationToken)
    {
        var items = await dsl.CompleteAsync(uri, region, point, cancellationToken).ConfigureAwait(false);
        return new CompletionList(items.Select(item => new CompletionItem
        {
            Label = item.Label,
            Kind = CompletionItemKind.Text,
            InsertText = item.InsertText ?? item.Label,
            Detail = item.Detail,
            Documentation = item.Documentation is null
                ? null
                : new StringOrMarkupContent(new MarkupContent { Kind = MarkupKind.Markdown, Value = item.Documentation })
        }), isIncomplete: false);
    }

    public Task<CompletionList> Handle(CompletionParams request, CancellationToken cancellationToken)
    {
        // 检查取消令牌
        cancellationToken.ThrowIfCancellationRequested();

        var uri = request.TextDocument.Uri.ToString();
        var document = documentManager.GetDocument(uri);
        if (dsl is not null && FindDslPosition(document, request.Position) is { } inside)
        {
            return CompleteDslAsync(dsl, uri, inside.Region, inside.Point, cancellationToken);
        }

        var effectiveWorkspace = workspaceIndex ?? documentManager.WorkspaceIndex;
        var recovered = document is { Ast: null }
            ? CompletionRecovery.TryCloseCurrentLineCalls(document, request.Position, cancellationToken)
            : null;
        var completionDocument = recovered ?? document;

        var completionItems = new List<CompletionItem>();

        // 先识别语法位置，再推断类型。无法解析的接收者仍处于成员位置，
        // 绝不能因此退回关键字、全局函数或自动导入列表。
        if (document?.Tokens is not null && FindMemberDot(document, request.Position) is { } dotIndex)
        {
            var members = completionDocument?.Ast is not null && completionDocument.SymbolTable is not null
                ? GetMemberCompletions(completionDocument, request.Position, effectiveWorkspace, dotIndex) ?? []
                : [];
            CompletionItemFactory.ApplySmartSorting(members);
            return Task.FromResult(new CompletionList(members, isIncomplete: false));
        }

        if (ImportModuleCompletionProvider.TryGetImportPosition(
                document,
                request.Position,
                out var importPrefix,
                out var replacementStart,
                out var replacementEnd))
        {
            var modules = ImportModuleCompletionProvider.Build(
                effectiveWorkspace,
                uri,
                importPrefix,
                replacementStart,
                replacementEnd);
            CompletionItemFactory.ApplySmartSorting(modules);
            return Task.FromResult(new CompletionList(modules, isIncomplete: false));
        }

        if (DeclarationNameCompletionFilter.IsDeclarationNamePosition(document, request.Position))
        {
            return Task.FromResult(new CompletionList([], isIncomplete: false));
        }

        if (document is not null && completionDocument?.Ast is null)
        {
            var recentSymbols = CompletionRecovery.TryCollectRecentValidSymbols(
                document,
                request.Position,
                cancellationToken);
            if (recentSymbols is not null)
            {
                var recentItems = CompletionItemFactory.ConvertSymbolsToCompletionItems([.. recentSymbols]).ToList();
                CompletionItemFactory.ApplySmartSorting(recentItems);
                return Task.FromResult(new CompletionList(recentItems, isIncomplete: false));
            }

            if (CompletionRecoveryHeuristics.HasBalancedBraces(document) &&
                document.Diagnostics.Any(diagnostic =>
                    diagnostic.Severity == Models.DiagnosticSeverity.Error &&
                    diagnostic.Line > 0 &&
                    diagnostic.Line - 1 < request.Position.Line))
            {
                var conservative = CompletionRecoveryHeuristics.TryCollectConservativeLocals(
                    document,
                    request.Position,
                    cancellationToken);
                var locals = CompletionItemFactory.ConvertSymbolsToCompletionItems([.. conservative]).ToList();
                if (locals.Count > 0)
                {
                    CompletionItemFactory.ApplySmartSorting(locals);
                    return Task.FromResult(new CompletionList(locals, isIncomplete: false));
                }
            }
        }

        // 添加关键字补全（上下文关键字按光标语境过滤）
        completionItems.AddRange(CompletionItemFactory.GetKeywordCompletions(document, request.Position));

        // 添加操作符补全
        completionItems.AddRange(CompletionItemFactory.GetOperatorCompletions());

        // 添加代码片段补全
        completionItems.AddRange(CompletionItemFactory.GetSnippetCompletions());

        // 添加内置函数补全（所有70+个全局函数）
        completionItems.AddRange(CompletionItemFactory.GetBuiltInFunctionCompletions());

        // 添加内置错误类型补全（可由构造式创建的类型附带参数位）
        completionItems.AddRange(CompletionItemFactory.GetBuiltInErrorTypeCompletions());

        // 添加符号补全（使用词法作用域链感知）
        BindingResolver? bindingResolver = null;
        IndexedFile? currentFile = null;
        HashSet<string>? explicitImportLabels = null;
        if (completionDocument?.SymbolTable != null && completionDocument.Ast != null)
        {
            if (recovered is null)
            {
                bindingResolver = BindingResolver.ForDocument(completionDocument, effectiveWorkspace);
                currentFile = bindingResolver.FindFileByUri(uri);
            }
            var importedSymbols = currentFile == null
                ? new List<Models.SymbolInfo>()
                : bindingResolver!.GetVisibleImportedSymbols(currentFile);
            explicitImportLabels = importedSymbols.Select(symbol => symbol.Name).ToHashSet(StringComparer.Ordinal);

            var scopeAnalyzer = new ScopeAnalyzer(
                completionDocument.Ast,
                request.Position,
                completionDocument.SymbolTable,
                uri,
                completionDocument.RootScope,
                effectiveWorkspace,
                importedSymbols);
            var visibleSymbols = scopeAnalyzer.GetVisibleSymbols();

            // 将符号转换为补全项
            var symbolCompletions = CompletionItemFactory.ConvertSymbolsToCompletionItems(visibleSymbols);
            completionItems.AddRange(symbolCompletions);
        }

        // 添加同项目可导入导出的补全（接受后附带导入编辑，或复用已有模块别名）
        if (recovered is null && bindingResolver != null && currentFile != null)
        {
            AddAutoImportCompletions(document!, bindingResolver, currentFile, request, completionItems);
        }

        // 智能排序：设置排序优先级
        var positionKind = CompletionPositionClassifier.Classify(document, request.Position);
        CompletionItemFactory.ApplySmartSorting(
            completionItems,
            explicitImportLabels,
            ExpectedTypeCompletionContext.TryGetExpectedType(document, request.Position, effectiveWorkspace),
            positionKind);
        var typePosition = TypePositionCompletionFilter.IsTypePosition(document, request.Position);
        if (typePosition)
        {
            completionItems.RemoveAll(item => !TypePositionCompletionFilter.IsTypeCandidate(item));
        }
        else if (positionKind == CompletionPositionKind.ClassBody)
        {
            completionItems.RemoveAll(IsDisallowedClassBodyItem);
        }

        return Task.FromResult(new CompletionList(completionItems, isIncomplete: false));
    }

    private static bool IsDisallowedClassBodyItem(CompletionItem item)
    {
        return item.Kind switch
        {
            CompletionItemKind.Keyword =>
                CompletionPositionClassifier.IsDisallowedInClassBody(item.Label),
            CompletionItemKind.Snippet =>
                !CompletionPositionClassifier.IsAllowedClassBodyKeyword(item.Label),
            CompletionItemKind.Operator or CompletionItemKind.Function or CompletionItemKind.Method
                or CompletionItemKind.Module
                => true,
            _ => false
        };
    }

    private static void AddAutoImportCompletions(
        Models.DocumentParseResult document,
        BindingResolver resolver,
        IndexedFile currentFile,
        CompletionParams request,
        List<CompletionItem> completionItems)
    {
        var existingLabels = new HashSet<string>(
            completionItems.Select(item => item.Label),
            StringComparer.Ordinal);
        var line = request.Position.Line;
        var column = request.Position.Character;
        var added = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (file, symbol) in resolver.GetAutoImportCandidates(currentFile))
        {
            if (existingLabels.Contains(symbol.Name))
            {
                continue;
            }

            var visible = resolver.ResolveNameAt(currentFile, line, column, symbol.Name);
            if (visible != null && !visible.IsSpeculative)
            {
                continue;
            }

            var alias = AutoImportPlanner.FindModuleAlias(resolver, currentFile, file);
            if (alias != null)
            {
                var key = $"{alias}:{symbol.Name}";
                if (!added.Add(key))
                {
                    continue;
                }

                completionItems.Add(new CompletionItem
                {
                    Label = symbol.Name,
                    Kind = CompletionItemFactory.ConvertSymbolKind(symbol.Kind),
                    Detail = $"通过模块别名 '{alias}' 访问",
                    Documentation = symbol.Documentation,
                    InsertText = $"{alias}.{symbol.Name}",
                    LabelDetails = new CompletionItemLabelDetails { Description = "复用模块别名" }
                });
                continue;
            }

            var moduleSpecifier = AutoImportPlanner.GetModuleSpecifier(currentFile, file);
            if (moduleSpecifier == null)
            {
                continue;
            }

            var plan = AutoImportPlanner.PlanNewImport(document, currentFile, file, symbol.Name);
            if (plan == null)
            {
                continue;
            }

            var duplicateKey = $"{moduleSpecifier}:{symbol.Name}";
            if (!added.Add(duplicateKey))
            {
                continue;
            }

            completionItems.Add(new CompletionItem
            {
                Label = symbol.Name,
                Kind = CompletionItemFactory.ConvertSymbolKind(symbol.Kind),
                Detail = $"自动导入自 \"{moduleSpecifier}\"",
                Documentation = symbol.Documentation,
                InsertText = symbol.Name,
                LabelDetails = new CompletionItemLabelDetails { Description = "自动导入" },
                AdditionalTextEdits = new TextEditContainer(plan.Edit)
            });
        }

        foreach (var (packageModule, file, symbol) in resolver.GetPackageExportCandidates(currentFile))
        {
            if (existingLabels.Contains(symbol.Name))
            {
                continue;
            }

            var visible = resolver.ResolveNameAt(currentFile, line, column, symbol.Name);
            if (visible != null && !visible.IsSpeculative)
            {
                continue;
            }

            var alias = AutoImportPlanner.FindModuleAlias(resolver, currentFile, file);
            if (alias != null)
            {
                var key = $"{alias}:{symbol.Name}";
                if (!added.Add(key))
                {
                    continue;
                }

                completionItems.Add(new CompletionItem
                {
                    Label = symbol.Name,
                    Kind = CompletionItemFactory.ConvertSymbolKind(symbol.Kind),
                    Detail = $"通过模块别名 '{alias}' 访问",
                    Documentation = symbol.Documentation,
                    InsertText = $"{alias}.{symbol.Name}",
                    LabelDetails = new CompletionItemLabelDetails { Description = "复用模块别名" }
                });
                continue;
            }

            var plan = AutoImportPlanner.PlanNewImport(document, currentFile, file, symbol.Name, packageModule);
            if (plan == null)
            {
                continue;
            }

            var duplicateKey = $"{packageModule}:{symbol.Name}";
            if (!added.Add(duplicateKey))
            {
                continue;
            }

            completionItems.Add(new CompletionItem
            {
                Label = symbol.Name,
                Kind = CompletionItemFactory.ConvertSymbolKind(symbol.Kind),
                Detail = $"自动导入自 \"{packageModule}\"",
                Documentation = symbol.Documentation,
                InsertText = symbol.Name,
                LabelDetails = new CompletionItemLabelDetails { Description = "自动导入（包）" },
                AdditionalTextEdits = new TextEditContainer(plan.Edit)
            });
        }
    }

    /// <summary>
    /// 获取成员补全（obj. / ClassName. / this. / super. 后面的补全）
    /// 支持继承链成员、Mixin/接口成员、静态成员区分与多级成员链。
    /// </summary>
    private static List<CompletionItem>? GetMemberCompletions(
        Models.DocumentParseResult document,
        Position position,
        WorkspaceIndex? workspaceIndex,
        int dotIndex)
    {
        var moduleExportCompletions = GetModuleAliasMemberCompletions(document, dotIndex, workspaceIndex);
        if (moduleExportCompletions is not null)
        {
            return moduleExportCompletions;
        }

        var analyzer = new MemberChainAnalyzer(document, position, workspaceIndex);
        var chain = analyzer.AnalyzeChainAtDotIndex(dotIndex);

        if (chain == null)
        {
            return null;
        }

        var accessLevel = TypeResolver.GetAccessLevel(
            chain.EnclosingClass,
            chain.TargetType,
            document.SymbolTable,
            workspaceIndex,
            document.Uri);

        // super. 只能访问基类的 public 与 protected 成员（不能访问基类 private）
        if (chain.IsSuperAccess && accessLevel == MemberAccessLevel.Private)
        {
            accessLevel = MemberAccessLevel.Protected;
        }

        var accessibleMembers = TypeResolver.GetAllMembers(
            chain.TargetType,
            document.SymbolTable,
            workspaceIndex,
            staticOnly: chain.IsStaticAccess,
            accessLevel: accessLevel,
            preferredUri: document.Uri);

        // 返回类的可访问成员
        return [.. accessibleMembers.Select(member =>
        {
            // 构建访问修饰符与继承来源信息
            var modifiers = new List<string>();
            if (member.AccessModifier != Models.AccessModifier.Public)
            {
                modifiers.Add(member.AccessModifier.ToString().ToLowerInvariant());
            }
            if (member.IsStatic)
            {
                modifiers.Add("static");
            }
            if (member.IsRequired)
            {
                modifiers.Add("required");
            }
            if (member.IsRecordField && !member.IsSynthetic)
            {
                modifiers.Add("record field");
            }
            else if (member.IsSynthetic)
            {
                modifiers.Add("tuple field");
            }
            if (member.Parent != null && member.Parent.Name != chain.TargetType.Name)
            {
                modifiers.Add($"from {member.Parent.Name}");
            }

            var labelDetails = modifiers.Count > 0
                ? new CompletionItemLabelDetails { Description = string.Join(" ", modifiers) }
                : null;

            // 根据成员类型构建不同的 CompletionItem
            if (member.Kind == Models.SymbolKind.Method)
            {
                return new CompletionItem
                {
                    Label = member.Name,
                    Kind = CompletionItemFactory.ConvertSymbolKind(member.Kind),
                    Detail = CompletionItemFactory.BuildFunctionSignature(member),
                    Documentation = member.Documentation,
                    InsertText = $"{member.Name}($0)",
                    InsertTextFormat = InsertTextFormat.Snippet,
                    LabelDetails = labelDetails
                };
            }
            else
            {
                return new CompletionItem
                {
                    Label = member.Name,
                    Kind = CompletionItemFactory.ConvertSymbolKind(member.Kind),
                    Detail = member.Type ?? member.Kind.ToString(),
                    Documentation = member.Documentation,
                    InsertText = member.Name,
                    LabelDetails = labelDetails
                };
            }
        })];
    }

    private static List<CompletionItem>? GetModuleAliasMemberCompletions(
        Models.DocumentParseResult document,
        int dotIndex,
        WorkspaceIndex? workspaceIndex)
    {
        if (document.Tokens is not { } tokens ||
            dotIndex < 1 ||
            tokens[dotIndex - 1].Type != LangTokenType.Identifier)
        {
            return null;
        }

        var resolver = BindingResolver.ForDocument(document, workspaceIndex);
        var file = resolver.FindFileByUri(document.Uri);
        if (file is null)
        {
            return null;
        }

        var receiver = tokens[dotIndex - 1];
        var binding = resolver.ResolveAt(
            file,
            Math.Max(0, receiver.Line - 1),
            receiver.Column);
        if (binding?.Kind != BindingKind.ModuleAlias || binding.Import is null)
        {
            return null;
        }

        var target = resolver.ResolveImport(file, binding.Import);
        if (target.TargetFile is null)
        {
            return StandardLibraryMemberCompletionProvider.Build(binding.Import.ModuleName) ?? [];
        }

        return [.. CompletionItemFactory.ConvertSymbolsToCompletionItems([.. target.TargetFile.Symbols.Values])];
    }

    private static int? FindMemberDot(Models.DocumentParseResult document, Position position)
    {
        var text = document.Text;
        var lineStart = 0;
        for (var line = 0; line < position.Line; line++)
        {
            var next = text.IndexOf('\n', lineStart);
            if (next < 0) return null;
            lineStart = next + 1;
        }

        var lineEnd = text.IndexOf('\n', lineStart);
        if (lineEnd < 0) lineEnd = text.Length;
        var caret = lineStart + position.Character;
        if (caret < lineStart || caret > lineEnd) return null;

        var prefixStart = caret;
        while (prefixStart > lineStart &&
               (char.IsLetterOrDigit(text[prefixStart - 1]) || text[prefixStart - 1] == '_'))
            prefixStart--;
        var dot = prefixStart - 1;
        while (dot >= lineStart && text[dot] is ' ' or '\t') dot--;
        if (dot < lineStart || text[dot] != '.') return null;

        // 仅接受词法分析器识别的点号，排除数字、字符串和注释中的同名字符。
        var tokens = document.Tokens!;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Line != position.Line + 1) continue;
            if (token.Type == LangTokenType.Dot && token.Column == dot - lineStart ||
                token.Type == LangTokenType.QuestionDot && token.Column + 1 == dot - lineStart)
                return i;
        }
        return null;
    }
}

