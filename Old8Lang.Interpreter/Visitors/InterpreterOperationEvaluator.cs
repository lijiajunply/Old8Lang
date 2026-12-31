using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.Error;
using Old8Lang.Runtime;
using Old8Lang.Error.Enhanced;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.Runtime.Dsl;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// 解释器 Operation 节点求值辅助类（一元、逻辑短路、空值合并、类型检查与二元运算）。
/// </summary>
internal static class InterpreterOperationEvaluator
{
    public static LangValueType Evaluate(InterpreterVisitor visitor, VariateManager manager, Operation node)
    {
        if (node is PatternConditionExpression patternCondition)
        {
            var matchedValue = patternCondition.MatchedValue.Accept(visitor);
            if (!IfPatternRuntime.TryMatch(patternCondition, matchedValue, manager, out var rawBindings))
                return BoolLangValue.Create(false, node.Position);
            var names = patternCondition.BindingNames;
            for (var index = 0; index < names.Count; index++)
            {
                manager.SetLocal(new LangId(names[index], position: patternCondition.Position),
                    StructuralPatternRuntime.ToLangValue(rawBindings[index]));
            }
            return BoolLangValue.Create(true, node.Position);
        }

        // 内部 null 身份判定（异步降级器生成）：按语言 null 表示判断，不经过相等重载
        if (node.Opera == LangTokenType.NullIdentityCheck)
        {
            var operand = node.Right?.Accept(new InterpreterVisitor(manager));
            return BoolLangValue.Create(operand is null or NullLangValue, node.Position);
        }

        // 处理一元运算符
        if (node.Left is null)
        {
            if (node.Opera == LangTokenType.Exclamation)
            {
                var rightExprValue = node.Right?.Accept(new InterpreterVisitor(manager));
                if (rightExprValue is AnyLangValue anyNotValue)
                    return anyNotValue.LogicalNot();
                if (rightExprValue is BoolLangValue boolNotValue)
                    return BoolLangValue.Create(!boolNotValue.Value, node.Position);
                throw new InvalidOperationError(node, "NOT运算符只支持布尔类型");
            }

            if (node.Opera == LangTokenType.Minus)
            {
                var rightValue = node.Right?.Accept(new InterpreterVisitor(manager));
                if (rightValue is IntLangValue intValue)
                {
                    if (intValue.Value == int.MinValue)
                        throw new OverflowError(node.Position, "整数取负");
                    return new IntLangValue(-intValue.Value, node.Position);
                }
                if (rightValue is DoubleLangValue doubleValue)
                    return new DoubleLangValue(-doubleValue.Value);
                if (rightValue is AnyLangValue anyNegValue)
                    return anyNegValue.Negate();
                throw new InvalidOperationError(node, "一元负号运算符只支持整数和浮点数");
            }

            throw new InvalidOperationError(node, "不支持的一元运算符");
        }

        // 处理this.id => dot_value
        if (node.Opera is LangTokenType.Dot or LangTokenType.QuestionDot && node.Left is LangId { IdName: "this" } && node.Right is not null)
        {
            var thisValue = node.Left.Accept(visitor);
            if (thisValue is AnyLangValue anyValue)
            {
                // V2 架构：直接调用 Dot，访问控制由内部实现
                return anyValue.Dot(node.Right, manager);
            }

            throw new NameError(node.Left, "this");
        }

        // 内置错误静态入口（Exception.Wrap 等）：仅在标识符未被用户绑定/导入遮蔽时生效
        if (node.Opera is LangTokenType.Dot or LangTokenType.QuestionDot &&
            node.Left is LangId ownerId &&
            LangErrorStaticApi.IsStaticOwner(ownerId.IdName) &&
            visitor.IsUnresolvedName(ownerId.IdName) &&
            node.Right is not null)
        {
            var staticRight = CallSyntaxAdapter.Normalize(node.Right);
            if (staticRight is Instance staticCall)
                return visitor.InvokeErrorStaticApi(ownerId.IdName, staticCall);
            if (staticRight is LangId methodId &&
                node.Right is FunctionCallExpression staticFunctionCall)
                return visitor.InvokeErrorStaticApi(ownerId.IdName, staticFunctionCall, methodId);
        }

        // 处理逻辑AND操作 - 短路求值
        if (node.Opera == LangTokenType.And)
        {
            var leftValue = node.Left.Accept(visitor) as BoolLangValue ??
                            throw new InvalidOperationError(node, "AND运算符只支持布尔类型");
            if (!leftValue.Value)
            {
                return BoolLangValue.Create(false, node.Position);
            }

            var rightValue = node.Right?.Accept(new InterpreterVisitor(manager)) as BoolLangValue ??
                             throw new InvalidOperationError(node, "AND运算符只支持布尔类型");
            return BoolLangValue.Create(leftValue.Value && rightValue.Value, node.Position);
        }

        // 处理逻辑OR操作 - 短路求值
        if (node.Opera == LangTokenType.Or)
        {
            var leftValue = node.Left.Accept(visitor) as BoolLangValue ?? throw new InvalidOperationError(node, "OR运算符只支持布尔类型");
            if (leftValue.Value)
            {
                return BoolLangValue.Create(true, node.Position);
            }

            var rightValue = node.Right?.Accept(new InterpreterVisitor(manager)) as BoolLangValue ??
                             throw new InvalidOperationError(node, "OR运算符只支持布尔类型");
            return BoolLangValue.Create(leftValue.Value || rightValue.Value, node.Position);
        }

        // 处理点操作；?? 安全访问在接收者为 null 时直接返回 null，参数不参与求值
        if (node.Opera is LangTokenType.Dot or LangTokenType.QuestionDot)
        {
            return InterpreterDotOperationHelper.EvaluateDot(visitor, manager, node);
        }

        // 处理其他二元运算符，运行左右操作数
        // 注意：直接在当前作用域中运行两个操作数
        // Set方法已经被修复，只在当前作用域中设置变量，不会修改外部变量
        var leftResult = node.Left.Accept(visitor);

        // 空值合并：左侧只求值一次，仅当左侧是语言 null 时才求值右侧。
        // void 是与 null 不同的语言值（见 AsyncVoidAwaitTests），`void ?? rhs` 原样返回 void。
        if (node.Opera == LangTokenType.NullishCoalescing)
        {
            if (leftResult is NullLangValue or null)
            {
                var coalescedResult = node.Right?.Accept(new InterpreterVisitor(manager)) ?? new NullLangValue(node.Position);
                return coalescedResult;
            }

            return leftResult;
        }

        if (node.Opera == LangTokenType.As)
        {
            // 处理安全类型转换操作：left as right
            // 右侧应该是一个类型标识符，如 int, double, string 等
            // 直接从 Right 表达式获取类型名称，而不是从运行结果
            string typeName;
            switch (node.Right)
            {
                case GenericInstanceExpression genericTarget
                    when InterpreterVisitor.TryResolveInterfaceTargetName(genericTarget, manager, out var interfaceName):
                    // `x as Container<int>`：运行时不保留实现处的泛型实参，
                    // 按接口名判定（与 `implements Container` 的语义兼容）。
                    typeName = interfaceName;
                    break;
                case LangId rightLangId:
                    typeName = rightLangId.IdName;
                    break;
                case TypeLangValue rightTypeLangValue:
                    typeName = rightTypeLangValue.ToString();
                    break;
                default:
                {
                    // 如果是其他表达式，尝试获取其值作为类型
                    var rightAsResult = node.Right?.Accept(new InterpreterVisitor(manager)) ?? throw new InvalidOperationError(node, "右操作数不能为空");

                    if (rightAsResult is TypeLangValue typeLangValue)
                    {
                        try
                        {
                            return leftResult.Converse(typeLangValue, manager);
                        }
                        catch (TypeError)
                        {
                            if (leftResult is DictionaryLangValue &&
                                manager.ResolveTypeTemplate(typeLangValue.Value ?? "") is { Metadata: not null })
                                throw;
                            // 安全转换失败，返回 null
                            return NullLangValue.Instance;
                        }
                    }

                    typeName = rightAsResult.ToString();
                    break;
                }
            }

            // 创建或获取类型对象
            var type = new TypeLangValue(typeName);
            try
            {
                return leftResult.Converse(type, manager);
            }
            catch (TypeError)
            {
                if (leftResult is DictionaryLangValue &&
                    manager.ResolveTypeTemplate(typeName) is { Metadata: not null })
                    throw;
                // 安全转换失败，返回 null
                return NullLangValue.Instance;
            }
        }

        if (node.Opera == LangTokenType.Is)
        {
            // 处理类型检查操作：left is right
            // 右侧应该是一个类型标识符或类名
            string typeName;
            switch (node.Right)
            {
                case GenericInstanceExpression genericTarget
                    when InterpreterVisitor.TryResolveInterfaceTargetName(genericTarget, manager, out var interfaceName):
                    // `x is Container<int>`：运行时不保留实现处的泛型实参，
                    // 按接口名判定（与 `implements Container` 的语义兼容）。
                    typeName = interfaceName;
                    break;
                case LangId rightLangId:
                    typeName = rightLangId.IdName;
                    break;
                case TypeLangValue rightTypeLangValue:
                    typeName = rightTypeLangValue.ToString();
                    break;
                default:
                {
                    // 如果是其他表达式，尝试获取其值作为类型
                    var rightIsResult = node.Right?.Accept(new InterpreterVisitor(manager)) ?? throw new InvalidOperationError(node, "右操作数不能为空");

                    if (rightIsResult is TypeLangValue typeLangValue)
                    {
                        typeName = typeLangValue.Value ?? typeLangValue.ToString();
                    }
                    else
                    {
                        typeName = rightIsResult.ToString();
                    }

                    break;
                }
            }

            // 检查左侧值是否是指定类型的实例
            return new BoolLangValue(OperationRuntimeExtensions.CheckIsInstance(leftResult, typeName, manager));
        }

        if (node.Opera == LangTokenType.IsNot)
        {
            // 处理否定类型检查操作：left is not right
            // 右侧应该是一个类型标识符或类名
            string typeName;
            switch (node.Right)
            {
                case GenericInstanceExpression genericTarget
                    when InterpreterVisitor.TryResolveInterfaceTargetName(genericTarget, manager, out var interfaceName):
                    // `x is not Container<int>`：同 is，按接口名判定。
                    typeName = interfaceName;
                    break;
                case LangId rightLangId:
                    typeName = rightLangId.IdName;
                    break;
                case TypeLangValue rightTypeLangValue:
                    typeName = rightTypeLangValue.ToString();
                    break;
                default:
                {
                    // 如果是其他表达式，尝试获取其值作为类型
                    var rightIsNotResult = node.Right?.Accept(new InterpreterVisitor(manager)) ?? throw new InvalidOperationError(node, "右操作数不能为空");

                    if (rightIsNotResult is TypeLangValue typeLangValue)
                    {
                        typeName = typeLangValue.Value ?? typeLangValue.ToString();
                    }
                    else
                    {
                        typeName = rightIsNotResult.ToString();
                    }

                    break;
                }
            }

            // 检查左侧值是否不是指定类型的实例（取反）
            return new BoolLangValue(!OperationRuntimeExtensions.CheckIsInstance(leftResult, typeName, manager));
        }

        var rightResult = node.Right?.Accept(new InterpreterVisitor(manager)) ?? throw new InvalidOperationError(node, "右操作数不能为空");

        // left xor right
        if (leftResult is BoolLangValue boolLeft && rightResult is BoolLangValue boolRight &&
            node.Opera == LangTokenType.Xor)
        {
            return BoolLangValue.Create(!boolLeft.Equal(boolRight), node.Position);
        }

        // == , < , >
        if (leftResult is not null && rightResult is not null)
        {
            switch (node.Opera)
            {
                case LangTokenType.Equals:
                    return BoolLangValue.Create(leftResult.Equal(rightResult), node.Position);
                case LangTokenType.LessThan:
                    return BoolLangValue.Create(leftResult.Less(rightResult), node.Position);
                case LangTokenType.GreaterThan:
                    return BoolLangValue.Create(leftResult.Greater(rightResult), node.Position);
                case LangTokenType.NotEquals:
                    return BoolLangValue.Create(!leftResult.Equal(rightResult), node.Position);
                case LangTokenType.LessThanEquals:
                    return BoolLangValue.Create(leftResult.LessEqual(rightResult), node.Position);
                case LangTokenType.GreaterThanEquals:
                    return BoolLangValue.Create(leftResult.GreaterEqual(rightResult), node.Position);
                case LangTokenType.In:
                    // 处理 in 操作符：检查左侧值是否存在于右侧集合中
                    if (rightResult is ILangList list)
                    {
                        return BoolLangValue.Create(list.In(leftResult), node.Position);
                    }

                    throw new InvalidOperationError(node, "in 操作符右侧必须是集合类型");
                // r (+-*/%) l
                case LangTokenType.Plus:
                    return leftResult is IntLangValue intPlusLeft
                        ? intPlusLeft.Plus(rightResult, node.Position)
                        : leftResult.Plus(rightResult);
                case LangTokenType.Minus:
                    return leftResult is IntLangValue intMinusLeft
                        ? intMinusLeft.Minus(rightResult, node.Position)
                        : leftResult.Minus(rightResult);
                case LangTokenType.Star:
                    return leftResult is IntLangValue intTimesLeft
                        ? intTimesLeft.Times(rightResult, node.Position)
                        : leftResult.Times(rightResult);
                case LangTokenType.Slash:
                    return leftResult switch
                    {
                        IntLangValue intDivLeft => intDivLeft.Divide(rightResult, node.Position),
                        DoubleLangValue doubleDivLeft => doubleDivLeft.Divide(rightResult, node.Position),
                        _ => leftResult.Divide(rightResult)
                    };
                case LangTokenType.Percent:
                    return leftResult switch
                    {
                        IntLangValue intModLeft => intModLeft.Mod(rightResult, node.Position),
                        DoubleLangValue doubleModLeft => doubleModLeft.Mod(rightResult, node.Position),
                        _ => leftResult.Mod(rightResult)
                    };
                case LangTokenType.Caret:
                    if (IsZeroNumeric(leftResult) && IsNegativeNumeric(rightResult))
                        throw new ZeroDivisionError(node.Position);
                    try { return leftResult.Power(rightResult); }
                    catch (OverflowError) when (leftResult is IntLangValue && rightResult is IntLangValue { Value: >= 0 })
                    {
                        throw new OverflowError(node.Position, "整数幂运算");
                    }
            }
        }

        throw new InvalidOperationError(node, $"不支持的操作类型: {node.OperaToString()}");
    }

    private static bool IsZeroNumeric(LangValueType value) => value switch
    {
        IntLangValue i => i.Value == 0,
        DoubleLangValue d => d.Value == 0.0,
        EnumLangValue e => e.Value == 0,
        _ => false
    };

    private static bool IsNegativeNumeric(LangValueType value) => value switch
    {
        IntLangValue i => i.Value < 0,
        DoubleLangValue d => d.Value < 0.0,
        EnumLangValue e => e.Value < 0,
        _ => false
    };
}
