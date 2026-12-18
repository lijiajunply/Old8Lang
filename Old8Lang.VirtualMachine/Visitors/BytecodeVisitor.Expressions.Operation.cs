using Old8Lang.Syntax;
using Old8Lang.Runtime;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 运算表达式
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitOperation(Operation node)
    {
        MarkPosition(node);
        if (node is PatternConditionExpression patternCondition)
        {
            if (patternCondition.MatchedValue != null)
                patternCondition.MatchedValue.Accept(this);
            int valueLocal = _compiler.AllocateLocal();
            Emit(OpCode.StoreLocal, valueLocal);
            Emit(OpCode.LoadLocal, valueLocal);
            Emit(OpCode.LoadConst, _compiler.AddConstant(IfPatternRuntime.Encode(patternCondition)));
            Emit(OpCode.CallNative, new object[] { 2, "__if_pattern_match" });
            int resultLocal = _compiler.AllocateLocal();
            Emit(OpCode.StoreLocal, resultLocal);
            Emit(OpCode.LoadLocal, resultLocal);
            Emit(OpCode.IsNull);
            int notMatchedJump = GetCurrentPosition();
            Emit(OpCode.JumpIfFalse, -1);
            Emit(OpCode.LoadFalse);
            int endJump = GetCurrentPosition();
            Emit(OpCode.Jump, -1);
            PatchJump(notMatchedJump, GetCurrentPosition());
            var names = patternCondition.BindingNames;
            for (int index = 0; index < names.Count; index++)
            {
                Emit(OpCode.LoadLocal, resultLocal);
                Emit(OpCode.LoadConst, _compiler.AddConstant(index));
                Emit(OpCode.GetIndex);
                Emit(OpCode.StoreLocal, _compiler.AllocateLocal(names[index]));
            }
            Emit(OpCode.LoadTrue);
            PatchJump(endJump, GetCurrentPosition());
            return null;
        }
        // 内部 null 身份判定（异步降级器生成，源码不产生）：按语言 null 身份判定
        if (node.Opera == LangTokenType.NullIdentityCheck)
        {
            if (node.Right != null)
                node.Right.Accept(this);
            Emit(OpCode.IsNull);
            return null;
        }

        // 特殊处理 Dot / ?. 运算符（成员访问和方法调用）
        if (node.Opera is LangTokenType.Dot or LangTokenType.QuestionDot)
        {
            var dotRight = CallSyntaxAdapter.Normalize(node.Right);
            // 静态类 API（Task.Delay / Thread.Sleep / Assert.Equal ...）必须在访问左操作数之前拦截：
            // 解释器把这些静态类注册为全局对象，字节码模式没有对应对象，按普通成员访问走只会报
            // “名称 'Task' 未定义”。?. 不参与该拦截：静态类名不是可空接收者。
            if (node.Opera == LangTokenType.Dot && TryCompileStaticClassAccess(node))
            {
                return null;
            }

            // 模块别名限定的泛型类型引用/构造（m.LoadState<string> / m.LoadState<string>.Tag()）：
            // 直接按导入模块的泛型模板编译，不把模块对象留在求值栈上。
            if (node.Opera == LangTokenType.Dot &&
                node.Left is LangId { IdName: var moduleAlias } &&
                dotRight is GenericInstanceExpression
                {
                    BaseExpression: LangId { IdName: var genericTypeName }
                } moduleGeneric &&
                _compiler.TryResolveModuleAliasGenericClass(moduleAlias, genericTypeName, out var genericTemplateKey))
            {
                CompileGenericExpression(moduleGeneric, genericTemplateKey);
                return null;
            }

            // 裸类名调用泛型类静态方法（Holder.bump()）：按默认 object 特化执行。
            if (node.Opera == LangTokenType.Dot && TryCompileBareGenericStaticCall(node))
            {
                return null;
            }

            // 检查是否是 super 表达式
            bool isSuperAccess = node.Left is SuperExpression;

            if (node.Opera == LangTokenType.Dot)
            {
                // 生成左操作数代码（对象或super）
                if (node.Left != null)
                    node.Left.Accept(this);

                EmitDotAccessBody(dotRight, isSuperAccess);
                return null;
            }

            // ?. 安全成员访问：接收者只求值一次，null 时结果为 null，实参不参与求值
            if (node.Left != null)
                node.Left.Accept(this);

            // [recv] → [recv, bool]；null 判定用专用指令，不经过 Equal/_eq
            Emit(OpCode.Dup);
            Emit(OpCode.IsNull);
            int nonNullJump = GetCurrentPosition();
            Emit(OpCode.JumpIfFalse, -1);

            // 接收者为 null：丢弃接收者，结果为 null
            Emit(OpCode.Pop);
            Emit(OpCode.LoadNull);
            int endJump = GetCurrentPosition();
            Emit(OpCode.Jump, -1);

            // 接收者非 null：执行与普通点访问相同的访问/调用；
            // super 接收者必须走父类非虚调用，否则会错误命中子类 override
            PatchJump(nonNullJump, GetCurrentPosition());
            EmitDotAccessBody(dotRight, isSuperAccess);
            PatchJump(endJump, GetCurrentPosition());
            return null;
        }

        // 原有逻辑：处理其他运算符

        // 特殊处理类型转换运算符 (as)
        if (node.Opera == LangTokenType.As)
        {
            // 生成左操作数（要转换的值）
            if (node.Left != null)
                node.Left.Accept(this);

            // 获取目标类型名称
            string typeName;
            if (node.Right is GenericInstanceExpression { BaseExpression: LangId genericBaseId })
            {
                // `x as Container<int>`：运行时不保留实现处的泛型实参，
                // 按接口名 Container 判定；非接口的泛型实参目标 as 失败返回 null。
                if (IsDeclaredInterfaceName(genericBaseId.IdName))
                {
                    EmitInterfaceSafeCast(genericBaseId.IdName);
                    return null;
                }

                Emit(OpCode.Pop);
                Emit(OpCode.LoadNull);
                return null;
            }

            if (node.Right is LangId rightId)
            {
                typeName = rightId.IdName;
            }
            else if (node.Right is TypeLangValue typeValue)
            {
                typeName = typeValue.ToString();
            }
            else if (node.Right is ILiteralSyntax { Kind: LiteralKind.String or LiteralKind.RawString } stringValue)
            {
                typeName = ((StringLangValue)ScalarLiteralRuntimeValueFactory.Create(stringValue)).Value;
            }
            else
            {
                throw new Exception($"类型转换运算符 'as' 的右操作数必须是类型名称，实际为: {node.Right?.GetType().Name}");
            }

            // 接口目标按运行期类型判定后保留原值或 null，不依赖「已知类型名」表：
            // 泛型接口没有字节码接口元数据，Cast 的失败兜底认不出它，会把原值当转换结果返回。
            if (IsDeclaredInterfaceName(typeName))
            {
                EmitInterfaceSafeCast(typeName);
                return null;
            }

            // 生成 Cast 指令
            Emit(OpCode.Cast, typeName);
            return null;
        }

        // 特殊处理类型检查运算符 (is / is not)
        if (node.Opera is LangTokenType.Is or LangTokenType.IsNot)
        {
            // 生成左操作数（要检查的值）
            if (node.Left != null)
                node.Left.Accept(this);

            string typeName;
            if (node.Right is GenericInstanceExpression { BaseExpression: LangId genericBaseId })
            {
                // `x is Container<int>`：运行时不保留实现处的泛型实参，按接口名判定；
                // 非接口的泛型实参目标不参与运行期判定，统一为 false。
                if (!IsDeclaredInterfaceName(genericBaseId.IdName))
                {
                    Emit(OpCode.Pop);
                    Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(false));
                    if (node.Opera == LangTokenType.IsNot)
                        Emit(OpCode.Not);
                    return null;
                }

                typeName = genericBaseId.IdName;
            }
            else
            {
                typeName = ResolveTypeOperandName(node.Right);
            }

            EmitStrictTypeCheck(typeName);

            if (node.Opera == LangTokenType.IsNot)
                Emit(OpCode.Not);
            return null;
        }

        // 特殊处理逻辑短路运算符 (&& / ||)：避免求值右侧表达式并保持布尔类型校验
        if (node.Opera == LangTokenType.And || node.Opera == LangTokenType.Or)
        {
            bool isAnd = node.Opera == LangTokenType.And;
            var leftExpr = node.Left;
            var rightExpr = node.Right;

            if (leftExpr != null)
            {
                leftExpr.Accept(this);
                if (!IsGuaranteedBoolExpression(leftExpr))
                {
                    Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(isAnd));
                    Emit(isAnd ? OpCode.And : OpCode.Or);
                }
            }

            // 复制左侧布尔值作为短路时的最终结果，条件满足时直接跳过右侧求值
            Emit(OpCode.Dup);
            int shortCircuitJump = GetCurrentPosition();
            Emit(isAnd ? OpCode.JumpIfFalse : OpCode.JumpIfTrue, -1);

            // 未短路：丢弃左侧值并求值右侧表达式
            Emit(OpCode.Pop);
            if (rightExpr != null)
            {
                rightExpr.Accept(this);
                if (!IsGuaranteedBoolExpression(rightExpr))
                {
                    Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(isAnd));
                    Emit(isAnd ? OpCode.And : OpCode.Or);
                }
            }

            PatchJump(shortCircuitJump, GetCurrentPosition());
            return null;
        }

        // 逻辑异或：两侧都按布尔校验，结果等于两侧不相等
        if (node.Opera == LangTokenType.Xor)
        {
            if (node.Left != null)
            {
                node.Left.Accept(this);
                if (!IsGuaranteedBoolExpression(node.Left))
                {
                    Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(true));
                    Emit(OpCode.And);
                }
            }

            if (node.Right != null)
            {
                node.Right.Accept(this);
                if (!IsGuaranteedBoolExpression(node.Right))
                {
                    Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(true));
                    Emit(OpCode.And);
                }
            }

            Emit(OpCode.NotEqual);
            return null;
        }

        // 空值合并 ??：左侧只求值一次，仅当左侧是语言 null 时才求值右侧
        if (node.Opera == LangTokenType.NullishCoalescing)
        {
            if (node.Left != null)
                node.Left.Accept(this);

            // [left] → [left, bool]；null 判定用专用指令，不经过 Equal/_eq
            Emit(OpCode.Dup);
            Emit(OpCode.IsNull);
            int rightBranchJump = GetCurrentPosition();
            Emit(OpCode.JumpIfTrue, -1);
            int endJump = GetCurrentPosition();
            Emit(OpCode.Jump, -1);

            // 左侧为 null：丢弃左侧值，求值右侧
            PatchJump(rightBranchJump, GetCurrentPosition());
            Emit(OpCode.Pop);
            if (node.Right != null)
                node.Right.Accept(this);

            PatchJump(endJump, GetCurrentPosition());
            return null;
        }

        // 检查是否是一元运算符
        bool isUnaryOperator = node.Opera == LangTokenType.Exclamation || // !
                                node is { Opera: LangTokenType.Minus, Left: null }; // 一元负号

        if (isUnaryOperator)
        {
            // 一元运算符：只生成右操作数
            if (node.Right != null)
                node.Right.Accept(this);

            // 生成一元运算符指令
            switch (node.Opera)
            {
                case LangTokenType.Exclamation:  // !
                    Emit(OpCode.Not);
                    break;
                case LangTokenType.Minus:  // 一元负号
                    Emit(OpCode.Neg);
                    break;
            }
        }
        else
        {
            // 二元运算符：生成左右操作数
            if (node.Left != null)
                node.Left.Accept(this);

            if (node.Right != null)
                node.Right.Accept(this);

            // 生成二元运算符指令
            switch (node.Opera)
            {
                case LangTokenType.Plus:
                    Emit(OpCode.Add);
                    break;
                case LangTokenType.Minus:
                    Emit(OpCode.Sub);
                    break;
                case LangTokenType.Star:
                    Emit(OpCode.Mul);
                    break;
                case LangTokenType.Slash:
                    Emit(OpCode.Div);
                    break;
                case LangTokenType.Percent:
                    Emit(OpCode.Mod);
                    break;
                case LangTokenType.Caret:  // ^ 幂运算
                    Emit(OpCode.Pow);
                    break;
                case LangTokenType.Equals:  // ==
                    Emit(OpCode.Equal);
                    break;
                case LangTokenType.NotEquals:  // !=
                    Emit(OpCode.NotEqual);
                    break;
                case LangTokenType.GreaterThan:  // >
                    Emit(OpCode.Greater);
                    break;
                case LangTokenType.LessThan:  // <
                    Emit(OpCode.Less);
                    break;
                case LangTokenType.GreaterThanEquals:  // >=
                    Emit(OpCode.GreaterEqual);
                    break;
                case LangTokenType.LessThanEquals:  // <=
                    Emit(OpCode.LessEqual);
                    break;
                case LangTokenType.In:  // in
                    Emit(OpCode.In);
                    break;
                case LangTokenType.And:  // &&
                    Emit(OpCode.And);
                    break;
                case LangTokenType.Or:  // ||
                    Emit(OpCode.Or);
                    break;
                default:
                    Emit(OpCode.Nop); // 未支持的运算符
                    break;
            }
        }

        return null;
    }

    /// <summary>
    /// 发射点访问主体：接收者已在栈顶。?. 的非空分支与普通 . 共用该逻辑，
    /// 实参只在这里发射，从而保证接收者为 null 时参数不参与求值。
    /// </summary>
    private void EmitDotAccessBody(LangExpression? dotRight, bool isSuperAccess)
    {
        // 惰性序列 OfType<T>()：类型实参不进入运行时方法表，专用原生调用；
        // 接收者已在栈顶，类型名通过常量入栈。
        if (dotRight is GenericInstanceExpression
            {
                BaseExpression: LangId { IdName: "OfType" },
                IsFunctionCall: true
            } ofType)
        {
            if (ofType.TypeArguments.Count != 1 || ofType.CallArguments is not { Count: 0 })
            {
                throw new ArgumentError(dotRight, "OfType<T>() 必须且只能提供一个类型参数且不接受调用实参");
            }

            Emit(OpCode.LoadConst, _compiler.AddConstant(ofType.TypeArguments[0]));
            Emit(OpCode.CallNative, new object[] { 2, "__lazy_of_type" });
            return;
        }

        // 检查右操作数是否是方法调用（Instance）
        if (dotRight is Instance instance)
        {
            // 这是方法调用：object.method(args) 或 super.method(args)
            // 左操作数（对象或super）已经在栈上

            if (Old8Lang.Execution.CallSpreadRuntime.HasSpread(instance.Ids))
            {
                EmitRawCallArguments(instance.Ids);
                var spreadNamed = instance.NamedArgs ?? [];
                foreach (var namedArg in spreadNamed)
                    namedArg.Value.Accept(this);
                var spreadNamedNames = spreadNamed.Count > 0
                    ? spreadNamed.Select(na => na.Name).ToArray()
                    : Array.Empty<string>();
                Emit(OpCode.CallSpread, new object[]
                {
                    isSuperAccess ? 3 : 2, instance.Ids.Count, spreadNamed.Count,
                    instance.Id.IdName, spreadNamedNames, -1, BuildSpreadFlags(instance.Ids)
                });
                return;
            }

            // 生成所有参数的代码（位置参数在前，命名参数的值紧随其后）
            foreach (var arg in instance.Ids)
            {
                arg.Accept(this);
            }

            var namedCallArgs = instance.NamedArgs ?? [];
            foreach (var namedArg in namedCallArgs)
            {
                namedArg.Value.Accept(this);
            }

            string methodName = instance.Id.IdName;
            int argCount = instance.Ids.Count + namedCallArgs.Count + 1; // +1 因为对象本身是第一个参数

            if (isSuperAccess)
            {
                // super.method(args) - 调用父类方法；命名实参把名字一并交给 VM，
                // 由 CallSuperMethod 按父类形参重排并做重复/未知/缺失校验。
                Emit(OpCode.CallSuperMethod, namedCallArgs.Count > 0
                    ? new object[] { argCount, methodName, namedCallArgs.Select(item => item.Name).ToArray() }
                    : new object[] { argCount, methodName });
            }
            else if (namedCallArgs.Count > 0)
            {
                Emit(OpCode.CallMethod,
                    new object[] { argCount, methodName, namedCallArgs.Select(item => item.Name).ToArray() });
            }
            else
            {
                // object.method(args) - 调用对象方法
                // 使用 CallMethod 指令，它会在对象的类中查找方法
                Emit(OpCode.CallMethod, new object[] { argCount, methodName });
            }
        }
        else if (dotRight is LangId memberId)
        {
            // 这是字段访问：object.field 或 super.field
            // 左操作数（对象或super）已经在栈上
            string fieldName = memberId.IdName;

            if (isSuperAccess)
            {
                // super.field - 访问父类字段
                Emit(OpCode.GetSuperField, fieldName);
            }
            else
            {
                // object.field - 访问普通字段
                Emit(OpCode.GetField, fieldName);
            }
        }
        else if (dotRight is ClassMemberId classMemberId)
        {
            // 这是字段访问：object.field 或 super.field（字段带访问修饰符）
            // 左操作数（对象或super）已经在栈上
            string fieldName = classMemberId.IdName;

            if (isSuperAccess)
            {
                Emit(OpCode.GetSuperField, fieldName);
            }
            else
            {
                // object.field - 访问普通字段
                Emit(OpCode.GetField, fieldName);
            }
        }
        else
        {
            // 其他情况：生成右操作数代码
            if (dotRight != null)
                dotRight.Accept(this);
            Emit(OpCode.Nop);
        }
    }

    private static bool IsGuaranteedBoolExpression(LangExpression expr)
    {
        return expr switch
        {
            BoolLangValue => true,
            ILiteralSyntax { Kind: LiteralKind.Bool } => true,
            Operation { Opera: LangTokenType.Equals
                or LangTokenType.NotEquals
                or LangTokenType.GreaterThan
                or LangTokenType.LessThan
                or LangTokenType.GreaterThanEquals
                or LangTokenType.LessThanEquals
                or LangTokenType.And
                or LangTokenType.Or
                or LangTokenType.Exclamation
                or LangTokenType.Is
                or LangTokenType.IsNot
                or LangTokenType.Xor
                or LangTokenType.In } => true,
            _ => false
        };
    }

    /// <summary>解析 is / is not 右操作数携带的类型名（含 null 字面量）。</summary>
    private static string ResolveTypeOperandName(LangExpression? right)
    {
        return right switch
        {
            LangId identifier => identifier.IdName,
            TypeLangValue typeValue => typeValue.ToString(),
            NullLangValue => "null",
            ILiteralSyntax { Kind: LiteralKind.Null } => "null",
            ILiteralSyntax { Kind: LiteralKind.String or LiteralKind.RawString } stringLiteral =>
                ((StringLangValue)ScalarLiteralRuntimeValueFactory.Create(stringLiteral)).Value,
            _ => throw new Exception(
                $"类型检查运算符的右操作数必须是类型名称，实际为: {right?.GetType().Name}")
        };
    }

    /// <summary>名称是否指向本文件声明的接口（含只登记在 GenericClasses 的泛型接口）。</summary>
    private bool IsDeclaredInterfaceName(string typeName)
    {
        if (_interfaceTemplates.TryGetValue(typeName, out var template) && template.IsInterface)
        {
            return true;
        }

        return _compiler.GenericClasses.TryGetValue(typeName, out var genericTemplate) &&
               genericTemplate.IsInterface;
    }

    /// <summary>
    /// 生成接口目标的 <c>as</c>：栈上已加载左值时，实现接口则保留原值，否则压入 null。
    /// </summary>
    /// <remarks>
    /// 不直接发 <c>Cast</c>：泛型接口没有字节码接口元数据，<c>Cast</c> 的失败兜底
    /// 认不出该名字是已定义类型，会把原值当作转换结果返回（解释器/IL 为 null）。
    /// </remarks>
    private void EmitInterfaceSafeCast(string typeName)
    {
        Emit(OpCode.Dup);
        Emit(OpCode.IsType, typeName);
        var failJump = GetCurrentPosition();
        Emit(OpCode.JumpIfFalse, -1);
        var endJump = GetCurrentPosition();
        Emit(OpCode.Jump, -1);

        PatchJump(failJump, GetCurrentPosition());
        Emit(OpCode.Pop);
        Emit(OpCode.LoadNull);
        PatchJump(endJump, GetCurrentPosition());
    }

    /// <summary>
    /// 生成运行期类型判定。赋值守卫允许 int 拓宽到 double，而 is 判定必须严格区分，
    /// 因此 double 目标额外排除整型值。
    /// </summary>
    private void EmitStrictTypeCheck(string typeName)
    {
        if (typeName == "double")
        {
            Emit(OpCode.Dup);
            Emit(OpCode.IsType, "int");
            var notDoubleJump = GetCurrentPosition();
            Emit(OpCode.JumpIfTrue, -1);
            Emit(OpCode.IsType, "double");
            var endJump = GetCurrentPosition();
            Emit(OpCode.Jump, -1);

            PatchJump(notDoubleJump, GetCurrentPosition());
            Emit(OpCode.Pop);
            Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(false));
            PatchJump(endJump, GetCurrentPosition());
            return;
        }

        Emit(OpCode.IsType, typeName);
    }
}
