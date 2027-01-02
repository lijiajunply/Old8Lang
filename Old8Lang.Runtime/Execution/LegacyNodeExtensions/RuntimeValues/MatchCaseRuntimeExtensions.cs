using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Execution;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.Intermediates;

/// <summary>
/// MatchCase 的模式匹配执行辅助（阶段 2 从语法节点迁出）。
/// </summary>
internal static class MatchCaseRuntimeExtensions
{

    /// <summary>
    /// 执行元组解构匹配
    /// </summary>
    private static bool MatchTuple(MatchCase node, LangValueType value, VariateManager manager,
        out Dictionary<string, LangValueType>? boundValues)
    {
        boundValues = null;

        if (node.TuplePattern is null)
            return false;

        // 检查值是否是元组类型
        if (value is not TupleLangValue tuple)
            return false;

        // 将元组展平为列表
        var tupleElements = FlattenTuple(tuple);

        // 检查元素数量是否匹配
        if (tupleElements.Count != node.TuplePattern.Elements.Count)
            return false;

        // 逐个匹配元组元素
        boundValues = new Dictionary<string, LangValueType>();

        for (int i = 0; i < node.TuplePattern.Elements.Count; i++)
        {
            var patternElement = node.TuplePattern.Elements[i];
            var tupleElement = tupleElements[i];

            // 通配符 _ 匹配任意值，不绑定
            if (patternElement.IsWildcard)
            {
                continue;
            }

            // 变量绑定：绑定值到变量
            if (patternElement.Variable is not null)
            {
                boundValues[patternElement.Variable] = tupleElement;
                continue;
            }

            // 值匹配：比较值是否相等
            if (patternElement.Value is not null)
            {
                var patternValue = patternElement.Value.Accept(RuntimeVisitors.CreateInterpreter(manager));
                if (!tupleElement.Equal(patternValue))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>
    /// 执行类型匹配（带可选守卫条件）
    /// </summary>
    private static bool MatchType(MatchCase node, LangValueType value, VariateManager manager,
        out Dictionary<string, LangValueType>? boundValues)
    {
        boundValues = null;

        if (node.TypeAnnotation is null || node.BindingVariable is null)
            return false;

        // 检查类型是否匹配
        if (!MatchesAnnotation(value, node.TypeAnnotation))
            return false;

        // 创建临时作用域来绑定变量，用于守卫条件评估
        boundValues = new Dictionary<string, LangValueType>
        {
            [node.BindingVariable] = value
        };

        // 如果有守卫条件，需要在绑定变量后评估守卫条件
        if (node.GuardCondition is not null)
        {
            // 添加新的子作用域并绑定变量
            manager.AddChildren();
            try
            {
                var tempId = new LangId(node.BindingVariable);
                // 守卫期绑定只在本子作用域遮蔽同名外层变量，Set 会写穿外层已存在的绑定
                manager.SetLocal(tempId, value);

                // 评估守卫条件
                var guardResult = node.GuardCondition.Accept(RuntimeVisitors.CreateInterpreter(manager));

                // 守卫条件必须是布尔类型
                if (guardResult is BoolLangValue boolValue)
                {
                    return boolValue.Value;
                }

                // 非布尔类型的守卫条件视为 false
                return false;
            }
            finally
            {
                manager.RemoveChildren();
            }
        }

        return true;
    }

    /// <summary>
    /// 执行结构模式（对象/列表）匹配，并在守卫条件下使用临时作用域验证绑定。
    /// 守卫失败或模式不匹配时不返回任何绑定，避免污染外层作用域。
    /// </summary>
    private static bool MatchStructural(StructuralPattern? pattern, MatchCase node, LangValueType value,
        VariateManager manager, out Dictionary<string, LangValueType>? boundValues)
    {
        boundValues = null;

        if (pattern is null)
            return false;

        var rawBindings = StructuralPatternRuntime.TryMatch(pattern, value,
            name => ResolveUnionPatternType(manager, name), manager);
        if (rawBindings is null)
            return false;

        var langBindings = StructuralPatternRuntime.ToLangValueBindings(rawBindings);

        if (node.GuardCondition is not null)
        {
            manager.AddChildren();
            try
            {
                // 守卫期绑定必须只在本子作用域遮蔽同名外层变量，不能通过 Set 写穿外层。
                foreach (var (name, boundValue) in langBindings)
                    manager.SetLocal(new LangId(name), boundValue);

                var guardResult = node.GuardCondition.Accept(RuntimeVisitors.CreateInterpreter(manager));
                if (guardResult is not BoolLangValue { Value: true })
                    return false;
            }
            finally
            {
                manager.RemoveChildren();
            }
        }

        boundValues = langBindings;
        return true;
    }

    /// <summary>
    /// 把模式里的类型名解析到当前解释器作用域可见的声明身份。
    /// 支持选择性别名（AState）、模块别名限定（A.State）与泛型声明名。
    /// </summary>
    private static UnionPatternResolution? ResolveUnionPatternType(VariateManager manager, string typeName)
    {
        var segments = typeName.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            return null;

        LangValueType? current = manager.GetValue(new LangId(segments[0]));
        for (var i = 1; i < segments.Length && current is not null; i++)
        {
            current = current is UnifiedModule module ? module.GetSymbol(segments[i]) : null;
        }

        if (current is TypeTemplate template)
            return new UnionPatternResolution(template.DeclarationIdentity, template.ClassName);

        if (segments.Length == 1 && manager.ResolveTypeTemplate(typeName) is { } resolved)
            return new UnionPatternResolution(resolved.DeclarationIdentity, resolved.ClassName);

        return Old8Lang.Bytecode.Core.VMContext.CurrentVM?.ResolveUnionPatternType(typeName);
    }

    /// <summary>
    /// 执行范围匹配
    /// </summary>
    private static bool MatchRange(MatchCase node, LangValueType value, VariateManager manager)
    {
        if (node.RangePattern is null)
            return false;

        // 计算范围的起始值和结束值
        var startValue = node.RangePattern.Start.Accept(RuntimeVisitors.CreateInterpreter(manager));
        var endValue = node.RangePattern.End.Accept(RuntimeVisitors.CreateInterpreter(manager));

        // 只支持数值类型的范围匹配
        if (!TryGetNumericValue(value, out var numValue))
            return false;

        if (!TryGetNumericValue(startValue, out var startNum))
            return false;

        if (!TryGetNumericValue(endValue, out var endNum))
            return false;

        // 检查是否在范围内
        bool inRange = true;

        if (node.RangePattern.IncludeStart)
        {
            inRange &= numValue >= startNum;
        }
        else
        {
            inRange &= numValue > startNum;
        }

        if (node.RangePattern.IncludeEnd)
        {
            inRange &= numValue <= endNum;
        }
        else
        {
            inRange &= numValue < endNum;
        }

        return inRange;
    }

    /// <summary>类型别名按其声明约束匹配，其余注解按基础类型匹配。</summary>
    private static bool MatchesAnnotation(LangValueType value, string annotation) =>
        TypeSystem.TypeAliasRuntime.MatchInstance(annotation, value, baseType => MatchesAnnotation(value, baseType)) ??
        CheckTypeMatch(value, annotation);

    /// <summary>
    /// 检查值的类型是否匹配给定的类型注解
    /// </summary>
    private static bool CheckTypeMatch(LangValueType value, string typeAnnotation)
    {
        return typeAnnotation.ToLowerInvariant() switch
        {
            "int" => value is IntLangValue,
            "double" => value is DoubleLangValue,
            "string" => value is StringLangValue,
            "bool" => value is BoolLangValue,
            "char" => value is CharLangValue,
            "list" => value is ListLangValue,
            "dict" => value is DictionaryLangValue,
            "tuple" => value is TupleLangValue,
            "array" => value is ArrayLangValue,
            _ => false
        };
    }

    /// <summary>
    /// 尝试从值中获取数值
    /// </summary>
    private static bool TryGetNumericValue(LangValueType value, out double numValue)
    {
        numValue = 0;

        switch (value)
        {
            case IntLangValue intVal:
                numValue = intVal.Value;
                return true;
            case DoubleLangValue doubleVal:
                numValue = doubleVal.Value;
                return true;
            case CharLangValue charVal:
                numValue = charVal.Value;
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// 获取元组的元素列表
    /// </summary>
    private static List<LangValueType> FlattenTuple(TupleLangValue tuple)
    {
        return [.. tuple.GetItems()];
    }
    extension(MatchCase node)
    {
        /// <summary>
        /// 检查给定的值是否匹配当前 case
        /// </summary>
        /// <param name="value">要匹配的值</param>
        /// <param name="manager">变量管理器</param>
        /// <param name="boundValues">输出绑定的变量字典（变量名 -> 值）</param>
        /// <returns>是否匹配</returns>
        internal bool IsMatch(LangValueType value, VariateManager manager,
            out Dictionary<string, LangValueType>? boundValues)
        {
            boundValues = null;

            switch (node.Type)
            {
                case PatternType.Wildcard:
                    // 通配符匹配所有值；带守卫时仅守卫为真才匹配。
                    if (node.GuardCondition is not null)
                    {
                        var wildcardGuard = node.GuardCondition.Accept(RuntimeVisitors.CreateInterpreter(manager));
                        return wildcardGuard is BoolLangValue { Value: true };
                    }
                    return true;

                case PatternType.VariableBinding:
                    // 变量绑定匹配所有值，并绑定变量
                    if (node.BindingVariable is not null)
                    {
                        boundValues = new Dictionary<string, LangValueType>
                        {
                            [node.BindingVariable] = value
                        };
                    }
                    return true;

                case PatternType.Value:
                    // 无负载联合标签：先按声明/标签匹配，兼容省略泛型实参的写法；非 union 目标回退值匹配。
                    if (node.UnionPattern is not null && MatchStructural(node.UnionPattern, node, value, manager, out boundValues))
                        return true;
                    // 值匹配：计算 pattern 表达式并比较
                    if (node.Pattern is not null)
                    {
                        var patternValue = node.Pattern.Accept(RuntimeVisitors.CreateInterpreter(manager));
                        if (!value.Equal(patternValue))
                            return false;
                        if (node.GuardCondition is not null)
                        {
                            var guardResult = node.GuardCondition.Accept(RuntimeVisitors.CreateInterpreter(manager));
                            return guardResult is BoolLangValue { Value: true };
                        }
                        return true;
                    }
                    return false;

                case PatternType.Tuple:
                    // 元组解构匹配
                    return MatchTuple(node, value, manager, out boundValues);

                case PatternType.TypeMatch:
                    // 类型匹配（带可选守卫条件）
                    return MatchType(node, value, manager, out boundValues);

                case PatternType.Object:
                    // 对象结构模式（带可选守卫条件）
                    return MatchStructural(node.ObjectPattern, node, value, manager, out boundValues);

                case PatternType.List:
                    // 列表结构模式（带可选守卫条件）
                    return MatchStructural(node.ListPattern, node, value, manager, out boundValues);

                case PatternType.Union:
                    // 联合标签构造模式（带可选守卫条件）
                    return MatchStructural(node.UnionPattern, node, value, manager, out boundValues);

                case PatternType.Or:
                    // or 模式（多选一结构模式）
                    return MatchStructural(node.OrPattern, node, value, manager, out boundValues);

                case PatternType.Range:
                    // 范围匹配
                    return MatchRange(node, value, manager);

                default:
                    return false;
            }
        }
    }
}
