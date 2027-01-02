using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Execution;
using Old8Lang.LangParser;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private string EmitDictionaryLiteralWithSpreads(DictionaryLiteralExpression dictionary)
    {
        var id = _localCounter++;
        var needsAsync = _inAsyncFunction && dictionary.Items.Any(item => ContainsAwait(item switch
        {
            DictionaryKeyValueItem pair => pair.Key,
            DictionarySpreadItem spread => spread.Source,
            _ => null
        }) || dictionary.Items.Any(item => item is DictionaryKeyValueItem pair && ContainsAwait(pair.Value)));

        var writer = new CSharpSourceWriter();
        writer.WriteRaw(needsAsync
            ? "await ((global::System.Func<global::System.Threading.Tasks.Task<object?>>)(async () =>\n{\n"
            : "((global::System.Func<object?>)(() =>\n{\n");
        writer.Indent();
        var dictName = $"__dict_{id}";
        writer.WriteLine($"var {dictName} = global::Old8Lang.Execution.DictionaryConstructionRuntime.CreateObjectDictionary();");
        foreach (var item in dictionary.Items)
        {
            switch (item)
            {
                case DictionaryKeyValueItem pair:
                {
                    var keyName = $"__dict_{id}_k_{_localCounter++}";
                    var valueName = $"__dict_{id}_v_{_localCounter++}";
                    writer.WriteLine($"object? {keyName} = {EmitExpression(pair.Key)};");
                    writer.WriteLine($"object? {valueName} = {EmitExpression(pair.Value)};");
                    writer.WriteLine(
                        $"global::Old8Lang.Execution.DictionaryConstructionRuntime.SetObjectEntry(" +
                        $"{dictName}, {keyName}, {valueName}, {PositionExpression(pair.Position)});");
                    break;
                }
                case DictionarySpreadItem spread:
                {
                    var sourceName = $"__dict_{id}_s_{_localCounter++}";
                    writer.WriteLine($"object? {sourceName} = {EmitExpression(spread.Source)};");
                    writer.WriteLine(
                        $"global::Old8Lang.Execution.DictionaryConstructionRuntime.AppendObjectSpread(" +
                        $"{dictName}, {sourceName}, {PositionExpression(spread.Position)});");
                    break;
                }
            }
        }

        writer.WriteLine($"return {dictName};");
        writer.Dedent();
        writer.WriteLine("}))()");
        return writer.ToSource();
    }

    private string EmitDictionaryComprehension(DictionaryComprehensionExpression node)
    {
        var id = _localCounter++;
        var needsAsync = _inAsyncFunction && DictionaryComprehensionNeedsAwait(node);
        var writer = new CSharpSourceWriter();
        writer.WriteRaw(needsAsync
            ? "await ((global::System.Func<global::System.Threading.Tasks.Task<object?>>)(async () =>\n{\n"
            : "((global::System.Func<object?>)(() =>\n{\n");
        writer.Indent();
        var dictName = $"__dictcomp_{id}";
        writer.WriteLine($"var {dictName} = global::Old8Lang.Execution.DictionaryConstructionRuntime.CreateObjectDictionary();");
        PushPendingFunctionScope();
        try
        {
            EmitDictionaryComprehensionClause(writer, node, 0, dictName, id);
        }
        finally
        {
            PopPendingFunctionScope();
        }
        writer.WriteLine($"return {dictName};");
        writer.Dedent();
        writer.WriteLine("}))()");
        return writer.ToSource();
    }

    private void EmitDictionaryComprehensionClause(CSharpSourceWriter writer, DictionaryComprehensionExpression node,
        int clauseIndex, string dictName, int id)
    {
        if (clauseIndex == node.Clauses.Count)
        {
            var keyName = $"__dictcomp_{id}_k_{_localCounter++}";
            var valueName = $"__dictcomp_{id}_v_{_localCounter++}";
            var keyCode = EmitExpression(node.Key);
            var valueCode = EmitExpression(node.Value);
            FlushPendingFunctionsTo(writer);
            writer.WriteLine($"object? {keyName} = {keyCode};");
            writer.WriteLine($"object? {valueName} = {valueCode};");
            writer.WriteLine(
                $"global::Old8Lang.Execution.DictionaryConstructionRuntime.SetObjectEntry(" +
                $"{dictName}, {keyName}, {valueName}, {PositionExpression(node.Position)});");
            return;
        }

        var clause = node.Clauses[clauseIndex];
        var itemName = $"__dictcomp_{id}_item_{_localCounter++}";
        var bindingsName = $"__dictcomp_{id}_bind_{_localCounter++}";
        var iterableName = $"__dictcomp_{id}_iter_{_localCounter++}";
        writer.WriteLine($"var {iterableName} = {EmitExpression(clause.Iterable)};");
        FlushPendingFunctionsTo(writer);
        writer.WriteLine(
            $"foreach (var {itemName} in global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.Enumerate(" +
            $"{iterableName}, {PositionExpression(node.Position)}))");
        writer.WriteLine("{");
        writer.Indent();
        PushScope();
        try
        {
            var descriptor = "new object?[] { \"s\", " + EmitStructuralPatternDescriptor(clause.Pattern) + " }";
            writer.WriteLine(
                $"object?[]? {bindingsName} = global::Old8Lang.Runtime.IlSupport.IlPatternIntrinsics.TryMatch(" +
                $"{descriptor}, {itemName}, {_managerExpression});");
            writer.WriteLine($"if ({bindingsName} is null) continue;");
            writer.WriteLine("{");
            writer.Indent();
            PushScope();
            try
            {
                var names = StructuralPatternRuntime.CollectBindingNames(clause.Pattern);
                for (var index = 0; index < names.Length; index++)
                {
                    var slot = DeclareLocal(null, names[index]);
                    if (slot.HasDeletion)
                        writer.WriteLine($"bool {slot.AliveName} = true;");
                    writer.WriteLine($"object? {slot.CSharpName} = {bindingsName}[{index}];");
                }

                if (clause.Condition is not null)
                {
                    writer.WriteLine(
                        $"if (!global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool(" +
                        $"{EmitExpression(clause.Condition)}, {PositionExpression(clause.Condition.Position)})) continue;");
                }

                EmitDictionaryComprehensionClause(writer, node, clauseIndex + 1, dictName, id);
            }
            finally
            {
                PopScope();
                writer.Dedent();
                writer.WriteLine("}");
            }
        }
        finally
        {
            PopScope();
            writer.Dedent();
            writer.WriteLine("}");
        }
    }

    private static bool DictionaryComprehensionNeedsAwait(DictionaryComprehensionExpression node)
    {
        if (ContainsAwait(node.Key) || ContainsAwait(node.Value))
            return true;
        foreach (var clause in node.Clauses)
        {
            if (ContainsAwait(clause.Iterable) || (clause.Condition is not null && ContainsAwait(clause.Condition)))
                return true;
        }
        return false;
    }

    private string EmitChainedComparison(ChainedComparisonExpression node)
    {
        var id = _localCounter++;
        var needsAsync = _inAsyncFunction && node.Operands.Any(ContainsAwait);
        var writer = new CSharpSourceWriter();
        writer.WriteRaw(needsAsync
            ? "await ((global::System.Func<global::System.Threading.Tasks.Task<object?>>)(async () =>\n{\n"
            : "((global::System.Func<object?>)(() =>\n{\n");
        writer.Indent();
        var previousName = $"__chain_{id}_0";
        writer.WriteLine($"object? {previousName} = {EmitExpression(node.Operands[0])};");
        for (var index = 0; index < node.Operators.Count; index++)
        {
            var rightName = $"__chain_{id}_{index + 1}";
            writer.WriteLine($"object? {rightName} = {EmitExpression(node.Operands[index + 1])};");
            var compare = node.Operators[index] switch
            {
                LangTokenType.LessThan => "Less",
                LangTokenType.LessThanEquals => "LessEqual",
                LangTokenType.GreaterThan => "Greater",
                LangTokenType.GreaterThanEquals => "GreaterEqual",
                _ => throw Unsupported($"链式比较不支持运算符 {node.Operators[index]}", node.Position)
            };
            writer.WriteLine(
                $"if (!global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.{compare}({previousName}, {rightName}))");
            writer.WriteLine("    return false;");
            previousName = rightName;
        }

        writer.WriteLine("return true;");
        writer.Dedent();
        writer.WriteLine("}))()");
        return writer.ToSource();
    }
}
