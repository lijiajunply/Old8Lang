using Old8Lang.LanguageServer.Models;
using Old8Lang.Runtime;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 惰性/异步序列链的内置接收者类型与成员推导。
/// 补全、悬停、签名帮助和表达式类型推断共用 Runtime 的共享签名目录，避免编辑器再复制一份签名。
/// </summary>
public static class SequenceEditorSupport
{
    public const string LazyTypeName = "LazySequence";
    public const string AsyncTypeName = "AsyncSequence";
    public const string TaskTypeName = "Task";

    private const string SyntheticUri = "old8lang-internal://sequence";

    public static bool IsSequenceTypeName(string? typeName)
    {
        var normalized = TypeResolver.NormalizeTypeName(typeName);
        return normalized.Equals(LazyTypeName, StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals(AsyncTypeName, StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals(TaskTypeName, StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryResolveTypeSymbol(string? typeName, out SymbolInfo symbol)
    {
        var normalized = TypeResolver.NormalizeTypeName(typeName);
        if (normalized.Equals(LazyTypeName, StringComparison.OrdinalIgnoreCase))
        {
            symbol = BuildLazySymbol();
            return true;
        }

        if (normalized.Equals(AsyncTypeName, StringComparison.OrdinalIgnoreCase))
        {
            symbol = BuildAsyncSymbol();
            return true;
        }

        if (normalized.Equals(TaskTypeName, StringComparison.OrdinalIgnoreCase))
        {
            symbol = BuildTaskSymbol();
            return true;
        }

        if (normalized.Equals("list", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("array", StringComparison.OrdinalIgnoreCase))
        {
            symbol = BuildSequenceSourceSymbol(normalized.Equals("list", StringComparison.OrdinalIgnoreCase)
                ? "list"
                : "array");
            return true;
        }

        symbol = null!;
        return false;
    }

    public static string? InferMemberType(string? receiverType, string memberName)
    {
        if (string.IsNullOrWhiteSpace(receiverType))
        {
            return null;
        }

        var receiver = TypeResolver.NormalizeTypeName(receiverType);
        if (receiver.Equals(LazyTypeName, StringComparison.OrdinalIgnoreCase))
        {
            if (memberName.Equals("AsAsync", StringComparison.Ordinal))
            {
                return AsyncTypeName;
            }

            if (!LazySequenceCatalog.TryGet(memberName, out var operation))
            {
                return null;
            }

            return operation.ReturnShape switch
            {
                "LazySequence<T>" or "LazySequence<U>" => LazyTypeName,
                "List<T>" => "list",
                "bool" => "bool",
                "void" => "void",
                _ => "any"
            };
        }

        if (receiver.Equals(AsyncTypeName, StringComparison.OrdinalIgnoreCase))
        {
            if (!AsyncSequenceCatalog.TryGet(memberName, out var operation))
            {
                return null;
            }

            return operation.ReturnShape switch
            {
                "AsyncSequence<T>" or "AsyncSequence<U>" => AsyncTypeName,
                "Task<List<T>>" => "Task<List<T>>",
                "Task<void>" => "Task<void>",
                _ => "any"
            };
        }

        if (receiver.Equals("list", StringComparison.OrdinalIgnoreCase) ||
            receiver.Equals("array", StringComparison.OrdinalIgnoreCase))
        {
            return memberName switch
            {
                "AsLazy" => LazyTypeName,
                "AsAsync" => AsyncTypeName,
                _ => null
            };
        }

        return null;
    }

    public static string? AwaitResultType(string? awaitedType)
    {
        if (string.IsNullOrWhiteSpace(awaitedType))
        {
            return null;
        }

        var trimmed = awaitedType.Trim();
        if (!trimmed.StartsWith("Task<", StringComparison.OrdinalIgnoreCase) || !trimmed.EndsWith('>'))
        {
            return trimmed;
        }

        var inner = trimmed["Task<".Length..^1].Trim();
        if (inner.StartsWith("List<", StringComparison.OrdinalIgnoreCase) && inner.EndsWith('>'))
        {
            return "list";
        }

        return inner switch
        {
            "List<T>" => "list",
            "void" => "void",
            _ => inner
        };
    }

    private static SymbolInfo BuildLazySymbol()
    {
        var members = new Dictionary<string, SymbolInfo>(StringComparer.Ordinal);
        foreach (var operation in LazySequenceCatalog.All)
        {
            members[operation.Name] = BuildOperationMember(
                operation.Name,
                operation.ParameterNames,
                operation.IsTerminal,
                operation.ReturnShape,
                $"惰性序列操作（回调仅在消费时执行，可按来源重复消费）：{operation.Documentation}");
        }

        foreach (var operation in AsyncSequenceCatalog.All)
        {
            if (!operation.Name.Equals("AsAsync", StringComparison.Ordinal))
            {
                continue;
            }

            members[operation.Name] = BuildOperationMember(
                operation.Name,
                operation.ParameterNames,
                operation.IsTerminal,
                operation.ReturnShape,
                $"{operation.Documentation}；ToListAsync/ForEachAsync 返回 Task，需要显式 await");
        }

        return BuildTypeSymbol(LazyTypeName, members,
            "同步惰性序列 L<T>；惰性操作在消费时执行，重复来源可重复消费");
    }

    private static SymbolInfo BuildAsyncSymbol()
    {
        var members = new Dictionary<string, SymbolInfo>(StringComparer.Ordinal);
        foreach (var operation in AsyncSequenceCatalog.All)
        {
            var suffix = operation.Name is "ToListAsync" or "ForEachAsync"
                ? "需要显式 await。"
                : string.Empty;
            members[operation.Name] = BuildOperationMember(
                operation.Name,
                operation.ParameterNames,
                operation.IsTerminal,
                operation.ReturnShape,
                $"异步序列操作（每次消费创建独立会话，不隐式阻塞）：{operation.Documentation}。{suffix}");
        }

        return BuildTypeSymbol(AsyncTypeName, members,
            "异步序列 A<T>；终结操作返回 Task，需要显式 await");
    }

    private static SymbolInfo BuildTaskSymbol() =>
        BuildTypeSymbol(TaskTypeName, new Dictionary<string, SymbolInfo>(StringComparer.Ordinal),
            "Task<T>；使用 await 取得结果");

    private static SymbolInfo BuildSequenceSourceSymbol(string sourceType)
    {
        var members = new Dictionary<string, SymbolInfo>(StringComparer.Ordinal);
        foreach (var operation in LazySequenceCatalog.All)
        {
            if (operation.Name.Equals("AsLazy", StringComparison.Ordinal))
            {
                members[operation.Name] = BuildOperationMember(
                    operation.Name,
                    operation.ParameterNames,
                    operation.IsTerminal,
                    operation.ReturnShape,
                    $"{operation.Documentation}；惰性操作在消费时执行，重复来源可重复消费");
            }
        }

        foreach (var operation in AsyncSequenceCatalog.All)
        {
            if (operation.Name.Equals("AsAsync", StringComparison.Ordinal))
            {
                members[operation.Name] = BuildOperationMember(
                    operation.Name,
                    operation.ParameterNames,
                    operation.IsTerminal,
                    operation.ReturnShape,
                    $"{operation.Documentation}；ToListAsync/ForEachAsync 返回 Task，需要显式 await");
            }
        }

        return BuildTypeSymbol(sourceType, members, $"{sourceType} 可转换为惰性序列或异步序列");
    }

    private static SymbolInfo BuildOperationMember(
        string name,
        string[] parameterNames,
        bool isTerminal,
        string returnShape,
        string documentation)
    {
        var owner = BuildPlaceholderType();
        var parameters = parameterNames.Select(parameterName => new SymbolInfo
        {
            Name = parameterName,
            Kind = SymbolKind.Parameter,
            Type = InferParameterType(parameterName),
            Location = SyntheticLocation(owner),
            Parent = owner
        }).ToList();

        return new SymbolInfo
        {
            Name = name,
            Kind = SymbolKind.Method,
            Type = returnShape,
            Location = SyntheticLocation(owner),
            Documentation = isTerminal ? documentation : $"{documentation}；返回 {returnShape}",
            Parent = owner,
            Parameters = parameters
        };
    }

    private static string InferParameterType(string parameterName) => parameterName switch
    {
        "predicate" or "selector" or "action" or "callback" or "accumulator" => "function",
        "count" or "capacity" or "concurrency" => "int",
        "ordered" => "bool",
        "token" => "CancellationToken",
        _ => "any"
    };

    private static SymbolInfo BuildPlaceholderType() => new()
    {
        Name = "Sequence",
        Kind = SymbolKind.Class,
        Location = new SourceLocation { Uri = SyntheticUri, Line = 0, Column = 0 }
    };

    private static SymbolInfo BuildTypeSymbol(
        string name,
        Dictionary<string, SymbolInfo> members,
        string documentation)
    {
        var symbol = new SymbolInfo
        {
            Name = name,
            Kind = SymbolKind.Class,
            Location = new SourceLocation { Uri = SyntheticUri, Line = 0, Column = 0 },
            Documentation = documentation,
            Members = members
        };

        foreach (var member in members.Values)
        {
            member.Parent = symbol;
            foreach (var parameter in member.Parameters)
            {
                parameter.Parent = symbol;
            }
        }

        return symbol;
    }

    private static SourceLocation SyntheticLocation(SymbolInfo? parent)
    {
        _ = parent;
        return new SourceLocation { Uri = SyntheticUri, Line = 0, Column = 0 };
    }
}
