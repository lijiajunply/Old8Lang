using Old8Lang.Error.Enhanced;
using Old8Lang.LanguageServer.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 内置错误类型在语言服务中的合成符号。
/// 供 catch 变量成员补全、业务异常继承聚合、错误成员诊断与构造函数签名共用。
/// </summary>
public static class BuiltInErrorSupport
{
    public const string SyntheticUri = "old8lang://builtin/error";
    public const string ExceptionTypeName = LangErrorTypes.ExceptionName;

    private static readonly SourceLocation SyntheticLocation = new()
    {
        Uri = SyntheticUri,
        Line = 0,
        Column = 0
    };

    private static readonly Lazy<IReadOnlyDictionary<string, SymbolInfo>> TypeSymbols = new(BuildTypeSymbols);

    /// <summary>判断名称是否为内置错误类型（不含可空/泛型修饰）。</summary>
    public static bool IsErrorTypeName(string? name)
    {
        var normalized = TypeResolver.NormalizeTypeName(name);
        return !string.IsNullOrEmpty(normalized) && LangErrorTypes.TryGet(normalized, out _);
    }

    /// <summary>按名称获取内置错误类型符号；不是内置错误时返回 null。</summary>
    public static SymbolInfo? TryGetTypeSymbol(string? name)
    {
        var normalized = TypeResolver.NormalizeTypeName(name);
        return string.IsNullOrEmpty(normalized) ? null : TypeSymbols.Value.GetValueOrDefault(normalized);
    }

    /// <summary>全部内置错误类型名，按描述表顺序。</summary>
    public static IEnumerable<string> GetAllTypeNames() => TypeSymbols.Value.Keys;

    /// <summary>该错误类型是否可用构造式创建。</summary>
    public static bool IsConstructibleTypeName(string? name) =>
        LangErrorTypes.TryGet(TypeResolver.NormalizeTypeName(name), out var descriptor) && descriptor.Constructible;

    /// <summary>
    /// 可构造内置错误的初始化签名（作为调用目标返回）；不可构造或未知时返回 null。
    /// </summary>
    public static SymbolInfo? TryGetConstructor(string? name)
    {
        if (!LangErrorTypes.TryGet(TypeResolver.NormalizeTypeName(name), out var descriptor) ||
            !descriptor.Constructible)
        {
            return null;
        }

        var parameters = new List<SymbolInfo>
        {
            Parameter("message", "string"),
            Parameter("errorCode", "string", hasDefault: true)
        };

        if (descriptor.HasHttpStatus)
        {
            parameters = [Parameter("message", "string"), Parameter("statusCode", "int"), Parameter("errorCode", "string", hasDefault: true)];
        }
        else if (descriptor.HasAggregateErrors)
        {
            parameters = [Parameter("message", "string"), Parameter("errors", "array")];
        }

        return new SymbolInfo
        {
            Name = descriptor.Name,
            Kind = SymbolKind.Function,
            Type = $"-> {descriptor.Name}",
            Location = SyntheticLocation,
            Documentation = $"创建 {descriptor.Name} 错误对象；未提供 errorCode 时使用 {descriptor.DefaultCode}。",
            Parameters = parameters
        };
    }

    private static SymbolInfo Parameter(string name, string type, bool hasDefault = false) => new()
    {
        Name = name,
        Kind = SymbolKind.Parameter,
        Type = type,
        Location = SyntheticLocation,
        HasDefaultValue = hasDefault
    };

    private static IReadOnlyDictionary<string, SymbolInfo> BuildTypeSymbols()
    {
        var symbols = new Dictionary<string, SymbolInfo>(StringComparer.Ordinal);
        foreach (var descriptor in LangErrorTypes.All)
        {
            symbols[descriptor.Name] = CreateTypeSymbol(descriptor);
        }

        return symbols;
    }

    private static SymbolInfo CreateTypeSymbol(ErrorTypeDescriptor descriptor)
    {
        var symbol = new SymbolInfo
        {
            Name = descriptor.Name,
            Kind = SymbolKind.Class,
            Location = SyntheticLocation,
            BaseClassName = descriptor.Parent,
            Documentation = $"内置错误类型 {descriptor.Name}，默认错误码 {descriptor.DefaultCode}。"
        };

        if (descriptor.Name == LangErrorTypes.ExceptionName)
        {
            // 诊断契约的公共成员；派生错误沿 Parent 继承
            AddProperty(symbol, "Message", "string", "错误消息，与 ToStr 相同");
            AddProperty(symbol, "ErrorCode", "string", "稳定错误码");
            AddProperty(symbol, "Type", "string", "错误类型名");
            AddProperty(symbol, "Value", "any", "原始载荷；原生错误对象为 null");
            AddProperty(symbol, "Data", "dict", "随错误对象共享的可写字典");
            AddProperty(symbol, "Position", "string", "源位置；无源码映射时为空串");
            AddProperty(symbol, "Line", "int", "源码行号；无源码映射时为 0");
            AddProperty(symbol, "Column", "int", "源码列号；无源码映射时为 0");
            AddProperty(symbol, "Cause", "any", "显式原因；无则为 null");
            AddProperty(symbol, "Context", "any", "捕获上下文；无则为 null");
            AddProperty(symbol, "Frames", "list", "调用帧快照");
            AddProperty(symbol, "Notes", "list", "备注快照");
            AddProperty(symbol, "Timestamp", "string", "抛出时间");
            AddProperty(symbol, "RequestId", "string", "请求标识");
            AddProperty(symbol, "Suggestion", "string", "修复建议；无则为 null");

            AddMethod(symbol, "GetChain", "list", "因果链快照");
            AddMethod(symbol, "GetRootCause", LangErrorTypes.ExceptionName, "因果链根因");
            AddMethod(symbol, "AddNote", "void", "追加备注（允许重复）", [Parameter("note", "string")]);
            AddMethod(symbol, "Format", "string", "带源码片段与预算的排障文本");
            AddMethod(symbol, "ToDict", "dict", "固定字段的字典摘要");
            AddMethod(symbol, "Wrap", LangErrorTypes.ExceptionName,
                "把任意动态值包装为错误对象；包装已有错误时返回同一记录",
                [Parameter("value", "any")], isStatic: true);
        }
        else if (descriptor.HasAggregateErrors)
        {
            AddProperty(symbol, "Errors", "list", "直接成员快照");
            AddProperty(symbol, "Count", "int", "直接成员数");
            AddMethod(symbol, "Flatten", LangErrorTypes.AggregateErrorName,
                "按深度优先展开聚合子项，保留次序与重复引用");
        }
        else if (descriptor.Name == LangErrorTypes.HttpErrorName)
        {
            AddProperty(symbol, "StatusCode", "int", "HTTP 状态码");
        }
        else if (descriptor.Name == "ArgumentError")
        {
            AddMethod(symbol, "ThrowIfNull", "void", "值为 null 时抛 ArgumentError",
                [Parameter("value", "any")], isStatic: true);
            AddMethod(symbol, "ThrowIfEmpty", "void", "字符串或集合为空时抛 ArgumentError",
                [Parameter("value", "any")], isStatic: true);
            AddMethod(symbol, "ThrowIfNegative", "void", "数值为负时抛 ArgumentError",
                [Parameter("value", "any")], isStatic: true);
            AddMethod(symbol, "ThrowIfOutOfRange", "void", "数值超出闭区间时抛 ArgumentError",
                [Parameter("value", "any"), Parameter("min", "any"), Parameter("max", "any")], isStatic: true);
        }

        return symbol;
    }

    private static void AddProperty(SymbolInfo type, string name, string typeName, string documentation)
    {
        type.Members[name] = new SymbolInfo
        {
            Name = name,
            Kind = SymbolKind.Property,
            Type = typeName,
            Location = SyntheticLocation,
            Documentation = documentation,
            Parent = type
        };
    }

    private static void AddMethod(
        SymbolInfo type,
        string name,
        string returnType,
        string documentation,
        IReadOnlyList<SymbolInfo>? parameters = null,
        bool isStatic = false)
    {
        parameters ??= [];
        type.Members[name] = new SymbolInfo
        {
            Name = name,
            Kind = SymbolKind.Method,
            Type = $"func({string.Join(", ", parameters.Select(p => p.Name))}) -> {returnType}",
            Location = SyntheticLocation,
            Documentation = documentation,
            Parent = type,
            IsStatic = isStatic,
            Parameters = [.. parameters]
        };
    }
}