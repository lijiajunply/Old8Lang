using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.LangParser;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// 自动补全处理器
/// </summary>
public class CompletionHandler(DocumentManager documentManager, WorkspaceIndex? workspaceIndex = null) : ICompletionHandler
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

    public Task<CompletionList> Handle(CompletionParams request, CancellationToken cancellationToken)
    {
        // 检查取消令牌
        cancellationToken.ThrowIfCancellationRequested();

        var uri = request.TextDocument.Uri.ToString();
        var document = documentManager.GetDocument(uri);
        var effectiveWorkspace = workspaceIndex ?? documentManager.WorkspaceIndex;

        var completionItems = new List<CompletionItem>();

        // 检查是否是成员访问补全（obj. / ClassName. / this. / super. / a.b().）
        if (document?.Tokens != null && document.SymbolTable != null)
        {
            var memberCompletions = GetMemberCompletions(document, request.Position, effectiveWorkspace);
            if (memberCompletions != null)
            {
                ApplySmartSorting(memberCompletions);
                // 确认处于成员访问位置时，即便因可见性过滤没有可访问成员也不回退到全局关键字补全
                return Task.FromResult(new CompletionList(memberCompletions, isIncomplete: false));
            }
        }

        // 添加关键字补全（上下文关键字按光标语境过滤）
        completionItems.AddRange(GetKeywordCompletions(document, request.Position));

        // 添加操作符补全
        completionItems.AddRange(GetOperatorCompletions());

        // 添加代码片段补全
        completionItems.AddRange(GetSnippetCompletions());

        // 添加内置函数补全（所有70+个全局函数）
        completionItems.AddRange(GetBuiltInFunctionCompletions());

        // 添加内置错误类型补全（可由构造式创建的类型附带参数位）
        completionItems.AddRange(GetBuiltInErrorTypeCompletions());

        // 添加符号补全（使用词法作用域链感知）
        BindingResolver? bindingResolver = null;
        IndexedFile? currentFile = null;
        HashSet<string>? explicitImportLabels = null;
        if (document?.SymbolTable != null && document.Ast != null)
        {
            bindingResolver = BindingResolver.ForDocument(document, effectiveWorkspace);
            currentFile = bindingResolver.FindFileByUri(uri);
            var importedSymbols = currentFile == null
                ? new List<Models.SymbolInfo>()
                : bindingResolver.GetVisibleImportedSymbols(currentFile);
            explicitImportLabels = importedSymbols.Select(symbol => symbol.Name).ToHashSet(StringComparer.Ordinal);

            var scopeAnalyzer = new ScopeAnalyzer(
                document.Ast,
                request.Position,
                document.SymbolTable,
                uri,
                document.RootScope,
                effectiveWorkspace,
                importedSymbols);
            var visibleSymbols = scopeAnalyzer.GetVisibleSymbols();

            // 将符号转换为补全项
            var symbolCompletions = ConvertSymbolsToCompletionItems(visibleSymbols);
            completionItems.AddRange(symbolCompletions);
        }

        // 添加同项目可导入导出的补全（接受后附带导入编辑，或复用已有模块别名）
        if (bindingResolver != null && currentFile != null)
        {
            AddAutoImportCompletions(document!, bindingResolver, currentFile, request, completionItems);
        }

        // 智能排序：设置排序优先级
        ApplySmartSorting(completionItems, explicitImportLabels);

        return Task.FromResult(new CompletionList(completionItems, isIncomplete: false));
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
        var line = (int)request.Position.Line;
        var column = (int)request.Position.Character;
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
                    Kind = ConvertSymbolKind(symbol.Kind),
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
                Kind = ConvertSymbolKind(symbol.Kind),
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
                    Kind = ConvertSymbolKind(symbol.Kind),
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
                Kind = ConvertSymbolKind(symbol.Kind),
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
        WorkspaceIndex? workspaceIndex)
    {
        var analyzer = new MemberChainAnalyzer(document, position, workspaceIndex);
        var chain = analyzer.AnalyzeChainWithContext();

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
        return accessibleMembers.Select(member =>
        {
            // 构建访问修饰符与继承来源信息
            var modifiers = new List<string>();
            if (member.AccessModifier != Models.AccessModifier.Public)
            {
                modifiers.Add(member.AccessModifier.ToString().ToLower());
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
                    Kind = ConvertSymbolKind(member.Kind),
                    Detail = BuildFunctionSignature(member),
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
                    Kind = ConvertSymbolKind(member.Kind),
                    Detail = member.Type ?? member.Kind.ToString(),
                    Documentation = member.Documentation,
                    InsertText = member.Name,
                    LabelDetails = labelDetails
                };
            }
        }).ToList();
    }

    /// <summary>
    /// 获取内置函数补全（从 GlobalFunctionRegistry 动态获取）
    /// </summary>
    private static IEnumerable<CompletionItem> GetBuiltInFunctionCompletions()
    {
        var completions = new List<CompletionItem>();

        // 1. 添加全局函数注册表中的函数
        GlobalFunctionInitializer.EnsureInitialized();
        var globalFunctions = GlobalFunctionRegistry.Instance.GetAllFunctionNames()
            .Where(name => !name.StartsWith("__old8_", StringComparison.Ordinal));

        completions.AddRange(globalFunctions.Select(name => new CompletionItem
        {
            Label = name,
            Kind = CompletionItemKind.Function,
            Detail = "全局函数",
            Documentation = $"Old8Lang 内置全局函数：{name}",
            InsertText = $"{name}($0)",
            InsertTextFormat = InsertTextFormat.Snippet
        }));

        // 2. 添加原生库函数（Old8LangLib）
        var nativeFunctions = NativeLibraryRegistry.GetAllFunctionNames();

        completions.AddRange(nativeFunctions.Select(name => new CompletionItem
        {
            Label = name,
            Kind = CompletionItemKind.Function,
            Detail = "原生库函数",
            Documentation = $"Old8LangLib 原生函数：{name}",
            InsertText = $"{name}($0)",
            InsertTextFormat = InsertTextFormat.Snippet
        }));

        return completions;
    }

    /// <summary>
    /// 获取内置错误类型补全；可构造类型插入构造调用，其余类型插入名称本身。
    /// </summary>
    private static IEnumerable<CompletionItem> GetBuiltInErrorTypeCompletions()
    {
        return BuiltInErrorSupport.GetAllTypeNames().Select(name =>
        {
            var constructible = BuiltInErrorSupport.IsConstructibleTypeName(name);
            return new CompletionItem
            {
                Label = name,
                Kind = CompletionItemKind.Class,
                Detail = constructible ? "内置错误类型（可构造）" : "内置错误类型",
                Documentation = $"Old8Lang 内置错误类型：{name}",
                InsertText = constructible ? $"{name}($0)" : name,
                InsertTextFormat = constructible ? InsertTextFormat.Snippet : InsertTextFormat.PlainText
            };
        });
    }

    private static IEnumerable<CompletionItem> GetKeywordCompletions(
        Models.DocumentParseResult? document, Position position)
    {
        // 从 KeywordType 枚举动态获取所有全局保留关键字
        var keywords = Enum.GetNames<LangParser.KeywordType>()
            .Select(name => name.ToLower())
            .ToList();

        // 添加类型关键字（不在 KeywordType 中但是语言的关键字）
        var typeKeywords = new[] { "int", "double", "string", "bool", "char", "void", "var", "any" };
        keywords.AddRange(typeKeywords);

        var completions = keywords.Distinct().Select(keyword => new CompletionItem
        {
            Label = keyword,
            Kind = CompletionItemKind.Keyword,
            Detail = "Old8Lang 关键字",
            InsertText = keyword
        }).ToList();

        // 上下文关键字只在特定语法位置生效，保留普通同名绑定，但补全里单独列出并标明语境
        var allowedContextual = ContextualKeywordCompletionFilter.GetAllowed(document, position);
        completions.AddRange(ContextualKeywordRegistry.Definitions
            .Where(definition => !keywords.Contains(definition.Spelling) &&
                                 allowedContextual.Contains(definition.Identity))
            .Select(definition => new CompletionItem
            {
                Label = definition.Spelling,
                Kind = CompletionItemKind.Keyword,
                Detail = "Old8Lang 上下文关键字",
                Documentation = definition.Context,
                InsertText = definition.Spelling
            }));

        return completions;
    }

    private static CompletionItem CreateSnippet(string label, string detail, string documentation, string insertText)
    {
        return new CompletionItem
        {
            Label = label,
            Kind = CompletionItemKind.Snippet,
            Detail = detail,
            Documentation = documentation,
            InsertText = insertText,
            InsertTextFormat = InsertTextFormat.Snippet
        };
    }

    private static CompletionItem CreateOperator(string label, string detail, string documentation)
    {
        return new CompletionItem
        {
            Label = label,
            Kind = CompletionItemKind.Operator,
            Detail = detail,
            Documentation = documentation,
            InsertText = label
        };
    }

    /// <summary>
    /// 获取操作符补全
    /// </summary>
    private static IEnumerable<CompletionItem> GetOperatorCompletions()
    {
        return
        [
            CreateOperator("|", "联合类型操作符", "用于联合类型（union types）：int | string"),
            CreateOperator("&", "交叉类型操作符", "用于交叉类型（intersection types）：IComparable & ICloneable"),
            CreateOperator("<-", "赋值操作符", "Old8Lang 赋值操作符：a <- 123"),
            CreateOperator("->", "箭头操作符", "用于表达式函数体、lambda 或旧式返回类型注解：func() -> x * 2 或 (x) -> x * 2")
        ];
    }

    /// <summary>
    /// 将符号列表转换为补全项（替换原来的 GetSymbolCompletions）
    /// </summary>
    private static CompletionItem CreateSymbolCompletion(Models.SymbolInfo symbol, string detail, string insertText,
        bool isSnippet)
    {
        return new CompletionItem
        {
            Label = symbol.Name,
            Kind = ConvertSymbolKind(symbol.Kind),
            Detail = detail,
            Documentation = symbol.Documentation,
            InsertText = insertText,
            InsertTextFormat = isSnippet ? InsertTextFormat.Snippet : default
        };
    }

    private static IEnumerable<CompletionItem> ConvertSymbolsToCompletionItems(List<Models.SymbolInfo> symbols)
    {
        return symbols.Select(symbol => symbol.Kind switch
        {
            Models.SymbolKind.Function or Models.SymbolKind.Method => CreateSymbolCompletion(
                symbol, BuildFunctionSignature(symbol), $"{symbol.Name}($0)", isSnippet: true),
            Models.SymbolKind.Class => CreateSymbolCompletion(
                symbol, $"{(symbol.IsUnion ? "union" : symbol.IsRecord ? "record" : "class")} {symbol.Name}",
                symbol.Name, isSnippet: false),
            _ => CreateSymbolCompletion(symbol, symbol.Type ?? symbol.Kind.ToString(), symbol.Name, isSnippet: false)
        });
    }

    /// <summary>
    /// 符号表已保存完整签名，避免把整个声明再次当作返回类型。
    /// </summary>
    private static string BuildFunctionSignature(Models.SymbolInfo symbol)
    {
        if (symbol.Type?.Contains("func ", StringComparison.Ordinal) == true) return symbol.Type;
        var parameters = string.Join(", ", symbol.Parameters.Select(p =>
            string.IsNullOrEmpty(p.Type) ? p.Name : $"{p.Name}:{p.Type}"));
        var result = string.IsNullOrEmpty(symbol.Type) ? "" : $":{symbol.Type}";
        return $"{symbol.Name}({parameters}){result}";
    }

    /// <summary>
    /// 应用智能排序
    /// </summary>
    private static void ApplySmartSorting(List<CompletionItem> items, HashSet<string>? explicitImportLabels = null)
    {
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var priority = GetCompletionPriority(item.Kind);
            var group = 0;
            var sourceDescription = item.LabelDetails?.Description;
            if (sourceDescription is not null &&
                (sourceDescription.Contains("自动导入", StringComparison.Ordinal) ||
                 sourceDescription.Contains("复用模块别名", StringComparison.Ordinal)))
            {
                group = 2;
            }
            else if (explicitImportLabels is not null && explicitImportLabels.Contains(item.Label))
            {
                group = 1;
            }

            items[i] = item with { SortText = $"{priority + group * 100:D3}_{item.Label}" };
        }
    }

    /// <summary>
    /// 获取补全项的优先级（数字越小优先级越高）
    /// </summary>
    private static int GetCompletionPriority(CompletionItemKind kind)
    {
        return kind switch
        {
            // 最高优先级：变量和参数（最常用）
            CompletionItemKind.Variable => 10,
            CompletionItemKind.Property => 11,

            // 高优先级：函数和方法
            CompletionItemKind.Function => 20,
            CompletionItemKind.Method => 21,

            // 中优先级：类和常量
            CompletionItemKind.Class => 30,
            CompletionItemKind.Constant => 31,

            // 低优先级：代码片段
            CompletionItemKind.Snippet => 40,

            // 较低优先级：操作符
            CompletionItemKind.Operator => 45,

            // 最低优先级：关键字
            CompletionItemKind.Keyword => 50,

            // 默认
            _ => 99
        };
    }

    /// <summary>
    /// 获取代码片段补全
    /// </summary>
    private static IEnumerable<CompletionItem> GetSnippetCompletions()
    {
        return
        [
            CreateSnippet("func", "函数定义", "创建一个新函数",
                "func ${1:functionName}(${2:params}):${3:void} {\n\t$0\n}"),
            CreateSnippet("async func", "异步函数定义", "创建一个新的异步函数",
                "async func ${1:functionName}(${2:params}):${3:void} {\n\t$0\n}"),
            CreateSnippet("class", "类定义", "创建一个新类", "class ${1:ClassName} {\n\t$0\n}"),
            CreateSnippet("interface", "接口定义", "创建一个新接口",
                "interface ${1:InterfaceName} {\n\tfunc ${2:methodName}(${3:params}):${4:void}\n}"),
            CreateSnippet("enum", "枚举定义", "创建一个新枚举",
                "enum ${1:EnumName} {\n\t${2:Value1},\n\t${3:Value2}\n}"),
            CreateSnippet("if", "if 语句", "创建 if 条件语句", "if ${1:condition} {\n\t$0\n}"),
            CreateSnippet("ifelse", "if-else 语句", "创建 if-else 条件语句",
                "if ${1:condition} {\n\t$0\n} else {\n\t\n}"),
            CreateSnippet("for", "for 循环", "创建 for 循环",
                "for ${1:i} <- ${2:0}, ${1:i} < ${3:10}, ${1:i} <- ${1:i} + 1 {\n\t$0\n}"),
            CreateSnippet("forin", "for-in 循环", "创建 for-in 循环",
                "for ${1:item} in ${2:collection} {\n\t$0\n}"),
            CreateSnippet("while", "while 循环", "创建 while 循环", "while ${1:condition} {\n\t$0\n}"),
            CreateSnippet("try", "try-catch 语句", "创建异常处理", "try {\n\t$0\n} catch ${1:e} {\n\t\n}"),
            CreateSnippet("switch", "switch 语句", "创建 switch 分支",
                "switch ${1:value} {\n\tcase ${2:value1}:\n\t\t$0\n\t\tbreak\n\tdefault:\n\t\tbreak\n}"),
            CreateSnippet("match", "match 表达式", "创建 match 模式匹配表达式",
                "${1:result} <- match ${2:value} {\n\tcase ${3:pattern1} -> ${4:expression1}\n\tcase _ -> ${5:defaultExpression}\n}"),
            CreateSnippet("defer", "defer 语句", "创建延迟执行语句", "defer ${1:statement}"),
            CreateSnippet("using", "using 语句", "创建资源管理语句",
                "using ${1:resource} <- ${2:CreateResource()} {\n\t$0\n}"),
            CreateSnippet("select", "select 语句", "创建 channel 多路选择语句",
                "select {\n\tcase ${1:ch1} <- ${2:value} -> {\n\t\t$0\n\t}\n\tcase ${3:val} from ${4:ch2} -> {\n\t\t\n\t}\n\tdefault -> {\n\t\t\n\t}\n}")
        ];
    }

    private static CompletionItemKind ConvertSymbolKind(Models.SymbolKind kind)
    {
        return kind switch
        {
            Models.SymbolKind.Variable => CompletionItemKind.Variable,
            Models.SymbolKind.Function => CompletionItemKind.Function,
            Models.SymbolKind.Class => CompletionItemKind.Class,
            Models.SymbolKind.Method => CompletionItemKind.Method,
            Models.SymbolKind.Property => CompletionItemKind.Property,
            Models.SymbolKind.Parameter => CompletionItemKind.Variable,
            Models.SymbolKind.Constant => CompletionItemKind.Constant,
            Models.SymbolKind.Field => CompletionItemKind.Field,
            Models.SymbolKind.Keyword => CompletionItemKind.Keyword,
            Models.SymbolKind.Enum => CompletionItemKind.Enum,
            Models.SymbolKind.EnumMember => CompletionItemKind.EnumMember,
            Models.SymbolKind.Interface => CompletionItemKind.Interface,
            Models.SymbolKind.Module => CompletionItemKind.Module,
            _ => CompletionItemKind.Text
        };
    }
}
