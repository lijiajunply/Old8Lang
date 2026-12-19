using System.Reflection;
using Old8Lang.ModuleSystem.StandardLibrary;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 为无工程目标文件的标准库模块别名按运行时导出规则枚举成员：
/// 静态类使用公开静态方法/属性/字段（原名，与 Math.Sqrt 一致），普通类使用类型名。
/// </summary>
public static class StandardLibraryMemberCompletionProvider
{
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
                                          !method.ContainsGenericParameters))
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
                         .Where(property => property.CanRead))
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
