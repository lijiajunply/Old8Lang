using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>语义模型导入/别名位置辅助：导入声明匹配、令牌位置与导入符号构造。</summary>
internal static class SemanticImportLocationHelpers
{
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

    internal static bool IsTokenAt(IReadOnlyList<LangToken> tokens, int tokenIndex, SourceLocation location)
    {
        var token = tokens[tokenIndex];
        return token.Line - 1 == location.Line && token.Column == location.Column;
    }

    internal static bool IsModuleAliasDeclaration(IndexedFile file, SourceLocation location)
    {
        return file.Imports.Any(import =>
            !string.IsNullOrEmpty(import.ModuleAlias) &&
            SameLocation(import.ModuleAliasLocation, location));
    }

    internal static bool SameLocation(SourceLocation left, SourceLocation right)
    {
        return left.Uri == right.Uri &&
               left.Line == right.Line &&
               left.Column == right.Column;
    }

    internal static SymbolInfo CreateAliasSymbol(
        ModuleImportInfo import,
        ImportSpecifierInfo specifier,
        SymbolInfo? export)
    {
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

    internal static SymbolInfo CreateModuleAliasSymbol(ModuleImportInfo import)
    {
        return new SymbolInfo
        {
            Name = import.ModuleAlias ?? string.Empty,
            Kind = SymbolKind.Variable,
            Type = "module",
            Location = import.ModuleAliasLocation,
            Documentation = $"Imported module: {import.ModuleName}"
        };
    }
}
