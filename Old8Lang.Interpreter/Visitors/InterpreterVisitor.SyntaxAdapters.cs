using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.AST.Visitor;

// 解释后端专属的语法节点适配：标量/集合字面量、简单调用与 lambda 表达式。
// 这些适配与具体后端绑定（字节码与 IL 适配仍在各自后端中），因此随解释后端一起迁出 Runtime。
public partial class InterpreterVisitor
{
    /// <summary>访问嵌套索引表达式。</summary>
    public LangValueType VisitNestedIndexExpression(NestedIndexExpression node) =>
        VisitNestedIndexAccess(LiteralCollectionRuntimeFactory.CreateNestedIndex(node));

    /// <summary>访问嵌套切片表达式。</summary>
    public LangValueType VisitNestedSliceExpression(NestedSliceExpression node) =>
        VisitNestedSliceAccess(LiteralCollectionRuntimeFactory.CreateNestedSlice(node));

    /// <summary>求值索引表达式。</summary>
    public LangValueType VisitIndexExpression(IndexExpression node) =>
        VisitLangListItem(LiteralCollectionRuntimeFactory.CreateIndex(node));

    /// <summary>求值切片表达式。</summary>
    public LangValueType VisitSliceExpression(SliceExpression node) =>
        VisitSliceLangValue(LiteralCollectionRuntimeFactory.CreateSlice(node));

    /// <summary>求值范围字面量。</summary>
    public LangValueType VisitRangeLiteralExpression(RangeLiteralExpression node) =>
        VisitRangeLangValue(LiteralCollectionRuntimeFactory.CreateRange(node));

    // 标量字面量不可变，可按语法节点缓存；可变集合与元组每次求值必须创建独立实例，
    // 避免循环或 LINQ 中多次迭代复用同一容器导致元素互相覆写。
    private static readonly ConditionalWeakTable<ScalarLiteralExpression, LangValueType> LiteralValues = new();

    /// <summary>求值元组字面量（每次返回独立实例）。</summary>
    public LangValueType VisitTupleLiteralExpression(TupleLiteralExpression node) =>
        VisitTupleLangValue(LiteralCollectionRuntimeFactory.CreateTuple(node));

    /// <summary>按原顺序求值字典字面量（支持展开项，每次返回独立实例）。</summary>
    public LangValueType VisitDictionaryLiteralExpression(DictionaryLiteralExpression node)
    {
        var dictionary = new DictionaryLangValue(position: node.Position);
        foreach (var item in node.Items)
        {
            switch (item)
            {
                case DictionaryKeyValueItem pair:
                {
                    var key = pair.Key.Accept(this);
                    var value = pair.Value.Accept(this);
                    Old8Lang.Execution.DictionaryConstructionRuntime.SetInterpreterEntry(dictionary, key, value);
                    break;
                }
                case DictionarySpreadItem spread:
                {
                    var source = spread.Source.Accept(this);
                    Old8Lang.Execution.DictionaryConstructionRuntime.AppendInterpreterSpread(
                        dictionary, source, spread.Position);
                    break;
                }
            }
        }
        return dictionary;
    }

    /// <summary>求值字典推导式：按左侧嵌套顺序立即物化，重复键后写覆盖并保留首次位置。</summary>
    public LangValueType VisitDictionaryComprehensionExpression(DictionaryComprehensionExpression node)
    {
        var dictionary = new DictionaryLangValue(position: node.Position);

        void EvaluateClause(int index, VariateManager activeScope)
        {
            if (index == node.Clauses.Count)
            {
                var key = node.Key.Accept(new InterpreterVisitor(activeScope));
                var value = node.Value.Accept(new InterpreterVisitor(activeScope));
                Old8Lang.Execution.DictionaryConstructionRuntime.SetInterpreterEntry(dictionary, key, value);
                return;
            }

            var clause = node.Clauses[index];
            var source = clause.Iterable.Accept(new InterpreterVisitor(activeScope));
            foreach (var item in EnumerateComprehensionSource(source, clause.Iterable, activeScope))
            {
                var bindings = Old8Lang.Execution.StructuralPatternRuntime.TryMatch(
                    clause.Pattern, item, null, activeScope);
                if (bindings is null)
                    continue;

                activeScope.AddChildren();
                try
                {
                    foreach (var (name, bound) in bindings)
                    {
                        activeScope.SetLocal(new LangId(name),
                            Old8Lang.Execution.StructuralPatternRuntime.ToLangValue(bound));
                    }

                    if (clause.Condition is not null)
                    {
                        var guard = clause.Condition.Accept(new InterpreterVisitor(activeScope));
                        if (guard is not BoolLangValue guardBool)
                            throw new Old8Lang.Error.TypeError(clause.Condition,
                                $"类型不匹配: 字典推导式守卫必须是布尔值，但得到 {guard.GetType().Name}");
                        if (!guardBool.Value)
                            continue;
                    }

                    EvaluateClause(index + 1, activeScope);
                }
                finally
                {
                    activeScope.RemoveChildren();
                }
            }
        }

        EvaluateClause(0, manager);
        return dictionary;
    }

    private IEnumerable<LangValueType> EnumerateComprehensionSource(LangValueType source, LangExpression origin, VariateManager scope)
    {
        switch (source)
        {
            case GeneratorLangValue generator:
            {
                try
                {
                    while (generator.State != GeneratorLangValue.GeneratorState.Completed)
                    {
                        var value = generator.Accept(new InterpreterVisitor(scope));
                        if (generator.State == GeneratorLangValue.GeneratorState.Completed)
                            yield break;
                        yield return value;
                    }
                }
                finally
                {
                    generator.Dispose();
                }
                yield break;
            }
            case RangeLangValue range:
            {
                var evaluated = range.Accept(new InterpreterVisitor(scope));
                if (evaluated is ArrayLangValue array)
                {
                    foreach (var item in array.GetItems()) yield return item;
                    yield break;
                }
                if (evaluated is ILangList lazyItems)
                {
                    foreach (var item in lazyItems.GetItems()) yield return item;
                    yield break;
                }
                throw new Old8Lang.Error.TypeError(origin, "范围表达式必须返回数组类型");
            }
            case StringLangValue str:
                foreach (var character in str.Value)
                    yield return new CharLangValue(character);
                yield break;
            case ILangList list:
                foreach (var item in list.GetItems())
                    yield return item;
                yield break;
            default:
                throw new Old8Lang.Error.TypeError(origin,
                    $"类型不匹配: 推导式的可迭代对象必须是数组、列表、范围或字符串，但得到 {source.GetType().Name}");
        }
    }

    /// <summary>求值同方向链式比较：缓存中间值，任何一步为假立即短路。</summary>
    public LangValueType VisitChainedComparisonExpression(ChainedComparisonExpression node)
    {
        var previous = node.Operands[0].Accept(this);
        for (var index = 0; index < node.Operators.Count; index++)
        {
            var right = node.Operands[index + 1].Accept(this);
            var position = node.OperatorPositions[index];
            var result = node.Operators[index] switch
            {
                LangTokenType.LessThan => previous.Less(right),
                LangTokenType.LessThanEquals => previous.LessEqual(right),
                LangTokenType.GreaterThan => previous.Greater(right),
                LangTokenType.GreaterThanEquals => previous.GreaterEqual(right),
                LangTokenType.Equals => previous.Equal(right),
                LangTokenType.NotEquals => !previous.Equal(right),
                _ => throw new Old8Lang.Error.TypeError(position, "比较运算符",
                    node.Operators[index].ToString(), "链式比较只支持有序比较")
            };
            if (!result)
                return BoolLangValue.Create(false, node.Position);
            previous = right;
        }

        return BoolLangValue.Create(true, node.Position);
    }

    /// <summary>求值列表字面量（每次返回独立实例）。</summary>
    public LangValueType VisitListLiteralExpression(ListLiteralExpression node) =>
        VisitListLangValue(new ListLangValue(node.Elements.ToList(), position: node.Position));

    /// <summary>求值数组字面量（每次返回独立实例）。</summary>
    public LangValueType VisitArrayLiteralExpression(ArrayLiteralExpression node) =>
        VisitArrayLangValue(new ArrayLangValue(node.Elements, position: node.Position));

    /// <summary>求值标量字面量。</summary>
    public LangValueType VisitScalarLiteralExpression(ScalarLiteralExpression node) =>
        LiteralValues.GetValue(node, static n => ScalarLiteralRuntimeValueFactory.Create(n));

    /// <summary>访问简单函数调用。</summary>
    public LangValueType VisitCallExpression(CallExpression node)
    {
        if (Old8Lang.TypeSystem.TypeAliasRuntime.IsDistinctTypeName(node.Id.IdName))
        {
            var distinctArgs = node.Arguments.Select(argument => argument.Accept(this)).ToList();
            Old8Lang.TypeSystem.TypeAliasRuntime.TryCreateDistinct(node.Id.IdName, distinctArgs,
                node.Position, out var distinctResult);
            return distinctResult;
        }

        var result = node.ToInstance().Accept(this);
        return ApplyObjectInitializers(node.Initializers, result);
    }

    /// <summary>访问 lambda 表达式。</summary>
    public LangValueType VisitLambdaExpression(LambdaExpression node) =>
        LambdaExpressionRuntimeFactory.Create(node).Accept(this);

    /// <summary>record with：克隆主字段后按顺序在调用方作用域求值并写入更新项。</summary>
    public LangValueType VisitWithExpression(WithExpression node)
    {
        var target = node.Target.Accept(this);
        var clone = RecordRuntime.CloneInterpreterRecord(target, node.Position);
        var updates = new List<(string Name, LangValueType Value, SourcePosition Position)>(node.Updates.Count);
        foreach (var update in node.Updates)
            updates.Add((update.Name, update.Value.Accept(this), update.Position));
        return RecordRuntime.ApplyInterpreterRecordUpdates(clone, updates);
    }

    public LangValueType VisitAwaitUsingValidateExpression(AwaitUsingValidateExpression node)
    {
        var resource = node.Operand.Accept(this);
        Old8Lang.Execution.AwaitUsingRuntime.ValidateObject(resource, node.Position);
        return resource;
    }

    public LangValueType VisitAwaitUsingCombineExpression(AwaitUsingCombineExpression node)
    {
        var bodyError = node.BodyError.Accept(this);
        var cleanupError = node.CleanupError.Accept(this);
        Old8Lang.Execution.AwaitUsingRuntime.CombineAndThrow(bodyError, cleanupError, node.Position);
        return new VoidLangValue(node.Position);
    }

    public LangValueType VisitAwaitUsingRethrowExpression(AwaitUsingRethrowExpression node)
    {
        var errorValue = node.ErrorValue.Accept(this);
        Old8Lang.Execution.AwaitUsingRuntime.Rethrow(errorValue, node.Position);
        return new VoidLangValue(node.Position);
    }

    /// <summary>Result 传播只在赋值位置由降级处理，不应独立求值。</summary>
    public LangValueType VisitResultPropagationExpression(ResultPropagationExpression node) =>
        throw new Old8Lang.Error.TypeError(node,
            "Result 传播只能出现在赋值语句的 `<-?` 位置（例如 x <-? f()）");

    /// <summary>校验待传播的值是内置 Result 且错误类型与目标一致。</summary>
    public LangValueType VisitResultValidationExpression(ResultValidationExpression node)
    {
        var value = node.Operand.Accept(this);
        return Old8Lang.Execution.ResultPropagationRuntime.ValidateValue(
            value, node.TargetReturnType, node.Position);
    }

    /// <summary>执行结构化并发块，完成时等待并收束全部直接子任务。</summary>
    public LangValueType VisitAsyncScopeStatement(AsyncScopeStatement node)
    {
        Exception? bodyException = null;
        bool earlyExit;
        using (Old8Lang.Execution.StructuredConcurrencyRuntime.PushScope(manager.AsyncCallCancellationToken))
        {
            // 与 if、await using 一致：块内首次声明的变量不泄漏到块外。
            manager.AddChildren();
            try
            {
                node.Block.Accept(this);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                bodyException = ex;
            }
            finally
            {
                manager.RemoveChildren();
            }

            earlyExit = manager.IsReturn ||
                        manager.ControlFlowManager.BreakFlag ||
                        manager.ControlFlowManager.ContinueFlag;
            Old8Lang.Execution.StructuredConcurrencyRuntime.Complete(bodyException, earlyExit, node.Position);
        }
        return new VoidLangValue(node.Position);
    }

    /// <summary>强类型别名值本身即求值结果。</summary>
    public LangValueType VisitDistinctValueLangValue(DistinctValueLangValue node) => node;

    /// <summary>类型声明作为会话元数据登记，不在语句流中产生值。</summary>
    public LangValueType VisitTypeAliasDeclaration(TypeAliasDeclaration node) =>
        new VoidLangValue(node.Position);

    /// <summary>求值编译期计算表达式：折叠为标量常量。</summary>
    public LangValueType VisitComptimeExpression(ComptimeExpression node) =>
        Old8Lang.Runtime.Contracts.ComptimeRuntime.Evaluate(node).Accept(new InterpreterVisitor(manager));

    /// <summary>求值 nameof：只做名称解析，不执行目标。</summary>
    public LangValueType VisitNameOfExpression(NameOfExpression node) {
        var name = NameOfResolver.Resolve(manager, node);
        return new StringLangValue(name, position: node.Position);
    }
}
