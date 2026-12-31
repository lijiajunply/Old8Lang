using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Compiler.Roslyn.Infrastructure;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private string EmitListComprehension(ListComprehension node)
    {
        var id = _localCounter++;
        var writer = new CSharpSourceWriter();
        var needsAsync = _inAsyncFunction && ListComprehensionNeedsAwait(node);
        writer.WriteRaw(needsAsync
            ? "await ((global::System.Func<global::System.Threading.Tasks.Task<object?>>)(async () =>\n{\n"
            : "((global::System.Func<object?>)(() =>\n{\n");
        writer.Indent();
        var listName = $"__comp_{id}_list";
        writer.WriteLine($"var {listName} = new global::System.Collections.Generic.List<object?>();");
        PushPendingFunctionScope();
        try
        {
            EmitComprehensionLoop(writer, node, node.Expression, listName, id);
        }
        finally
        {
            PopPendingFunctionScope();
        }
        writer.WriteLine($"return {listName};");
        writer.Dedent();
        writer.WriteLine("}))()");
        return writer.ToSource();
    }

    private void EmitComprehensionLoop(CSharpSourceWriter writer, ListComprehension loop,
        LangExpression projection, string listName, int id)
    {
        var itemName = $"__comp_{id}_item_{_localCounter++}";
        var iterableName = $"__comp_{id}_iter_{_localCounter++}";
        writer.WriteLine($"var {iterableName} = {EmitExpression(loop.Iterable)};");
        FlushPendingFunctionsTo(writer);
        writer.WriteLine(
            $"foreach (var {itemName} in global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.Enumerate(" +
            $"{iterableName}, {PositionExpression(loop.Position)}))");
        writer.WriteLine("{");
        writer.Indent();
        PushScope();
        try
        {
            var slot = DeclareLocal(null, loop.Variable.IdName);
            if (slot.HasDeletion) writer.WriteLine($"bool {slot.AliveName} = true;");
            writer.WriteLine($"object? {slot.CSharpName} = {itemName};");
            var hasCondition = loop.Condition is not null;
            if (hasCondition)
            {
                var conditionName = $"__comp_{id}_cond_{_localCounter++}";
                writer.WriteLine($"var {conditionName} = {EmitExpression(loop.Condition!)};");
                FlushPendingFunctionsTo(writer);
                writer.WriteLine(
                    $"if (global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool(" +
                    $"{conditionName}, {PositionExpression(loop.Condition!.Position)}))");
                writer.WriteLine("{");
                writer.Indent();
            }

            if (loop.NestedLoops is { Count: > 0 })
            {
                foreach (var nested in loop.NestedLoops)
                {
                    EmitComprehensionLoop(writer, nested, projection, listName, id);
                }
            }
            else
            {
                var projectionCode = EmitExpression(projection);
                FlushPendingFunctionsTo(writer);
                writer.WriteLine($"{listName}.Add({projectionCode});");
            }

            if (hasCondition)
            {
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

    private static bool ListComprehensionNeedsAwait(ListComprehension node)
    {
        if (ContainsAwait(node.Iterable) || ContainsAwait(node.Condition) || ContainsAwait(node.Expression))
        {
            return true;
        }

        return node.NestedLoops is { Count: > 0 } && node.NestedLoops.Any(ListComprehensionNeedsAwait);
    }

    private string EmitLazyComprehension(LazyComprehension node)
    {
        var loops = node.Flatten();
        var outer = EmitExpression(node.Iterable);
        var providers = new List<string>(loops.Count);
        for (var index = 0; index < loops.Count; index++)
        {
            providers.Add(index == 0 ? "null" : EmitLazyLambda(loops[index].Iterable, loops, index));
        }

        var conditions = loops.Select((loop, index) => loop.Condition is null
            ? "null"
            : EmitLazyLambda(loop.Condition, loops, index + 1)).ToList();
        var projection = EmitLazyLambda(node.Expression, loops, loops.Count);
        return "global::Old8Lang.Runtime.NativeLazySequenceRuntime.CreateComprehension(" +
               $"{outer}, new object?[] {{ {string.Join(", ", providers)} }}, " +
               $"new object?[] {{ {string.Join(", ", conditions)} }}, {projection})";
    }

    private string EmitLazyLambda(LangExpression expression, List<LazyComprehension> loops, int parameterCount)
    {
        PushScope();
        try
        {
            var parameterNames = new List<string>(parameterCount);
            for (var index = 0; index < parameterCount; index++)
            {
                var slot = DeclareLocal(null, loops[index].Variable.IdName);
                parameterNames.Add(slot.CSharpName);
            }

            var body = EmitExpression(expression);
            var functionType = parameterCount == 0
                ? "global::System.Func<object?>"
                : $"global::System.Func<{string.Join(", ", Enumerable.Repeat("object?", parameterCount))}, object?>";
            var parameters = string.Join(", ", parameterNames.Select(name => $"object? {name}"));
            return $"({functionType})(({parameters}) => {body})";
        }
        finally
        {
            PopScope();
        }
    }
}
