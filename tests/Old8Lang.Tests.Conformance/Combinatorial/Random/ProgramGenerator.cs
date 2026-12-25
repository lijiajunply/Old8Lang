using System.Collections.Immutable;

namespace Old8Lang.Tests.Conformance.Combinatorial.Random;

/// <summary>按类型生成合法程序。同一种子在任何平台得到同一程序，因此不使用 <c>System.Random</c>。</summary>
internal sealed class ProgramGenerator
{
    // 溢出与除零边界的整数出现得足够频繁，不回避这些情况。
    private static readonly int[] Interesting = [0, 1, -1, 2, 7, -7, 46341, 65536, int.MaxValue, int.MinValue + 1];

    private readonly List<Function> _functions = [];
    private ulong _state;
    private int _names;

    private ProgramGenerator(int seed) => _state = unchecked((ulong)seed * 0x9E3779B97F4A7C15UL + 0x1234567UL);

    public static RandomProgram Generate(int seed)
    {
        for (var attempt = 0; ; attempt++)
        {
            // 步数过多或没有输出的程序换一个派生种子重试，结果仍只取决于 seed。
            var program = new ProgramGenerator(unchecked(seed + attempt * 1_000_003)).Program();
            if (ProgramEvaluator.Evaluate(program) is not null)
            {
                return program;
            }
        }
    }

    private int Next(int maxExclusive)
    {
        _state += 0x9E3779B97F4A7C15UL;
        var z = _state;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return (int)((z ^ (z >> 31)) % (ulong)maxExclusive);
    }

    private T Pick<T>(IReadOnlyList<T> items) => items[Next(items.Count)];

    private string Name(string prefix) => prefix + ++_names;

    private RandomProgram Program()
    {
        var count = 1 + Next(2);
        for (var i = 0; i < count; i++)
        {
            Variable[] parameters = [new(Name("p"), ValueType.Int), new(Name("p"), Pick<ValueType>([ValueType.Int, ValueType.Text, ValueType.Bool]))];
            var visible = parameters.ToList();
            var body = Statements(visible, 1 + Next(2), 1);
            _functions.Add(new Function(Name("f"), [.. parameters], body, Expression(ValueType.Int, visible, 2)));
        }

        var globals = new List<Variable>();
        var statements = new List<Statement>();
        foreach (var type in Enum.GetValues<ValueType>())
        {
            var variable = new Variable(Name("g"), type);
            statements.Add(new Assign(variable.Name, Literal(type), Next(2) == 0));
            globals.Add(variable);
        }

        for (var i = 0; i < 4 + Next(4); i++)
        {
            statements.Add(new Guard(Statements(globals, 2 + Next(3), 2)));
        }

        statements.AddRange(globals.Select(g => new Print(g)));
        return new RandomProgram([.. _functions], [.. statements]);
    }

    private ImmutableArray<Statement> Statements(List<Variable> outer, int count, int depth)
    {
        var visible = outer.ToList();
        var result = ImmutableArray.CreateBuilder<Statement>();
        for (var i = 0; i < count; i++)
        {
            result.Add(Statement(visible, depth));
        }

        return result.ToImmutable();
    }

    private Statement Statement(List<Variable> visible, int depth)
    {
        switch (Next(depth > 0 ? 9 : 5))
        {
            case 0:
                var declared = new Variable(Name("v"), Pick(Enum.GetValues<ValueType>()));
                var declaration = new Assign(declared.Name, Expression(declared.Type, visible, 3), Next(2) == 0);
                visible.Add(declared);
                return declaration;
            case 1 or 2 when Writable(visible) is { } target:
                return new Assign(target.Name, Expression(target.Type, visible, 3), false);
            case 5:
                return new Branch(Expression(ValueType.Bool, visible, 2), Statements(visible, 1 + Next(2), depth - 1),
                    Statements(visible, 1 + Next(2), depth - 1));
            case 6:
                // 以 i 开头的循环变量不会被选为赋值目标。
                var index = new Variable(Name("i"), ValueType.Int);
                return new Repeat(index.Name, 1 + Next(4), Statements([.. visible, index], 1 + Next(2), depth - 1));
            case 7:
                return new Guard(Statements(visible, 1 + Next(2), depth - 1));
            case 8 when Writable([.. visible.Where(v => v.Type == ValueType.Int)]) is { } number:
                return new Accumulate(Name("h"), number.Name, Expression(ValueType.Int, visible, 1), 1 + Next(3));
            default:
                return new Print(Expression(Pick(Enum.GetValues<ValueType>()), visible, 3));
        }
    }

    private Variable? Writable(IReadOnlyList<Variable> visible)
    {
        Variable[] targets = [.. visible.Where(v => v.Name[0] is 'g' or 'v')];
        return targets.Length == 0 ? null : Pick(targets);
    }

    private Expr Literal(ValueType type) => type switch
    {
        ValueType.Int => new IntLiteral(Next(3) == 0 ? Pick(Interesting) : Next(41) - 20),
        ValueType.Bool => new BoolLiteral(Next(2) == 0),
        ValueType.Text => new TextLiteral(Pick<string>(["", "a", "xyz", "中文"])),
        _ => new ListLiteral([.. Enumerable.Range(0, 1 + Next(3)).Select(_ => Literal(ValueType.Int))])
    };

    private Expr Expression(ValueType type, IReadOnlyList<Variable> visible, int depth)
    {
        Variable[] candidates = [.. visible.Where(v => v.Type == type)];
        if (depth == 0 || Next(4) == 0)
        {
            return candidates.Length > 0 && Next(3) > 0 ? Pick(candidates) : Literal(type);
        }

        Expr Sub(ValueType t) => Expression(t, visible, depth - 1);
        Operation Make(string name, string form, params ValueType[] operands) => new(name, form, type, [.. operands.Select(Sub)]);
        const ValueType i = ValueType.Int, b = ValueType.Bool, t = ValueType.Text, l = ValueType.IntList;

        return (type, Next(10)) switch
        {
            (_, 0) => Make("choose", "({0} ? {1} : {2})", b, type, type),
            (i, 1 or 2) => Make("add", "({0} + {1})", i, i),
            (i, 3) => Make("subtract", "({0} - {1})", i, i),
            (i, 4) => Make("multiply", "({0} * {1})", i, i),
            (i, 5) => Next(2) == 0 ? Make("divide", "({0} / {1})", i, i) : Make("remainder", "({0} % {1})", i, i),
            (i, 6) => Next(2) == 0 ? Make("length", "{0}.Length()", t) : Make("negate", "(-{0})", i),
            (i, 7) => Next(2) == 0 ? Make("count", "{0}.Count()", l) : Make("index", "{0}[{1}]", l, i),
            (i, _) when _functions.Count > 0 => Invoke(Pick(_functions), visible, depth),
            (b, 1 or 2 or 3) => Make("less", "({0} < {1})", i, i),
            (b, 4 or 5) => Make("equal", "({0} == {1})", i, i),
            (b, 6) => Make("not", "(not {0})", b),
            (b, 7) => Make("and", "({0} and {1})", b, b),
            (b, 8) => Make("or", "({0} or {1})", b, b),
            (b, 9) => Make("or_and", "({0} or {1} and {2})", b, b, b),
            (t, <= 5) => Make("concat", "({0} + {1})", t, t),
            (t, _) => Make("to_text", "{0}.ToStr()", i),
            _ => candidates.Length > 0 ? Pick(candidates) : Literal(type)
        };
    }

    private Call Invoke(Function function, IReadOnlyList<Variable> visible, int depth) =>
        new(function.Name, function.Result.Type, [.. function.Parameters.Select(p => Expression(p.Type, visible, depth - 1))]);
}
