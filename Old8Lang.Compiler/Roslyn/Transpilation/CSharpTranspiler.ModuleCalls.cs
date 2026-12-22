using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void ValidateModuleAliasFunctionCall(
        ImportedModuleRef moduleRef,
        string functionName,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position)
    {
        if (arguments.Any(static argument => argument is SpreadElementExpression)) return;
        var moduleInfo = _imports.ImportedModules.Values.FirstOrDefault(candidate =>
            string.Equals(candidate.ModulePrefix, moduleRef.ModulePrefix, StringComparison.Ordinal));
        if (moduleInfo is null) return;
        var functions = new List<FunctionSyntax>();
        foreach (var statement in moduleInfo.Program.ImportStatements.Concat(moduleInfo.Program.OtherStatements))
        {
            switch (statement)
            {
                case FuncInit func when func.Id?.IdName == functionName:
                    functions.Add(func.Syntax);
                    break;
                case AsyncFuncInit asyncFunc when asyncFunc.Id?.IdName == functionName:
                    functions.Add(asyncFunc.Syntax);
                    break;
            }
        }

        if (functions.Count == 0) return;
        var total = arguments.Count + namedArguments.Count;
        if (functions.Any(function => AcceptsArgumentCount(function, total, arguments.Count, namedArguments)))
        {
            return;
        }

        var expected = string.Join(" | ", functions.Select(function =>
        {
            var parameters = string.Join(", ", function.Parameters.Select(parameter =>
                string.IsNullOrWhiteSpace(parameter.AssumptionType)
                    ? "object"
                    : NormalizeAnnotation(parameter.AssumptionType) ?? "object"));
            return $"({parameters})";
        }));
        var actual = string.Join(", ", arguments.Select(_ => "object"));
        throw new TypeError(position,
            $"模块函数 '{functionName}' 没有接受实参 ({actual}) 的重载；该模块导出的签名：{expected}");
    }

    private static bool AcceptsArgumentCount(
        FunctionSyntax function,
        int total,
        int positionalCount,
        IReadOnlyList<NamedArgument> namedArguments)
    {
        var parameters = function.Parameters;
        if (parameters.Any(static parameter => parameter.IsParams)) return true;
        var namedNames = namedArguments.Select(static argument => argument.Name)
            .ToHashSet(StringComparer.Ordinal);
        var parameterNames = parameters.Select(static parameter => parameter.IdName)
            .ToHashSet(StringComparer.Ordinal);
        if (namedNames.Any(name => !parameterNames.Contains(name))) return false;
        var required = 0;
        for (var i = 0; i < parameters.Count; i++)
        {
            var provided = i < positionalCount || namedNames.Contains(parameters[i].IdName);
            if (!provided && !HasRealDefaultValue(parameters[i])) required++;
        }

        if (positionalCount > parameters.Count) return false;
        return total >= required && total <= parameters.Count;
    }
}
