using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error.Enhanced;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 异常处理
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitTryStatement(TryStatement node)
    {
        MarkPosition(node);
        // Try-Catch-Finally 异常处理
        // 完整实现：生成异常表和相应的字节码指令
        //
        // 捕获路径二选一（由编译单元的 NeedsErrorCapture 决定）：
        // - 完整路径：发射 __error_depth/__error_capture/__error_push/__error_pop/__error_trim/__error_rethrow，
        //   保留 throw 位置、捕获记录与处理器链；
        // - 快路径：只用异常表分发原始异常值，不发射任何 __error_* 原生调用。
        var needsCapture = _compiler.NeedsErrorCapture;

        int handlerDepthLocal = -1;
        if (needsCapture)
        {
            handlerDepthLocal = _compiler.AllocateLocal("<error_handler_depth>");
            Emit(OpCode.CallNative, new object[] { 0, "__error_depth" });
            Emit(OpCode.StoreLocal, handlerDepthLocal);
        }

        var hasElse = node.ElseBlock is not null;
        if (hasElse)
        {
            // try 体内直接声明的局部留在当前作用域，else 天然可见；
            // 被块作用域弹出的局部（if/循环体内新建）在此时开始收集。
            _compiler.BeginTryElseCapture(node);
        }

        // 深度保存之后才是受保护区间：异常进入 catch 时按该深度找回入口状态
        int tryStart = _instructions.Count;

        // 生成 try 块的字节码
        node.TryBlock.Accept(this);

        if (hasElse)
        {
            _compiler.EndTryElseCapture(node);
        }

        // 记录 try 块的结束位置
        int tryEnd = _instructions.Count;

        // 生成跳转到 else/finally 或结束的指令 (跳过 catch 块)
        int jumpToFinallyIndex = GetCurrentPosition();
        Emit(OpCode.Jump, -1);

        // 处理 catch 块 (实现手动分发逻辑)
        string exceptionVariable = "<exception_dispatch>";
        int exceptionVariableIndex = _compiler.AllocateLocal(exceptionVariable);

        int elseStart = -1;
        int elseEnd = -1;

        if (node.CatchClauses.Count > 0)
        {
            int catchStart = _instructions.Count;

            // 1. 保存异常对象到临时变量
            Emit(OpCode.StoreLocal, exceptionVariableIndex);
            int errorCaptureIndex = -1;
            if (needsCapture)
            {
                errorCaptureIndex = _compiler.AllocateLocal("<error_capture>");
                var catchPosition = node.CatchClauses[0].Body.Position.Line > 0
                    ? node.CatchClauses[0].Body.Position
                    : node.Position;
                Emit(OpCode.LoadLocal, exceptionVariableIndex);
                Emit(OpCode.LoadConst, _compiler.AddConstant(catchPosition.Line));
                Emit(OpCode.LoadConst, _compiler.AddConstant(catchPosition.Column));
                Emit(OpCode.LoadConst, _compiler.AddConstant(catchPosition.FileName ?? string.Empty));
                Emit(OpCode.CallNative, new object[] { 4, "__error_capture" });
                Emit(OpCode.StoreLocal, errorCaptureIndex);
                Emit(OpCode.LoadLocal, handlerDepthLocal);
                Emit(OpCode.CallNative, new object[] { 1, "__error_trim" });
                Emit(OpCode.Pop);
            }

            // 2. 遍历所有 catch 块，生成检查链
            List<int> jumpsToNextBlock = [];
            List<int> jumpsToFinally = [];

            for (int i = 0; i < node.CatchClauses.Count; i++)
            {
                var clause = node.CatchClauses[i];
                var filter = clause.Filter;
                var catchBlock = clause.Body;
                
                // 修补上一个块失败后的跳转（跳到当前块的开始）
                foreach (var jump in jumpsToNextBlock)
                {
                    PatchJump(jump, GetCurrentPosition());
                }
                jumpsToNextBlock.Clear();

                // --- 类型检查：联合类型任一命中即进入候选 ---
                EmitCatchClauseTypeMatch(clause, exceptionVariableIndex, jumpsToNextBlock);

                // 候选绑定只在过滤器与处理体期间可见，结束后恢复外层同名绑定；
                // 处理体内新声明的变量仍留在当前作用域（与解释器提升规则一致）。
                var boundVariableName = ResolveCatchVariableName(clause);
                int? boundLocalIndex = null;
                if (boundVariableName is not null)
                {
                    boundLocalIndex = _compiler.BeginCatchBinding(boundVariableName);
                }

                try
                {
                    if (needsCapture)
                    {
                        // 进入候选：激活处理器记录，供 Wrap/链查询使用
                        Emit(OpCode.LoadLocal, exceptionVariableIndex);
                        Emit(OpCode.LoadLocal, errorCaptureIndex);
                        Emit(OpCode.LoadLocal, handlerDepthLocal);
                        Emit(OpCode.CallNative, new object[] { 3, "__error_push" });
                        Emit(OpCode.Pop);
                    }

                    if (boundLocalIndex.HasValue)
                    {
                        Emit(OpCode.LoadLocal, exceptionVariableIndex);
                        // Only user catch-all bindings retain the ordinary direct-await projection.
                        if (clause.Types.Count == 0 && boundVariableName is not null &&
                            !boundVariableName.StartsWith("__await_using_", StringComparison.Ordinal) &&
                            boundVariableName != ExceptionTableEntry.AsyncScopeCatch)
                            Emit(OpCode.CallNative, new object[] { 1, "__error_await_catch" });
                        Emit(OpCode.RefreshLocalBinding, boundLocalIndex.Value);
                        Emit(OpCode.StoreLocal, boundLocalIndex.Value);
                    }

                    // --- 过滤器检查 ---
                    if (filter != null)
                    {
                        int filterStart = GetCurrentPosition();
                        filter.Accept(this);
                        int filterEnd = GetCurrentPosition();

                        // 只接受严格布尔真；非布尔或一般真值不通过
                        Emit(OpCode.CallNative, new object[] { 1, "__error_filter_accept" });
                        int filterAcceptedJump = GetCurrentPosition();
                        Emit(OpCode.JumpIfTrue, -1);

                        // 过滤器为假：退出候选处理器并跳到下一个 catch 块
                        Emit(OpCode.CallNative, new object[] { 0, "__error_pop" });
                        Emit(OpCode.Pop);
                        jumpsToNextBlock.Add(GetCurrentPosition());
                        Emit(OpCode.Jump, -1);

                        // 过滤器求值抛出可捕获的语言失败：视为拒绝，丢弃失败并恢复原异常后继续
                        int filterFailureStart = GetCurrentPosition();
                        Emit(OpCode.Pop);
                        Emit(OpCode.CallNative, new object[] { 0, "__error_pop" });
                        Emit(OpCode.Pop);
                        jumpsToNextBlock.Add(GetCurrentPosition());
                        Emit(OpCode.Jump, -1);
                        int filterFailureEnd = GetCurrentPosition();

                        _compiler.AddExceptionTableEntry(new ExceptionTableEntry
                        {
                            TryStart = filterStart,
                            TryEnd = filterEnd,
                            CatchStart = filterFailureStart,
                            CatchEnd = filterFailureEnd,
                            ExceptionType = CatchFilterRuntime.FilterCatchMarker,
                            ExceptionVariable = null,
                            ExceptionVariableIndex = -1
                        });

                        PatchJump(filterAcceptedJump, GetCurrentPosition());
                    }

                    // --- 执行 Catch 块 ---
                    if (needsCapture) _activeCatchHandlerCount++;
                    try
                    {
                        catchBlock.Accept(this);
                    }
                    finally
                    {
                        if (needsCapture) _activeCatchHandlerCount--;
                    }

                    if (needsCapture)
                    {
                        // 正常退出候选：移除处理器记录
                        Emit(OpCode.CallNative, new object[] { 0, "__error_pop" });
                        Emit(OpCode.Pop);
                    }

                    // 执行完 catch 块后，跳到 finally（成功路径的 else 不执行）
                    jumpsToFinally.Add(GetCurrentPosition());
                    Emit(OpCode.Jump, -1);
                }
                finally
                {
                    if (boundVariableName is not null)
                    {
                        _compiler.EndCatchBinding(boundVariableName);
                    }
                }
            }

            // --- 所有 Catch 块都不匹配 ---
            // 重新抛出异常
            // 如果最后一个 catch 是 catch-all，则不会到达这里
            foreach (var jump in jumpsToNextBlock)
            {
                PatchJump(jump, GetCurrentPosition());
            }

            Emit(OpCode.LoadLocal, exceptionVariableIndex);
            if (needsCapture)
            {
                Emit(OpCode.LoadLocal, errorCaptureIndex);
                Emit(OpCode.CallNative, new object[] { 2, "__error_rethrow" });
            }

            Emit(OpCode.Throw);

            int catchEnd = _instructions.Count;

            // 3. else 块：只由 try 正常落底的跳转进入，catch 正常结束的跳转直接越过它
            if (hasElse)
            {
                elseStart = _instructions.Count;
                _compiler.BeginTryElseBindings(node);
                try
                {
                    node.ElseBlock!.Accept(this);
                }
                finally
                {
                    _compiler.LeaveScope();
                }

                elseEnd = _instructions.Count;
            }

            // 处理 finally 块
            int finallyStart = -1;
            int finallyEnd = -1;

            if (node.FinallyBlock != null)
            {
                finallyStart = _instructions.Count;

                if (needsCapture)
                {
                    // 进入 finally 时本 try 的 catch 处理器已退出（异常穿越时此处补齐清理）
                    Emit(OpCode.LoadLocal, handlerDepthLocal);
                    Emit(OpCode.CallNative, new object[] { 1, "__error_trim" });
                    Emit(OpCode.Pop);
                }

                // 生成 finally 块的字节码
                node.FinallyBlock.Accept(this);
                SealFinallyEnd(finallyStart);

                finallyEnd = _instructions.Count;
            }
            
            int endPos = GetCurrentPosition();
            int target = finallyStart != -1 ? finallyStart : endPos;
            
            foreach (var jump in jumpsToFinally)
            {
                PatchJump(jump, target);
            }

            // try 正常落底：有 else 时先进 else，由 else 落进 finally
            PatchJump(jumpToFinallyIndex, hasElse ? elseStart : target);

            // 创建异常表条目 (单个入口，匹配所有异常)
            var exceptionEntry = new ExceptionTableEntry
            {
                TryStart = tryStart,
                TryEnd = tryEnd,
                CatchStart = catchStart,
                CatchEnd = catchEnd,
                FinallyStart = finallyStart,
                FinallyEnd = finallyEnd,
                ExceptionType = null, // 匹配所有异常
                ExceptionVariable = ResolveCatchVariableName(node.CatchClauses[0]) == ExceptionTableEntry.AsyncScopeCatch
                    ? ExceptionTableEntry.AsyncScopeCatch : null,
                ExceptionVariableIndex = -1
            };

            // 将异常表条目添加到当前函数的异常表
            _compiler.AddExceptionTableEntry(exceptionEntry);

            // else 自己的错误不进入同层 catch：单独登记一条只带 finally 的区间
            if (hasElse && finallyStart >= 0)
            {
                _compiler.AddExceptionTableEntry(new ExceptionTableEntry
                {
                    TryStart = elseStart,
                    TryEnd = elseEnd,
                    CatchStart = -1,
                    CatchEnd = -1,
                    FinallyStart = finallyStart,
                    FinallyEnd = finallyEnd,
                    ExceptionType = null,
                    ExceptionVariable = null,
                    ExceptionVariableIndex = -1
                });
            }
        }
        else
        {
            // 没有 catch 块：else（若有）仍然先于 finally，且只能被 try 正常落底进入
            if (hasElse)
            {
                elseStart = _instructions.Count;
                _compiler.BeginTryElseBindings(node);
                try
                {
                    node.ElseBlock!.Accept(this);
                }
                finally
                {
                    _compiler.LeaveScope();
                }

                elseEnd = _instructions.Count;
            }

            int finallyStart = -1;
            int finallyEnd = -1;

            if (node.FinallyBlock != null)
            {
                finallyStart = _instructions.Count;
                if (needsCapture)
                {
                    Emit(OpCode.LoadLocal, handlerDepthLocal);
                    Emit(OpCode.CallNative, new object[] { 1, "__error_trim" });
                    Emit(OpCode.Pop);
                }
                node.FinallyBlock.Accept(this);
                SealFinallyEnd(finallyStart);
                finallyEnd = _instructions.Count;
            }
            
            int endPos = GetCurrentPosition();
            int target = finallyStart != -1 ? finallyStart : endPos;
            PatchJump(jumpToFinallyIndex, hasElse ? elseStart : target);
            
            if (node.FinallyBlock != null)
            {
                var exceptionEntry = new ExceptionTableEntry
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
                };
                _compiler.AddExceptionTableEntry(exceptionEntry);

                // else 自己的错误在清理后向外传播，不进入同层 catch
                if (hasElse)
                {
                    _compiler.AddExceptionTableEntry(new ExceptionTableEntry
                    {
                        TryStart = elseStart,
                        TryEnd = elseEnd,
                        CatchStart = -1,
                        CatchEnd = -1,
                        FinallyStart = finallyStart,
                        FinallyEnd = finallyEnd,
                        ExceptionType = null,
                        ExceptionVariable = null,
                        ExceptionVariableIndex = -1
                    });
                }
            }
        }

        if (hasElse)
        {
            _compiler.RemoveTryElseCapture(node);
        }

        return null;
    }


    /// <summary>
    /// finally 体末尾若有内部跳转（嵌套 try、if/else 的收尾跳转）落在体外第一条指令上，补一条 Nop 作为落点。
    /// </summary>
    /// <remarks>
    /// break/continue 展开 finally 时把「跳出 finally 体」视为覆盖原跳转；没有体内落点时，
    /// 正常走到末尾的内部跳转会被误判为新的跳转目标，使原 break 丢失。此时体内真正的
    /// break/continue 占位目标仍是 -1 或循环头，不会等于当前位置。
    /// </remarks>
    private void SealFinallyEnd(int finallyStart)
    {
        var end = _instructions.Count;
        for (var index = finallyStart; index < end; index++)
        {
            if (_instructions[index].OpCode == OpCode.Jump && _instructions[index].IntOperand == end)
            {
                Emit(OpCode.Nop);
                return;
            }
        }
    }

    private void EmitCatchClauseTypeMatch(CatchClause clause, int exceptionLocalIndex,
        List<int> jumpsToNextBlock)
    {
        if (clause.Types.Count == 0)
            return;

        var hasWildcard = clause.Types.Any(type =>
            string.IsNullOrEmpty(type.Name) || type.Name == "Exception");
        if (hasWildcard)
            return;

        if (clause.Types.Count == 1)
        {
            Emit(OpCode.LoadLocal, exceptionLocalIndex);
            Emit(OpCode.IsType, clause.Types[0].Name);
            jumpsToNextBlock.Add(GetCurrentPosition());
            Emit(OpCode.JumpIfFalse, -1);
            return;
        }

        var matchedJumps = new List<int>();
        foreach (var catchType in clause.Types)
        {
            Emit(OpCode.LoadLocal, exceptionLocalIndex);
            Emit(OpCode.IsType, catchType.Name);
            matchedJumps.Add(GetCurrentPosition());
            Emit(OpCode.JumpIfTrue, -1);
        }

        jumpsToNextBlock.Add(GetCurrentPosition());
        Emit(OpCode.Jump, -1);

        var matchedPosition = GetCurrentPosition();
        foreach (var jump in matchedJumps)
            PatchJump(jump, matchedPosition);
    }

    /// <summary>
    /// 解析 catch 子句应绑定的变量名：只有命名形式绑定；裸 <c>catch { }</c> 或省略变量不创建绑定。
    /// </summary>
    private static string? ResolveCatchVariableName(CatchClause clause)
    {
        if (clause.BindingKind == CatchBindingKind.Named)
            return string.IsNullOrEmpty(clause.Variable?.IdName) ? null : clause.Variable!.IdName;
        return null;
    }


    public Instruction? VisitThrowStatement(ThrowStatement node)
    {
        MarkPosition(node);
        if (node.IsBare)
        {
            Emit(OpCode.CallNative, new object[] { 0, "__error_bare_throw" });
            Emit(OpCode.Throw);
            return null;
        }

        var valueSlot = _compiler.AllocateLocal("<throw_value>");
        node.Expression!.Accept(this);
        Emit(OpCode.StoreLocal, valueSlot);

        if (node.HasExplicitCause)
        {
            var causeSlot = _compiler.AllocateLocal("<throw_cause>");
            node.CauseExpression!.Accept(this);
            Emit(OpCode.StoreLocal, causeSlot);

            Emit(OpCode.LoadLocal, valueSlot);
            Emit(OpCode.LoadLocal, causeSlot);
            Emit(OpCode.LoadConst, _compiler.AddConstant(1));
            Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Line));
            Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Column));
            Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.FileName ?? string.Empty));
            Emit(OpCode.CallNative, new object[] { 6, "__error_prepare_throw_from" });
            Emit(OpCode.Throw);
            return null;
        }

        Emit(OpCode.LoadLocal, valueSlot);
        if (_compiler.NeedsErrorCapture)
        {
            // 完整路径：登记待抛记录（throw 位置与捕获信息），同帧 catch 消费它做捕获匹配
            Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Line));
            Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Column));
            Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.FileName ?? string.Empty));
            Emit(OpCode.CallNative, new object[] { 4, "__error_prepare_throw" });
        }
        // 快路径：抛出点位置由 VM 在 Throw 指令分发时按指令位置登记（零分配），
        // 此处只压载荷，避免 CallNative 的参数数组分配破坏高抛出率预算。

        // 快路径：直接抛出原始值，由异常表在同帧内分发给 catch（零记录分配）
        Emit(OpCode.Throw);
        return null;
    }

    /// <summary>
    /// 访问 ThrowExpression 节点：与 throw 语句相同的待抛记录路径，求值即抛出、不产生正常值。
    /// </summary>
    public Instruction? VisitThrowExpression(ThrowExpression node)
    {
        MarkPosition(node);
        var valueSlot = _compiler.AllocateLocal("<throw_value>");
        node.Expression.Accept(this);
        Emit(OpCode.StoreLocal, valueSlot);

        if (node.HasExplicitCause)
        {
            var causeSlot = _compiler.AllocateLocal("<throw_cause>");
            node.CauseExpression!.Accept(this);
            Emit(OpCode.StoreLocal, causeSlot);

            Emit(OpCode.LoadLocal, valueSlot);
            Emit(OpCode.LoadLocal, causeSlot);
            Emit(OpCode.LoadConst, _compiler.AddConstant(1));
            Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Line));
            Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Column));
            Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.FileName ?? string.Empty));
            Emit(OpCode.CallNative, new object[] { 6, "__error_prepare_throw_from" });
            Emit(OpCode.Throw);
            return null;
        }

        Emit(OpCode.LoadLocal, valueSlot);
        if (_compiler.NeedsErrorCapture)
        {
            Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Line));
            Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.Column));
            Emit(OpCode.LoadConst, _compiler.AddConstant(node.Position.FileName ?? string.Empty));
            Emit(OpCode.CallNative, new object[] { 4, "__error_prepare_throw" });
        }

        // 快路径的抛出点位置由 VM 在 Throw 指令分发时登记（零分配），此处只压载荷。
        Emit(OpCode.Throw);
        return null;
    }

}
