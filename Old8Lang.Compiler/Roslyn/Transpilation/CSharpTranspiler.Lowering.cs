using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

/// <summary>
/// 类型化降级：每个表达式只发射一次，同时得到代码与静态类型。能证明类型时生成原生 C#，
/// 否则生成与动态形态相同的 Runtime 原语调用。
/// </summary>
public sealed partial class CSharpTranspiler
{
    private const string DynamicOps = "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics";

    /// <summary>已降级但尚未使用的子表达式，供随后的普通路径直接使用。</summary>
    private readonly Dictionary<LangExpression, Lowered> _loweredLeaves = new(ReferenceEqualityComparer.Instance);

    private string EmitExpression(LangExpression expression) =>
        _typedLowering ? Lower(expression, default).Code : EmitExpressionCore(expression);

    private Lowered Lower(LangExpression expression, LowerContext context)
    {
        if (_loweredLeaves.Count > 0 && _loweredLeaves.Remove(expression, out var cached)) return cached;
        switch (expression)
        {
            case ScalarLiteralExpression literal:
                return new Lowered(EmitLiteral(literal), LiteralType(literal));
            case LangId id:
                return LowerIdentifier(id);
            // 条件模式是 Operation 的子类，必须先交给模式发射。
            case Operation { Opera: not (LangTokenType.Dot or LangTokenType.QuestionDot) } operation
                when operation is not PatternConditionExpression:
                return LowerOperation(operation, context);
            case Operation member when TryLowerQualifiedStaticCall(member, out var lowered):
                return lowered;
            case Operation { Opera: LangTokenType.Dot } member when TryLowerPrivateListCount(member, out var lowered):
                return lowered;
            case Operation { Opera: LangTokenType.Dot } member when TryLowerMember(member, out var lowered):
                return lowered;
            case ThisExpression when CurrentLayout is { } current:
                return new Lowered("this", current.Type);
            case LambdaExpression:
                // 创建闭包不会出错，不需要位置。
                return new Lowered(EmitExpressionCore(expression), StaticType.Object);
            case IndexExpression { IsSafe: false } index:
                return LowerIndexRead(index.Target, index.Key);
            case NestedIndexExpression { IsSafe: false } nested:
                return LowerIndexRead(nested.Target, nested.Index);
            case TernaryExpression ternary when CanLowerTernary(ternary):
                return LowerTernary(ternary);
            case CallExpression { Initializers: not { Count: > 0 } } call
                when TryLowerCall(call.Id.IdName, call.Arguments, call.NamedArguments, call.Position, context,
                    out var lowered):
                return lowered;
            case FunctionCallExpression { FunctionExpression: LangId callId, Initializers: not { Count: > 0 } } call
                when TryLowerCall(callId.IdName, call.Arguments, call.NamedArguments, call.Position, context,
                    out var lowered):
                return lowered;
            case Instance instance
                when TryLowerCall(instance.Id.IdName, instance.Ids, instance.NamedArgs, instance.Position, context,
                    out var lowered):
                return lowered;
            default:
                var code = EmitUnloweredExpression(expression);
                // 未被通用路径取用的接收者缓存不得留给同一节点的下次发射。
                if (expression is Operation { Left: { } unused }) _loweredLeaves.Remove(unused);
                return new Lowered(code,
                    expression is StringTemplateValue ? StaticType.String : StaticType.Object);
        }
    }

    private static StaticType LiteralType(ScalarLiteralExpression literal) => literal.Kind switch
    {
        LiteralKind.Int => StaticType.Int,
        LiteralKind.Double => StaticType.Double,
        LiteralKind.Bool => StaticType.Bool,
        LiteralKind.String or LiteralKind.RawString => StaticType.String,
        LiteralKind.Char => StaticType.Char,
        LiteralKind.Null => StaticType.Null,
        _ => StaticType.Object
    };

    private Lowered LowerIdentifier(LangId id)
    {
        if (id.IdName != "_" && FindLocal(id.IdName) is { } local)
            return new Lowered(EmitIdentifier(id), SlotType(local));
        if (id.IdName != "_" && _plan.TopLevel.TryGetValue(id.IdName, out var global) && !global.HasDeletion)
            return LowerTopLevelRead(id, global);
        if (id.IdName != "_" && !_plan.TopLevel.ContainsKey(id.IdName) && CurrentLayout is { } current &&
            TryLowerFieldRead(new Lowered("this", current.Type), current, id.IdName, id.Position, out var member))
            return member;
        // 变量与函数值读取自带位置；类成员和标准库成员经桥接层，可能依赖当前语句位置。
        if (FindFunctions(id.IdName).Count == 0) _needsMark = true;
        return new Lowered(EmitIdentifier(id), StaticType.Object);
    }

    private Lowered LowerTopLevelRead(LangId id, VariableSlotInfo global)
    {
        var type = StaticType.FromClr(global.CSharpType);
        // 编译期的未声明检查与动态形态共用一处；读取本身免去 ReadGlobal 的调用与装箱。
        _ = EmitIdentifier(id);
        var field = GlobalFieldName(id.IdName);
        if (!_isRootModule || _definiteTopLevel.Contains(id.IdName)) return new Lowered(field, type);
        return new Lowered(
            $"({GlobalInitName(id.IdName)} ? {field} : throw {FastOps}.UndefinedName(" +
            $"{CSharpLiteralEncoder.String(id.IdName)}, {SourceArguments(id.Position)}))", type);
    }

    /// <summary>展开为“文件, 行, 列”三个常量实参，供冷路径构造位置。</summary>
    private string SourceArguments(SourcePosition position)
    {
        var file = !string.IsNullOrEmpty(position.FileName) ? position.FileName : _sourcePath;
        return $"{CSharpLiteralEncoder.String(file)}, {(position.Line > 0 ? position.Line : 1)}, " +
               $"{Math.Max(0, position.Column)}";
    }

    private bool CanLowerTernary(TernaryExpression ternary) =>
        !(_inAsyncFunction && ContainsAwait(ternary)) && !ContainsPatternCondition(ternary);

    private static bool ContainsPatternCondition(LangExpression expression)
    {
        var patterns = new List<PatternConditionExpression>();
        CollectPatternConditions(expression, patterns);
        return patterns.Count > 0;
    }

    private Lowered LowerTernary(TernaryExpression ternary)
    {
        var condition = RequireBool(Lower(ternary.Condition, default));
        var whenTrue = Lower(ternary.TrueExpression, default);
        var whenFalse = Lower(ternary.FalseExpression, default);
        if (whenTrue.Type == whenFalse.Type && whenTrue.Type.Kind is not (StaticKind.Object or StaticKind.Null))
            return new Lowered($"({condition} ? {whenTrue.Code} : {whenFalse.Code})", whenTrue.Type);
        return new Lowered($"({condition} ? (object?)({whenTrue.Code}) : (object?)({whenFalse.Code}))",
            StaticType.Object);
    }

    private static string RequireBool(Lowered value) => value.Type.Kind == StaticKind.Bool
        ? value.Code
        : $"{DynamicOps}.RequireConditionBool({value.Code})";

    private Lowered Dynamic(string method, Lowered left, Lowered right, StaticType type)
    {
        _needsMark = true;
        return new Lowered($"{DynamicOps}.{method}({left.Code}, {right.Code})", type);
    }

    private Lowered LowerOperation(Operation operation, LowerContext context)
    {
        if (operation.Left is null) return LowerUnary(operation, context);
        switch (operation.Opera)
        {
            case LangTokenType.Is or LangTokenType.IsNot:
                _needsMark = true;
                return new Lowered(EmitOperation(operation), StaticType.Bool);
            case LangTokenType.As or LangTokenType.NullishCoalescing or LangTokenType.Caret:
                _needsMark = true;
                return new Lowered(EmitOperation(operation), StaticType.Object);
            case LangTokenType.LessThan or LangTokenType.GreaterThan
                or LangTokenType.LessThanEquals or LangTokenType.GreaterThanEquals
                when IsBooleanExpression(operation.Left) || IsBooleanExpression(operation.Right):
                throw new InvalidOperationError(operation.Position, "布尔值不支持大小比较");
        }

        if (operation.Right is null) throw Unsupported("二元运算缺少操作数", operation.Position);
        var left = Lower(operation.Left, context);
        var right = Lower(operation.Right, context);
        return operation.Opera switch
        {
            LangTokenType.Plus => LowerAddition(left, right, context),
            LangTokenType.Minus => LowerSubtraction(left, right),
            LangTokenType.Star => LowerMultiplication(left, right),
            LangTokenType.Slash => LowerDivision(left, right),
            LangTokenType.Percent => LowerRemainder(left, right),
            LangTokenType.Equals => LowerEquality(left, right, negated: false),
            LangTokenType.NotEquals => LowerEquality(left, right, negated: true),
            LangTokenType.LessThan => LowerRelational(left, right, operation.Opera, "<", "Less"),
            LangTokenType.GreaterThan => LowerRelational(left, right, operation.Opera, ">", "Greater"),
            LangTokenType.LessThanEquals => LowerRelational(left, right, operation.Opera, "<=", "LessEqual"),
            LangTokenType.GreaterThanEquals => LowerRelational(left, right, operation.Opera, ">=", "GreaterEqual"),
            LangTokenType.In => Dynamic("In", left, right, StaticType.Bool),
            LangTokenType.And => new Lowered($"({RequireBool(left)} && {RequireBool(right)})", StaticType.Bool),
            LangTokenType.Or => new Lowered($"({RequireBool(left)} || {RequireBool(right)})", StaticType.Bool),
            LangTokenType.Xor => new Lowered($"({RequireBool(left)} ^ {RequireBool(right)})", StaticType.Bool),
            _ => throw Unsupported($"R1 转译器暂不支持运算符 {operation.Opera}", operation.Position)
        };
    }

    private Lowered LowerUnary(Operation operation, LowerContext context)
    {
        var operand = Lower(operation.Right ?? throw Unsupported("一元运算缺少操作数", operation.Position), context);
        switch (operation.Opera)
        {
            case LangTokenType.Plus:
                return operand;
            case LangTokenType.Minus when operand.Type.Kind == StaticKind.Int:
                return operand with { Code = NegateIntCode(operand.Code) };
            case LangTokenType.Minus when operand.Type.Kind == StaticKind.Double:
                return operand with { Code = $"(-({operand.Code}))" };
            case LangTokenType.Exclamation when operand.Type.Kind == StaticKind.Bool:
                return operand with { Code = $"(!({operand.Code}))" };
            case LangTokenType.NullIdentityCheck:
                return new Lowered($"{DynamicOps}.IsNull({operand.Code})", StaticType.Bool);
            case LangTokenType.Minus or LangTokenType.Exclamation:
                _needsMark = true;
                var method = operation.Opera == LangTokenType.Minus ? "Negate" : "Not";
                return new Lowered($"{DynamicOps}.{method}({operand.Code})", StaticType.Object);
            default:
                throw Unsupported($"R1 转译器暂不支持一元运算符 {operation.Opera}", operation.Position);
        }
    }

    /// <summary>int 运算一律检查溢出，冷路径以所在语句的位置抛出 <c>OVERFLOW_ERROR</c>。</summary>
    private string CheckedInt(string method, string left, string right) =>
        $"{FastOps}.{method}({left}, {right}, {SourceArguments(_statementPosition)})";

    private string NegateIntCode(string operand) =>
        int.TryParse(operand, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out _)
            ? $"(-{operand})"
            : $"{FastOps}.NegateChecked({operand}, {SourceArguments(_statementPosition)})";

    private static string AsDouble(Lowered value) =>
        value.Type.Kind == StaticKind.Int ? $"((double)({value.Code}))" : value.Code;

    private Lowered LowerAddition(Lowered left, Lowered right, LowerContext context)
    {
        switch (left.Type.Kind, right.Type.Kind)
        {
            case (StaticKind.Int, StaticKind.Int):
                return new Lowered(CheckedInt("AddChecked", left.Code, right.Code), StaticType.Int);
            case (StaticKind.String, StaticKind.String):
                return new Lowered($"{FastOps}.Concat({left.Code}, {right.Code})", StaticType.String);
        }

        if (left.Type.IsNumeric && right.Type.IsNumeric)
        {
            return new Lowered(context.NativeDouble
                ? $"({AsDouble(left)} + {AsDouble(right)})"
                : $"{FastOps}.AddDouble({AsDouble(left)}, {AsDouble(right)})", StaticType.Double);
        }

        return Dynamic("Add", left, right, StaticType.Object);
    }

    private Lowered LowerSubtraction(Lowered left, Lowered right)
    {
        if (left.Type.Kind == StaticKind.Int && right.Type.Kind == StaticKind.Int)
            return new Lowered(CheckedInt("SubtractChecked", left.Code, right.Code), StaticType.Int);
        if (!left.Type.IsNumeric || !right.Type.IsNumeric) return Dynamic("Sub", left, right, StaticType.Object);
        // 动态形态中 int - double 不检查 NaN，double - x 检查。
        return new Lowered(left.Type.Kind == StaticKind.Int
            ? $"({AsDouble(left)} - {right.Code})"
            : $"{FastOps}.SubtractDouble({left.Code}, {AsDouble(right)})", StaticType.Double);
    }

    private Lowered LowerMultiplication(Lowered left, Lowered right)
    {
        if (left.Type.Kind == StaticKind.Int && right.Type.Kind == StaticKind.Int)
            return new Lowered(CheckedInt("MultiplyChecked", left.Code, right.Code), StaticType.Int);
        return left.Type.IsNumeric && right.Type.IsNumeric
            ? new Lowered($"{FastOps}.MultiplyDouble({AsDouble(left)}, {AsDouble(right)})", StaticType.Double)
            : Dynamic("Mul", left, right, StaticType.Object);
    }

    private Lowered LowerDivision(Lowered left, Lowered right)
    {
        if (left.Type.Kind == StaticKind.Int && right.Type.Kind == StaticKind.Int)
        {
            return new Lowered(IsSafeDivisor(right.Code)
                ? $"({left.Code} / {right.Code})"
                : $"{FastOps}.DivideInt({left.Code}, {right.Code}, {SourceArguments(_statementPosition)})",
                StaticType.Int);
        }

        return left.Type.IsNumeric && right.Type.IsNumeric
            ? new Lowered($"{FastOps}.DivideDouble({AsDouble(left)}, {AsDouble(right)}, " +
                          $"{SourceArguments(_statementPosition)})", StaticType.Double)
            : Dynamic("Div", left, right, StaticType.Object);
    }

    private Lowered LowerRemainder(Lowered left, Lowered right)
    {
        if (left.Type.Kind != StaticKind.Int || right.Type.Kind != StaticKind.Int)
            return Dynamic("Mod", left, right, StaticType.Object);
        return new Lowered(IsSafeDivisor(right.Code)
            ? $"({left.Code} % {right.Code})"
            : $"{FastOps}.RemainderInt({left.Code}, {right.Code}, {SourceArguments(_statementPosition)})",
            StaticType.Int);
    }

    /// <summary>正整数字面量除数既不会除零，也不会触发 <c>int.MinValue / -1</c> 溢出。</summary>
    private static bool IsSafeDivisor(string code) =>
        int.TryParse(code, System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var divisor) && divisor > 0;

    private Lowered LowerEquality(Lowered left, Lowered right, bool negated)
    {
        var symbol = negated ? "!=" : "==";
        var (leftKind, rightKind) = (left.Type.Kind, right.Type.Kind);
        if (left.Type.IsNumeric && right.Type.IsNumeric && leftKind != rightKind)
            return new Lowered($"({AsDouble(left)} {symbol} {AsDouble(right)})", StaticType.Bool);
        if (left.Type.IsScalar && leftKind == rightKind)
            return new Lowered($"({left.Code} {symbol} {right.Code})", StaticType.Bool);
        if (rightKind == StaticKind.Null && leftKind is StaticKind.String or StaticKind.Class)
            return new Lowered($"({left.Code} is {(negated ? "not " : string.Empty)}null)", StaticType.Bool);
        return Dynamic(negated ? "NotEqual" : "Equal", left, right, StaticType.Bool);
    }

    private Lowered LowerRelational(Lowered left, Lowered right, LangTokenType opera, string symbol, string method)
    {
        var (leftKind, rightKind) = (left.Type.Kind, right.Type.Kind);
        if (left.Type.IsNumeric && right.Type.IsNumeric)
        {
            return new Lowered(leftKind == rightKind
                ? $"({left.Code} {symbol} {right.Code})"
                : $"({AsDouble(left)} {symbol} {AsDouble(right)})", StaticType.Bool);
        }

        if (leftKind == StaticKind.Char && rightKind == StaticKind.Char)
            return new Lowered($"({left.Code} {symbol} {right.Code})", StaticType.Bool);
        if (leftKind == StaticKind.String && rightKind == StaticKind.String)
        {
            return new Lowered($"{FastOps}.{StringComparisonMethod(opera)}({left.Code}, {right.Code})",
                StaticType.Bool);
        }

        return Dynamic(method, left, right, StaticType.Bool);
    }

    private bool TryLowerCall(string name, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments, SourcePosition position, LowerContext context,
        out Lowered lowered)
    {
        lowered = default;
        if (Old8Lang.TypeSystem.TypeAliasRuntime.IsDistinctTypeName(name)) return false;
        if (FindDirectLambda(name) is { } lambda)
            return TryLowerDirectLambdaCall(lambda, arguments, namedArguments, position, isTopLevel: false, out lowered);
        if (TryLowerTopLevelLambdaCall(name, arguments, namedArguments, position, out lowered)) return true;
        return TryLowerNamedFunctionCall(name, arguments, namedArguments, position, out lowered);
    }

    /// <summary>
    /// 直接调用 lambda。局部 lambda 在两种形态下都就地校验实参；顶层 lambda 的动态形态是函数值调用，
    /// 须先求值全部实参再校验，实参也按普通表达式求值。
    /// </summary>
    private bool TryLowerDirectLambdaCall(DirectLambdaInfo info, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments, SourcePosition position, bool isTopLevel,
        out Lowered lowered)
    {
        lowered = default;
        // 形状不符时由动态路径给出参数错误。
        if (namedArguments.Count != 0 || arguments.Count != info.Parameters.Count ||
            arguments.Any(static argument => argument is SpreadElementExpression))
        {
            return false;
        }

        var values = arguments.Select((argument, index) => isTopLevel
            ? Lower(argument, default)
            : LowerForSlot(argument, StaticType.FromClr(info.Parameters[index].ClrType))).ToList();
        if (isTopLevel && ValidatesBeforeEvaluation(info, arguments, values))
        {
            KeepLowered(arguments, values);
            return false;
        }

        var parts = new List<string>(arguments.Count);
        for (var index = 0; index < arguments.Count; index++)
        {
            var parameter = info.Parameters[index];
            var type = StaticType.FromClr(parameter.ClrType);
            var value = values[index];
            if (TryCoerce(value, type, out var code))
            {
                parts.Add(code);
                continue;
            }

            _needsMark = true;
            var annotation = NormalizeAnnotation(parameter.Parameter.AssumptionType) ?? parameter.ClrType;
            parts.Add(ConvertObjectToScalar(
                $"{DynamicOps}.ValidateParameterType({value.Code}, {CSharpLiteralEncoder.String(annotation)}, " +
                $"{CSharpLiteralEncoder.String(parameter.Parameter.IdName)}, " +
                $"{CSharpLiteralEncoder.String(info.Name)}, {PositionExpression(position)})", parameter.ClrType));
        }

        lowered = new Lowered($"{info.CSharpName}({string.Join(", ", parts)})",
            StaticType.FromClr(info.ReturnClrType));
        return true;
    }

    /// <summary>已证明的值能否无校验地放入目标类型；int 可放入 double，派生类可放入基类。</summary>
    private bool TryCoerce(Lowered value, StaticType target, out string code)
    {
        code = value.Code;
        if (value.Type == target) return true;
        if (value.Type.Kind == StaticKind.Null && target.Kind is StaticKind.String or StaticKind.Class) return true;
        if (value.Type.Kind == StaticKind.Class && target.Kind == StaticKind.Class)
            return IsAssignable(value.Type, target);
        if (value.Type.Kind != StaticKind.Int || target.Kind != StaticKind.Double) return false;
        code = AsDouble(value);
        return true;
    }

    /// <summary>为标量槽位降级；纯标量表达式沿用既有的原生浮点加法规则。</summary>
    private Lowered LowerForSlot(LangExpression value, StaticType target) =>
        Lower(value, new LowerContext(
            target.Kind is StaticKind.Double or StaticKind.Bool && ContainsAddition(value) &&
            IsPureScalar(value, target)));

    private static bool ContainsAddition(LangExpression? expression) => expression is Operation operation &&
        (operation.Opera == LangTokenType.Plus || ContainsAddition(operation.Left) ||
         ContainsAddition(operation.Right));

    /// <summary>复用既有纯标量判定；它会试发射实参，须还原其间登记的局部函数与位置标记。</summary>
    private bool IsPureScalar(LangExpression value, StaticType target)
    {
        var needsMark = _needsMark;
        var pending = _pendingFunctions.Count > 0 ? _pendingFunctions.Peek() : null;
        var count = pending?.Count ?? 0;
        var pure = TryEmitTypedExpression(value, target.ClrText, out _);
        if (pending is not null && pending.Count > count) pending.RemoveRange(count, pending.Count - count);
        _needsMark = needsMark;
        return pure;
    }
}
