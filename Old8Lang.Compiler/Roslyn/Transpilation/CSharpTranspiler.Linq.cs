using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.Compiler.Roslyn.Infrastructure;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private string EmitLinqExpression(LinqExpression expression)
    {
        var id = _localCounter++;
        var writer = new CSharpSourceWriter();
        writer.WriteRaw("((global::System.Func<object?>)(() =>\n{\n");
        writer.Indent();
        var rows = $"__linq_{id}_rows";
        writer.WriteLine(
            $"var {rows} = new global::System.Collections.Generic.List<global::System.Collections.Generic.Dictionary<string, object?>>();");
        var item = $"__linq_{id}_item";
        writer.WriteLine(
            $"foreach (var {item} in global::Old8Lang.Runtime.IlSupport.IlLinqIntrinsics.EnumerateSource(" +
            $"{EmitExpression(expression.FromClause.DataSource)}, {PositionExpression(expression.FromClause.Position)}))");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine(
            $"{rows}.Add(new global::System.Collections.Generic.Dictionary<string, object?>(global::System.StringComparer.Ordinal) " +
            $"{{ [{CSharpLiteralEncoder.String(expression.FromClause.RangeVariable)}] = {item} }});");
        writer.Dedent();
        writer.WriteLine("}");
        var result = EmitLinqPipeline(writer, rows, expression.BodyClauses, expression.TerminationClause,
            expression.Continuation, [expression.FromClause.RangeVariable], id);
        writer.WriteLine($"return {result};");
        writer.Dedent();
        writer.WriteLine("}))()");
        return writer.ToSource();
    }

    private string EmitLinqPipeline(CSharpSourceWriter writer, string rows,
        List<LinqClause> bodyClauses, LinqClause termination, QueryContinuation? continuation,
        List<string> variables, int id)
    {
        var vars = new List<string>(variables);
        EmitLinqClauses(writer, rows, bodyClauses, vars, id);
        var result = $"__linq_{id}_result_{_localCounter++}";
        writer.WriteLine($"var {result} = new global::System.Collections.Generic.List<object?>();");
        EmitLinqTermination(writer, rows, termination, vars, result);
        if (continuation is null) return result;
        var continuationRows = $"__linq_{id}_cont_rows_{_localCounter++}";
        writer.WriteLine(
            $"var {continuationRows} = new global::System.Collections.Generic.List<global::System.Collections.Generic.Dictionary<string, object?>>();");
        var contItem = $"__linq_{id}_cont_item_{_localCounter++}";
        writer.WriteLine($"foreach (var {contItem} in {result})");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine(
            $"{continuationRows}.Add(new global::System.Collections.Generic.Dictionary<string, object?>(global::System.StringComparer.Ordinal) " +
            $"{{ [{CSharpLiteralEncoder.String(continuation.Variable)}] = {contItem} }});");
        writer.Dedent();
        writer.WriteLine("}");
        return EmitLinqPipeline(writer, continuationRows, continuation.BodyClauses,
            continuation.TerminationClause, continuation.Continuation, [continuation.Variable], id);
    }

    private void EmitLinqClauses(CSharpSourceWriter writer, string rows, List<LinqClause> clauses,
        List<string> variables, int id)
    {
        foreach (var clause in clauses)
        {
            switch (clause)
            {
                case LetClause letClause:
                    writer.WriteLine($"foreach (var __linq_row in {rows})");
                    writer.WriteLine("{");
                    writer.Indent();
                    var letValue = EmitWithRowScope(variables, "__linq_row",
                        () => EmitExpression(letClause.Expression));
                    writer.WriteLine($"__linq_row[{CSharpLiteralEncoder.String(letClause.Variable)}] = {letValue};");
                    writer.Dedent();
                    writer.WriteLine("}");
                    if (!variables.Contains(letClause.Variable)) variables.Add(letClause.Variable);
                    break;

                case WhereClause whereClause:
                {
                    var filtered = $"__linq_{id}_filtered_{_localCounter++}";
                    writer.WriteLine(
                        $"var {filtered} = new global::System.Collections.Generic.List<global::System.Collections.Generic.Dictionary<string, object?>>();");
                    writer.WriteLine($"foreach (var __linq_row in {rows})");
                    writer.WriteLine("{");
                    writer.Indent();
                    var condition = EmitWithRowScope(variables, "__linq_row",
                        () => EmitExpression(whereClause.Condition));
                    writer.WriteLine(
                        $"if (global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool({condition})) {filtered}.Add(__linq_row);");
                    writer.Dedent();
                    writer.WriteLine("}");
                    writer.WriteLine($"{rows} = {filtered};");
                    break;
                }

                case OrderByClause orderByClause:
                    if (orderByClause.Orderings.Count == 0) break;
                    var keyLambda = EmitRowLambda(variables, () =>
                    {
                        var keys = orderByClause.Orderings.Select(ordering => EmitExpression(ordering.KeyExpression));
                        return $"new object?[] {{ {string.Join(", ", keys)} }}";
                    });
                    var ascending = orderByClause.Orderings.Select(ordering => ordering.IsAscending ? "true" : "false");
                    writer.WriteLine(
                        $"{rows} = global::Old8Lang.Runtime.IlSupport.IlLinqIntrinsics.OrderRows(" +
                        $"{rows}, {keyLambda}, new bool[] {{ {string.Join(", ", ascending)} }});");
                    break;

                case JoinClause joinClause:
                    EmitLinqJoin(writer, rows, joinClause, variables, id);
                    break;
            }
        }
    }

    private void EmitLinqJoin(CSharpSourceWriter writer, string rows, JoinClause joinClause,
        List<string> variables, int id)
    {
        var joined = $"__linq_{id}_joined_{_localCounter++}";
        writer.WriteLine(
            $"var {joined} = new global::System.Collections.Generic.List<global::System.Collections.Generic.Dictionary<string, object?>>();");
        writer.WriteLine($"foreach (var __linq_row in {rows})");
        writer.WriteLine("{");
        writer.Indent();
        var innerSource = EmitWithRowScope(variables, "__linq_row",
            () => EmitExpression(joinClause.InnerDataSource));
        var outerKey = EmitWithRowScope(variables, "__linq_row",
            () => EmitExpression(joinClause.OuterKeyExpression));
        writer.WriteLine($"var __linq_outer_key = {outerKey};");
        writer.WriteLine("var __linq_matches = new global::System.Collections.Generic.List<object?>();");
        writer.WriteLine(
            $"foreach (var __linq_inner in global::Old8Lang.Runtime.IlSupport.IlLinqIntrinsics.EnumerateSource(" +
            $"{innerSource}, {PositionExpression(joinClause.Position)}))");
        writer.WriteLine("{");
        writer.Indent();
        var innerKey = EmitWithRowAndInnerScope(variables, "__linq_row", joinClause.RangeVariable, "__linq_inner",
            () => EmitExpression(joinClause.InnerKeyExpression));
        writer.WriteLine("if (global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.Equal(__linq_outer_key, " + innerKey + "))");
        writer.WriteLine("{");
        writer.Indent();
        if (joinClause.IsGroupJoin && joinClause.GroupVariable is not null)
        {
            writer.WriteLine("__linq_matches.Add(__linq_inner);");
        }
        else
        {
            writer.WriteLine(
                "var __linq_copy = new global::System.Collections.Generic.Dictionary<string, object?>(__linq_row, global::System.StringComparer.Ordinal);");
            writer.WriteLine($"__linq_copy[{CSharpLiteralEncoder.String(joinClause.RangeVariable)}] = __linq_inner;");
            writer.WriteLine($"{joined}.Add(__linq_copy);");
        }

        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
        if (joinClause.IsGroupJoin && joinClause.GroupVariable is not null)
        {
            writer.WriteLine(
                "var __linq_group_row = new global::System.Collections.Generic.Dictionary<string, object?>(__linq_row, global::System.StringComparer.Ordinal);");
            writer.WriteLine($"__linq_group_row[{CSharpLiteralEncoder.String(joinClause.GroupVariable)}] = __linq_matches;");
            writer.WriteLine($"{joined}.Add(__linq_group_row);");
            if (!variables.Contains(joinClause.GroupVariable)) variables.Add(joinClause.GroupVariable);
        }
        else if (!variables.Contains(joinClause.RangeVariable))
        {
            variables.Add(joinClause.RangeVariable);
        }

        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine($"{rows} = {joined};");
    }

    private void EmitLinqTermination(CSharpSourceWriter writer, string rows, LinqClause termination,
        List<string> variables, string result)
    {
        switch (termination)
        {
            case SelectClause selectClause:
                writer.WriteLine($"foreach (var __linq_row in {rows})");
                writer.WriteLine("{");
                writer.Indent();
                var projection = EmitWithRowScope(variables, "__linq_row",
                    () => EmitExpression(selectClause.Projection));
                writer.WriteLine($"{result}.Add({projection});");
                writer.Dedent();
                writer.WriteLine("}");
                break;

            case GroupByClause groupBy:
                var keyLambda = EmitRowLambda(variables, () => EmitExpression(groupBy.KeyExpression));
                var elementLambda = EmitRowLambda(variables, () => EmitExpression(groupBy.ElementExpression));
                writer.WriteLine(
                    $"{result} = global::Old8Lang.Runtime.IlSupport.IlLinqIntrinsics.GroupRows({rows}, {keyLambda}, {elementLambda});");
                break;
        }
    }

    private string EmitWithRowScope(List<string> variables, string rowParameter, Func<string> emit)
    {
        PushScope();
        try
        {
            foreach (var variable in variables)
            {
                _scopes.Peek()[variable] = new LocalSlot(
                    $"((object?){rowParameter}[{CSharpLiteralEncoder.String(variable)}])", false, string.Empty);
            }

            return emit();
        }
        finally
        {
            PopScope();
        }
    }

    private string EmitWithRowAndInnerScope(List<string> variables, string rowParameter,
        string innerVariable, string innerParameter, Func<string> emit)
    {
        PushScope();
        try
        {
            foreach (var variable in variables)
            {
                _scopes.Peek()[variable] = new LocalSlot(
                    $"((object?){rowParameter}[{CSharpLiteralEncoder.String(variable)}])", false, string.Empty);
            }

            _scopes.Peek()[innerVariable] = new LocalSlot(
                $"((object?){innerParameter})", false, string.Empty);
            return emit();
        }
        finally
        {
            PopScope();
        }
    }

    private string EmitRowLambda(List<string> variables, Func<string> emit)
    {
        var parameter = "__linq_lambda_row_" + _localCounter++;
        PushScope();
        try
        {
            foreach (var variable in variables)
            {
                _scopes.Peek()[variable] = new LocalSlot(
                    $"((object?){parameter}[{CSharpLiteralEncoder.String(variable)}])", false, string.Empty);
            }

            var body = emit();
            return $"(global::System.Collections.Generic.Dictionary<string, object?> {parameter}) => {body}";
        }
        finally
        {
            PopScope();
        }
    }
}
