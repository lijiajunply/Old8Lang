using System.Collections.Concurrent;
using System.Reflection;
using Old8Lang.LanguageServer.Models;
using Old8Lang.ModuleSystem.StandardLibrary;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 为无工程目标文件的标准库模块别名按运行时导出规则枚举成员：
/// 静态类使用公开静态方法/属性/字段（原名，与 Math.Sqrt 一致），普通类使用类型名。
/// 同时把标准库导出的 CLR 类型按反射元数据转换为可补全、可做类型推断的合成符号。
/// </summary>
public static class StandardLibraryMemberCompletionProvider
{
    public const string SyntheticUri = "old8lang://stdlib";

    private static readonly ConcurrentDictionary<string, Type> KnownClrTypes = new(StringComparer.Ordinal);

    private static readonly HashSet<string> ObjectMethodNames = new(StringComparer.Ordinal)
    {
        "ToString", "Equals", "GetHashCode", "GetType",
        "ReferenceEquals", "Finalize", "MemberwiseClone"
    };

    public static List<CompletionItem>? Build(string? moduleName)
    {
        if (string.IsNullOrWhiteSpace(moduleName))
        {
            return null;
        }

        return Create(moduleName);
    }

    /// <summary>
    /// 推断模块成员访问（例如 Net.WebApiServer 或 Gui.State）得到的语言类型名。
    /// 无法从导出元数据证明时返回 null，不猜测成员或返回类型。
    /// </summary>
    public static string? ResolveModuleMemberTypeName(string? moduleName, string memberName)
    {
        if (string.IsNullOrWhiteSpace(moduleName) || string.IsNullOrEmpty(memberName))
        {
            return null;
        }

        var info = StandardLibraryRegistry.GetLibraryInfo(moduleName);
        if (info?.TypeConfigs is not { Count: > 0 } configs)
        {
            return null;
        }

        foreach (var config in configs)
        {
            var type = config.Type;
            if (!config.ImportStaticMembers || config.UseNativeStaticAny)
            {
                if (string.Equals(type.Name, memberName, StringComparison.Ordinal))
                {
                    return GetTypeName(type);
                }

                continue;
            }

            var method = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(candidate => !ObjectMethodNames.Contains(candidate.Name) &&
                                    !candidate.ContainsGenericParameters &&
                                    !candidate.IsSpecialName &&
                                    string.Equals(candidate.Name, memberName, StringComparison.Ordinal))
                .OrderBy(candidate => candidate.GetParameters().Length)
                .FirstOrDefault();
            if (method != null)
            {
                return MapClrTypeName(method.ReturnType);
            }

            var property = type.GetProperties(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(candidate => candidate.CanRead &&
                                             candidate.GetMethod is { IsPublic: true } &&
                                             candidate.GetIndexParameters().Length == 0 &&
                                             string.Equals(candidate.Name, memberName, StringComparison.Ordinal));
            if (property != null)
            {
                return MapClrTypeName(property.PropertyType);
            }

            var field = type.GetFields(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(candidate => string.Equals(candidate.Name, memberName, StringComparison.Ordinal));
            if (field != null)
            {
                return MapClrTypeName(field.FieldType);
            }
        }

        return null;
    }

    /// <summary>
    /// 按完整类型名或唯一简单名解析标准库导出类型，并依据公开反射元数据构造合成类符号。
    /// </summary>
    public static bool TryResolveTypeSymbol(string? typeName, out SymbolInfo symbol)
    {
        symbol = null!;
        if (string.IsNullOrWhiteSpace(typeName))
        {
            return false;
        }

        var normalized = TypeResolver.NormalizeTypeName(typeName);
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        if (KnownClrTypes.TryGetValue(normalized, out var knownType))
        {
            symbol = BuildTypeSymbol(knownType);
            return true;
        }

        var simpleMatches = new List<Type>();
        foreach (var libraryName in StandardLibraryRegistry.GetAllLibraryNames())
        {
            var info = StandardLibraryRegistry.GetLibraryInfo(libraryName);
            if (info?.TypeConfigs is not { Count: > 0 } configs)
            {
                continue;
            }

            foreach (var config in configs)
            {
                var type = config.Type;
                if (string.Equals(type.FullName, normalized, StringComparison.Ordinal))
                {
                    symbol = BuildTypeSymbol(type);
                    return true;
                }

                if (string.Equals(type.Name, normalized, StringComparison.Ordinal))
                {
                    simpleMatches.Add(type);
                }
            }
        }

        var distinctMatches = simpleMatches.Distinct().ToList();
        if (distinctMatches.Count == 1)
        {
            symbol = BuildTypeSymbol(distinctMatches[0]);
            return true;
        }

        return false;
    }

    private static List<CompletionItem> Create(string moduleName)
    {
        var info = StandardLibraryRegistry.GetLibraryInfo(moduleName);
        if (info?.TypeConfigs is not { Count: > 0 } configs)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<CompletionItem>();
        foreach (var config in configs)
        {
            var type = config.Type;
            if (!config.ImportStaticMembers)
            {
                AddItem(items, seen, new CompletionItem
                {
                    Label = type.Name,
                    Kind = CompletionItemKind.Class,
                    Detail = type.Name,
                    InsertText = type.Name
                });
                continue;
            }

            if (config.UseNativeStaticAny)
            {
                AddItem(items, seen, new CompletionItem
                {
                    Label = type.Name,
                    Kind = CompletionItemKind.Class,
                    Detail = type.Name,
                    InsertText = type.Name
                });
                continue;
            }

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                         .Where(method => !ObjectMethodNames.Contains(method.Name) &&
                                          !method.ContainsGenericParameters &&
                                          !method.IsSpecialName))
            {
                var parameters = string.Join(", ", method.GetParameters().Select(parameter =>
                    $"{parameter.ParameterType.Name} {parameter.Name}"));
                AddItem(items, seen, new CompletionItem
                {
                    Label = method.Name,
                    Kind = CompletionItemKind.Method,
                    Detail = $"{method.Name}({parameters}) -> {method.ReturnType.Name}",
                    InsertText = $"{method.Name}($0)",
                    InsertTextFormat = InsertTextFormat.Snippet
                });
            }

            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Static)
                         .Where(property => property.CanRead &&
                                            property.GetMethod is { IsPublic: true } &&
                                            property.GetIndexParameters().Length == 0))
            {
                AddItem(items, seen, new CompletionItem
                {
                    Label = property.Name,
                    Kind = CompletionItemKind.Property,
                    Detail = property.PropertyType.Name,
                    InsertText = property.Name
                });
            }

            foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                AddItem(items, seen, new CompletionItem
                {
                    Label = field.Name,
                    Kind = CompletionItemKind.Field,
                    Detail = field.FieldType.Name,
                    InsertText = field.Name
                });
            }
        }

        return items;
    }

    private static SymbolInfo BuildTypeSymbol(Type type)
    {
        var fullName = GetTypeName(type);
        var location = new SourceLocation
        {
            Uri = SyntheticUri,
            Line = 0,
            Column = 0,
            EndLine = 0,
            EndColumn = 0
        };
        var symbol = new SymbolInfo
        {
            Name = fullName,
            Kind = SymbolKind.Class,
            Type = fullName,
            Location = location,
            Documentation = $"标准库类型 {fullName}",
            IsSynthetic = true
        };

        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                     .Where(method => !ObjectMethodNames.Contains(method.Name) &&
                                      !method.ContainsGenericParameters &&
                                      !method.IsSpecialName))
        {
            if (symbol.Members.ContainsKey(method.Name))
            {
                continue;
            }

            var parameters = method.GetParameters()
                .Select((parameter, index) => new SymbolInfo
                {
                    Name = string.IsNullOrEmpty(parameter.Name) ? $"arg{index}" : parameter.Name,
                    Kind = SymbolKind.Parameter,
                    Type = MapClrTypeName(parameter.ParameterType) ?? parameter.ParameterType.Name,
                    Location = location,
                    HasDefaultValue = parameter.HasDefaultValue,
                    Parent = symbol
                })
                .ToList();
            var returnType = MapClrTypeName(method.ReturnType) ?? method.ReturnType.Name;
            symbol.Members[method.Name] = new SymbolInfo
            {
                Name = method.Name,
                Kind = SymbolKind.Method,
                Type = returnType,
                Location = location,
                IsStatic = method.IsStatic,
                AccessModifier = AccessModifier.Public,
                Parameters = parameters,
                Parent = symbol,
                Documentation = $"标准库成员 {fullName}.{method.Name}"
            };
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                     .Where(property => property.CanRead &&
                                        property.GetMethod is { IsPublic: true } &&
                                        property.GetIndexParameters().Length == 0))
        {
            if (symbol.Members.ContainsKey(property.Name))
            {
                continue;
            }

            symbol.Members[property.Name] = new SymbolInfo
            {
                Name = property.Name,
                Kind = SymbolKind.Property,
                Type = MapClrTypeName(property.PropertyType) ?? property.PropertyType.Name,
                Location = location,
                IsStatic = property.GetMethod?.IsStatic ?? false,
                AccessModifier = AccessModifier.Public,
                Parent = symbol,
                Documentation = $"标准库属性 {fullName}.{property.Name}"
            };
        }

        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            if (symbol.Members.ContainsKey(field.Name))
            {
                continue;
            }

            symbol.Members[field.Name] = new SymbolInfo
            {
                Name = field.Name,
                Kind = SymbolKind.Field,
                Type = MapClrTypeName(field.FieldType) ?? field.FieldType.Name,
                Location = location,
                IsStatic = field.IsStatic,
                AccessModifier = AccessModifier.Public,
                Parent = symbol,
                Documentation = $"标准库字段 {fullName}.{field.Name}"
            };
        }

        return symbol;
    }

    private static string GetTypeName(Type type) => type.FullName ?? type.Name;

    private static string? MapClrTypeName(Type type)
    {
        if (type == typeof(void)) return "void";
        if (type == typeof(bool)) return "bool";
        if (type == typeof(char)) return "char";
        if (type == typeof(string)) return "string";
        if (type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) || type == typeof(ushort) ||
            type == typeof(int) || type == typeof(uint) || type == typeof(long) || type == typeof(ulong))
        {
            return "int";
        }

        if (type == typeof(float) || type == typeof(double) || type == typeof(decimal)) return "double";
        if (type == typeof(object)) return null;
        if (type.IsArray) return "array";
        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(List<>) || definition == typeof(IEnumerable<>)) return "list";
            if (definition == typeof(Dictionary<,>)) return "dict";
            if (definition == typeof(Task<>)) return "task";
            return null;
        }

        if (type.IsEnum)
        {
            return null;
        }

        var fullName = GetTypeName(type);
        KnownClrTypes[fullName] = type;
        return fullName;
    }

    private static void AddItem(
        List<CompletionItem> items,
        HashSet<string> seen,
        CompletionItem item)
    {
        if (seen.Add(item.Label))
        {
            items.Add(item);
        }
    }
}
