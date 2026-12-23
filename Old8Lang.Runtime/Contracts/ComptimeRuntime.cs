using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Semantic;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Runtime.Contracts;

/// <summary>受限编译期求值器：仅处理内置标量与同模块纯表达式体函数，不启动脚本或执行 I/O。</summary>
public static partial class ComptimeRuntime
{
    private const int MaxSteps = 20_000;
    private const int MaxDepth = 64;
    private const int MaxStringLength = 1_000_000;

    private static readonly AsyncLocal<Dictionary<string, List<FunctionSyntax>>?> FunctionSlot = new();
    private static readonly AsyncLocal<Dictionary<ComptimeExpression, CacheEntry>?> CacheSlot = new();
    private static readonly AsyncLocal<Dictionary<ComptimeExpression, Dictionary<string, List<FunctionSyntax>>>?> NodeFunctionSlot = new();

    private static Dictionary<string, List<FunctionSyntax>> Functions =>
        FunctionSlot.Value ??= new(StringComparer.Ordinal);

    public static void Clear()
    {
        FunctionSlot.Value = new(StringComparer.Ordinal);
        CacheSlot.Value = new(ReferenceEqualityComparer.Instance);
        NodeFunctionSlot.Value = new(ReferenceEqualityComparer.Instance);
    }

    public static void SetProgramFunctions(IEnumerable<FunctionSyntax> functions)
    {
        var map = new Dictionary<string, List<FunctionSyntax>>(StringComparer.Ordinal);
        foreach (var function in functions)
        {
            if (function.Id is not { } id)
                continue;
            if (!map.TryGetValue(id.IdName, out var overloads))
            {
                overloads = [];
                map[id.IdName] = overloads;
            }

            if (!overloads.Any(existing => ReferenceEquals(existing, function)))
                overloads.Add(function);
        }

        FunctionSlot.Value = map;
    }

    /// <summary>在语义准备阶段折叠并校验程序中所有 comptime 表达式（含死分支）。</summary>
    public static void ValidateProgram(BlockStatement program)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        WalkNode(program, visited);
    }

    private static void WalkNode(object? node, HashSet<object> visited)
    {
        if (node is null || node is string || node.GetType().IsPrimitive || !visited.Add(node))
            return;
        if (node is ComptimeExpression comptime)
            _ = EvaluateWithProgramFunctions(comptime, Functions);
        foreach (var child in AstTreeChildEnumerator.GetChildren(node))
            WalkNode(child, visited);
    }

    public static ScalarLiteralExpression Evaluate(ComptimeExpression node)
    {
        var nodeFunctions = NodeFunctionSlot.Value ??= new(ReferenceEqualityComparer.Instance);
        if (!nodeFunctions.TryGetValue(node, out var programFunctions))
        {
            programFunctions = Functions;
            nodeFunctions[node] = programFunctions;
        }

        return EvaluateWithProgramFunctions(node, programFunctions);
    }

    private static ScalarLiteralExpression EvaluateWithProgramFunctions(ComptimeExpression node,
        Dictionary<string, List<FunctionSyntax>> programFunctions)
    {
        var cache = CacheSlot.Value ??= new(ReferenceEqualityComparer.Instance);
        var nodeFunctions = NodeFunctionSlot.Value ??= new(ReferenceEqualityComparer.Instance);
        nodeFunctions[node] = programFunctions;
        var fingerprint = Fingerprints.GetValue(programFunctions, BuildFingerprint);
        if (cache.TryGetValue(node, out var cached) &&
            string.Equals(cached.Fingerprint, fingerprint, StringComparison.Ordinal))
            return cached.Literal;

        ValidateComptimeSyntax(node.Expression, new HashSet<string>(StringComparer.Ordinal),
            programFunctions, new HashSet<string>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal), node.Position);
        var evaluator = new Evaluator(programFunctions);
        var value = evaluator.EvaluateExpression(node.Expression, [], 0);
        var literal = ToLiteral(value, node.Position);
        cache[node] = new CacheEntry(literal, fingerprint);
        return literal;
    }


    /// <summary>在给定隐式绑定下求值受限纯谓词（供精化类型等复用）。</summary>
    public static bool EvaluatePredicate(LangExpression expression, IReadOnlyDictionary<string, object?> variables,
        SourcePosition fallbackPosition)
    {
        var evaluator = new Evaluator(new Dictionary<string, List<FunctionSyntax>>(StringComparer.Ordinal));
        var frame = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, value) in variables)
            frame[name] = value;
        var result = evaluator.EvaluateExpression(expression, frame, 0);
        if (result is bool boolean)
            return boolean;
        throw new CompileTimeError(fallbackPosition.Line > 0 ? fallbackPosition : expression.Position,
            "受限谓词必须返回布尔值");
    }

    private sealed class Evaluator(Dictionary<string, List<FunctionSyntax>> functions)
    {
        private int _steps;
        private readonly HashSet<FunctionSyntax> _callStack = new(ReferenceEqualityComparer.Instance);

        public object? EvaluateExpression(LangExpression expression, Dictionary<string, object?> variables, int depth)
        {
            if (++_steps > MaxSteps)
                throw new CompileTimeError(expression.Position, "编译期计算超过步骤预算上限");
            if (depth > MaxDepth)
                throw new CompileTimeError(expression.Position, "编译期计算调用深度超过上限");

            switch (expression)
            {
                case ScalarLiteralExpression { Kind: LiteralKind.Int or LiteralKind.Double or LiteralKind.Bool
                    or LiteralKind.String or LiteralKind.RawString or LiteralKind.Char or LiteralKind.Null } literal:
                    return CheckFinite(literal.LiteralValue, literal.Position);

                case ComptimeExpression nested:
                    return EvaluateExpression(nested.Expression, variables, depth + 1);

                case LangId id:
                    if (variables.TryGetValue(id.IdName, out var bound))
                        return bound;
                    throw new CompileTimeError(id.Position,
                        $"编译期计算不能读取外部变量或动态绑定 '{id.IdName}'");

                case ChainedComparisonExpression chain:
                {
                    var previous = EvaluateExpression(chain.Operands[0], variables, depth + 1);
                    for (var index = 0; index < chain.Operators.Count; index++)
                    {
                        var right = EvaluateExpression(chain.Operands[index + 1], variables, depth + 1);
                        if (!EvaluateComparison(chain.Operators[index], previous, right, chain.OperatorPositions[index]))
                            return false;
                        previous = right;
                    }
                    return true;
                }

                case TernaryExpression ternary:
                {
                    var condition = RequireBool(EvaluateExpression(ternary.Condition, variables, depth + 1), ternary.Condition);
                    return EvaluateExpression(condition ? ternary.TrueExpression : ternary.FalseExpression, variables, depth + 1);
                }

                case Operation operation:
                    return EvaluateOperation(operation, variables, depth);

                case FunctionCallExpression call:
                    return EvaluateCall(call.FunctionExpression, call.Arguments, variables, depth, call.Position);

                case CallExpression call:
                    return EvaluateCall(call.Id, call.Arguments, variables, depth, call.Position);

                default:
                    throw new CompileTimeError(expression.Position,
                        $"编译期计算不支持表达式类型 '{expression.GetType().Name}'（禁止 I/O、动态派发、互操作与副作用）");
            }
        }

        private object? EvaluateCall(LangExpression callee, IReadOnlyList<LangExpression> arguments,
            Dictionary<string, object?> variables, int depth, SourcePosition position)
        {
            if (callee is not LangId id)
                throw new CompileTimeError(position, "编译期计算只允许调用同模块中静态可解析的纯函数");
            if (!functions.TryGetValue(id.IdName, out var overloads))
                throw new CompileTimeError(position,
                    $"编译期计算不能调用未在模块中静态解析的函数 '{id.IdName}'（禁止 I/O、反射、版本文件等）");
            var matching = overloads.Where(candidate => candidate.Parameters.Count == arguments.Count).ToList();
            if (matching.Count != 1)
            {
                throw new CompileTimeError(position, matching.Count == 0
                    ? $"编译期调用 '{id.IdName}' 的实参数量不符：候选重载 {overloads.Count} 个"
                    : $"编译期调用 '{id.IdName}' 存在歧义：{matching.Count} 个同元数重载，首版不支持重载解析");
            }

            var function = matching[0];
            if (function.IsAsync || function.Decorators is { Count: > 0 } || function.GenericParameters is { Count: > 0 })
                throw new CompileTimeError(position, $"编译期计算不能调用异步、带装饰器或泛型的函数 '{id.IdName}'");
            if (!function.IsExpressionBody)
                throw new CompileTimeError(position,
                    $"编译期计算只允许调用无副作用的表达式体函数 '{id.IdName}'");
            var frame = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var index = 0; index < arguments.Count; index++)
            {
                var parameter = function.Parameters[index];
                var argumentValue = EvaluateExpression(arguments[index], variables, depth + 1);
                EnsureAnnotation(argumentValue, parameter.AssumptionType, position,
                    $"函数 '{id.IdName}' 的形参 '{parameter.IdName}'");
                frame[parameter.IdName] = argumentValue;
            }
            if (!_callStack.Add(function))
                throw new CompileTimeError(position, $"编译期计算检测到递归调用 '{id.IdName}'");

            try
            {
                var returnExpression = ExtractReturnExpression(function.Body, position);
                var result = EvaluateExpression(returnExpression, frame, depth + 1);
                EnsureAnnotation(result, function.Id?.AssumptionType, position, $"函数 '{id.IdName}' 的返回值");
                return result;
            }
            finally
            {
                _callStack.Remove(function);
            }
        }

        internal static LangExpression ExtractReturnExpression(BlockStatement body, SourcePosition callPosition)
        {
            var statements = body.OtherStatements;
            if (body.ImportStatements.Count == 0 && statements.Count == 1 &&
                statements[0] is ReturnStatement returnStatement)
                return returnStatement.Expression;
            throw new CompileTimeError(callPosition,
                "编译期计算只允许调用单一 return 表达式体的纯函数");
        }

        private object? EvaluateOperation(Operation operation, Dictionary<string, object?> variables, int depth)
        {
            if (operation.Left is null)
            {
                var unaryValue = EvaluateExpression(operation.Right!, variables, depth + 1);
                return operation.Opera switch
                {
                    // 显式以 object 作为分支类型，避免 int 分支被提升为 double。
                    LangTokenType.Minus => (object)(unaryValue switch
                    {
                        int i => i == int.MinValue
                            ? throw new CompileTimeError(operation.Position, "编译期整数算术溢出")
                            : (object)-i,
                        double d => (object)-d,
                        _ => throw new CompileTimeError(operation.Position, "编译期一元负号只支持数值")
                    }),
                    LangTokenType.Exclamation or LangTokenType.Not => !RequireBool(unaryValue, operation),
                    _ => throw new CompileTimeError(operation.Position,
                        $"编译期计算不支持一元操作符 '{operation.Opera}'")
                };
            }

            if (operation.Opera == LangTokenType.And)
            {
                var leftBool = RequireBool(EvaluateExpression(operation.Left, variables, depth + 1), operation.Left);
                return leftBool && RequireBool(EvaluateExpression(operation.Right!, variables, depth + 1), operation.Right!);
            }
            if (operation.Opera == LangTokenType.Or)
            {
                var leftBool = RequireBool(EvaluateExpression(operation.Left, variables, depth + 1), operation.Left);
                return leftBool || RequireBool(EvaluateExpression(operation.Right!, variables, depth + 1), operation.Right!);
            }

            var left = EvaluateExpression(operation.Left, variables, depth + 1);
            var right = EvaluateExpression(operation.Right!, variables, depth + 1);
            try
            {
                return CheckFinite(operation.Opera switch
                {
                    LangTokenType.Plus => Add(left, right, operation.Position),
                    LangTokenType.Minus => Subtract(left, right, operation.Position),
                    LangTokenType.Star => Multiply(left, right, operation.Position),
                    LangTokenType.Slash => Divide(left, right, operation.Position),
                    LangTokenType.Percent => Modulo(left, right, operation.Position),
                    LangTokenType.Equals => AreEqual(left, right),
                    LangTokenType.NotEquals => !AreEqual(left, right),
                    LangTokenType.LessThan or LangTokenType.LessThanEquals
                        or LangTokenType.GreaterThan or LangTokenType.GreaterThanEquals =>
                        EvaluateComparison(operation.Opera, left, right, operation.Position),
                    _ => throw new CompileTimeError(operation.Position,
                        $"编译期计算不支持运算符 '{operation.Opera}'")
                }, operation.Position);
            }
            catch (OverflowException)
            {
                throw new CompileTimeError(operation.Position, "编译期整数算术溢出");
            }
        }

        private static object? CheckFinite(object? value, SourcePosition position) =>
            value is double number && !double.IsFinite(number)
                ? throw new CompileTimeError(position, "编译期浮点数溢出")
                : value;

        private static object Add(object? left, object? right, SourcePosition position)
        {
            if (left is string a && right is string b)
            {
                if ((long)a.Length + b.Length > MaxStringLength)
                    throw new CompileTimeError(position, "编译期计算结果超过字符串大小预算");
                return a + b;
            }
            if (left is int li && right is int ri)
                return checked(li + ri);
            if (TryDouble(left, right, out var ld, out var rd))
                return ld + rd;
            throw new CompileTimeError(position, "编译期加法只支持 int/double 或同类型字符串");
        }

        private static object Subtract(object? left, object? right, SourcePosition position)
        {
            if (left is int li && right is int ri) return checked(li - ri);
            if (TryDouble(left, right, out var ld, out var rd)) return ld - rd;
            throw new CompileTimeError(position, "编译期减法只支持数值");
        }

        private static object Multiply(object? left, object? right, SourcePosition position)
        {
            if (left is int li && right is int ri) return checked(li * ri);
            if (TryDouble(left, right, out var ld, out var rd)) return ld * rd;
            throw new CompileTimeError(position, "编译期乘法只支持数值");
        }

        private static object Divide(object? left, object? right, SourcePosition position)
        {
            if (left is int li && right is int ri)
            {
                if (ri == 0) throw new CompileTimeError(position, "编译期计算发生除零");
                if (li == int.MinValue && ri == -1)
                    throw new CompileTimeError(position, "编译期整数算术溢出");
                return li / ri;
            }
            if (TryDouble(left, right, out var ld, out var rd))
            {
                if (rd == 0) throw new CompileTimeError(position, "编译期计算发生除零");
                return ld / rd;
            }
            throw new CompileTimeError(position, "编译期除法只支持数值");
        }

        private static object Modulo(object? left, object? right, SourcePosition position)
        {
            if (left is int li && right is int ri)
            {
                if (ri == 0) throw new CompileTimeError(position, "编译期计算发生除零");
                if (li == int.MinValue && ri == -1) return 0;
                return li % ri;
            }
            throw new CompileTimeError(position, "编译期取模只支持整数");
        }

        private static bool TryDouble(object? left, object? right, out double l, out double r)
        {
            if (left is int li && right is double rd) { l = li; r = rd; return true; }
            if (left is double ld && right is int ri) { l = ld; r = ri; return true; }
            if (left is double a && right is double b) { l = a; r = b; return true; }
            l = 0; r = 0; return false;
        }

        private static bool AreEqual(object? left, object? right)
        {
            if (left is null || right is null) return left is null && right is null;
            if (left is int li && right is int ri) return li == ri;
            if (left is double ld && right is double rd) return ld == rd;
            if (left is int l2 && right is double r2) return l2 == r2;
            if (left is double l3 && right is int r3) return l3 == r3;
            return left.GetType() == right.GetType() && left.Equals(right);
        }

        private static bool EvaluateComparison(LangTokenType op, object? left, object? right, SourcePosition position)
        {
            if (op == LangTokenType.Equals) return AreEqual(left, right);
            if (op == LangTokenType.NotEquals) return !AreEqual(left, right);
            if (left is bool or null || right is bool or null)
                throw new CompileTimeError(position, "编译期大小比较只支持数值或同类型字符");
            if (TryDouble(left, right, out var ld, out var rd))
                return op switch
                {
                    LangTokenType.LessThan => ld < rd,
                    LangTokenType.LessThanEquals => ld <= rd,
                    LangTokenType.GreaterThan => ld > rd,
                    _ => ld >= rd
                };
            if (left is int a && right is int b)
                return op switch
                {
                    LangTokenType.LessThan => a < b,
                    LangTokenType.LessThanEquals => a <= b,
                    LangTokenType.GreaterThan => a > b,
                    _ => a >= b
                };
            if (left is char ca && right is char cb)
                return op switch
                {
                    LangTokenType.LessThan => ca < cb,
                    LangTokenType.LessThanEquals => ca <= cb,
                    LangTokenType.GreaterThan => ca > cb,
                    _ => ca >= cb
                };
            if (left is string sa && right is string sb)
                return op switch
                {
                    LangTokenType.LessThan => string.CompareOrdinal(sa, sb) < 0,
                    LangTokenType.LessThanEquals => string.CompareOrdinal(sa, sb) <= 0,
                    LangTokenType.GreaterThan => string.CompareOrdinal(sa, sb) > 0,
                    _ => string.CompareOrdinal(sa, sb) >= 0
                };
            throw new CompileTimeError(position, "编译期大小比较两侧类型不兼容");
        }

        private static bool RequireBool(object? value, LangExpression node)
        {
            if (value is bool boolean) return boolean;
            throw new CompileTimeError(node.Position, "编译期逻辑/条件表达式必须是布尔值");
        }

        private static bool RequireBool(object? value, Operation node)
        {
            if (value is bool boolean) return boolean;
            throw new CompileTimeError(node.Position, "编译期逻辑/条件表达式必须是布尔值");
        }
    }

    private static void ValidateComptimeSyntax(LangExpression expression,
        HashSet<string> allowedVariables,
        Dictionary<string, List<FunctionSyntax>> functions,
        HashSet<string> visiting,
        HashSet<string> validatedCalls,
        SourcePosition fallbackPosition)
    {
        switch (expression)
        {
            case ScalarLiteralExpression:
            case ComptimeExpression { Expression: ScalarLiteralExpression }:
                return;
            case ComptimeExpression comptime:
                ValidateComptimeSyntax(comptime.Expression, allowedVariables, functions, visiting, validatedCalls,
                    fallbackPosition);
                return;
            case LangId id:
                if (!allowedVariables.Contains(id.IdName))
                {
                    throw new CompileTimeError(id.Position.Line > 0 ? id.Position : fallbackPosition,
                        $"编译期计算不能读取外部变量或动态绑定 '{id.IdName}'");
                }
                return;
            case ChainedComparisonExpression chain:
                foreach (var operand in chain.Operands)
                    ValidateComptimeSyntax(operand, allowedVariables, functions, visiting, validatedCalls,
                        fallbackPosition);
                return;
            case TernaryExpression ternary:
                ValidateComptimeSyntax(ternary.Condition, allowedVariables, functions, visiting, validatedCalls,
                    fallbackPosition);
                ValidateComptimeSyntax(ternary.TrueExpression, allowedVariables, functions, visiting, validatedCalls,
                    fallbackPosition);
                ValidateComptimeSyntax(ternary.FalseExpression, allowedVariables, functions, visiting, validatedCalls,
                    fallbackPosition);
                return;
            case Operation operation:
                if (operation.Left is not null)
                    ValidateComptimeSyntax(operation.Left, allowedVariables, functions, visiting, validatedCalls,
                        fallbackPosition);
                if (operation.Right is not null)
                    ValidateComptimeSyntax(operation.Right, allowedVariables, functions, visiting, validatedCalls,
                        fallbackPosition);
                if (operation.Opera is LangTokenType.Dot or LangTokenType.QuestionDot or
                    LangTokenType.LeftParen or LangTokenType.LeftBracket)
                {
                    throw new CompileTimeError(operation.Position.Line > 0 ? operation.Position : fallbackPosition,
                        $"编译期计算不支持表达式节点 '{operation.Opera}'（禁止动态派发与互操作）");
                }
                return;
            case FunctionCallExpression call:
                ValidateComptimeCall(call.FunctionExpression, call.Arguments, call.NamedArguments, functions, visiting,
                    validatedCalls, call.Position.Line > 0 ? call.Position : fallbackPosition);
                foreach (var argument in call.Arguments)
                    ValidateComptimeSyntax(argument, allowedVariables, functions, visiting, validatedCalls,
                        fallbackPosition);
                foreach (var named in call.NamedArguments)
                    ValidateComptimeSyntax(named.Value, allowedVariables, functions, visiting, validatedCalls,
                        fallbackPosition);
                return;
            case CallExpression call:
                ValidateComptimeCall(new LangId(call.Id.IdName, position: call.Id.Position), call.Arguments,
                    call.NamedArguments, functions, visiting, validatedCalls,
                    call.Position.Line > 0 ? call.Position : fallbackPosition);
                foreach (var argument in call.Arguments)
                    ValidateComptimeSyntax(argument, allowedVariables, functions, visiting, validatedCalls,
                        fallbackPosition);
                foreach (var named in call.NamedArguments)
                    ValidateComptimeSyntax(named.Value, allowedVariables, functions, visiting, validatedCalls,
                        fallbackPosition);
                return;
            default:
                throw new CompileTimeError(expression.Position.Line > 0 ? expression.Position : fallbackPosition,
                    $"编译期计算不支持表达式类型 '{expression.GetType().Name}'（禁止 I/O、动态派发、互操作与副作用）");
        }
    }

    private static void ValidateComptimeCall(LangExpression callee, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument>? namedArguments,
        Dictionary<string, List<FunctionSyntax>> functions,
        HashSet<string> visiting,
        HashSet<string> validatedCalls,
        SourcePosition position)
    {
        if (callee is not LangId id)
            throw new CompileTimeError(position, "编译期计算只允许调用同模块中静态可解析的纯函数");
        if (namedArguments is { Count: > 0 })
            throw new CompileTimeError(position, $"编译期调用 '{id.IdName}' 不支持命名实参");
        if (!functions.TryGetValue(id.IdName, out var overloads))
            throw new CompileTimeError(position,
                $"编译期计算不能调用未在模块中静态解析的函数 '{id.IdName}'（禁止 I/O、反射、版本文件等）");
        var matching = overloads.Where(candidate => candidate.Parameters.Count == arguments.Count).ToList();
        if (matching.Count != 1)
        {
            throw new CompileTimeError(position, matching.Count == 0
                ? $"编译期调用 '{id.IdName}' 的实参数量不符：候选重载 {overloads.Count} 个"
                : $"编译期调用 '{id.IdName}' 存在歧义：{matching.Count} 个同元数重载，首版不支持重载解析");
        }

        var function = matching[0];
        if (function.IsAsync || function.Decorators is { Count: > 0 } || function.GenericParameters is { Count: > 0 })
            throw new CompileTimeError(position, $"编译期计算不能调用异步、带装饰器或泛型的函数 '{id.IdName}'");
        if (!function.IsExpressionBody)
            throw new CompileTimeError(position,
                $"编译期计算只允许调用无副作用的表达式体函数 '{id.IdName}'");
        var callKey = $"{id.IdName}/{arguments.Count}";
        if (validatedCalls.Contains(callKey))
            return;
        if (!visiting.Add(callKey))
            throw new CompileTimeError(position, $"编译期计算检测到递归调用 '{id.IdName}'");
        try
        {
            var returnExpression = Evaluator.ExtractReturnExpression(function.Body, position);
            ValidateComptimeSyntax(returnExpression,
                new HashSet<string>(function.Parameters.Select(static parameter => parameter.IdName),
                    StringComparer.Ordinal),
                functions, visiting, validatedCalls, position);
            validatedCalls.Add(callKey);
        }
        finally
        {
            visiting.Remove(callKey);
        }
    }

    private static ScalarLiteralExpression ToLiteral(object? value, SourcePosition position)
    {
        var literal = value switch
        {
            null => new LiteralSyntax(LiteralKind.Null, null, position),
            int i => new LiteralSyntax(LiteralKind.Int, i, position),
            double d => new LiteralSyntax(LiteralKind.Double, d, position),
            bool b => new LiteralSyntax(LiteralKind.Bool, b, position),
            string s => new LiteralSyntax(LiteralKind.String, s, position),
            char c => new LiteralSyntax(LiteralKind.Char, c, position),
            _ => throw new CompileTimeError(position, "编译期折叠结果必须是内置标量")
        };
        return new ScalarLiteralExpression(literal);
    }
}
