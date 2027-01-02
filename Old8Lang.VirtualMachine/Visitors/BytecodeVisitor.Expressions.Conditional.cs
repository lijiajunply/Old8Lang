using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Bytecode.Core;
using Old8Lang.Execution;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 条件和模式匹配
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitTernaryExpression(TernaryExpression node)
    {
        MarkPosition(node);
        // 三元运算符: condition ? trueExpr : falseExpr
        // 生成条件表达式代码
        node.Condition.Accept(this);

        // 如果条件为false，跳转到false分支；条件必须严格为布尔值
        int jumpIfFalseIndex = GetCurrentPosition();
        Emit(OpCode.JumpIfFalseStrict, -1);

        // True分支
        node.TrueExpression.Accept(this);
        int jumpToEndIndex = GetCurrentPosition();
        Emit(OpCode.Jump, -1); // 跳转到结束

        // False分支
        PatchJump(jumpIfFalseIndex, GetCurrentPosition());
        node.FalseExpression.Accept(this);

        // 结束
        PatchJump(jumpToEndIndex, GetCurrentPosition());

        return null;
    }


    public Instruction? VisitMatchExpression(MatchExpression node)
    {
        MarkPosition(node);
        // Match 表达式（模式匹配）
        // 实现完整的 match 支持：
        // 1. 值匹配
        // 2. 通配符匹配 (_)
        // 3. 变量绑定
        // 4. 类型匹配（带可选守卫条件）
        // 5. 元组解构匹配
        // 6. 范围匹配

        // 1. 计算被匹配的值并存储到局部变量
        node.MatchValue.Accept(this);
        int matchValueLocal = _compiler.AllocateLocal();
        Emit(OpCode.StoreLocal, matchValueLocal);

        // 2. 为每个 case 创建标签
        var caseLabels = new List<int>();
        // 结构模式 case 的匹配结果槽位：case 下标 → (暂存对局部变量, 模式)
        var structuralCases = new Dictionary<int, (int PairLocal, StructuralPattern Pattern)>();
        // 元组模式 case 的匹配结果槽位：case 下标 → (展平数组局部变量, 模式)
        var tupleCases = new Dictionary<int, (int FlattenedLocal, TuplePattern Pattern)>();

        // 3. 生成每个 case 的匹配判断
        for (int i = 0; i < node.Cases.Count; i++)
        {
            var matchCase = node.Cases[i];

            // 检查是否是通配符或变量绑定（匹配所有；带守卫时仅守卫为真才命中）
            if (matchCase.IsWildcard || matchCase.IsVariableBinding)
            {
                if (matchCase.GuardCondition is not null)
                {
                    matchCase.GuardCondition.Accept(this);
                    int guardJumpIndex = GetCurrentPosition();
                    Emit(OpCode.JumpIfTrue, -1);
                    caseLabels.Add(guardJumpIndex);
                }
                else
                {
                    // 通配符或变量绑定：直接跳转到对应的 case
                    int jumpIndex = GetCurrentPosition();
                    Emit(OpCode.Jump, -1); // 占位，稍后修补
                    caseLabels.Add(jumpIndex);
                }
                continue;
            }

            // 根据模式类型生成匹配代码
            switch (matchCase.Type)
            {
                case PatternType.Value when matchCase.UnionPattern is not null &&
                                           IsKnownVmUnionTypeName(matchCase.UnionPattern.TypeName):
                {
                    var unionPattern = matchCase.UnionPattern;
                    var pairLocal = GenerateStructuralMatchCode(matchCase, unionPattern, matchValueLocal);
                    structuralCases[i] = (pairLocal, unionPattern);
                    int unionJumpIndex = GetCurrentPosition();
                    Emit(OpCode.JumpIfTrue, -1);
                    caseLabels.Add(unionJumpIndex);
                    break;
                }

                case PatternType.Union:
                {
                    var unionPattern = matchCase.UnionPattern
                        ?? throw new NotSupportedException("虚拟机模式缺少 union 模式描述");
                    var pairLocal = GenerateStructuralMatchCode(matchCase, unionPattern, matchValueLocal);
                    structuralCases[i] = (pairLocal, unionPattern);
                    int unionJumpIndex = GetCurrentPosition();
                    Emit(OpCode.JumpIfTrue, -1);
                    caseLabels.Add(unionJumpIndex);
                    break;
                }

                case PatternType.Value:
                    // 值匹配：比较 match 值和 case 值
                    Emit(OpCode.LoadLocal, matchValueLocal);
                    matchCase.Pattern!.Accept(this);
                    Emit(OpCode.Equal);

                    if (matchCase.GuardCondition != null)
                    {
                        int skipGuardJump = GetCurrentPosition();
                        Emit(OpCode.JumpIfFalse, -1);
                        matchCase.GuardCondition.Accept(this);
                        int guardEndJump = GetCurrentPosition();
                        Emit(OpCode.Jump, -1);
                        PatchJump(skipGuardJump, GetCurrentPosition());
                        Emit(OpCode.LoadFalse);
                        PatchJump(guardEndJump, GetCurrentPosition());
                    }

                    // 如果匹配，跳转到对应的 case
                    int jumpIfTrueIndex = GetCurrentPosition();
                    Emit(OpCode.JumpIfTrue, -1); // 占位，稍后修补
                    caseLabels.Add(jumpIfTrueIndex);
                    break;

                case PatternType.TypeMatch:
                    // 类型匹配（带可选守卫条件）
                    GenerateTypeMatchCode(matchCase, matchValueLocal);
                    int typeMatchJumpIndex = GetCurrentPosition();
                    Emit(OpCode.JumpIfTrue, -1); // 占位，稍后修补
                    caseLabels.Add(typeMatchJumpIndex);
                    break;

                case PatternType.Range:
                    // 范围匹配
                    GenerateRangeMatchCode(matchCase, matchValueLocal);
                    int rangeMatchJumpIndex = GetCurrentPosition();
                    Emit(OpCode.JumpIfTrue, -1); // 占位，稍后修补
                    caseLabels.Add(rangeMatchJumpIndex);
                    break;

                case PatternType.Tuple:
                    // 元组解构匹配：测试阶段只展平暂存，元素绑定推迟到命中分支的作用域内
                    GenerateTupleMatchCode(matchCase, matchValueLocal, out var tupleFlattenedLocal);
                    tupleCases[i] = (tupleFlattenedLocal, matchCase.TuplePattern!);
                    int tupleMatchJumpIndex = GetCurrentPosition();
                    Emit(OpCode.JumpIfTrue, -1); // 占位，稍后修补
                    caseLabels.Add(tupleMatchJumpIndex);
                    break;

                case PatternType.Or:
                {
                    var orPattern = matchCase.OrPattern
                        ?? throw new NotSupportedException("虚拟机模式缺少 or 模式描述");
                    var pairLocal = GenerateStructuralMatchCode(matchCase, orPattern, matchValueLocal);
                    structuralCases[i] = (pairLocal, orPattern);
                    int orJumpIndex = GetCurrentPosition();
                    Emit(OpCode.JumpIfTrue, -1);
                    caseLabels.Add(orJumpIndex);
                    break;
                }

                case PatternType.Object:
                case PatternType.List:
                {
                    // 结构模式：模式描述进常量池，匹配语义与解释器/IL 共用共享运行时。
                    var pattern = matchCase.Type == PatternType.Object
                        ? (StructuralPattern)matchCase.ObjectPattern!
                        : matchCase.ListPattern!;
                    var pairLocal = GenerateStructuralMatchCode(matchCase, pattern, matchValueLocal);
                    structuralCases[i] = (pairLocal, pattern);
                    int structuralJumpIndex = GetCurrentPosition();
                    Emit(OpCode.JumpIfTrue, -1); // 占位，稍后修补
                    caseLabels.Add(structuralJumpIndex);
                    break;
                }

                default:
                    throw new NotSupportedException($"虚拟机模式暂不支持模式类型: {matchCase.Type}");
            }
        }

        // 4. 所有 case 都不匹配，抛出结构化语言错误（与解释器/IL 同一错误码与消息）
        MarkPosition(node);
        Emit(OpCode.ThrowError, new object[] { "invalid_operation", "Match 表达式没有匹配的分支" });

        // 5. 生成各个 case 的执行代码
        var caseEndJumps = new List<int>();

        for (int i = 0; i < node.Cases.Count; i++)
        {
            var matchCase = node.Cases[i];

            // 修补跳转到此 case 的指令
            PatchJump(caseLabels[i], GetCurrentPosition());

            // 结构模式：绑定写进独立的编译期子作用域，遮蔽同名外层局部变量，
            // 守卫失败或分支结束都不改写外层槽位。
            var structural = structuralCases.TryGetValue(i, out var pendingStructural)
                ? pendingStructural
                : default;

            if (structural.Pattern is not null)
            {
                _compiler.EnterScope();
                try
                {
                    PublishStructuralBindings(structural.PairLocal, structural.Pattern);
                    matchCase.ResultExpression.Accept(this);
                }
                finally
                {
                    _compiler.LeaveScope();
                }
            }
            else if (tupleCases.TryGetValue(i, out var tupleCase))
            {
                _compiler.EnterScope();
                try
                {
                    PublishTupleBindings(tupleCase.FlattenedLocal, tupleCase.Pattern);
                    matchCase.ResultExpression.Accept(this);
                }
                finally
                {
                    _compiler.LeaveScope();
                }
            }
            else if (matchCase.BindingVariable != null)
            {
                // 变量绑定同样限定在分支作用域内，避免写穿同名形参/外层局部
                _compiler.EnterScope();
                try
                {
                    Emit(OpCode.LoadLocal, matchValueLocal);
                    int bindingLocal = _compiler.AllocateLocal(matchCase.BindingVariable);
                    Emit(OpCode.StoreLocal, bindingLocal);
                    matchCase.ResultExpression.Accept(this);
                }
                finally
                {
                    _compiler.LeaveScope();
                }
            }
            else
            {
                // 执行 case 的结果表达式
                matchCase.ResultExpression.Accept(this);
            }

            // 跳转到结束
            int jumpToEndIndex = GetCurrentPosition();
            Emit(OpCode.Jump, -1); // 占位，稍后修补
            caseEndJumps.Add(jumpToEndIndex);
        }

        // 6. 修补所有跳转到结束的指令
        int endPosition = GetCurrentPosition();
        foreach (var jumpIndex in caseEndJumps)
        {
            PatchJump(jumpIndex, endPosition);
        }

        // 7. 释放 match 值的局部变量
        _compiler.FreeLocal(matchValueLocal);

        return null;
    }

    private bool IsKnownVmUnionTypeName(string typeName)
    {
        if (_compiler.GetClassMetadata(typeName) is { IsUnion: true })
            return true;
        if (_compiler.GenericClasses.TryGetValue(typeName, out var template) && template.IsUnion)
            return true;
        var dot = typeName.LastIndexOf('.');
        if (dot >= 0)
        {
            var bare = typeName[(dot + 1)..];
            if (_compiler.GetClassMetadata(bare) is { IsUnion: true })
                return true;
            if (_compiler.GenericClasses.TryGetValue(bare, out var bareTemplate) && bareTemplate.IsUnion)
                return true;
        }
        return false;
    }

    /// <summary>
    /// 生成类型匹配代码（带可选守卫条件）
    /// </summary>
    private void GenerateTypeMatchCode(MatchCase matchCase, int matchValueLocal)
    {
        // 加载 match 值
        Emit(OpCode.LoadLocal, matchValueLocal);

        // 调用类型检查指令
        Emit(OpCode.IsType, matchCase.TypeAnnotation!);

        // 如果有守卫条件，需要额外检查
        if (matchCase.GuardCondition != null)
        {
            // 如果类型不匹配，跳过守卫条件检查
            int skipGuardJump = GetCurrentPosition();
            Emit(OpCode.JumpIfFalse, -1); // 占位

            // 类型匹配，在独立子作用域绑定变量并评估守卫条件（不写穿同名形参/外层局部）
            _compiler.EnterScope();
            try
            {
                Emit(OpCode.LoadLocal, matchValueLocal);
                int guardBindingLocal = _compiler.AllocateLocal(matchCase.BindingVariable!);
                Emit(OpCode.StoreLocal, guardBindingLocal);

                // 评估守卫条件
                matchCase.GuardCondition.Accept(this);
            }
            finally
            {
                _compiler.LeaveScope();
            }

            // 守卫结果（bool）已在栈顶，跳过类型不匹配分支的补 false
            int guardEndJump = GetCurrentPosition();
            Emit(OpCode.Jump, -1);

            // 类型不匹配：JumpIfFalse 已弹掉类型检查结果，这里补外层 JumpIfTrue 需要的 false
            PatchJump(skipGuardJump, GetCurrentPosition());
            Emit(OpCode.LoadFalse);

            PatchJump(guardEndJump, GetCurrentPosition());
        }
    }

    /// <summary>
    /// 生成范围匹配代码
    /// </summary>
    private void GenerateRangeMatchCode(MatchCase matchCase, int matchValueLocal)
    {
        var rangePattern = matchCase.RangePattern!;

        // 加载 match 值
        Emit(OpCode.LoadLocal, matchValueLocal);

        // 计算范围起始值
        rangePattern.Start.Accept(this);

        // 计算范围结束值
        rangePattern.End.Accept(this);

        // 加载范围包含标志
        Emit(OpCode.LoadConst, _compiler.AddConstant(rangePattern.IncludeStart));
        Emit(OpCode.LoadConst, _compiler.AddConstant(rangePattern.IncludeEnd));

        // 调用原生函数进行范围检查
        // 参数顺序: value, start, end, includeStart, includeEnd
        Emit(OpCode.CallNative, new object[] { 5, "CheckRange" });
    }

    /// <summary>
    /// 生成元组解构匹配代码。测试阶段只校验结构与元素，命中后的变量绑定由调用方在
    /// 分支作用域内按 <paramref name="flattenedLocal"/> 发布，避免不匹配的 case 预先写穿外层。
    /// </summary>
    private void GenerateTupleMatchCode(MatchCase matchCase, int matchValueLocal, out int flattenedLocal)
    {
        var tuplePattern = matchCase.TuplePattern!;

        // 加载 match 值
        Emit(OpCode.LoadLocal, matchValueLocal);

        // 检查是否是元组类型
        Emit(OpCode.IsType, "tuple");

        // 如果不是元组，返回 false
        int notTupleJump = GetCurrentPosition();
        Emit(OpCode.JumpIfFalse, -1); // 占位

        // 展平元组并检查元素数量
        Emit(OpCode.LoadLocal, matchValueLocal);
        Emit(OpCode.CallNative, new object[] { 1, "FlattenTuple" });
        flattenedLocal = _compiler.AllocateLocal();
        Emit(OpCode.StoreLocal, flattenedLocal);

        // 检查元素数量
        Emit(OpCode.LoadLocal, flattenedLocal);
        Emit(OpCode.CallNative, new object[] { 1, "GetCount" });
        Emit(OpCode.LoadConst, _compiler.AddConstant(tuplePattern.Elements.Count));
        Emit(OpCode.Equal);

        // 如果数量不匹配，返回 false
        int countMismatchJump = GetCurrentPosition();
        Emit(OpCode.JumpIfFalse, -1); // 占位

        // 逐个匹配元组元素
        var elementMismatchJumps = new List<int>();

        for (int i = 0; i < tuplePattern.Elements.Count; i++)
        {
            var patternElement = tuplePattern.Elements[i];

            // 通配符跳过
            if (patternElement.IsWildcard)
                continue;

            // 获取元组元素
            Emit(OpCode.LoadLocal, flattenedLocal);
            Emit(OpCode.LoadConst, _compiler.AddConstant(i));
            Emit(OpCode.GetIndex);

            if (patternElement.Variable != null)
            {
                // 变量绑定推迟到命中分支：测试阶段只丢弃已取出的元素
                Emit(OpCode.Pop);
            }
            else if (patternElement.Value != null)
            {
                // 值匹配：比较值
                patternElement.Value.Accept(this);
                Emit(OpCode.Equal);

                // 如果不匹配，跳转
                int mismatchJump = GetCurrentPosition();
                Emit(OpCode.JumpIfFalse, -1); // 占位
                elementMismatchJumps.Add(mismatchJump);
            }
        }

        // 所有元素都匹配，压入 true
        Emit(OpCode.LoadTrue);
        int successJump = GetCurrentPosition();
        Emit(OpCode.Jump, -1); // 占位

        // 修补不匹配的跳转（压入 false）
        PatchJump(notTupleJump, GetCurrentPosition());
        PatchJump(countMismatchJump, GetCurrentPosition());
        foreach (var jump in elementMismatchJumps)
        {
            PatchJump(jump, GetCurrentPosition());
        }
        Emit(OpCode.LoadFalse);

        // 修补成功跳转
        PatchJump(successJump, GetCurrentPosition());

        // 释放临时变量
        _compiler.FreeLocal(flattenedLocal);
    }

    /// <summary>
    /// 生成结构模式（对象/列表）的匹配代码。
    /// 匹配语义交给共享运行时；这里只负责暂存结果、把守卫条件纳入判断，
    /// 并保证两条路径都恰好压入一个布尔值给外层的 JumpIfTrue 消费。
    /// </summary>
    private int GenerateStructuralMatchCode(MatchCase matchCase, StructuralPattern pattern, int matchValueLocal)
    {
        var descriptor = StructuralPatternDescriptor.Encode(pattern);
        Emit(OpCode.LoadLocal, matchValueLocal);
        Emit(OpCode.LoadConst, _compiler.AddConstant(descriptor));
        Emit(OpCode.CallNative, new object[] { 2, "__structural_match" });

        var pairLocal = _compiler.AllocateLocal("<temp_structural_match>");
        Emit(OpCode.StoreLocal, pairLocal);

        // 不匹配时运行时返回 null；匹配时返回按绑定名顺序排列的绑定数组
        Emit(OpCode.LoadLocal, pairLocal);
        Emit(OpCode.IsNull);
        Emit(OpCode.Not);

        if (matchCase.GuardCondition == null)
        {
            return pairLocal;
        }

        int notMatchedJump = GetCurrentPosition();
        Emit(OpCode.JumpIfFalse, -1); // 不匹配：跳到压 false 的分支

        // 匹配成功，在独立子作用域写回绑定，守卫表达式按遮蔽后的绑定名读取局部变量
        _compiler.EnterScope();
        try
        {
            PublishStructuralBindings(pairLocal, pattern);
            matchCase.GuardCondition.Accept(this);
        }
        finally
        {
            _compiler.LeaveScope();
        }
        int guardEndJump = GetCurrentPosition();
        Emit(OpCode.Jump, -1); // 守卫结果已在栈顶，跳过 false 分支

        PatchJump(notMatchedJump, GetCurrentPosition());
        Emit(OpCode.LoadFalse);

        PatchJump(guardEndJump, GetCurrentPosition());
        return pairLocal;
    }

    /// <summary>
    /// 把结构模式匹配收集到的绑定按源码顺序写回同名局部变量。
    /// 匹配结果槽位存放的是按 <see cref="StructuralPatternRuntime.CollectBindingNames"/>
    /// 顺序排列的绑定数组。
    /// </summary>
    private void PublishStructuralBindings(int pairLocal, StructuralPattern pattern)
    {
        var names = StructuralPatternRuntime.CollectBindingNames(pattern);
        for (int index = 0; index < names.Length; index++)
        {
            Emit(OpCode.LoadLocal, pairLocal);
            Emit(OpCode.LoadConst, _compiler.AddConstant(index));
            Emit(OpCode.GetIndex);
            Emit(OpCode.StoreLocal, _compiler.AllocateLocal(names[index]));
        }
    }

    /// <summary>
    /// 把元组模式命中后的变量绑定按元素下标写回同名局部变量（调用方已进入分支子作用域）。
    /// </summary>
    private void PublishTupleBindings(int flattenedLocal, TuplePattern pattern)
    {
        for (int index = 0; index < pattern.Elements.Count; index++)
        {
            var element = pattern.Elements[index];
            if (element.IsWildcard || element.Variable is null)
                continue;

            Emit(OpCode.LoadLocal, flattenedLocal);
            Emit(OpCode.LoadConst, _compiler.AddConstant(index));
            Emit(OpCode.GetIndex);
            Emit(OpCode.StoreLocal, _compiler.AllocateLocal(element.Variable));
        }
    }


}
