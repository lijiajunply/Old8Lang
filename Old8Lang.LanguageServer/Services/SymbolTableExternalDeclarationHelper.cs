using Old8Lang.AST.Statement;
using Old8Lang.LanguageServer.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// SymbolTableBuilder 的 native / extern / import 声明符号注册辅助类。
/// </summary>
internal static class SymbolTableExternalDeclarationHelper
{
    public static void VisitNativeStatement(string uri, NativeStatement nativeStatement, SymbolScope scope)
    {
        var methodName = nativeStatement.MethodName;
        var nativeName = nativeStatement.NativeName;
        var funcSyntax = nativeStatement.Function;
        var className = nativeStatement.ClassName;

        if (!string.IsNullOrEmpty(methodName))
        {
            var functionName = !string.IsNullOrEmpty(nativeName) ? nativeName : methodName;

            string funcSignature;
            if (funcSyntax?.Id != null)
            {
                var paramList = funcSyntax.Parameters.Count > 0
                    ? string.Join(", ",
                        funcSyntax.Parameters.Select(p =>
                            $"{p.IdName}{(string.IsNullOrEmpty(p.AssumptionType) ? "" : ":" + p.AssumptionType)}"))
                    : "";
                var returnType = string.IsNullOrEmpty(funcSyntax.Id.AssumptionType) ? "void" : funcSyntax.Id.AssumptionType;
                funcSignature = $"native func {functionName}({paramList}):{returnType}";
            }
            else
            {
                funcSignature = $"native func {functionName}(...)";
            }

            var location = SymbolTableRangeAndDocHelper.CreateLocation(uri, nativeStatement.NamePosition, functionName.Length, nativeStatement.Position);

            scope.Declare(new SymbolInfo
            {
                Name = functionName,
                Kind = SymbolKind.Function,
                Type = funcSignature,
                Location = location,
                Documentation = $"Native function from {className}"
            });
        }
        else if (!string.IsNullOrEmpty(nativeStatement.ClassAlias) || !string.IsNullOrEmpty(nativeStatement.ClassName))
        {
            var name = !string.IsNullOrEmpty(nativeStatement.ClassAlias)
                ? nativeStatement.ClassAlias
                : nativeStatement.ClassName;
            var location = SymbolTableRangeAndDocHelper.CreateLocation(uri, nativeStatement.NamePosition, name.Length, nativeStatement.Position);
            scope.Declare(new SymbolInfo
            {
                Name = name,
                Kind = SymbolKind.Class,
                Type = $"native class {nativeStatement.ClassName}",
                Location = location,
                Documentation = $"Native class from {nativeStatement.DllName}"
            });
        }
    }

    public static void VisitExternStatement(string uri, ExternStatement externStatement, SymbolScope scope)
    {
        foreach (var func in externStatement.Functions)
        {
            var functionName = func.Alias ?? func.FunctionName;

            string funcSignature;
            var paramSymbols = new List<SymbolInfo>();
            if (func.FunctionSignature != null)
            {
                var funcSyntax = func.FunctionSignature.Syntax;
                var paramList = funcSyntax.Parameters.Count > 0
                    ? string.Join(", ",
                        funcSyntax.Parameters.Select(p =>
                            $"{p.IdName}{(string.IsNullOrEmpty(p.AssumptionType) ? "" : ":" + p.AssumptionType)}"))
                    : "";
                var returnType = string.IsNullOrEmpty(funcSyntax.Id?.AssumptionType) ? "void" : funcSyntax.Id!.AssumptionType;
                funcSignature = $"extern func {functionName}({paramList}):{returnType}";

                foreach (var p in funcSyntax.Parameters)
                {
                    paramSymbols.Add(new SymbolInfo
                    {
                        Name = p.IdName,
                        Kind = SymbolKind.Parameter,
                        Type = string.IsNullOrEmpty(p.AssumptionType) ? "var" : p.AssumptionType,
                        Location = SymbolTableRangeAndDocHelper.CreateLocation(uri, p.Position, p.IdName.Length, externStatement.Position),
                        HasExplicitTypeAnnotation = !string.IsNullOrEmpty(p.AssumptionType),
                        HasDefaultValue = p.DefaultValue != null,
                        IsParams = p.IsParams
                    });
                }
            }
            else
            {
                funcSignature = $"extern func {functionName}(...)";
            }

            var location = SymbolTableRangeAndDocHelper.CreateLocation(uri, func.NamePosition, functionName.Length, externStatement.Position);

            var symbol = new SymbolInfo
            {
                Name = functionName,
                Kind = SymbolKind.Function,
                Type = funcSignature,
                Location = location,
                Documentation = "External function",
                Parameters = paramSymbols
            };
            foreach (var p in paramSymbols) p.Parent = symbol;

            scope.Declare(symbol);
        }
    }

    public static void VisitImportStatement(string uri, ImportStatement importStatement, SymbolScope scope)
    {
        var moduleAlias = importStatement.GetModuleAlias();
        var importString = importStatement.GetImportString();
        var moduleName = importString.Trim('"');

        if (!string.IsNullOrEmpty(moduleAlias))
        {
            var location = SymbolTableRangeAndDocHelper.CreateLocation(uri, importStatement.ModuleAliasPosition, moduleAlias.Length, importStatement.Position);

            scope.Declare(new SymbolInfo
            {
                Name = moduleAlias,
                Kind = SymbolKind.Variable,
                Type = "module",
                ModuleName = moduleName,
                Location = location,
                Documentation = $"Imported module: {importString}"
            });
            return;
        }

        if (importStatement.IsSelective ||
            importStatement.IsDynamicImport ||
            importStatement.GetFromClause() ||
            importStatement.IsLazy ||
            ModuleSystem.StandardLibrary.StandardLibraryRegistry.GetLibraryInfo(moduleName) is null)
        {
            return;
        }

        var implicitModuleName = Path.GetFileNameWithoutExtension(moduleName);
        if (string.IsNullOrEmpty(implicitModuleName) || !IsValidModuleBindingName(implicitModuleName))
        {
            return;
        }

        var implicitLocation = SymbolTableRangeAndDocHelper.CreateLocation(
            uri,
            importStatement.ModuleNamePosition,
            moduleName.Length,
            importStatement.Position);
        scope.Declare(new SymbolInfo
        {
            Name = implicitModuleName,
            Kind = SymbolKind.Variable,
            Type = "module",
            ModuleName = moduleName,
            Location = implicitLocation,
            Documentation = $"Imported module: {importString}"
        });
    }

    private static bool IsValidModuleBindingName(string name)
    {
        if (string.IsNullOrEmpty(name) || !(char.IsLetter(name[0]) || name[0] == '_'))
        {
            return false;
        }

        return name.All(character => char.IsLetterOrDigit(character) || character == '_');
    }
}
