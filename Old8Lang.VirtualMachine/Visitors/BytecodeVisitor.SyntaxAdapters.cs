using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Execution;
using Old8Lang.LangParser;
using Old8Lang.Bytecode.Core;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using Old8Lang.Error;
using Old8Lang.Syntax;

namespace Old8Lang.AST.Visitor;

// 字节码/VM 后端专属的语法节点适配：标量/集合字面量、简单调用与 lambda 表达式。
public partial class BytecodeVisitor
{
    /// <summary>访问嵌套索引表达式。</summary>
    public Instruction? VisitNestedIndexExpression(NestedIndexExpression node) =>
        VisitNestedIndexAccess(LiteralCollectionRuntimeFactory.CreateNestedIndex(node));

    /// <summary>访问嵌套切片表达式。</summary>
    public Instruction? VisitNestedSliceExpression(NestedSliceExpression node) =>
        VisitNestedSliceAccess(LiteralCollectionRuntimeFactory.CreateNestedSlice(node));

    /// <summary>生成索引表达式的字节码。</summary>
    public Instruction? VisitIndexExpression(IndexExpression node) =>
        VisitLangListItem(LiteralCollectionRuntimeFactory.CreateIndex(node));

    /// <summary>生成切片表达式的字节码。</summary>
    public Instruction? VisitSliceExpression(SliceExpression node) =>
        VisitSliceLangValue(LiteralCollectionRuntimeFactory.CreateSlice(node));

    /// <summary>生成范围字面量的字节码。</summary>
    public Instruction? VisitRangeLiteralExpression(RangeLiteralExpression node) =>
        VisitRangeLangValue(LiteralCollectionRuntimeFactory.CreateRange(node));

    /// <summary>生成元组字面量的字节码。</summary>
    public Instruction? VisitTupleLiteralExpression(TupleLiteralExpression node) =>
        VisitTupleLangValue(LiteralCollectionRuntimeFactory.CreateTuple(node));

    /// <summary>生成字典字面量的字节码（支持展开项）。</summary>
    public Instruction? VisitDictionaryLiteralExpression(DictionaryLiteralExpression node)
    {
        if (!node.Items.Any(item => item is DictionarySpreadItem))
            return VisitDictionaryLangValue(LiteralCollectionRuntimeFactory.CreateDictionary(node));

        MarkPosition(node);
        var dictionaryLocal = _compiler.AllocateLocal($"<dict_literal_{GetCurrentPosition()}>");
        Emit(OpCode.NewDict, 0);
        Emit(OpCode.StoreLocal, dictionaryLocal);
        foreach (var item in node.Items)
        {
            Emit(OpCode.LoadLocal, dictionaryLocal);
            if (item is DictionarySpreadItem spread)
            {
                spread.Source.Accept(this);
                Emit(OpCode.CallNative, new object[] { 2, "__dict_spread" });
            }
            else if (item is DictionaryKeyValueItem pair)
            {
                pair.Key.Accept(this);
                pair.Value.Accept(this);
                Emit(OpCode.CallNative, new object[] { 3, "__dict_set" });
            }
            Emit(OpCode.Pop);
        }

        Emit(OpCode.LoadLocal, dictionaryLocal);
        _compiler.FreeLocal(dictionaryLocal);
        return null;
    }

    /// <summary>生成字典推导式字节码：立即物化、嵌套循环与模式绑定。</summary>
    public Instruction? VisitDictionaryComprehensionExpression(DictionaryComprehensionExpression node)
    {
        MarkPosition(node);
        var dictionaryLocal = _compiler.AllocateLocal($"<dictcomp_{GetCurrentPosition()}>");
        Emit(OpCode.NewDict, 0);
        Emit(OpCode.StoreLocal, dictionaryLocal);
        EmitDictionaryComprehensionClause(node, 0, dictionaryLocal, 0);
        Emit(OpCode.LoadLocal, dictionaryLocal);
        _compiler.FreeLocal(dictionaryLocal);
        return null;
    }

    private void EmitDictionaryComprehensionClause(DictionaryComprehensionExpression node, int clauseIndex,
        int dictionaryLocal, int depth)
    {
        if (clauseIndex >= node.Clauses.Count)
        {
            Emit(OpCode.LoadLocal, dictionaryLocal);
            node.Key.Accept(this);
            node.Value.Accept(this);
            Emit(OpCode.CallNative, new object[] { 3, "__dict_set" });
            Emit(OpCode.Pop);
            return;
        }

        var clause = node.Clauses[clauseIndex];
        clause.Iterable.Accept(this);
        Emit(OpCode.GetIterator);
        var iteratorLocal = _compiler.AllocateLocal($"<dictcomp_iterator_{GetCurrentPosition()}_{depth}>");
        Emit(OpCode.StoreLocal, iteratorLocal);
        var tryStart = GetCurrentPosition();
        var loopStart = GetCurrentPosition();

        Emit(OpCode.LoadLocal, iteratorLocal);
        Emit(OpCode.IteratorMoveNext);
        var jumpExit = GetCurrentPosition();
        Emit(OpCode.JumpIfFalse, -1);

        Emit(OpCode.IteratorCurrent);
        var itemLocal = _compiler.AllocateLocal($"<dictcomp_item_{GetCurrentPosition()}_{depth}>");
        Emit(OpCode.StoreLocal, itemLocal);

        Emit(OpCode.LoadLocal, itemLocal);
        Emit(OpCode.LoadConst, _compiler.AddConstant(StructuralPatternDescriptor.Encode(clause.Pattern)));
        Emit(OpCode.CallNative, new object[] { 2, "__structural_match" });
        var bindingsLocal = _compiler.AllocateLocal($"<dictcomp_bind_{GetCurrentPosition()}_{depth}>");
        Emit(OpCode.StoreLocal, bindingsLocal);

        Emit(OpCode.LoadLocal, bindingsLocal);
        Emit(OpCode.IsNull);
        var skipJump = GetCurrentPosition();
        Emit(OpCode.JumpIfTrue, -1);

        _compiler.EnterScope();
        var names = StructuralPatternRuntime.CollectBindingNames(clause.Pattern);
        var bindingLocals = new int[names.Length];
        for (var index = 0; index < names.Length; index++)
        {
            var target = _compiler.DeclareLocalVariable(names[index]);
            bindingLocals[index] = target;
        }

        for (var index = 0; index < names.Length; index++)
        {
            Emit(OpCode.LoadLocal, bindingsLocal);
            Emit(OpCode.LoadConst, _compiler.AddConstant(index));
            Emit(OpCode.GetIndex);
            Emit(OpCode.RefreshLocalBinding, bindingLocals[index]);
            Emit(OpCode.StoreLocal, bindingLocals[index]);
        }

        var guardJump = -1;
        if (clause.Condition is not null)
        {
            clause.Condition.Accept(this);
            Emit(OpCode.CallNative, new object[] { 1, "__require_bool" });
            guardJump = GetCurrentPosition();
            Emit(OpCode.JumpIfFalse, -1);
        }

        EmitDictionaryComprehensionClause(node, clauseIndex + 1, dictionaryLocal, depth + 1);
        _compiler.LeaveScope();

        PatchJump(skipJump, GetCurrentPosition());
        if (guardJump >= 0)
            PatchJump(guardJump, GetCurrentPosition());
        Emit(OpCode.Pop); // 弹出留在栈上的迭代器
        Emit(OpCode.Jump, loopStart);

        var tryEnd = GetCurrentPosition();
        var loopEnd = tryEnd;
        PatchJump(jumpExit, loopEnd);
        Emit(OpCode.Pop); // 退出时弹出迭代器
        Emit(OpCode.LoadLocal, iteratorLocal);
        Emit(OpCode.DisposeResource);
        var jumpAfterDispose = GetCurrentPosition();
        Emit(OpCode.Jump, -1);

        var finallyStart = GetCurrentPosition();
        Emit(OpCode.LoadLocal, iteratorLocal);
        Emit(OpCode.DisposeResource);
        var finallyEnd = GetCurrentPosition();
        var afterDispose = GetCurrentPosition();
        PatchJump(jumpAfterDispose, afterDispose);
        _compiler.AddExceptionTableEntry(new ExceptionTableEntry
        {
            TryStart = tryStart,
            TryEnd = tryEnd,
            CatchStart = -1,
            CatchEnd = -1,
            FinallyStart = finallyStart,
            FinallyEnd = finallyEnd,
            ExceptionType = null,
            ExceptionVariable = null,
            ExceptionVariableIndex = -1
        });

        _compiler.FreeLocal(iteratorLocal);
        _compiler.FreeLocal(itemLocal);
        _compiler.FreeLocal(bindingsLocal);
        foreach (var bindingLocal in bindingLocals)
            _compiler.FreeLocal(bindingLocal);
    }

    /// <summary>生成同方向链式比较字节码：中间值缓存到局部，失败短路。</summary>
    public Instruction? VisitChainedComparisonExpression(ChainedComparisonExpression node)
    {
        MarkPosition(node);
        var previousLocal = _compiler.AllocateLocal($"<chain_{GetCurrentPosition()}>");
        node.Operands[0].Accept(this);
        Emit(OpCode.StoreLocal, previousLocal);
        var endJumps = new List<int>();
        for (var index = 0; index < node.Operators.Count; index++)
        {
            var rightLocal = _compiler.AllocateLocal($"<chain_{GetCurrentPosition()}_{index}>");
            node.Operands[index + 1].Accept(this);
            Emit(OpCode.StoreLocal, rightLocal);
            Emit(OpCode.LoadLocal, previousLocal);
            Emit(OpCode.LoadLocal, rightLocal);
            Emit(node.Operators[index] switch
            {
                LangTokenType.LessThan => OpCode.Less,
                LangTokenType.LessThanEquals => OpCode.LessEqual,
                LangTokenType.GreaterThan => OpCode.Greater,
                LangTokenType.GreaterThanEquals => OpCode.GreaterEqual,
                _ => throw new InvalidOperationError(node, $"链式比较不支持运算符 {node.Operators[index]}")
            });
            var falseJump = GetCurrentPosition();
            Emit(OpCode.JumpIfFalse, -1);
            endJumps.Add(falseJump);
            Emit(OpCode.LoadLocal, rightLocal);
            Emit(OpCode.StoreLocal, previousLocal);
            _compiler.FreeLocal(rightLocal);
        }

        Emit(OpCode.LoadTrue);
        var endJump = GetCurrentPosition();
        Emit(OpCode.Jump, -1);
        var falseTarget = GetCurrentPosition();
        foreach (var jump in endJumps)
            PatchJump(jump, falseTarget);
        Emit(OpCode.LoadFalse);
        PatchJump(endJump, GetCurrentPosition());
        _compiler.FreeLocal(previousLocal);
        return null;
    }

    /// <summary>生成列表字面量的字节码。</summary>
    public Instruction? VisitListLiteralExpression(ListLiteralExpression node) =>
        VisitListLangValue(LiteralCollectionRuntimeFactory.CreateList(node));

    /// <summary>生成数组字面量的字节码。</summary>
    public Instruction? VisitArrayLiteralExpression(ArrayLiteralExpression node) =>
        VisitArrayLangValue(new ArrayLangValue(node.Elements, position: node.Position));

    /// <summary>生成标量字面量的字节码。</summary>
    public Instruction? VisitScalarLiteralExpression(ScalarLiteralExpression node) =>
        ScalarLiteralRuntimeValueFactory.Create(node).Accept(this);

    /// <summary>访问简单函数调用。</summary>
    public Instruction? VisitCallExpression(CallExpression node)
    {
        if (node.Id.IdName is "__async_scope_begin" or "__async_scope_success"
            or "__async_scope_failure" or "__async_scope_early")
        {
            MarkPosition(node);
            foreach (var argument in node.Arguments)
                argument.Accept(this);
            Emit(OpCode.CallNative, new object[] { node.Arguments.Count, node.Id.IdName });
            return null;
        }

        if (TypeAliasRuntime.IsDistinctTypeName(node.Id.IdName))
        {
            MarkPosition(node);
            EmitDistinctConstruct(node.Id.IdName, node.Arguments, node.Position);
            return null;
        }

        var instruction = node.ToInstance().Accept(this);
        if (node.Initializers is { Count: > 0 })
        {
            foreach (var member in node.Initializers)
            {
                Emit(OpCode.Dup);
                member.Value.Accept(this);
                Emit(OpCode.SetField, "\u0001" + member.Name);
            }
        }
        Emit(OpCode.SetField, "\u0002__validate_required");
        return instruction;
    }

    private void EmitDistinctConstruct(string name, IReadOnlyList<LangExpression> arguments,
        SourcePosition position)
    {
        foreach (var argument in arguments)
            argument.Accept(this);
        Emit(OpCode.LoadConst, _compiler.AddConstant(name));
        Emit(OpCode.LoadConst, _compiler.AddConstant(arguments.Count));
        Emit(OpCode.LoadConst, _compiler.AddConstant(position.Line));
        Emit(OpCode.LoadConst, _compiler.AddConstant(position.Column));
        Emit(OpCode.LoadConst, _compiler.AddConstant(position.FileName ?? string.Empty));
        Emit(OpCode.CallNative, new object[] { arguments.Count + 5, "__distinct_construct" });
    }

    /// <summary>生成 record with 的字节码：克隆后按顺序求值更新项。</summary>
    public Instruction? VisitWithExpression(WithExpression node)
    {
        node.Target.Accept(this);
        Emit(OpCode.CallNative, new object[] { 1, "__record_clone" });
        foreach (var update in node.Updates)
        {
            Emit(OpCode.LoadConst, _compiler.AddConstant(update.Name));
            update.Value.Accept(this);
        }
        Emit(OpCode.CallNative, new object[] { 1 + node.Updates.Count * 2, "__record_with" });
        return null;
    }

    /// <summary>访问 lambda 表达式。</summary>
    public Instruction? VisitLambdaExpression(LambdaExpression node) =>
        LambdaExpressionRuntimeFactory.Create(node).Accept(this);

    public Instruction? VisitAwaitUsingValidateExpression(AwaitUsingValidateExpression node)
    {
        MarkPosition(node);
        node.Operand.Accept(this);
        Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Line));
        Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Column));
        Emit(OpCode.CallNative, new object[] { 3, "__await_using_validate" });
        return null;
    }

    public Instruction? VisitAwaitUsingCombineExpression(AwaitUsingCombineExpression node)
    {
        MarkPosition(node);
        node.BodyError.Accept(this);
        node.CleanupError.Accept(this);
        Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Line));
        Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Column));
        Emit(OpCode.CallNative, new object[] { 4, "__await_using_combine" });
        return null;
    }

    public Instruction? VisitAwaitUsingRethrowExpression(AwaitUsingRethrowExpression node)
    {
        MarkPosition(node);
        node.ErrorValue.Accept(this);
        Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Line));
        Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Column));
        Emit(OpCode.CallNative, new object[] { 3, "__await_using_rethrow" });
        return null;
    }

    /// <summary>Result 传播只能出现在赋值位置，应由语句降级处理。</summary>
    public Instruction? VisitResultPropagationExpression(ResultPropagationExpression node) =>
        throw new Error.InvalidOperationError(node, "Result 传播只能出现在赋值运算符 `<-?` 位置");

    /// <summary>生成 Result 传播前的运行时校验原生调用。</summary>
    public Instruction? VisitResultValidationExpression(ResultValidationExpression node)
    {
        MarkPosition(node);
        node.Operand.Accept(this);
        Emit(OpCode.LoadConst, _compiler.AddConstant(node.TargetReturnType));
        Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Line));
        Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Column));
        Emit(OpCode.CallNative, new object[] { 4, "__result_validate" });
        return null;
    }

    /// <summary>把 async scope 降为作用域句柄 + try/catch 完成调用。</summary>
    public Instruction? VisitAsyncScopeStatement(AsyncScopeStatement node)
    {
        MarkPosition(node);
        var id = GetCurrentPosition();
        var position = node.Position;
        var handleId = new LangId($"__async_scope_handle_{id}", position: position);
        var errorId = new LangId($"__async_scope_error_{id}", position: position);
        var caughtId = new LangId(ExceptionTableEntry.AsyncScopeCatch, position: position);

        var beginCall = new CallExpression(new LangId("__async_scope_begin", position: position),
            [], null, position);
        var init = new SetStatement(handleId, beginCall, position);
        var clearError = new SetStatement(errorId,
            new ScalarLiteralExpression(LiteralSyntax.Null(position)), position);

        var bodyBlock = new BlockStatement(
            [.. node.Block.ImportStatements, .. node.Block.OtherStatements], node.Block.Position);
        var catchAssign = new SetStatement(errorId, caughtId, position);
        var catchClause = new CatchClause([], CatchBindingKind.Named, caughtId, null,
            new BlockStatement(new List<OldStatement> { catchAssign }, position), position, position);
        var innerTry = new TryStatement(bodyBlock, [catchClause], null, null, position);

        var errorCheck = new Operation(errorId, LangTokenType.NotEquals,
            new ScalarLiteralExpression(LiteralSyntax.Null(position)), position);
        var failureCall = new CallExpression(new LangId("__async_scope_failure", position: position),
            [handleId, errorId], null, position);
        var successCall = new CallExpression(new LangId("__async_scope_success", position: position),
            [handleId], null, position);
        var failureBlock = new BlockStatement(new List<OldStatement>
        {
            new FuncRunStatement(failureCall, position)
        }, position);
        var successBlock = new BlockStatement(new List<OldStatement>
        {
            new FuncRunStatement(successCall, position)
        }, position);
        var outcomeIf = new IfStatement(new IfChild(errorCheck, failureBlock, position), [], successBlock, position);
        var outerTryBody = new BlockStatement(new List<OldStatement> { innerTry, outcomeIf }, position);

        var earlyCall = new CallExpression(new LangId("__async_scope_early", position: position),
            [handleId], null, position);
        var finallyBlock = new BlockStatement(new List<OldStatement>
        {
            new FuncRunStatement(earlyCall, position)
        }, position);
        var outerTry = new TryStatement(outerTryBody, [], null, finallyBlock, position);
        var lowered = new BlockStatement(new List<OldStatement> { init, clearError, outerTry }, position);
        // 与 if、await using 一致：用独立子作用域承载块内首次声明的变量。
        return new IfStatement(
            new IfChild(new ScalarLiteralExpression(LiteralSyntax.Bool(true, position)), lowered, position),
            [], null, position).Accept(this);
    }

    /// <summary>强类型别名值作为运行期对象直接参与字节码求值。</summary>
    public Instruction? VisitDistinctValueLangValue(DistinctValueLangValue node)
    {
        MarkPosition(node);
        node.BaseValue.Accept(this);
        Emit(OpCode.LoadConst, _compiler.AddConstant(node.TypeIdentity));
        Emit(OpCode.LoadConst, _compiler.AddConstant(node.TypeName));
        Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Line));
        Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Column));
        Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.FileName ?? string.Empty));
        Emit(OpCode.CallNative, new object[] { 6, "__distinct_restore" });
        return null;
    }

    /// <summary>类型声明由程序准备阶段统一登记，运行时语句不产生产出。</summary>
    public Instruction? VisitTypeAliasDeclaration(TypeAliasDeclaration node)
    {
        MarkPosition(node);
        return null;
    }

    /// <summary>编译期计算在字节码生成阶段折叠为常量，不产生运行期求值。</summary>
    public Instruction? VisitComptimeExpression(ComptimeExpression node) =>
        Old8Lang.Runtime.Contracts.ComptimeRuntime.Evaluate(node).Accept(this);

    /// <summary>nameof 在编译期只解析名字与声明成员，并生成常量字符串。</summary>
    public Instruction? VisitNameOfExpression(NameOfExpression node)
    {
        var segments = node.Segments;
        var first = segments[0].IdName;
        if (!_compiler.HasVisibleBinding(first))
            throw new NameError(node, first);

        if (segments.Count > 1)
        {
            var dotted = first;
            var ownerTypeName = _compiler.ResolveVisibleTypeName(first);
            foreach (var segment in segments.Skip(1))
            {
                dotted += "." + segment.IdName;
                if (ownerTypeName is null ||
                    !_compiler.TryGetDeclaredMemberType(ownerTypeName, segment.IdName, out var memberType))
                    throw new NameError(node, dotted);
                ownerTypeName = memberType;
            }
        }

        Emit(OpCode.LoadConst, _compiler.AddConstant(node.LastName));
        return null;
    }

    private string? ResolveNameOfAssignedType(LangExpression value)
    {
        return value switch
        {
            CallExpression call when _compiler.IsKnownClassTypeName(call.Id.IdName) => call.Id.IdName,
            Instance instance when _compiler.IsKnownClassTypeName(instance.Id.IdName) => instance.Id.IdName,
            _ => null
        };
    }
}
