using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.LangParser;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>自动补全项工厂：内置函数/错误类型/关键字/操作符/代码片段生成、符号转换与智能排序。</summary>
internal static class CompletionItemFactory
{
    /// <summary>
    /// 获取内置函数补全（从 GlobalFunctionRegistry 动态获取）
    /// </summary>
    internal static IEnumerable<CompletionItem> GetBuiltInFunctionCompletions()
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
    internal static IEnumerable<CompletionItem> GetBuiltInErrorTypeCompletions()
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

    internal static IEnumerable<CompletionItem> GetKeywordCompletions(
        Models.DocumentParseResult? document, Position position)
    {
        // 从 KeywordType 枚举动态获取全局保留关键字；移除仅供旧语法诊断拒绝的词。
        var removedKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "match", "extends", "implements", "then"
        };
        var keywords = Enum.GetNames<KeywordType>()
            .Select(name => name.ToLowerInvariant())
            .Where(keyword => !removedKeywords.Contains(keyword))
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

    internal static CompletionItem CreateSnippet(string label, string detail, string documentation, string insertText)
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

    internal static CompletionItem CreateOperator(string label, string detail, string documentation)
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
    internal static IEnumerable<CompletionItem> GetOperatorCompletions()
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
    internal static CompletionItem CreateSymbolCompletion(Models.SymbolInfo symbol, string detail, string insertText,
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

    internal static IEnumerable<CompletionItem> ConvertSymbolsToCompletionItems(List<Models.SymbolInfo> symbols)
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
    internal static string BuildFunctionSignature(Models.SymbolInfo symbol)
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
    internal static void ApplySmartSorting(
        List<CompletionItem> items,
        HashSet<string>? explicitImportLabels = null,
        string? expectedType = null,
        CompletionPositionKind positionKind = CompletionPositionKind.Unspecified)
    {
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var priority = GetCompletionPriority(item.Kind);
            if (positionKind == CompletionPositionKind.StatementStart &&
                item.Kind == CompletionItemKind.Keyword &&
                CompletionPositionClassifier.IsStatementKeyword(item.Label))
            {
                priority = Math.Min(priority, 15);
            }

            if (expectedType is not null)
            {
                priority = MatchesExpectedType(item, expectedType)
                    ? Math.Max(0, priority - 5)
                    : priority + 300;
            }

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

    internal static bool MatchesExpectedType(CompletionItem item, string expectedType)
    {
        var detail = item.Detail;
        if (string.IsNullOrWhiteSpace(detail))
        {
            return false;
        }

        var compactDetail = detail.Replace(" ", string.Empty, StringComparison.Ordinal);
        var compactExpected = expectedType.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (item.Kind is CompletionItemKind.Variable or CompletionItemKind.Property
            or CompletionItemKind.Constant)
        {
            return TypeMatches(compactDetail, compactExpected);
        }

        if (item.Kind == CompletionItemKind.Class)
        {
            return TypeMatches(item.Label, compactExpected);
        }

        if (item.Kind is not (CompletionItemKind.Function or CompletionItemKind.Method))
        {
            return false;
        }

        var returnType = ExtractReturnTypeDetail(compactDetail);
        return returnType is not null && TypeMatches(returnType, compactExpected);
    }

    internal static string? ExtractReturnTypeDetail(string compactDetail)
    {
        var arrowIndex = compactDetail.LastIndexOf("->", StringComparison.Ordinal);
        if (arrowIndex >= 0)
        {
            return compactDetail[(arrowIndex + 2)..];
        }

        var colonIndex = compactDetail.LastIndexOf(':');
        return colonIndex >= 0 ? compactDetail[(colonIndex + 1)..] : null;
    }

    internal static bool TypeMatches(string? actualType, string expectedType)
    {
        if (string.IsNullOrEmpty(actualType))
        {
            return false;
        }

        if (string.Equals(actualType, expectedType, StringComparison.Ordinal))
        {
            return true;
        }

        if (expectedType.EndsWith('?') &&
            string.Equals(actualType, expectedType[..^1], StringComparison.Ordinal))
        {
            return true;
        }

        if (!expectedType.Contains('|'))
        {
            return false;
        }

        foreach (var part in expectedType.Split('|', StringSplitOptions.RemoveEmptyEntries |
                                             StringSplitOptions.TrimEntries))
        {
            if (TypeMatches(actualType, part))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 获取补全项的优先级（数字越小优先级越高）
    /// </summary>
    internal static int GetCompletionPriority(CompletionItemKind kind)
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
    internal static IEnumerable<CompletionItem> GetSnippetCompletions()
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
            CreateSnippet("switch", "switch 表达式", "创建 switch 模式匹配表达式",
                "${1:result} <- switch ${2:value} {\n\tcase ${3:pattern1} -> ${4:expression1}\n\tdefault -> ${5:defaultExpression}\n}"),
            CreateSnippet("defer", "defer 语句", "创建延迟执行语句", "defer ${1:statement}"),
            CreateSnippet("using", "using 语句", "创建资源管理语句",
                "using ${1:resource} <- ${2:CreateResource()} {\n\t$0\n}"),
            CreateSnippet("select", "select 语句", "创建 channel 多路选择语句",
                "select {\n\tcase ${1:ch1} <- ${2:value} -> {\n\t\t$0\n\t}\n\tcase ${3:val} from ${4:ch2} -> {\n\t\t\n\t}\n\tdefault -> {\n\t\t\n\t}\n}")
        ];
    }

    internal static CompletionItemKind ConvertSymbolKind(Models.SymbolKind kind)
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
            Models.SymbolKind.TypeAlias => CompletionItemKind.Class,
            _ => CompletionItemKind.Text
        };
    }
}
