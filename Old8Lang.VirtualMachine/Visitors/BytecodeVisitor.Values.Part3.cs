using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error.Enhanced;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Implementations;
using Old8Lang.Bytecode.Closures;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from BytecodeVisitor.Values.</summary>
public partial class BytecodeVisitor
{

    /// <summary>
    /// 生成列表推导式中一层 for 子句的字节码
    /// </summary>
    /// <param name="level">当前层节点</param>
    /// <param name="resultLocalIndex">收集结果的列表所在局部变量下标</param>
    /// <param name="depth">嵌套深度，仅用于生成唯一的临时变量名</param>
    private void EmitComprehensionLevel(ListComprehension level, int resultLocalIndex, int depth)
    {
        int iteratorLocalIndex = _compiler.AllocateLocal($"<comprehension_iterator_{GetCurrentPosition()}_{depth}>");

        // 求值可迭代对象并取出迭代器
        level.Iterable.Accept(this);
        Emit(OpCode.GetIterator);
        Emit(OpCode.StoreLocal, iteratorLocalIndex);

        int loopStart = GetCurrentPosition();

        // 迭代器在循环开始时压栈，跳出循环时弹出，与 for-in 的栈约定保持一致
        Emit(OpCode.LoadLocal, iteratorLocalIndex);
        Emit(OpCode.IteratorMoveNext);
        int jumpIfNoMore = GetCurrentPosition();
        Emit(OpCode.JumpIfFalse, -1);

        // IteratorCurrent / IteratorMoveNext 都只做 Peek，取完当前元素后需要手动弹出迭代器
        Emit(OpCode.IteratorCurrent);

        var varName = level.Variable.IdName;
        if (_compiler.IsLocalVariable(varName))
        {
            Emit(OpCode.StoreLocal, _compiler.GetLocalIndex(varName));
        }
        else
        {
            Emit(OpCode.StoreLocal, _compiler.DeclareLocalVariable(varName));
        }

        Emit(OpCode.Pop);

        // 条件筛选
        int jumpIfConditionFalse = -1;
        if (level.Condition is not null)
        {
            level.Condition.Accept(this);
            jumpIfConditionFalse = GetCurrentPosition();
            Emit(OpCode.JumpIfFalse, -1);
        }

        var nestedLoops = level.NestedLoops;
        if (nestedLoops is { Count: > 0 })
        {
            // 还有后续 for 子句，继续向下嵌套
            foreach (var nested in nestedLoops)
            {
                EmitComprehensionLevel(nested, resultLocalIndex, depth + 1);
            }
        }
        else
        {
            // 最内层：求值元素表达式并追加到结果列表。
            // CallNative 按约定无条件压回返回值（__list_append 返回 null），
            // 这里是语句位置，净增必须为 0，否则每轮迭代都在栈上留下残值（R11/R12）。
            Emit(OpCode.LoadLocal, resultLocalIndex);
            level.Expression.Accept(this);
            Emit(OpCode.CallNative, new object[] { 2, "__list_append" });
            Emit(OpCode.Pop);
        }

        // 本轮结束：条件不满足时直接跳到循环末尾
        int continueTarget = GetCurrentPosition();
        if (jumpIfConditionFalse >= 0)
        {
            PatchJump(jumpIfConditionFalse, continueTarget);
        }

        Emit(OpCode.Jump, loopStart);

        int loopEnd = GetCurrentPosition();
        PatchJump(jumpIfNoMore, loopEnd);

        // 跳出循环时栈上还留着迭代器
        Emit(OpCode.Pop);

        _compiler.FreeLocal(iteratorLocalIndex);
    }
    /// <summary>
    /// 访问惰性推导式节点（字节码）：外层来源立即求值，其余回调编译为闭包。
    /// </summary>
    public Instruction? VisitLazyComprehension(LazyComprehension node)
    {
        MarkPosition(node);
        var loops = node.Flatten();

        // 1. 外层来源立即求值
        node.Iterable.Accept(this);

        // 2. 层数
        Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(loops.Count));

        // 3. 每层：来源提供者（第 0 层占位 null）+ 筛选条件（可空）
        for (var i = 0; i < loops.Count; i++)
        {
            if (i > 0)
            {
                EmitLazyCallback(loops[i].Iterable, loops, i);
            }
            else
            {
                Emit(OpCode.LoadNull);
            }

            if (loops[i].Condition is not null)
            {
                EmitLazyCallback(loops[i].Condition!, loops, i + 1);
            }
            else
            {
                Emit(OpCode.LoadNull);
            }
        }

        // 4. 投影
        EmitLazyCallback(node.Expression, loops, loops.Count);

        Emit(OpCode.CallNative, new object[] { 2 + loops.Count * 2 + 1, "__lazy_comprehension" });
        return null;
    }

    /// <summary>
    /// 惰性序列语言值是解释器侧的运行时值，字节码模式不直接求值该节点。
    /// </summary>
    public Instruction? VisitLazySequenceLangValue(LazySequenceLangValue node) =>
        throw new VmUnsupportedError(node, "惰性序列值");

    private void EmitLazyCallback(LangExpression expression, List<LazyComprehension> loops, int parameterCount)
    {
        var parameters = new List<LangId>(parameterCount);
        for (var i = 0; i < parameterCount; i++)
        {
            parameters.Add(new LangId(loops[i].Variable.IdName));
        }

        var body = new BlockStatement([new ReturnStatement(expression, expression.Position)]);
        var lambda = new LambdaExpression(null, parameters, body, false, expression.Position);
        lambda.Accept(this);
    }

    /// <summary>
    /// 方法重载列表是编译期的元数据集合，本身不是可求值的表达式，因此不产出字节码。
    /// 这里返回 null 是设计如此（与 CompilerVisitor 的处理一致），并非未实现的桩。
    /// </summary>
    public Instruction? VisitMethodOverloadList(MethodOverloadList node) => null;
    public Instruction? VisitNestedIndexAccess(NestedIndexAccess node)
    {
        MarkPosition(node);
        if (node.IsSafe)
        {
            EmitSafeIndexAccess(node.BaseExpression, node.NestedIndex);
            return null;
        }

        // 访问基础表达式 (例如 array[index1] 或更深的嵌套)
        node.BaseExpression.Accept(this);

        // 访问嵌套索引 (例如 index2)
        node.NestedIndex.Accept(this);

        // 发出GetIndex指令来执行嵌套索引访问
        Emit(OpCode.GetIndex);

        return null;
    }
    public Instruction? VisitNestedSliceAccess(NestedSliceAccess node)
    {
        MarkPosition(node);
        // 访问基础表达式
        node.BaseExpression.Accept(this);

        // 访问切片起始索引
        node.SliceStart.Accept(this);

        // 访问切片结束索引(如果有)
        if (node.SliceEnd != null)
        {
            node.SliceEnd.Accept(this);
        }
        else
        {
            // 如果没有结束索引,使用int.MaxValue表示到末尾
            int constIndex = _compiler.ConstantPool.AddConstant(int.MaxValue);
            Emit(OpCode.LoadConst, constIndex);
        }

        // 访问切片步长(如果有)
        if (node.SliceStep != null)
        {
            node.SliceStep.Accept(this);
        }
        else
        {
            // 如果没有步长,默认为1
            int constIndex = _compiler.ConstantPool.AddConstant(1);
            Emit(OpCode.LoadConst, constIndex);
        }

        // 发出Slice指令
        Emit(OpCode.Slice);

        return null;
    }
    public Instruction? VisitRangeLangValue(RangeLangValue node)
    {
        MarkPosition(node);
        if (node.Start is not null)
            node.Start.Accept(this);
        else
            Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(0));

        if (node.End is not null)
            node.End.Accept(this);
        else
            Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(0));

        node.Step?.Accept(this);
        Emit(node.IncludeStart ? OpCode.LoadTrue : OpCode.LoadFalse);
        Emit(node.IncludeEnd ? OpCode.LoadTrue : OpCode.LoadFalse);

        // 无操作数的旧指令仍从栈弹出四项，显式步长使用第五项。
        Emit(OpCode.NewRange, node.Step is null ? null : true);

        return null;
    }
    public Instruction? VisitSliceLangValue(SliceLangValue node)
    {
        MarkPosition(node);
        // 访问集合变量
        node.Id.Accept(this);

        // 访问起始索引(如果有)
        if (node.Start != null)
        {
            node.Start.Accept(this);
        }
        else
        {
            // 省略起始索引：null 交给 Slice 指令按步长方向补默认值（反向切片为 length-1）
            Emit(OpCode.LoadNull);
        }

        // 访问结束索引(如果有)
        if (node.End != null)
        {
            node.End.Accept(this);
        }
        else
        {
            // 省略结束索引：null 交给 Slice 指令按步长方向补默认值（反向切片为 -1）
            Emit(OpCode.LoadNull);
        }

        // 访问步长(如果有)
        if (node.Step != null)
        {
            node.Step.Accept(this);
        }
        else
        {
            // 默认步长为1
            int constIndex = _compiler.ConstantPool.AddConstant(1);
            Emit(OpCode.LoadConst, constIndex);
        }

        // 发出Slice指令
        Emit(OpCode.Slice);

        return null;
    }
    public Instruction? VisitStringTemplateValue(StringTemplateValue node)
    {
        MarkPosition(node);
        // 字符串模板: $"Hello {name}, you are {age} years old"
        // 策略: 将所有表达式结果压入栈，创建数组，然后调用string.Concat

        var expressionList = node.ExpressionList;

        if (expressionList.Count == 0)
        {
            // 空模板,返回空字符串
            Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(""));
            return null;
        }

        // 1. 遍历所有表达式,将结果压入栈；带 D6 格式/对齐的片段先经共享格式器转为字符串
        for (var i = 0; i < expressionList.Count; i++)
        {
            var expr = expressionList[i];
            expr.Accept(this);
            var spec = i < node.FormatSpecs.Count ? node.FormatSpecs[i] : null;
            if (spec is { HasFormatting: true })
            {
                Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(spec.Format ?? string.Empty));
                Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(spec.Alignment ?? int.MinValue));
                Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(spec.Position.Line));
                Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(spec.Position.Column));
                Emit(OpCode.CallNative, new object[] { 5, "__template_format" });
            }
        }

        // 2. 创建对象数组: NewArray指令 (会从栈中弹出 expressionList.Count 个元素)
        Emit(OpCode.NewArray, expressionList.Count);

        // 3. 调用string.Concat(object[])方法
        var concatMethodName = "System.String::Concat";
        Emit(OpCode.CallNative, new object[] { 1, concatMethodName });

        return null;
    }
    public Instruction? VisitSuperExpression(SuperExpression node)
    {
        MarkPosition(node);
        // 加载 super 引用（实际上是加载当前实例 this）
        // LoadSuper 指令会将当前实例压栈，并标记为 super 上下文
        Emit(OpCode.LoadSuper);
        return null;
    }

    public Instruction? VisitThisExpression(ThisExpression node)
    {
        MarkPosition(node);
        // 加载 this 引用
        // LoadThis 指令会将当前实例压栈
        Emit(OpCode.LoadThis);
        return null;
    }

    public Instruction? VisitDslExpression(DslExpression node)
    {
        MarkPosition(node);
        var sourceFile = node.BodyPosition.FileName ?? _compiler.SourceFilePath ?? "";
        Emit(OpCode.DslExecute, new object?[]
        {
            node.DslId,
            node.Body,
            sourceFile,
            node.BodyPosition.Line,
            node.BodyPosition.Column
        });
        return null;
    }

    public Instruction VisitSuperProxy(SuperProxy node)
    {
        // SuperProxy 在字节码模式中不应该直接访问
        // 它应该通过 super.method() 或 super.field 的形式使用
        throw new NotSupportedException("SuperProxy 不应该在字节码模式中直接访问");
    }
    // 以下静态类在解释器模式下由 LangInterpreter 注册为全局对象，字节码模式尚未提供对应实现，
    // 详见 Docs/MODE_SUPPORT.md 的支持矩阵。这里显式报错以指明真实原因。

    public Instruction? VisitTaskClassLangValue(TaskClassLangValue node) =>
        throw new VmUnsupportedError(node, "Task 静态 API（Task.Delay / Task.WhenAll / Task.WhenAny）");

    public Instruction? VisitTaskCompletionSourceLangValue(TaskCompletionSourceLangValue node) =>
        throw new VmUnsupportedError(node, "TaskCompletionSource");

    public Instruction? VisitTaskFactoryClassLangValue(TaskFactoryClassLangValue node) =>
        throw new VmUnsupportedError(node, "TaskFactory");

    public Instruction? VisitTaskFactoryStaticMethodWrapper(TaskFactoryStaticMethodWrapper node) =>
        throw new VmUnsupportedError(node, "TaskFactory 静态方法");

    public Instruction? VisitTaskLangValue(TaskLangValue node) =>
        throw new VmUnsupportedError(node, "Task 实例");

    public Instruction? VisitDateTimeLangValue(DateTimeLangValue node) =>
        throw new VmUnsupportedError(node, "DateTime 实例");
    public Instruction? VisitTimeSpanLangValue(TimeSpanLangValue node) =>
        throw new VmUnsupportedError(node, "TimeSpan 实例");
    public Instruction? VisitDateTimeClassLangValue(DateTimeClassLangValue node) =>
        throw new VmUnsupportedError(node, "DateTime 静态 API");
    public Instruction? VisitTimeSpanClassLangValue(TimeSpanClassLangValue node) =>
        throw new VmUnsupportedError(node, "TimeSpan 静态 API");

    public Instruction? VisitTaskSchedulerClassLangValue(TaskSchedulerClassLangValue node) =>
        throw new VmUnsupportedError(node, "TaskScheduler");

    public Instruction? VisitTaskSchedulerLangValue(TaskSchedulerLangValue node) =>
        throw new VmUnsupportedError(node, "TaskScheduler 实例");

    public Instruction? VisitTaskStaticMethodWrapper(TaskStaticMethodWrapper node) =>
        throw new VmUnsupportedError(node, "Task 静态方法");

    public Instruction? VisitThreadClassLangValue(ThreadClassLangValue node) =>
        throw new VmUnsupportedError(node, "Thread 静态 API（Thread.Sleep / Thread.CurrentThread）");

    public Instruction? VisitThreadLangValue(ThreadLangValue node) =>
        throw new VmUnsupportedError(node, "Thread 实例");

    public Instruction? VisitThreadStaticMethodWrapper(ThreadStaticMethodWrapper node) =>
        throw new VmUnsupportedError(node, "Thread 静态方法");

    public Instruction? VisitTypeLangValue(TypeLangValue node) =>
        throw new VmUnsupportedError(node, "Type 类型对象");

    public Instruction? VisitAssertClassLangValue(AssertClassLangValue node) =>
        throw new VmUnsupportedError(node, "Assert 断言 API（Assert.Equal 等）");

    public Instruction? VisitTestRunnerClassLangValue(TestRunnerClassLangValue node) =>
        throw new VmUnsupportedError(node, "TestRunner API");

    public Instruction? VisitMockLibClassLangValue(MockLibClassLangValue node) =>
        throw new VmUnsupportedError(node, "Mock API");
    public Instruction? VisitEnumLangValue(EnumLangValue node)
    {
        MarkPosition(node);
        // 枚举值在字节码模式下加载其整数值
        Emit(OpCode.LoadConst, node.Value);
        return null;
    }
    public Instruction? VisitAssertStaticMethodWrapper(AssertStaticMethodWrapper node) =>
        throw new VmUnsupportedError(node, "Assert 静态方法");

    public Instruction? VisitMockObjectLangValue(MockObjectLangValue node) =>
        throw new VmUnsupportedError(node, "Mock 对象");

    public Instruction? VisitMockLibStaticMethodWrapper(MockLibStaticMethodWrapper node) =>
        throw new VmUnsupportedError(node, "Mock 静态方法");

    public Instruction? VisitTestRunnerStaticMethodWrapper(TestRunnerStaticMethodWrapper node) =>
        throw new VmUnsupportedError(node, "TestRunner 静态方法");

    public Instruction? VisitLockedVariableLangValue(LockedVariableLangValue node) =>
        throw new VmUnsupportedError(node, "锁变量（lock）");

    /// <summary>
    /// 生成唯一的 lambda 函数名；在类方法体内编译时带类名前缀。
    /// </summary>
    /// <remarks>
    /// 运行期按函数名的 <c>类名.</c> 前缀判断成员访问权限，方法体里的 lambda 在词法上属于
    /// 该类的成员，因此必须带上同一个前缀，否则写回 private 成员会被判为越权访问。
    /// </remarks>
    private string BuildLambdaName()
    {
        var lambdaName = $"<lambda_{Guid.NewGuid():N}>";
        return _compiler.CurrentClassName is { } className ? $"{className}.{lambdaName}" : lambdaName;
    }
}
