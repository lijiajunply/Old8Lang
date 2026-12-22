using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Debugging;

/// <summary>
/// 调试表达式求值器：复用主语法树解析单条表达式，并在只读变量视图上求值。
/// </summary>
/// <remarks>
/// 设计约束（见 changes/2026-11-28-调试与监控演进/spec.md）：
/// <list type="bullet">
/// <item>不新写一套表达式语法：解析统一走 <c>LangParser.LangParser.ParseExpressionEntry</c>，
/// 因此调试器接受的表达式与语言本身保持一致（括号、结合律、短路、优先级全部由解析器负责）。</item>
/// <item>求值只读：不赋值、不调用用户函数、不修改集合，函数调用仅限只读白名单。</item>
/// <item>解析结果按表达式文本缓存，避免每步暂停都重新解析；缓存有上限，不会无限增长。</item>
/// </list>
/// 求值失败通过 <see cref="DebugEvaluationException"/> 报告，由调用方转成调试协议错误。
/// </remarks>
public sealed class DebugExpressionEvaluator
{
    private const int MaxCachedExpressions = 512;

    private readonly Dictionary<string, LangExpression> _cache = new(StringComparer.Ordinal);
    private readonly Lock _cacheLock = new();

    /// <summary>共享实例（解析缓存随会话复用）。</summary>
    public static DebugExpressionEvaluator Shared { get; } = new();

    /// <summary>
    /// 解析并求值一条表达式。
    /// </summary>
    /// <param name="expression">表达式文本</param>
    /// <param name="provider">当前暂停位置的变量视图</param>
    /// <param name="result">求值结果（统一 CLR 表示）</param>
    /// <param name="error">失败原因</param>
    /// <returns>是否成功</returns>
    public bool TryEvaluate(string expression, IDebugVariableProvider provider, out object? result, [NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(provider);
        result = null;
        error = null;

        if (string.IsNullOrWhiteSpace(expression))
        {
            error = "表达式为空";
            return false;
        }

        LangExpression ast;
        try
        {
            ast = Parse(expression);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            error = ex.Message;
            return false;
        }

        try
        {
            result = provider.Normalize(Evaluate(ast, provider));
            return true;
        }
        catch (DebugEvaluationException ex)
        {
            error = ex.Message;
            return false;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// 解析单条表达式（结果带缓存）。
    /// </summary>
    public LangExpression Parse(string expression)
    {
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(expression, out var cached))
            {
                return cached;
            }
        }

        var tokens = LangTokenizer.Tokenize(expression);
        var parser = new LangParser.LangParser(tokens, expression);
        var ast = parser.ParseExpressionEntry();

        lock (_cacheLock)
        {
            if (_cache.Count >= MaxCachedExpressions)
            {
                _cache.Clear();
            }

            _cache[expression] = ast;
        }

        return ast;
    }

    private object? Evaluate(LangExpression node, IDebugVariableProvider provider)
    {
        switch (node)
        {
            case ScalarLiteralExpression scalar:
                return DecodeLiteral(scalar);
            case IntLangValue intValue:
                return intValue.Value;
            case DoubleLangValue doubleValue:
                return doubleValue.Value;
            case StringLangValue stringValue:
                return stringValue.Value;
            case BoolLangValue boolValue:
                return boolValue.Value;
            case CharLangValue charValue:
                return charValue.Value;
            case NullLangValue:
                return null;
            case StringTemplateValue template:
                return EvaluateTemplate(template, provider);
            case LangId identifier:
                if (provider.TryGetVariable(identifier.IdName, out var variable))
                {
                    return variable;
                }

                throw new DebugEvaluationException($"未找到变量 '{identifier.IdName}'");
            case Operation operation:
                return EvaluateOperation(operation, provider);
            case TernaryExpression ternary:
                return IsTruthy(Evaluate(ternary.Condition, provider))
                    ? Evaluate(ternary.TrueExpression, provider)
                    : Evaluate(ternary.FalseExpression, provider);
            case ListLiteralExpression list:
                return EvaluateElements(list.Elements, provider);
            case ArrayLiteralExpression array:
                return EvaluateElements(array.Elements, provider);
            case TupleLiteralExpression tuple:
                return EvaluateElements(tuple.Elements, provider);
            case DictionaryLiteralExpression dictionary:
                return EvaluateDictionary(dictionary, provider);
            case IndexExpression index:
            {
                var target = Evaluate(index.Target, provider);
                if (index.IsSafe && target is null)
                    return null;
                var key = Evaluate(index.Key, provider);
                return GetIndex(provider, target, key);
            }
            case NestedIndexExpression nestedIndex:
            {
                var target = Evaluate(nestedIndex.Target, provider);
                if (nestedIndex.IsSafe && target is null)
                    return null;
                var key = Evaluate(nestedIndex.Index, provider);
                return GetIndex(provider, target, key);
            }
            case SliceExpression slice:
            {
                var target = Evaluate(slice.Id, provider);
                return GetSlice(provider, target,
                    slice.Start is null ? null : Evaluate(slice.Start, provider),
                    slice.End is null ? null : Evaluate(slice.End, provider),
                    slice.Step is null ? null : Evaluate(slice.Step, provider));
            }
            case NestedSliceExpression nestedSlice:
            {
                var target = Evaluate(nestedSlice.Target, provider);
                return GetSlice(provider, target,
                    nestedSlice.Start is null ? null : Evaluate(nestedSlice.Start, provider),
                    nestedSlice.End is null ? null : Evaluate(nestedSlice.End, provider),
                    nestedSlice.Step is null ? null : Evaluate(nestedSlice.Step, provider));
            }
            case FunctionCallExpression functionCall:
                return EvaluateFunctionCall(functionCall, provider);
            case CallExpression identifierCall:
                return EvaluateCall(identifierCall, provider);
            default:
                throw new DebugEvaluationException($"调试求值不支持表达式 '{node.GetType().Name}'");
        }
    }

    private object? EvaluateOperation(Operation operation, IDebugVariableProvider provider)
    {
        switch (operation.Opera)
        {
            case LangTokenType.Exclamation or LangTokenType.Not when operation is { Left: null, Right: not null }:
                return !IsTruthy(Evaluate(operation.Right, provider));
            case LangTokenType.Minus when operation is { Left: null, Right: not null }:
                return Negate(Evaluate(operation.Right, provider));
            case LangTokenType.Plus when operation is { Left: null, Right: not null }:
                return Evaluate(operation.Right, provider);
            case LangTokenType.And:
            {
                var left = Evaluate(operation.Left!, provider);
                if (!IsTruthy(left))
                {
                    return false;
                }

                return IsTruthy(Evaluate(operation.Right!, provider));
            }
            case LangTokenType.Or:
            {
                var left = Evaluate(operation.Left!, provider);
                if (IsTruthy(left))
                {
                    return true;
                }

                return IsTruthy(Evaluate(operation.Right!, provider));
            }
            case LangTokenType.NullishCoalescing:
            {
                var left = Evaluate(operation.Left!, provider);
                return left ?? Evaluate(operation.Right!, provider);
            }
            case LangTokenType.Dot:
                return EvaluateMember(operation, provider);
            case LangTokenType.QuestionDot:
                return EvaluateSafeMember(operation, provider);
            case LangTokenType.Is:
                return EvaluateIsType(operation, provider, negate: false);
            case LangTokenType.IsNot:
                return EvaluateIsType(operation, provider, negate: true);
            case LangTokenType.As:
                return Evaluate(operation.Left!, provider);
            case LangTokenType.In:
            {
                var item = Evaluate(operation.Left!, provider);
                var collection = Evaluate(operation.Right!, provider);
                return DebugValueAccess.Contains(collection, item);
            }
        }

        var leftValue = Evaluate(operation.Left!, provider);
        var rightValue = operation.Right is null ? null : Evaluate(operation.Right, provider);
        return EvaluateBinary(operation.Opera, leftValue, rightValue);
    }

    private object? EvaluateMember(Operation operation, IDebugVariableProvider provider)
    {
        var target = Evaluate(operation.Left!, provider);
        return EvaluateMemberAccess(target, operation, provider);
    }

    private object? EvaluateSafeMember(Operation operation, IDebugVariableProvider provider)
    {
        var target = Evaluate(operation.Left!, provider);
        if (target is null)
        {
            return null;
        }

        return EvaluateMemberAccess(target, operation, provider);
    }

    private object? EvaluateMemberAccess(object? target, Operation operation, IDebugVariableProvider provider)
    {
        // 解析器可能把 s.Method(args) 解析成 Operation(s, Dot, Call/CallExpression)，
        // 也可能解析成 FunctionCall(Operation(s, Dot, Method))，两种形态都要支持。
        if (operation.Right is FunctionCallExpression { FunctionExpression: LangId method } functionCall)
        {
            var arguments = EvaluateElements(functionCall.Arguments, provider);
            return InvokeMethod(target, method.IdName, arguments);
        }

        if (operation.Right is CallExpression callExpression)
        {
            var arguments = EvaluateElements(callExpression.Arguments, provider);
            return InvokeMethod(target, callExpression.Id.IdName, arguments);
        }

        if (operation.Right is LangId member)
        {
            if (provider.TryGetMember(target, member.IdName, out var value))
            {
                return value;
            }

            throw new DebugEvaluationException($"类型 '{DebugValueAccess.GetTypeName(target)}' 上不存在成员 '{member.IdName}'");
        }

        throw new DebugEvaluationException("成员访问只支持 '对象.字段' 或 '对象.方法(...)' 形式");
    }

    private bool EvaluateIsType(Operation operation, IDebugVariableProvider provider, bool negate)
    {
        if (operation.Right is not LangId typeIdentifier)
        {
            throw new DebugEvaluationException("'is' 右侧必须是语言类型名");
        }

        var value = Evaluate(operation.Left!, provider);
        var matches = provider.IsInstanceOf(value, typeIdentifier.IdName);
        return negate ? !matches : matches;
    }

    private object? EvaluateFunctionCall(FunctionCallExpression call, IDebugVariableProvider provider)
    {
        if (call.NamedArguments is { Count: > 0 })
        {
            throw new DebugEvaluationException("调试求值不支持命名参数");
        }

        // 安全调用：接收者为 null 时实参不参与求值
        if (call.FunctionExpression is Operation { Opera: LangTokenType.QuestionDot } safeMember)
        {
            var target = Evaluate(safeMember.Left!, provider);
            if (target is null)
            {
                return null;
            }

            if (safeMember.Right is LangId safeMethod)
            {
                return InvokeMethod(target, safeMethod.IdName, EvaluateElements(call.Arguments, provider));
            }

            throw new DebugEvaluationException("安全成员调用只支持 '对象?.方法(...)' 形式");
        }

        var arguments = new List<object?>(call.Arguments.Count);
        foreach (var argument in call.Arguments)
        {
            arguments.Add(Evaluate(argument, provider));
        }

        switch (call.FunctionExpression)
        {
            case LangId function:
                return InvokeGlobalFunction(function.IdName, arguments);
            case Operation { Opera: LangTokenType.Dot, Right: LangId method }:
            {
                var target = Evaluate(methodOperationLeft(call.FunctionExpression), provider);
                return InvokeMethod(target, method.IdName, arguments);
            }
            default:
                throw new DebugEvaluationException("调试求值只支持内置函数与只读实例方法调用");
        }

        static LangExpression methodOperationLeft(LangExpression expression) =>
            ((Operation)expression).Left!;
    }

    private object EvaluateCall(CallExpression call, IDebugVariableProvider provider)
    {
        if (call.NamedArguments is { Count: > 0 })
        {
            throw new DebugEvaluationException("调试求值不支持命名参数");
        }

        var arguments = new List<object?>(call.Arguments.Count);
        foreach (var argument in call.Arguments)
        {
            arguments.Add(Evaluate(argument, provider));
        }

        return InvokeGlobalFunction(call.Id.IdName, arguments);
    }

    private List<object?> EvaluateElements(IReadOnlyList<LangExpression> elements, IDebugVariableProvider provider)
    {
        var values = new List<object?>(elements.Count);
        foreach (var element in elements)
        {
            values.Add(Evaluate(element, provider));
        }

        return values;
    }

    private Dictionary<object, object?> EvaluateDictionary(DictionaryLiteralExpression dictionary,
        IDebugVariableProvider provider)
    {
        var result = new Dictionary<object, object?>();
        foreach (var (keyExpression, valueExpression) in dictionary.Entries)
        {
            var key = Evaluate(keyExpression, provider) ?? throw new DebugEvaluationException("字典键不能为空");
            result[key] = Evaluate(valueExpression, provider);
        }

        return result;
    }

    private string EvaluateTemplate(StringTemplateValue template, IDebugVariableProvider provider)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var part in template.ExpressionList)
        {
            builder.Append(DebugValueAccess.Format(Evaluate(part, provider)));
        }

        return builder.ToString();
    }

    private static object? DecodeLiteral(ScalarLiteralExpression scalar)
    {
        var value = scalar.LiteralValue;
        return scalar.Kind switch
        {
            LiteralKind.String => DebugValueAccess.UnescapeStringLiteral((string)value!),
            LiteralKind.RawString => value,
            LiteralKind.Null => null,
            _ => value
        };
    }

    private static object? GetIndex(IDebugVariableProvider provider, object? target, object? key)
    {
        if (provider.TryGetIndex(target, key, out var value))
        {
            return value;
        }

        throw new DebugEvaluationException(
            $"无法读取下标：目标类型 '{DebugValueAccess.GetTypeName(target)}'，索引 '{DebugValueAccess.Format(key)}'");
    }

    private static object? GetSlice(IDebugVariableProvider provider, object? target, object? start, object? end,
        object? step)
    {
        if (provider.TryGetSlice(target, start, end, step, out var value))
        {
            return value;
        }

        throw new DebugEvaluationException($"类型 '{DebugValueAccess.GetTypeName(target)}' 不支持切片");
    }

    private static object? EvaluateBinary(LangTokenType op, object? left, object? right)
    {
        switch (op)
        {
            case LangTokenType.Plus:
                if (left is string || right is string)
                {
                    return DebugValueAccess.Format(left) + DebugValueAccess.Format(right);
                }

                return Arithmetic(left, right, op);
            case LangTokenType.Minus:
            case LangTokenType.Star:
            case LangTokenType.Slash:
            case LangTokenType.Percent:
            case LangTokenType.Caret:
                return Arithmetic(left, right, op);
            case LangTokenType.Equals:
                return DebugValueAccess.ValuesEqual(left, right);
            case LangTokenType.NotEquals:
                return !DebugValueAccess.ValuesEqual(left, right);
            case LangTokenType.GreaterThan:
                return Compare(left, right) > 0;
            case LangTokenType.LessThan:
                return Compare(left, right) < 0;
            case LangTokenType.GreaterThanEquals:
                return Compare(left, right) >= 0;
            case LangTokenType.LessThanEquals:
                return Compare(left, right) <= 0;
            case LangTokenType.Xor:
                return IsTruthy(left) ^ IsTruthy(right);
            default:
                throw new DebugEvaluationException($"调试求值不支持运算符 '{op}'");
        }
    }

    private static object? Arithmetic(object? left, object? right, LangTokenType op)
    {
        var bothIntegral = DebugValueAccess.IsIntegral(left) && DebugValueAccess.IsIntegral(right);
        if (bothIntegral && op is not (LangTokenType.Caret or LangTokenType.Slash))
        {
            var leftLong = DebugValueAccess.TryToLong(left, out var l) ? l : 0;
            var rightLong = DebugValueAccess.TryToLong(right, out var r) ? r : 0;
            return op switch
            {
                LangTokenType.Plus => leftLong + rightLong,
                LangTokenType.Minus => leftLong - rightLong,
                LangTokenType.Star => leftLong * rightLong,
                LangTokenType.Percent => rightLong == 0
                    ? throw new DebugEvaluationException("取模运算的除数为零")
                    : leftLong % rightLong,
                _ => throw new DebugEvaluationException($"调试求值不支持运算符 '{op}'")
            };
        }

        if (!DebugValueAccess.TryToDouble(left, out var leftNumber) ||
            !DebugValueAccess.TryToDouble(right, out var rightNumber))
        {
            throw new DebugEvaluationException(
                $"运算符 '{op}' 不支持类型 '{DebugValueAccess.GetTypeName(left)}' 与 '{DebugValueAccess.GetTypeName(right)}'");
        }

        return op switch
        {
            LangTokenType.Plus => BothIntegralDivide(left, right) ? (long)(leftNumber + rightNumber) : leftNumber + rightNumber,
            LangTokenType.Minus => BothIntegralDivide(left, right) ? (long)(leftNumber - rightNumber) : leftNumber - rightNumber,
            LangTokenType.Star => BothIntegralDivide(left, right) ? (long)(leftNumber * rightNumber) : leftNumber * rightNumber,
            LangTokenType.Slash => rightNumber == 0
                ? throw new DebugEvaluationException("除法运算的除数为零")
                : BothIntegralDivide(left, right) ? (long)(leftNumber / rightNumber) : leftNumber / rightNumber,
            LangTokenType.Percent => rightNumber == 0
                ? throw new DebugEvaluationException("取模运算的除数为零")
                : leftNumber % rightNumber,
            LangTokenType.Caret => Power(leftNumber, rightNumber, bothIntegral),
            _ => throw new DebugEvaluationException($"调试求值不支持运算符 '{op}'")
        };

        static bool BothIntegralDivide(object? leftValue, object? rightValue) =>
            DebugValueAccess.IsIntegral(leftValue) && DebugValueAccess.IsIntegral(rightValue);
    }

    private static object Power(double left, double right, bool bothIntegral)
    {
        var result = Math.Pow(left, right);
        if (double.IsNaN(result) || double.IsInfinity(result))
        {
            throw new DebugEvaluationException("幂运算结果溢出");
        }

        if (bothIntegral && Math.Abs(result - Math.Round(result)) < 1e-12 && result is >= long.MinValue and <= long.MaxValue)
        {
            return (long)result;
        }

        return result;
    }

    private static int Compare(object? left, object? right)
    {
        if (left is string leftText && right is string rightText)
        {
            return string.CompareOrdinal(leftText, rightText);
        }

        if (left is char leftChar && right is char rightChar)
        {
            return leftChar.CompareTo(rightChar);
        }

        if (DebugValueAccess.TryToDouble(left, out var leftNumber) &&
            DebugValueAccess.TryToDouble(right, out var rightNumber))
        {
            return leftNumber.CompareTo(rightNumber);
        }

        throw new DebugEvaluationException(
            $"无法比较类型 '{DebugValueAccess.GetTypeName(left)}' 与 '{DebugValueAccess.GetTypeName(right)}'");
    }

    private static object? Negate(object? value)
    {
        if (DebugValueAccess.IsIntegral(value) && DebugValueAccess.TryToLong(value, out var integral))
        {
            return -integral;
        }

        if (DebugValueAccess.TryToDouble(value, out var number))
        {
            return -number;
        }

        throw new DebugEvaluationException($"无法对类型 '{DebugValueAccess.GetTypeName(value)}' 取负");
    }

    /// <summary>语言真值判断（与虚拟机调试器的既有语义保持一致）。</summary>
    public static bool IsTruthy(object? value) => value switch
    {
        null => false,
        bool boolean => boolean,
        sbyte or byte or short or ushort or int or uint or long or ulong =>
            DebugValueAccess.TryToLong(value, out var integral) && integral != 0,
        float or double or decimal =>
            DebugValueAccess.TryToDouble(value, out var number) && number != 0,
        string text => text.Length > 0,
        _ => true
    };

    private static object InvokeGlobalFunction(string name, IReadOnlyList<object?> arguments)
    {
        switch (name)
        {
            case "Len" or "Count" or "length":
                RequireArgumentCount(name, arguments, 1);
                if (DebugValueAccess.TryGetLength(arguments[0], out var length))
                {
                    return length;
                }

                throw new DebugEvaluationException($"Len 不支持类型 '{DebugValueAccess.GetTypeName(arguments[0])}'");
            case "Abs":
                RequireArgumentCount(name, arguments, 1);
                if (DebugValueAccess.IsIntegral(arguments[0]) && DebugValueAccess.TryToLong(arguments[0], out var integral))
                {
                    return Math.Abs(integral);
                }

                if (DebugValueAccess.TryToDouble(arguments[0], out var number))
                {
                    return Math.Abs(number);
                }

                throw new DebugEvaluationException($"Abs 不支持类型 '{DebugValueAccess.GetTypeName(arguments[0])}'");
            case "Sqrt":
                RequireArgumentCount(name, arguments, 1);
                return Math.Sqrt(RequireNumber(name, arguments[0]));
            case "Floor":
                RequireArgumentCount(name, arguments, 1);
                return (long)Math.Floor(RequireNumber(name, arguments[0]));
            case "Ceil":
                RequireArgumentCount(name, arguments, 1);
                return (long)Math.Ceiling(RequireNumber(name, arguments[0]));
            case "Round":
                RequireArgumentCount(name, arguments, 1);
                return (long)Math.Round(RequireNumber(name, arguments[0]), MidpointRounding.AwayFromZero);
            case "Pow":
                RequireArgumentCount(name, arguments, 2);
                return Math.Pow(RequireNumber(name, arguments[0]), RequireNumber(name, arguments[1]));
            case "Min":
                RequireMinimumArguments(name, arguments, 1);
                return arguments.Select(value => RequireNumber(name, value)).Min();
            case "Max":
                RequireMinimumArguments(name, arguments, 1);
                return arguments.Select(value => RequireNumber(name, value)).Max();
            case "ToString" or "Str":
                RequireArgumentCount(name, arguments, 1);
                return DebugValueAccess.Format(arguments[0]);
            case "ToInt":
                RequireArgumentCount(name, arguments, 1);
                if (DebugValueAccess.TryToLong(arguments[0], out var parsed))
                {
                    return parsed;
                }

                throw new DebugEvaluationException($"无法把 '{DebugValueAccess.Format(arguments[0])}' 转换为 int");
            case "ToDouble":
                RequireArgumentCount(name, arguments, 1);
                if (DebugValueAccess.TryToDouble(arguments[0], out var parsedDouble))
                {
                    return parsedDouble;
                }

                throw new DebugEvaluationException($"无法把 '{DebugValueAccess.Format(arguments[0])}' 转换为 double");
            default:
                throw new DebugEvaluationException($"调试求值不允许调用函数 '{name}'（仅支持只读内置函数）");
        }
    }

    private static object InvokeMethod(object? target, string name, IReadOnlyList<object?> arguments)
    {
        switch (target)
        {
            case string text:
                return InvokeStringMethod(text, name, arguments);
            case IList list:
                return InvokeListMethod(list, name, arguments);
            case IDictionary dictionary:
                return InvokeDictionaryMethod(dictionary, name, arguments);
            default:
                throw new DebugEvaluationException(
                    $"类型 '{DebugValueAccess.GetTypeName(target)}' 不支持只读方法调用 '{name}'");
        }
    }

    private static object InvokeStringMethod(string text, string name, IReadOnlyList<object?> arguments)
    {
        switch (name)
        {
            case "StartsWith":
                RequireArgumentCount(name, arguments, 1);
                return text.StartsWith(DebugValueAccess.Format(arguments[0]), StringComparison.Ordinal);
            case "EndsWith":
                RequireArgumentCount(name, arguments, 1);
                return text.EndsWith(DebugValueAccess.Format(arguments[0]), StringComparison.Ordinal);
            case "Contains":
                RequireArgumentCount(name, arguments, 1);
                return text.Contains(DebugValueAccess.Format(arguments[0]), StringComparison.Ordinal);
            case "ToUpper":
                RequireArgumentCount(name, arguments, 0);
                return text.ToUpperInvariant();
            case "ToLower":
                RequireArgumentCount(name, arguments, 0);
                return text.ToLowerInvariant();
            case "Trim":
                RequireArgumentCount(name, arguments, 0);
                return text.Trim();
            case "TrimStart":
                RequireArgumentCount(name, arguments, 0);
                return text.TrimStart();
            case "TrimEnd":
                RequireArgumentCount(name, arguments, 0);
                return text.TrimEnd();
            case "Substring":
                if (arguments.Count == 1 && DebugValueAccess.TryToLong(arguments[0], out var startOnly))
                {
                    return text.Substring((int)startOnly);
                }

                if (arguments.Count == 2 &&
                    DebugValueAccess.TryToLong(arguments[0], out var start) &&
                    DebugValueAccess.TryToLong(arguments[1], out var length))
                {
                    return text.Substring((int)start, (int)length);
                }

                throw new DebugEvaluationException("Substring 需要 1 或 2 个整数参数");
            case "IndexOf":
                RequireArgumentCount(name, arguments, 1);
                return text.IndexOf(DebugValueAccess.Format(arguments[0]), StringComparison.Ordinal);
            case "LastIndexOf":
                RequireArgumentCount(name, arguments, 1);
                return text.LastIndexOf(DebugValueAccess.Format(arguments[0]), StringComparison.Ordinal);
            case "Replace":
                RequireArgumentCount(name, arguments, 2);
                return text.Replace(DebugValueAccess.Format(arguments[0]), DebugValueAccess.Format(arguments[1]),
                    StringComparison.Ordinal);
            case "ToString":
                RequireArgumentCount(name, arguments, 0);
                return text;
            default:
                throw new DebugEvaluationException($"字符串不支持只读方法 '{name}'");
        }
    }

    private static object InvokeListMethod(IList list, string name, IReadOnlyList<object?> arguments)
    {
        switch (name)
        {
            case "Contains":
                RequireArgumentCount(name, arguments, 1);
                return DebugValueAccess.Contains(list, arguments[0]);
            case "IndexOf":
                RequireArgumentCount(name, arguments, 1);
                for (var i = 0; i < list.Count; i++)
                {
                    if (DebugValueAccess.ValuesEqual(list[i], arguments[0]))
                    {
                        return i;
                    }
                }

                return -1;
            case "Count":
                RequireArgumentCount(name, arguments, 0);
                return list.Count;
            case "ToString":
                RequireArgumentCount(name, arguments, 0);
                return DebugValueAccess.Format(list);
            default:
                throw new DebugEvaluationException($"列表不支持只读方法 '{name}'");
        }
    }

    private static object InvokeDictionaryMethod(IDictionary dictionary, string name,
        IReadOnlyList<object?> arguments)
    {
        switch (name)
        {
            case "ContainsKey":
                RequireArgumentCount(name, arguments, 1);
                return DebugValueAccess.Contains(dictionary, arguments[0]);
            case "Count":
                RequireArgumentCount(name, arguments, 0);
                return dictionary.Count;
            case "ToString":
                RequireArgumentCount(name, arguments, 0);
                return DebugValueAccess.Format(dictionary);
            default:
                throw new DebugEvaluationException($"字典不支持只读方法 '{name}'");
        }
    }

    private static double RequireNumber(string functionName, object? value)
    {
        if (DebugValueAccess.TryToDouble(value, out var number))
        {
            return number;
        }

        throw new DebugEvaluationException(
            $"{functionName} 需要数值参数，实际为 '{DebugValueAccess.GetTypeName(value)}'");
    }

    private static void RequireArgumentCount(string functionName, IReadOnlyList<object?> arguments, int expected)
    {
        if (arguments.Count != expected)
        {
            throw new DebugEvaluationException($"{functionName} 需要 {expected} 个参数，实际传入 {arguments.Count} 个");
        }
    }

    private static void RequireMinimumArguments(string functionName, IReadOnlyList<object?> arguments, int minimum)
    {
        if (arguments.Count < minimum)
        {
            throw new DebugEvaluationException($"{functionName} 至少需要 {minimum} 个参数");
        }
    }
}
