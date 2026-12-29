using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace Old8Lang.Tests.Conformance.Combinatorial.Random;

/// <summary>随机程序的预期输出，以及执行中触及的已登记差异。</summary>
internal sealed record Expectation(string Output, IReadOnlySet<string> Hazards);

/// <summary>
/// 按语言设计独立求值，不依赖任何执行模式。执行到已登记缺陷覆盖的行为时记下编号，供归类使用。
/// 引用不存在的变量或类型不符时返回 null，缩小过程据此丢弃无效候选。
/// </summary>
internal static class ProgramEvaluator
{
    public const string Overflow = "CMD-025";
    public const string LogicPrecedence = "CMD-028";
    public const string LiteralIndex = "CMD-094";

    private const int MaxSteps = 20_000;

    private sealed class LanguageError(string code) : Exception
    {
        public string Code { get; } = code;
    }

    private sealed class InvalidProgram : Exception;

    /// <summary>一层作用域；赋值写入最近的已有绑定，否则在当前层声明。</summary>
    private sealed class Scope(Scope? parent)
    {
        private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);

        public object Read(string name) =>
            _values.TryGetValue(name, out var value) ? value : parent?.Read(name) ?? throw new InvalidProgram();

        public void Declare(string name, object value) => _values[name] = value;

        public bool TryWrite(string name, object value)
        {
            if (!_values.TryGetValue(name, out var old))
            {
                return parent?.TryWrite(name, value) ?? false;
            }

            if (old.GetType() != value.GetType())
            {
                throw new InvalidProgram();
            }

            _values[name] = value;
            return true;
        }
    }

    public static Expectation? Evaluate(RandomProgram program)
    {
        var state = new State(program);
        try
        {
            state.Run(program.Body, state.Globals);
        }
        catch (InvalidProgram)
        {
            return null;
        }
        catch (LanguageError)
        {
            return null; // 生成器保证错误都在 Guard 内；缩小时去掉 Guard 的候选无效
        }

        return state.Output.Length == 0 ? null : new Expectation(state.Output.ToString(), state.Hazards);
    }

    public static string Format(object value) => value switch
    {
        bool b => b ? "true" : "false",
        int i => i.ToString(CultureInfo.InvariantCulture),
        ImmutableArray<int> items => $"[{string.Join(", ", items.Select(Format))}]",
        _ => (string)value
    };

    private static string Format(int value) => value.ToString(CultureInfo.InvariantCulture);

    private sealed class State(RandomProgram program)
    {
        private readonly Dictionary<string, Function> _functions =
            program.Functions.ToDictionary(f => f.Name, StringComparer.Ordinal);

        private int _steps;

        public Scope Globals { get; } = new(null);
        public StringBuilder Output { get; } = new();
        public HashSet<string> Hazards { get; } = new(StringComparer.Ordinal);

        public void Run(ImmutableArray<Statement> statements, Scope scope)
        {
            foreach (var statement in statements)
            {
                Step();
                switch (statement)
                {
                    case Assign assign:
                        var assigned = Evaluate(assign.Value, scope);
                        if (!scope.TryWrite(assign.Name, assigned))
                        {
                            scope.Declare(assign.Name, assigned);
                        }

                        break;
                    case Print print:
                        Output.Append(Format(Evaluate(print.Value, scope))).Append('\n');
                        break;
                    case Branch branch:
                        Run((bool)Evaluate(branch.Condition, scope) ? branch.Then : branch.Else, new Scope(scope));
                        break;
                    case Repeat repeat:
                        for (var i = 0; i < repeat.Count; i++)
                        {
                            var body = new Scope(scope);
                            body.Declare(repeat.Variable, i);
                            Run(repeat.Body, body);
                        }

                        break;
                    case Guard guard:
                        try
                        {
                            Run(guard.Body, new Scope(scope));
                        }
                        catch (LanguageError error)
                        {
                            Output.Append(error.Code).Append('\n');
                        }

                        break;
                    case Accumulate accumulate:
                        for (var i = 0; i < accumulate.Calls; i++)
                        {
                            var current = scope.Read(accumulate.Target) is int number ? number : throw new InvalidProgram();
                            scope.TryWrite(accumulate.Target, Checked((long)current + (int)Evaluate(accumulate.Step, scope)));
                        }

                        break;
                }
            }
        }

        private void Step()
        {
            if (++_steps > MaxSteps)
            {
                throw new InvalidProgram();
            }
        }

        private int Checked(long value)
        {
            if (value is >= int.MinValue and <= int.MaxValue)
            {
                return (int)value;
            }

            Hazards.Add(Overflow);
            throw new LanguageError("OVERFLOW_ERROR");
        }

        private object Evaluate(Expr expression, Scope scope)
        {
            Step();
            switch (expression)
            {
                case IntLiteral literal:
                    return literal.Value;
                case BoolLiteral literal:
                    return literal.Value;
                case TextLiteral literal:
                    return literal.Value;
                case ListLiteral list:
                    return list.Items.Select(item => (int)Evaluate(item, scope)).ToImmutableArray();
                case Variable variable:
                    var value = scope.Read(variable.Name);
                    return TypeOf(value) == variable.Type ? value : throw new InvalidProgram();
                case Call call:
                    return Invoke(call, scope);
                default:
                    return Apply((Operation)expression, scope);
            }
        }

        private object Invoke(Call call, Scope scope)
        {
            if (!_functions.TryGetValue(call.Function, out var function) || function.Parameters.Length != call.Arguments.Length)
            {
                throw new InvalidProgram();
            }

            var local = new Scope(Globals);
            foreach (var (parameter, argument) in function.Parameters.Zip(call.Arguments))
            {
                local.Declare(parameter.Name, Evaluate(argument, scope));
            }

            Run(function.Body, local);
            return Evaluate(function.Result, local);
        }

        private object Apply(Operation operation, Scope scope)
        {
            var operands = operation.Operands;
            object Get(int index) => Evaluate(operands[index], scope);
            int Int(int index) => (int)Get(index);
            bool Bool(int index) => (bool)Get(index);
            string Text(int index) => (string)Get(index);

            switch (operation.Name)
            {
                case "add": return Checked((long)Int(0) + Int(1));
                case "subtract": return Checked((long)Int(0) - Int(1));
                case "multiply": return Checked((long)Int(0) * Int(1));
                case "negate": return Checked(-(long)Int(0));
                case "divide":
                case "remainder":
                    var (left, right) = (Int(0), Int(1));
                    if (right == 0)
                    {
                        throw new LanguageError("ZERO_DIVISION_ERROR");
                    }

                    return operation.Name == "divide" ? Checked((long)left / right) : (int)((long)left % right);
                case "less": return Int(0) < Int(1);
                case "equal": return Int(0) == Int(1);
                case "not": return !Bool(0);
                case "and": return Bool(0) && Bool(1);
                case "or": return Bool(0) || Bool(1);
                case "or_and":
                    // 不加括号的 a or b and c：裁定 C6 要求 and 先结合。
                    Hazards.Add(LogicPrecedence);
                    return Bool(0) || (Bool(1) && Bool(2));
                case "choose": return Bool(0) ? Get(1) : Get(2);
                case "concat": return Text(0) + Text(1);
                case "to_text": return Format(Int(0));
                case "length": return Text(0).Length;
                case "count": return ((ImmutableArray<int>)Get(0)).Length;
                case "index":
                    if (operands[0] is ListLiteral && operands[1].Render().Contains(':'))
                    {
                        Hazards.Add(LiteralIndex);
                    }

                    var (items, position) = ((ImmutableArray<int>)Get(0), Int(1));
                    // 数组/列表索引支持负索引：-1 指向最后一个元素（MODE_SUPPORT §3）。
                    var resolved = position < 0 ? position + items.Length : position;
                    return resolved >= 0 && resolved < items.Length ? items[resolved] : throw new LanguageError("INDEX_ERROR");
                default: throw new InvalidOperationException($"未知运算: {operation.Name}");
            }
        }

        private static ValueType TypeOf(object value) => value switch
        {
            int => ValueType.Int,
            bool => ValueType.Bool,
            string => ValueType.Text,
            _ => ValueType.IntList
        };
    }
}
