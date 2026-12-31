using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.LangParser;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void EmitWhile(CSharpSourceWriter writer, WhileStatement whileStatement)
    {
        var hasInvariants = whileStatement.Invariants.Count > 0;
        var skipExitCheck = $"__while_skip_exit_{_localCounter++}";
        writer.WriteLine("{");
        writer.Indent();
        PushScope();
        try
        {
            if (hasInvariants)
                writer.WriteLine($"bool {skipExitCheck} = true;");
            // 条件不含模式绑定与循环不变式时直接生成 while(条件)，便于 JIT 识别循环。
            var directCondition = _typedLowering && !hasInvariants &&
                                  !ContainsPatternCondition(whileStatement.Condition);
            writer.WriteLine(directCondition
                ? $"while ({EmitConditionExpression(whileStatement.Condition)})"
                : "while (true)");
            writer.WriteLine("{");
            writer.Indent();
            PushScope();
            try
            {
                EmitWhileInvariantChecks(writer, whileStatement);
                DeclarePatternBindings(writer, whileStatement.Condition, forceShadow: true);
                if (hasInvariants)
                    writer.WriteLine($"if (!({EmitConditionExpression(whileStatement.Condition)})) {{ {skipExitCheck} = true; break; }}");
                else if (!directCondition)
                    writer.WriteLine($"if (!({EmitConditionExpression(whileStatement.Condition)})) break;");
                if (hasInvariants)
                    writer.WriteLine($"{skipExitCheck} = false;");
                _loopDepth++;
                try
                {
                    EmitBody(writer, whileStatement.Block);
                }
                finally
                {
                    _loopDepth--;
                }
            }
            finally
            {
                PopScope();
                writer.Dedent();
                writer.WriteLine("}");
            }

            if (hasInvariants)
            {
                writer.WriteLine($"if (!{skipExitCheck})");
                writer.WriteLine("{");
                writer.Indent();
                EmitWhileInvariantChecks(writer, whileStatement);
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

    private void EmitWhileInvariantChecks(CSharpSourceWriter writer, WhileStatement whileStatement)
    {
        for (var index = 0; index < whileStatement.Invariants.Count; index++)
        {
            var clause = whileStatement.Invariants[index];
            writer.WriteLine(
                "global::Old8Lang.Runtime.Contracts.LoopInvariantRuntime.Check(" +
                $"() => {EmitLoopInvariantExpression(clause.Predicate)}, \"while\", {index + 1}, " +
                $"{CSharpLiteralEncoder.String(clause.Text)}, {PositionExpression(clause.Position)});");
        }
    }

    private string EmitLoopInvariantExpression(LangExpression expression)
    {
        const string runtime = "global::Old8Lang.Runtime.Contracts.LoopInvariantRuntime";
        const string tokens = "global::Old8Lang.LangParser.LangTokenType";
        switch (expression)
        {
            case ChainedComparisonExpression chain:
            {
                var operands = string.Join(", ", chain.Operands.Select(
                    operand => $"(global::System.Func<object?>)(() => {EmitLoopInvariantExpression(operand)})"));
                var operators = string.Join(", ",
                    chain.Operators.Select(op => $"{tokens}.{op}"));
                return $"{runtime}.CheckChained(new[] {{ {operators} }}, new global::System.Func<object?>[] {{ {operands} }})";
            }
            case Operation operation when operation.Left is null:
                return $"{runtime}.Unary({tokens}.{operation.Opera}, {EmitLoopInvariantExpression(operation.Right!)})";
            case Operation { Left: not null, Right: not null, Opera: Old8Lang.LangParser.LangTokenType.And } logical:
                return $"({runtime}.ToBool({EmitLoopInvariantExpression(logical.Left)}) && " +
                       $"{runtime}.ToBool({EmitLoopInvariantExpression(logical.Right)}))";
            case Operation { Left: not null, Right: not null, Opera: Old8Lang.LangParser.LangTokenType.Or } logical:
                return $"({runtime}.ToBool({EmitLoopInvariantExpression(logical.Left)}) || " +
                       $"{runtime}.ToBool({EmitLoopInvariantExpression(logical.Right)}))";
            case Operation operation:
                return $"{runtime}.Binary({tokens}.{operation.Opera}, " +
                       $"{EmitLoopInvariantExpression(operation.Left!)}, {EmitLoopInvariantExpression(operation.Right!)})";
            default:
                return EmitExpression(expression);
        }
    }
}
