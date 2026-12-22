using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>BindingResolver 的符号构造与位置比较辅助。</summary>
internal static class BindingResolverSymbolHelper
{
    internal static SymbolInfo CreateAliasSymbol(BindingResolver resolver, IndexedFile file, ModuleImportInfo import, ImportSpecifierInfo specifier)
    {
        SymbolInfo? export = null;
        var target = resolver.ResolveImport(file, import);
        if (target.TargetFile != null)
        {
            target.TargetFile.Symbols.TryGetValue(specifier.Name, out export);
        }

        return new SymbolInfo
        {
            Name = specifier.Alias,
            Kind = export?.Kind ?? SymbolKind.Variable,
            Type = export?.Type,
            Location = specifier.AliasLocation,
            Documentation = export?.Documentation ?? $"Imported from {import.ModuleName}",
            Parent = export?.Parent,
            AccessModifier = export?.AccessModifier ?? AccessModifier.Public,
            IsStatic = export?.IsStatic ?? false,
            BaseClassName = export?.BaseClassName,
            InterfaceNames = export?.InterfaceNames.ToList() ?? [],
            MixinNames = export?.MixinNames.ToList() ?? [],
            IsInterface = export?.IsInterface ?? false,
            IsAbstract = export?.IsAbstract ?? false,
            IsMixin = export?.IsMixin ?? false,
            HasExplicitTypeAnnotation = export?.HasExplicitTypeAnnotation ?? false,
            GenericParameters = export?.GenericParameters.ToList() ?? [],
            Parameters = export?.Parameters.ToList() ?? [],
            Members = export?.Members ?? new Dictionary<string, SymbolInfo>()
        };
    }

    internal static SymbolInfo CreateModuleAliasSymbol(IndexedFile file, ModuleImportInfo import)
    {
        _ = file;
        var bindingName = import.ModuleAlias ?? BindingResolver.GetPlainModuleBindingName(import) ?? string.Empty;
        var location = !string.IsNullOrEmpty(import.ModuleAlias)
            ? import.ModuleAliasLocation
            : import.ModuleNameLocation;
        return new SymbolInfo
        {
            Name = bindingName,
            // 与 SymbolTableBuilder 对模块别名的声明保持一致，确保声明位置可比较
            Kind = SymbolKind.Variable,
            Type = "module",
            ModuleName = import.ModuleName,
            Location = location,
            Documentation = $"Imported module: {import.ModuleName}"
        };
    }

    internal static bool IsDefinedInFile(IndexedFile file, SymbolInfo symbol)
    {
        return string.Equals(symbol.Location.Uri, file.Uri, StringComparison.Ordinal);
    }

    internal static ModuleImportInfo? FindImportAt(IndexedFile file, int line, int column)
    {
        foreach (var import in file.Imports)
        {
            if (!import.IsDynamic && import.ContainsPosition(line, column))
            {
                return import;
            }
        }

        return null;
    }

    internal static bool IsTokenAt(List<LangToken> tokens, int tokenIndex, SourceLocation location)
    {
        var token = tokens[tokenIndex];
        return token.Line - 1 == location.Line && token.Column == location.Column;
    }

    internal static bool IsModuleNameToken(IndexedFile file, int tokenIndex)
    {
        var token = file.Tokens[tokenIndex];
        var line = token.Line - 1;
        var column = token.Column;
        return file.Imports.Any(import =>
            import.ContainsPosition(line, column) &&
            import.ModuleNameLocation.Line == line &&
            import.ModuleNameLocation.Column == column);
    }

    internal static bool IsNamedArgumentKey(List<LangToken> tokens, int index)
    {
        if (index + 1 >= tokens.Count || tokens[index + 1].Type != LangTokenType.Colon || index == 0)
        {
            return false;
        }

        return tokens[index - 1].Type is LangTokenType.LeftParen or LangTokenType.LeftBrace or LangTokenType.Comma;
    }

    internal static bool IsLocalDeclarationAt(IndexedFile file, string name, int line, int column)
    {
        if (file.RootScope == null)
        {
            return false;
        }

        var innermost = file.RootScope.FindInnermostScope(line, column);
        for (var scope = innermost; scope != null; scope = scope.Parent)
        {
            foreach (var declaration in scope.AllDeclarations)
            {
                if (declaration.Name == name &&
                    declaration.Location.Line == line &&
                    declaration.Location.Column == column)
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static bool IsDeclarationAt(IndexedFile file, string name, int line, int column)
    {
        if (file.RootScope == null)
        {
            return false;
        }

        var innermost = file.RootScope.FindInnermostScope(line, column);
        for (var scope = innermost; scope != null; scope = scope.Parent)
        {
            foreach (var declaration in scope.AllDeclarations)
            {
                if (declaration.Name == name &&
                    declaration.Location.Line == line &&
                    declaration.Location.Column == column)
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static int FindTokenIndexAt(List<LangToken> tokens, int line, int column)
    {
        var targetLine = line + 1;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Line != targetLine)
            {
                continue;
            }

            var start = token.Column;
            var end = token.Column + Math.Max(0, token.Value.Length - 1);
            if (column >= start && column <= end)
            {
                return i;
            }
        }

        return -1;
    }

    internal static bool SameLocation(SourceLocation left, SourceLocation right)
    {
        return left.Uri == right.Uri && left.Line == right.Line && left.Column == right.Column;
    }

    internal static bool IsSameLocation(SourceLocation left, SourceLocation right)
    {
        return left.Uri == right.Uri && left.Line == right.Line && left.Column == right.Column;
    }

    internal static string NormalizeModuleName(string moduleName)
    {
        var normalized = moduleName.Replace('\\', '/').Trim();
        while (normalized.StartsWith("./", StringComparison.Ordinal))
        {
            normalized = normalized[2..];
        }

        return normalized;
    }
}
