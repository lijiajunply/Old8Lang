using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.Execution;

namespace Old8Lang.Semantic;

internal sealed partial class StaticSemanticAnalyzer
{
    private void RecordFunctionFact(FunctionSyntax syntax, string name, string? symbolIdentity, string? owner)
    {
        // ResultPrelude 注入的内置类方法/异步辅助函数不属于用户源码声明；
        // 解析器合成的属性访问器与记录方法也没有对应用户函数体，均不能写入函数结构事实。
        if (string.Equals(syntax.Position.FileName, ResultPrelude.FileName, StringComparison.Ordinal) ||
            string.Equals(syntax.Id?.Position.FileName, ResultPrelude.FileName, StringComparison.Ordinal) ||
            syntax.Body.IsSynthesized)
        {
            return;
        }

        if (!_recordedFunctionFactSyntaxes.Add(syntax)) return;
        var position = syntax.Position;
        if (position.Line <= 0) position = syntax.Id?.Position ?? position;
        var line = Math.Max(1, position.Line);
        var column = Math.Max(0, position.Column);
        var endColumn = column + Math.Max(1, name.Length);
        _functionFacts.Add(new StaticFunctionAnalysisFact(
            _uri,
            name,
            line,
            column,
            line,
            endColumn,
            symbolIdentity,
            syntax.IsAsync,
            StaticFunctionSyntaxFacts.ContainsYield(syntax.Body),
            owner));
    }

    /// <summary>类体中未包装成 ClassFuncInitStatement 的异步/普通方法声明也要登记结构事实。</summary>
    private void RecordRawClassMethodFacts(IEnumerable<OldStatement> classStatements, string className)
    {
        foreach (var statement in classStatements)
        {
            FunctionSyntax? syntax = statement switch
            {
                AsyncFuncInit asyncMethod when asyncMethod.Id is not null => asyncMethod.Syntax,
                FuncInit rawMethod when rawMethod.Id is not null => rawMethod.Syntax,
                _ => null
            };
            if (syntax?.Id is null) continue;
            var name = syntax.Id.IdName;
            RecordFunctionFact(syntax, name,
                BindingIdentity(name, syntax.Id.Position, $"{_uri}#{className}.{name}", "Function"),
                className);
        }
    }

    private List<StaticFunctionAnalysisFact> BuildFunctionFacts() =>
        [.. _functionFacts
            .OrderBy(fact => fact.Line)
            .ThenBy(fact => fact.Column)
            .ThenBy(fact => fact.Name, StringComparer.Ordinal)
            .ThenBy(fact => fact.SymbolIdentity ?? string.Empty, StringComparer.Ordinal)];
}
