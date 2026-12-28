using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 控制流语句
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitIfStatement(IfStatement node)
    {
        MarkPosition(node);
        var elseLabel = new List<int>();

        // 处理第一个if分支（主构造函数参数）
        var ifChild = GetPrimaryConstructorParameter<IfChild>(node, "ifChildBlock");
        if (ifChild != null)
        {
            // 手动处理IfChild（不使用Accept，因为IfChild不支持Visitor）
            var expression = GetPrimaryConstructorParameter<LangExpression>(ifChild, "expression");
            var blockStatement = GetPrimaryConstructorParameter<BlockStatement>(ifChild, "blockStatement");

            if (expression != null && blockStatement != null)
            {
                _compiler.EnterScope();
                try
                {
                    expression.Accept(this);
                    int jumpIfFalseIndex = GetCurrentPosition();
                    Emit(ConditionJumpOpCode(expression), -1);
                    CompileIsolatedBody(blockStatement);
                    elseLabel.Add(GetCurrentPosition());
                    Emit(OpCode.Jump, -1);
                    PatchJump(jumpIfFalseIndex, GetCurrentPosition());
                }
                finally
                {
                    _compiler.LeaveScope();
                }
            }
        }

        // 处理elif分支（主构造函数参数）
        var elifBlocks = GetPrimaryConstructorParameter<List<IfChild?>>(node, "elifBlock") ?? [];
        foreach (var elif in elifBlocks.OfType<IfChild>())
        {
            // 手动处理IfChild
            var expression = GetPrimaryConstructorParameter<LangExpression>(elif, "expression");
            var blockStatement = GetPrimaryConstructorParameter<BlockStatement>(elif, "blockStatement");

            if (expression != null && blockStatement != null)
            {
                _compiler.EnterScope();
                try
                {
                    expression.Accept(this);
                    int jumpIfFalseIndex = GetCurrentPosition();
                    Emit(ConditionJumpOpCode(expression), -1);
                    CompileIsolatedBody(blockStatement);
                    elseLabel.Add(GetCurrentPosition());
                    Emit(OpCode.Jump, -1);
                    PatchJump(jumpIfFalseIndex, GetCurrentPosition());
                }
                finally
                {
                    _compiler.LeaveScope();
                }
            }
        }

        // 处理else分支（主构造函数参数）
        var elseBlock = GetPrimaryConstructorParameter<BlockStatement>(node, "elseBlockStatement");
        if (elseBlock != null)
        {
            CompileIsolatedBody(elseBlock);
        }

        // 修补所有跳转到结束的指令
        var endLabel = GetCurrentPosition();
        foreach (var jumpIndex in elseLabel)
        {
            PatchJump(jumpIndex, endLabel);
        }

        return null;
    }


    /// <summary>
    /// if / elif 条件使用的条件跳转指令：静态类型已知为布尔的表达式沿用 <see cref="OpCode.JumpIfFalse"/>
    /// （保留优化器的「比较 + 条件跳转」融合），其余表达式走严格变体，
    /// 运行期遇到非布尔条件抛 <c>TYPE_ERROR</c>，与解释器 / IL 一致。
    /// </summary>
    private static OpCode ConditionJumpOpCode(LangExpression? condition)
    {
        return IsStaticallyBoolean(condition) ? OpCode.JumpIfFalse : OpCode.JumpIfFalseStrict;
    }

    /// <summary>
    /// 判断表达式是否在语法上必然产生布尔值。
    /// </summary>
    private static bool IsStaticallyBoolean(LangExpression? expression)
    {
        return expression switch
        {
            null => true,
            ScalarLiteralExpression { Kind: LiteralKind.Bool } => true,
            Operation operation => operation.Opera is LangTokenType.Equals
                or LangTokenType.NotEquals
                or LangTokenType.GreaterThan
                or LangTokenType.LessThan
                or LangTokenType.GreaterThanEquals
                or LangTokenType.LessThanEquals
                or LangTokenType.And
                or LangTokenType.Or
                or LangTokenType.Is
                or LangTokenType.IsNot,
            _ => false
        };
    }

    public Instruction? VisitIfChild(IfChild node)
    {
        MarkPosition(node);
        // 获取expression和blockStatement字段（主构造函数参数）
        var expression = GetPrimaryConstructorParameter<LangExpression>(node, "expression");
        var blockStatement = GetPrimaryConstructorParameter<BlockStatement>(node, "blockStatement");

        if (expression == null || blockStatement == null)
        {
            throw new Exception("IfChild节点缺少必要的字段");
        }

        // 生成条件表达式代码
        expression.Accept(this);

        // 如果条件为false,跳转到下一个分支（条件必须是布尔值）
        int jumpIfFalseIndex = GetCurrentPosition();
        Emit(ConditionJumpOpCode(expression), -1);

        // 生成if块代码
        blockStatement.Accept(this);

        // 修补跳转目标
        PatchJump(jumpIfFalseIndex, GetCurrentPosition());

        return null;
    }


    /// <summary>
    /// 在独立块作用域里编译控制流语句体（if/elif/else/while 体）。
    /// </summary>
    /// <remarks>
    /// 与解释器一致：体内首次声明的变量属于该块，语句结束后不可见。
    /// 作用域只影响编译期名字解析与局部槽位分配，运行期槽位由同一分配器统一编号；
    /// 对已有外层局部/形参/全局绑定的赋值仍解析到原绑定，写穿语义保持不变。
    /// </remarks>
    private void CompileIsolatedBody(OldStatement body)
    {
        _compiler.EnterScope();
        try
        {
            body.Accept(this);
        }
        finally
        {
            _compiler.LeaveScope();
        }
    }

    public Instruction? VisitWhileStatement(WhileStatement node)
    {
        MarkPosition(node);
        // 获取expression和blockStatement字段（主构造函数参数）
        var expression = GetPrimaryConstructorParameter<LangExpression>(node, "expression");
        var blockStatement = GetPrimaryConstructorParameter<OldStatement>(node, "blockStatement");

        if (expression == null || blockStatement == null)
        {
            throw new Exception("WhileStatement节点缺少必要的字段");
        }

        // 创建循环标签
        var loopLabels = new LoopLabels { CatchDepth = _activeCatchHandlerCount };
        _loopLabels.Push(loopLabels);
        _compiler.EnterScope();
        try
        {
            int loopStart = GetCurrentPosition();
            loopLabels.ContinueTarget = loopStart;

            // 入口与每次回边（含 continue）在条件判断前检查循环不变量
            EmitWhileInvariantChecks(node);

            // 生成条件代码（每轮在循环作用域内重新匹配并刷新模式绑定共享单元）
            expression.Accept(this);

            // 如果条件为false,跳出循环（上一回边已检查，不重复检查）
            int jumpIfFalseIndex = GetCurrentPosition();
            Emit(ConditionJumpOpCode(expression), -1);

            // 生成循环体代码（循环体是独立块作用域：体内首次声明的变量在循环结束后不可见）
            CompileIsolatedBody(blockStatement);

            // 跳回循环开始
            Emit(OpCode.Jump, loopStart);

            // break 退出前对退出状态再检查一次；条件为假走另一出口不检查
            int breakTarget = GetCurrentPosition();
            EmitWhileInvariantChecks(node);

            int loopEnd = GetCurrentPosition();
            PatchJump(jumpIfFalseIndex, loopEnd);

            // 修补所有break跳转
            foreach (var breakJump in loopLabels.BreakJumps)
            {
                PatchJump(breakJump, breakTarget);
            }

            // 修补所有continue跳转
            foreach (var continueJump in loopLabels.ContinueJumps)
            {
                PatchJump(continueJump, loopLabels.ContinueTarget);
            }
        }
        finally
        {
            _compiler.LeaveScope();
            _loopLabels.Pop();
        }

        return null;
    }


    private void EmitWhileInvariantChecks(WhileStatement node)
    {
        if (node.Invariants.Count == 0)
            return;
        for (var index = 0; index < node.Invariants.Count; index++)
        {
            var clause = node.Invariants[index];
            EmitLoopInvariantExpression(clause.Predicate, clause, index);
            Emit(OpCode.LoadConst, _compiler.AddConstant("while"));
            Emit(OpCode.LoadConst, _compiler.AddConstant(index + 1));
            Emit(OpCode.LoadConst, _compiler.AddConstant(clause.Text));
            Emit(OpCode.LoadConst, _compiler.AddConstant(clause.Position.Line));
            Emit(OpCode.LoadConst, _compiler.AddConstant(clause.Position.Column));
            Emit(OpCode.CallNative, new object[] { 6, "__check_loop_invariant" });
            Emit(OpCode.Pop);
        }
    }

    private void EmitLoopInvariantExpression(LangExpression expression, ContractClauseSyntax clause, int index)
    {
        switch (expression)
        {
            case ChainedComparisonExpression chain:
            {
                var prevLocal = _compiler.AllocateLocal($"<loop_inv_chain_prev_{GetCurrentPosition()}>");
                var rightLocal = _compiler.AllocateLocal($"<loop_inv_chain_right_{GetCurrentPosition()}>");
                var falseJumps = new List<int>();
                EmitLoopInvariantExpression(chain.Operands[0], clause, index);
                Emit(OpCode.StoreLocal, prevLocal);
                for (var operandIndex = 0; operandIndex < chain.Operators.Count; operandIndex++)
                {
                    EmitLoopInvariantExpression(chain.Operands[operandIndex + 1], clause, index);
                    Emit(OpCode.StoreLocal, rightLocal);
                    Emit(OpCode.LoadLocal, prevLocal);
                    Emit(OpCode.LoadLocal, rightLocal);
                    Emit(OpCode.LoadConst, _compiler.AddConstant((int)chain.Operators[operandIndex]));
                    EmitLoopInvariantContext(clause, index);
                    Emit(OpCode.CallNative, new object[] { 8, "__loop_inv_binary" });
                    if (operandIndex + 1 < chain.Operators.Count)
                    {
                        Emit(OpCode.Dup);
                        falseJumps.Add(GetCurrentPosition());
                        Emit(OpCode.JumpIfFalse, -1);
                        Emit(OpCode.Pop);
                        Emit(OpCode.LoadLocal, rightLocal);
                        Emit(OpCode.StoreLocal, prevLocal);
                    }
                }

                foreach (var jump in falseJumps)
                    PatchJump(jump, GetCurrentPosition());
                break;
            }
            case Operation { Left: not null, Right: not null, Opera: Old8Lang.LangParser.LangTokenType.And or Old8Lang.LangParser.LangTokenType.Or } logical:
            {
                var isAnd = logical.Opera == Old8Lang.LangParser.LangTokenType.And;
                EmitLoopInvariantExpression(logical.Left, clause, index);
                Emit(OpCode.CallNative, new object[] { 1, "__require_bool" });
                Emit(OpCode.Dup);
                var shortCircuitJump = GetCurrentPosition();
                Emit(isAnd ? OpCode.JumpIfFalse : OpCode.JumpIfTrue, -1);
                Emit(OpCode.Pop);
                EmitLoopInvariantExpression(logical.Right, clause, index);
                Emit(OpCode.CallNative, new object[] { 1, "__require_bool" });
                PatchJump(shortCircuitJump, GetCurrentPosition());
                break;
            }
            case Operation { Left: null } unary:
                EmitLoopInvariantExpression(unary.Right!, clause, index);
                Emit(OpCode.LoadConst, _compiler.AddConstant((int)unary.Opera));
                EmitLoopInvariantContext(clause, index);
                Emit(OpCode.CallNative, new object[] { 7, "__loop_inv_unary" });
                break;
            case Operation binary when binary.Left is not null && binary.Right is not null:
                EmitLoopInvariantExpression(binary.Left, clause, index);
                EmitLoopInvariantExpression(binary.Right, clause, index);
                Emit(OpCode.LoadConst, _compiler.AddConstant((int)binary.Opera));
                EmitLoopInvariantContext(clause, index);
                Emit(OpCode.CallNative, new object[] { 8, "__loop_inv_binary" });
                break;
            default:
                expression.Accept(this);
                break;
        }
    }

    private void EmitLoopInvariantContext(ContractClauseSyntax clause, int index)
    {
        Emit(OpCode.LoadConst, _compiler.AddConstant(clause.Position.Line));
        Emit(OpCode.LoadConst, _compiler.AddConstant(clause.Position.Column));
        Emit(OpCode.LoadConst, _compiler.AddConstant("while"));
        Emit(OpCode.LoadConst, _compiler.AddConstant(index + 1));
        Emit(OpCode.LoadConst, _compiler.AddConstant(clause.Text));
    }

    public Instruction? VisitForStatement(ForStatement node)
    {
        MarkPosition(node);

        // C 风格 for 的循环变量属于循环自己的作用域（与解释器一致）：
        // 进入独立作用域并把它声明成局部变量，而不是脚本顶层的全局变量。
        // 这样循环体内创建的闭包按引用捕获到的是局部槽位，
        // 配合 EmitLoopVariableRebind 每轮换新共享单元，闭包才能拿到本轮的值（0/1/2 而不是 3/3/3）。
        _compiler.EnterScope();

        // 获取ForStatement的字段（主构造函数参数）
        var setStatement = GetPrimaryConstructorParameter<SetStatement>(node, "setStatement");
        var expression = GetPrimaryConstructorParameter<LangExpression>(node, "expression");
        var statement = GetPrimaryConstructorParameter<OldStatement>(node, "statement");
        var blockStatement = GetPrimaryConstructorParameter<BlockStatement>(node, "blockStatement");

        // 循环变量在循环作用域中声明为新的局部变量（同名时遮蔽外层同名变量）；
        // `_` 是弃元，不建立循环变量绑定。
        if (setStatement?.Id is not null && setStatement.Id.IdName != "_")
        {
            _compiler.DeclareLocalVariable(setStatement.Id.IdName);
        }

        // 创建循环标签
        var loopLabels = new LoopLabels { CatchDepth = _activeCatchHandlerCount };
        _loopLabels.Push(loopLabels);

        // 初始化
        if (setStatement != null)
            setStatement.Accept(this);

        int loopStart = GetCurrentPosition();

        // 条件
        if (expression != null)
        {
            expression.Accept(this);

            int jumpIfFalseIndex = GetCurrentPosition();
            Emit(OpCode.JumpIfFalse, -1);

            // 生成循环体代码
            blockStatement?.Accept(this);

            // continue跳转到这里(增量语句之前)
            int continueTarget = GetCurrentPosition();
            loopLabels.ContinueTarget = continueTarget;

            // 增量之前为循环变量换新共享单元：循环体内新建的闭包继续持有本轮那个盒子
            // （值停在当轮），增量写进新盒子，下一轮迭代的闭包才捕获到新值。
            // 若在循环体之前换盒子，增量会写进闭包仍持有的盒子，结果变成 1,2,3。
            // 循环变量在 VisitForStatement 中已声明为循环作用域的局部变量（含脚本顶层），
            // 因此这里总能拿到可换的槽位。
            EmitLoopVariableRebind(setStatement?.Id?.IdName);

            // 增量
            if (statement != null)
                statement.Accept(this);

            // 跳回循环开始
            Emit(OpCode.Jump, loopStart);

            // 修补跳出循环
            int loopEnd = GetCurrentPosition();
            PatchJump(jumpIfFalseIndex, loopEnd);

            // 修补所有break跳转
            foreach (var breakJump in loopLabels.BreakJumps)
            {
                PatchJump(breakJump, loopEnd);
            }

            // 修补所有continue跳转
            foreach (var continueJump in loopLabels.ContinueJumps)
            {
                PatchJump(continueJump, continueTarget);
            }
        }
        else
        {
            // 无条件循环
            blockStatement?.Accept(this);

            // continue跳转到这里(增量语句之前)
            int continueTarget = GetCurrentPosition();
            loopLabels.ContinueTarget = continueTarget;

            EmitLoopVariableRebind(setStatement?.Id?.IdName);

            if (statement != null)
                statement.Accept(this);

            Emit(OpCode.Jump, loopStart);

            // 修补所有break跳转(无条件循环的break跳到循环后)
            int loopEnd = GetCurrentPosition();
            foreach (var breakJump in loopLabels.BreakJumps)
            {
                PatchJump(breakJump, loopEnd);
            }

            // 修补所有continue跳转
            foreach (var continueJump in loopLabels.ContinueJumps)
            {
                PatchJump(continueJump, continueTarget);
            }
        }

        _loopLabels.Pop();

        // 退出循环变量所在的作用域
        _compiler.LeaveScope();

        return null;
    }


    public Instruction? VisitReturnStatement(ReturnStatement node)
    {
        MarkPosition(node);
        // 获取returnExpression字段（主构造函数参数）
        var returnExpression = GetPrimaryConstructorParameter<LangExpression>(node, "returnExpression");

        // Ordinary frame exit owns defer, after RHS evaluation and finally unwinding.
        // Preserve the historical generator instruction path.
        if (_compiler.IsCurrentFunctionGenerator)
            Emit(OpCode.ExecuteDefers);

        // 裸 return 被解析为 void 字面量；按无返回值处理，不能落到 LoadNull，
        // 否则 await 结果会把 void 和语言 null 混为一谈（T13）。
        if (returnExpression is null or
            ScalarLiteralExpression
            { Kind: LiteralKind.Void })
        {
            EmitPopCatchHandlers(_activeCatchHandlerCount);
            Emit(OpCode.ReturnVoid);
        }
        else
        {
            returnExpression.Accept(this);
            EmitPopCatchHandlers(_activeCatchHandlerCount);
            Emit(OpCode.Return);
        }

        return null;
    }


    public Instruction? VisitBreakStatement(BreakStatement node)
    {
        MarkPosition(node);
        // 检查是否在循环内部
        if (_loopLabels.Count == 0)
        {
            throw new Exception("break语句只能在循环内部使用");
        }

        // 记录需要修补的跳转位置
        var currentLoop = _loopLabels.Peek();
        EmitPopCatchHandlers(_activeCatchHandlerCount - currentLoop.CatchDepth);
        currentLoop.BreakJumps.Add(GetCurrentPosition());

        // 发出跳转指令(目标位置稍后修补)
        Emit(OpCode.Jump, -1);

        return null;
    }


    public Instruction? VisitContinueStatement(ContinueStatement node)
    {
        MarkPosition(node);
        // 检查是否在循环内部
        if (_loopLabels.Count == 0)
        {
            throw new Exception("continue语句只能在循环内部使用");
        }

        // 记录需要修补的跳转位置
        var currentLoop = _loopLabels.Peek();
        EmitPopCatchHandlers(_activeCatchHandlerCount - currentLoop.CatchDepth);
        currentLoop.ContinueJumps.Add(GetCurrentPosition());

        // 发出跳转指令(目标位置稍后修补)
        Emit(OpCode.Jump, -1);

        return null;
    }


}
