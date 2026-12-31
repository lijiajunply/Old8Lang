using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private FunctionDecl? FindFunction(string name)
    {
        foreach (var scope in _functionScopes)
        {
            if (scope.TryGetValue(name, out var local)) return local;
        }

        return _topLevelFunctions.TryGetValue(name, out var global) && global.Count > 0 ? global[0] : null;
    }

    private IReadOnlyList<FunctionDecl> FindFunctions(string name)
    {
        foreach (var scope in _functionScopes)
        {
            if (scope.TryGetValue(name, out var local)) return [local];
        }

        return _topLevelFunctions.TryGetValue(name, out var global) ? global : [];
    }
}
