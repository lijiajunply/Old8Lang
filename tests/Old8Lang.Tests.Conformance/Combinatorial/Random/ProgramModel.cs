using System.Collections.Immutable;
using System.Globalization;

namespace Old8Lang.Tests.Conformance.Combinatorial.Random;

/// <summary>随机程序中值的类型。</summary>
internal enum ValueType
{
    Int,
    Bool,
    Text,
    IntList
}

/// <summary>表达式。每种节点都能渲染为源码，由 <see cref="ProgramEvaluator"/> 独立求值。</summary>
internal abstract record Expr(ValueType Type)
{
    public abstract IEnumerable<Expr> Children { get; }
    public abstract Expr WithChildren(IReadOnlyList<Expr> children);
    public abstract string Render();
}

internal sealed record IntLiteral(int Value) : Expr(ValueType.Int)
{
    public override IEnumerable<Expr> Children => [];
    public override Expr WithChildren(IReadOnlyList<Expr> children) => this;

    // 负数加括号，避免与前面的运算符连成其他记号；最小值不能写成一个字面量的相反数。
    public override string Render() => Value switch
    {
        int.MinValue => "(-2147483647 - 1)",
        < 0 => $"({Value.ToString(CultureInfo.InvariantCulture)})",
        _ => Value.ToString(CultureInfo.InvariantCulture)
    };
}

internal sealed record BoolLiteral(bool Value) : Expr(ValueType.Bool)
{
    public override IEnumerable<Expr> Children => [];
    public override Expr WithChildren(IReadOnlyList<Expr> children) => this;
    public override string Render() => Value ? "true" : "false";
}

internal sealed record TextLiteral(string Value) : Expr(ValueType.Text)
{
    public override IEnumerable<Expr> Children => [];
    public override Expr WithChildren(IReadOnlyList<Expr> children) => this;
    public override string Render() => $"\"{Value}\"";
}

internal sealed record ListLiteral(ImmutableArray<Expr> Items) : Expr(ValueType.IntList)
{
    public override IEnumerable<Expr> Children => Items;
    public override Expr WithChildren(IReadOnlyList<Expr> children) => new ListLiteral([.. children]);
    public override string Render() => $"[{string.Join(", ", Items.Select(i => i.Render()))}]";
}

internal sealed record Variable(string Name, ValueType Type) : Expr(Type)
{
    public override IEnumerable<Expr> Children => [];
    public override Expr WithChildren(IReadOnlyList<Expr> children) => this;
    public override string Render() => Name;
}

/// <summary>运算。<paramref name="Form"/> 是格式串，运算符优先级一律用括号固定。</summary>
internal sealed record Operation(string Name, string Form, ValueType Type, ImmutableArray<Expr> Operands) : Expr(Type)
{
    public override IEnumerable<Expr> Children => Operands;
    public override Expr WithChildren(IReadOnlyList<Expr> children) => this with { Operands = [.. children] };
    public override string Render() => string.Format(CultureInfo.InvariantCulture, Form, [.. Operands.Select(o => (object)o.Render())]);
}

/// <summary>调用随机程序自己声明的函数。</summary>
internal sealed record Call(string Function, ValueType Type, ImmutableArray<Expr> Arguments) : Expr(Type)
{
    public override IEnumerable<Expr> Children => Arguments;
    public override Expr WithChildren(IReadOnlyList<Expr> children) => this with { Arguments = [.. children] };
    public override string Render() => $"{Function}({string.Join(", ", Arguments.Select(a => a.Render()))})";
}

internal abstract record Statement;

/// <summary>声明或重新赋值；<paramref name="Annotated"/> 只影响首次声明的写法。</summary>
internal sealed record Assign(string Name, Expr Value, bool Annotated) : Statement;

internal sealed record Print(Expr Value) : Statement;

internal sealed record Branch(Expr Condition, ImmutableArray<Statement> Then, ImmutableArray<Statement> Else) : Statement;

/// <summary>循环固定次数；循环变量只读。</summary>
internal sealed record Repeat(string Variable, int Count, ImmutableArray<Statement> Body) : Statement;

/// <summary>捕获语言错误并打印错误码。</summary>
internal sealed record Guard(ImmutableArray<Statement> Body) : Statement;

/// <summary>声明 lambda，把外层整数变量加上给定值，并调用若干次。</summary>
internal sealed record Accumulate(string Lambda, string Target, Expr Step, int Calls) : Statement;

/// <summary>顶层函数：形参加注解，函数体是语句序列加一个返回表达式。</summary>
internal sealed record Function(
    string Name, ImmutableArray<Variable> Parameters, ImmutableArray<Statement> Body, Expr Result);

internal sealed record RandomProgram(ImmutableArray<Function> Functions, ImmutableArray<Statement> Body)
{
    public string Render()
    {
        var lines = new List<string>();
        foreach (var function in Functions)
        {
            var parameters = string.Join(", ", function.Parameters.Select(p => $"{p.Name}:{TypeName(p.Type)}"));
            lines.Add($"func {function.Name}({parameters}):{TypeName(function.Result.Type)} {{");
            Render(function.Body, 1, lines);
            lines.Add($"    return {function.Result.Render()}");
            lines.Add("}");
        }

        Render(Body, 0, lines);
        return string.Join('\n', lines);
    }

    public static string TypeName(ValueType type) => type switch
    {
        ValueType.Int => "int",
        ValueType.Bool => "bool",
        ValueType.Text => "string",
        _ => "array<int>"
    };

    private static void Render(ImmutableArray<Statement> statements, int depth, List<string> lines)
    {
        var indent = new string(' ', depth * 4);
        foreach (var statement in statements)
        {
            switch (statement)
            {
                case Assign assign:
                    lines.Add($"{indent}{assign.Name}{(assign.Annotated ? ":" + TypeName(assign.Value.Type) : "")} <- {assign.Value.Render()}");
                    break;
                case Print print:
                    lines.Add($"{indent}PrintLine({print.Value.Render()})");
                    break;
                case Branch branch:
                    lines.Add($"{indent}if {branch.Condition.Render()} {{");
                    Render(branch.Then, depth + 1, lines);
                    lines.Add($"{indent}}} else {{");
                    Render(branch.Else, depth + 1, lines);
                    lines.Add($"{indent}}}");
                    break;
                case Repeat repeat:
                    lines.Add($"{indent}for {repeat.Variable} <- 0, {repeat.Variable} < {repeat.Count}, {repeat.Variable}++ {{");
                    Render(repeat.Body, depth + 1, lines);
                    lines.Add($"{indent}}}");
                    break;
                case Guard guard:
                    lines.Add($"{indent}try {{");
                    Render(guard.Body, depth + 1, lines);
                    lines.Add($"{indent}}} catch error {{");
                    lines.Add($"{indent}    PrintLine(error.ErrorCode)");
                    lines.Add($"{indent}}}");
                    break;
                case Accumulate accumulate:
                    lines.Add($"{indent}{accumulate.Lambda} <- () -> {{ {accumulate.Target} <- ({accumulate.Target} + {accumulate.Step.Render()}) }}");
                    lines.AddRange(Enumerable.Repeat($"{indent}{accumulate.Lambda}()", accumulate.Calls));
                    break;
            }
        }
    }
}
