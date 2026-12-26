using System.Collections.Immutable;

namespace Old8Lang.Tests.Conformance.Combinatorial.Random;

/// <summary>
/// 程序级缩小：删语句、展开语句块、删未用函数、用子表达式或字面量替换表达式、减小数值。
/// 候选程序须仍然有效并重现同一失败，反复进行直到不能再小。
/// </summary>
internal static class ProgramShrinker
{
    public static RandomProgram Shrink(RandomProgram program, Func<RandomProgram, bool> stillFails, int maxAttempts = 2_000)
    {
        var attempts = 0;
        while (true)
        {
            var smaller = Candidates(program)
                .Where(candidate => ProgramEvaluator.Evaluate(candidate) is not null)
                .TakeWhile(_ => attempts++ < maxAttempts)
                .FirstOrDefault(stillFails);
            if (smaller is null)
            {
                return program;
            }

            program = smaller;
        }
    }

    private static IEnumerable<RandomProgram> Candidates(RandomProgram program)
    {
        for (var i = 0; i < program.Functions.Length; i++)
        {
            yield return program with { Functions = program.Functions.RemoveAt(i) };
        }

        foreach (var body in Smaller(program.Body))
        {
            yield return program with { Body = body };
        }

        for (var i = 0; i < program.Functions.Length; i++)
        {
            var function = program.Functions[i];
            foreach (var body in Smaller(function.Body))
            {
                yield return program with { Functions = program.Functions.SetItem(i, function with { Body = body }) };
            }

            foreach (var result in Smaller(function.Result))
            {
                yield return program with { Functions = program.Functions.SetItem(i, function with { Result = result }) };
            }
        }
    }

    private static IEnumerable<ImmutableArray<Statement>> Smaller(ImmutableArray<Statement> statements)
    {
        // 先成半删除，再逐条删除，最后简化单条语句。
        for (var size = statements.Length / 2; size > 1; size /= 2)
        {
            for (var start = 0; start + size <= statements.Length; start += size)
            {
                yield return statements.RemoveRange(start, size);
            }
        }

        for (var i = 0; i < statements.Length; i++)
        {
            yield return statements.RemoveAt(i);
        }

        for (var i = 0; i < statements.Length; i++)
        {
            foreach (var replacement in Smaller(statements[i]))
            {
                yield return statements.RemoveAt(i).InsertRange(i, replacement);
            }
        }
    }

    private static IEnumerable<ImmutableArray<Statement>> Smaller(Statement statement)
    {
        switch (statement)
        {
            case Assign assign:
                foreach (var value in Smaller(assign.Value))
                {
                    yield return [assign with { Value = value }];
                }

                if (assign.Annotated)
                {
                    yield return [assign with { Annotated = false }];
                }

                break;
            case Print print:
                foreach (var value in Smaller(print.Value))
                {
                    yield return [new Print(value)];
                }

                break;
            case Branch branch:
                yield return branch.Then;
                yield return branch.Else;
                foreach (var then in Smaller(branch.Then))
                {
                    yield return [branch with { Then = then }];
                }

                foreach (var otherwise in Smaller(branch.Else))
                {
                    yield return [branch with { Else = otherwise }];
                }

                foreach (var condition in Smaller(branch.Condition))
                {
                    yield return [branch with { Condition = condition }];
                }

                break;
            case Repeat repeat:
                yield return repeat.Body;
                if (repeat.Count > 1)
                {
                    yield return [repeat with { Count = 1 }];
                    yield return [repeat with { Count = repeat.Count - 1 }];
                }

                foreach (var body in Smaller(repeat.Body))
                {
                    yield return [repeat with { Body = body }];
                }

                break;
            case Guard guard:
                yield return guard.Body;
                foreach (var body in Smaller(guard.Body))
                {
                    yield return [new Guard(body)];
                }

                break;
            case Accumulate accumulate:
                if (accumulate.Calls > 1)
                {
                    yield return [accumulate with { Calls = 1 }];
                }

                foreach (var step in Smaller(accumulate.Step))
                {
                    yield return [accumulate with { Step = step }];
                }

                break;
        }
    }

    private static IEnumerable<Expr> Smaller(Expr expression)
    {
        Expr[] children = [.. expression.Children];
        foreach (var child in children.Where(c => c.Type == expression.Type))
        {
            yield return child;
        }

        if (expression is not (IntLiteral or BoolLiteral or TextLiteral or ListLiteral))
        {
            yield return Simplest(expression.Type);
        }

        switch (expression)
        {
            case IntLiteral { Value: not 0 } literal:
                yield return new IntLiteral(0);
                if (literal.Value is not (1 or -1))
                {
                    yield return new IntLiteral(literal.Value / 2);
                }

                break;
            case TextLiteral { Value.Length: > 0 }:
                yield return new TextLiteral("");
                break;
            case ListLiteral { Items.Length: > 1 } list:
                yield return new ListLiteral([list.Items[0]]);
                break;
        }

        for (var i = 0; i < children.Length; i++)
        {
            foreach (var child in Smaller(children[i]))
            {
                Expr[] replaced = [.. children];
                replaced[i] = child;
                yield return expression.WithChildren(replaced);
            }
        }
    }

    private static Expr Simplest(ValueType type) => type switch
    {
        ValueType.Int => new IntLiteral(0),
        ValueType.Bool => new BoolLiteral(false),
        ValueType.Text => new TextLiteral(""),
        _ => new ListLiteral([new IntLiteral(0)])
    };
}
