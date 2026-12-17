using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Compiler;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 基础语句
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitExtensionDeclaration(ExtensionDeclaration node)
    {
        MarkPosition(node);
        // 在字节码模式下，扩展方法在编译阶段已经被处理
        // 在 BytecodeCompiler.PreprocessExtensionDefinitions 中
        // 扩展方法被编译为普通函数并添加到 BytecodeFile.Extensions 列表
        // 在 VM 初始化时，这些扩展方法会被注册到 InstanceMethodRegistry

        // 这里不需要生成任何字节码指令
        return null;
    }

    public Instruction? VisitBlockStatement(BlockStatement node)
    {
        MarkPosition(node);
        // 先处理导入语句（函数定义、类定义等）
        foreach (var statement in node.ImportStatements)
        {
            if (statement is OldStatement oldStatement)
            {
                oldStatement.Accept(this);
            }
        }

        // 再处理其他语句
        foreach (var statement in node.OtherStatements)
        {
            statement.Accept(this);
            DiscardStatementValue(statement);
        }

        return null;
    }

    /// <summary>
    /// 丢弃语句位置上被调用的函数留下的返回值
    /// </summary>
    /// <remarks>
    /// 调用约定要求"一次调用在求值栈上恰好留下一个值"（无返回值的调用由 ExecuteFrame 补 VoidLangValue 占位）。
    /// FuncRunStatement 表示"把调用当语句执行"，其返回值按语言语义应被丢弃，
    /// 因此这里补一条 Pop，否则每次这样的调用都会在栈上多留一个值。
    /// </remarks>
    private void DiscardStatementValue(OldStatement statement)
    {
        if (statement is FuncRunStatement)
        {
            Emit(OpCode.Pop);
        }
    }

    public Instruction? VisitDelStatement(DelStatement node)
    {
        MarkPosition(node);
        var name = node.Id.IdName;

        // 锁定保护（T10）：lock() 登记过的绑定在作用域结束前不可 del
        if (_compiler.IsLockedVariable(name))
        {
            throw new InvalidOperationError(node, $"不能删除被锁定的变量 '{name}'");
        }

        if (_compiler.IsLocalVariable(name))
        {
            EnsureNotReadonly(node, name);
            int localIndex = _compiler.GetLocalIndex(name);
            Emit(OpCode.DeleteLocal, localIndex);
            // del 后注解在运行期失效（不是编译期注销）：死分支里的 del 不执行，
            // 因此不能在这里删掉类型表——否则没执行的 del 也会关掉后续写入的类型检查。
            Emit(OpCode.MarkAnnotationCleared, localIndex);
            return null;
        }

        if (_compiler.IsCapturedVariable(name))
        {
            EnsureNotReadonly(node, name);
            Emit(OpCode.DeleteGlobal, name);
            Emit(OpCode.MarkAnnotationCleared, name);
            return null;
        }

        // 以下都不是「变量绑定」：导入、函数/类声明与模块不允许删除。
        if (_compiler.IsImportedName(name))
            throw new InvalidOperationError(node, $"不能删除导入的符号 '{name}'");

        if (_compiler.HasFunction(name))
            throw new InvalidOperationError(node, $"不能删除函数声明 '{name}'");

        if (_compiler.IsClassName(name))
            throw new InvalidOperationError(node, $"不能删除类声明 '{name}'");

        if (Bytecode.VmStaticClassRegistry.IsStaticClass(name))
            throw new InvalidOperationError(node, $"不能删除模块 '{name}'");

        if (_compiler.IsClassField(name))
            throw new InvalidOperationError(node, $"不能删除类字段 '{name}'");

        if (_compiler.IsGlobalVariable(name))
        {
            EnsureNotReadonly(node, name);
            Emit(OpCode.DeleteGlobal, name);
            Emit(OpCode.MarkAnnotationCleared, name);
            return null;
        }

        throw new NameError(node, name);
    }

    private void EnsureNotReadonly(OldStatement node, string name)
    {
        if (_compiler.IsReadonlyName(name))
            throw new InvalidOperationError(node, $"不能删除只读变量 '{name}'");
    }

    /// <summary>
    /// 按当前泛型特化映射替换变量声明注解中的类型参数（T -> int）。
    /// 非泛型上下文或没有映射时原样返回。
    /// </summary>
    private string? ResolveGenericAnnotation(string? annotation)
    {
        if (string.IsNullOrEmpty(annotation) || _compiler.CurrentTypeParameterMapping.Count == 0)
            return annotation;

        // const 只是只读标记，真正的类型约束在其后，替换时保留前缀
        if (DeletionAnalysis.IsConstAnnotation(annotation!))
        {
            var typePart = annotation.Length > "const".Length ? annotation["const".Length..].Trim() : "";
            return string.IsNullOrEmpty(typePart)
                ? annotation
                : "const " + ReplaceTypeParameters(typePart, _compiler.CurrentTypeParameterMapping);
        }

        return ReplaceTypeParameters(annotation, _compiler.CurrentTypeParameterMapping);
    }

    public Instruction? VisitSetStatement(SetStatement node)
    {
        MarkPosition(node);
        // 数组剩余解构：[head, ..tail] <- 来源
        if (node.DestructuringPattern is { } restDestructuring)
        {
            EmitRestDestructuring(node, restDestructuring);
            return null;
        }

        // 检查是普通变量赋值还是索引/成员访问赋值
        if (node.Id != null)
        {
            // 普通变量赋值: x <- value
            string varName = node.Id.IdName;

            // 弃元赋值：`_` 永远只是弃元，只求值、不创建变量
            if (varName == "_")
            {
                node.Value.Accept(this);
                Emit(OpCode.Pop);
                return null;
            }

            // 泛型函数特化后，函数体内局部变量注解里的类型参数要换成实际类型（T -> int）
            var declaredAnnotation = ResolveGenericAnnotation(node.Id.AssumptionType) ?? "";
            string typeToCheck = declaredAnnotation;
            // 无注解写入沿用绑定注解；该注解可能已在运行期被 del 清除（死分支里的 del 不执行）。
            var hasOwnAnnotation = !string.IsNullOrEmpty(node.Id.AssumptionType);
            var skipWhenCleared = !hasOwnAnnotation;

            // 注解为 dict 的空字面量 `{}` 按空字典构造：`{}` 在语法层是空列表字面量，
            // 与解释器的注解补全、IL 的静态类型判定保持一致。
            if (hasOwnAnnotation &&
                TypeChecker.IsDictionaryTypeAnnotation(typeToCheck) &&
                node.Value is ListLiteralExpression { Elements.Count: 0 })
            {
                MarkPosition(node.Value);
                Emit(OpCode.NewDict, 0);
            }
            else
            {
                // 生成右侧表达式的代码
                node.Value.Accept(this);
            }

            // const 是只读标记而不是可校验的值类型；`const int` 形式取剩余部分作为类型约束。
            var isConstDeclaration = DeletionAnalysis.IsConstAnnotation(typeToCheck);
            if (isConstDeclaration)
            {
                typeToCheck = typeToCheck!["const".Length..].Trim();
            }
            else if (_compiler.IsReadonlyName(varName))
            {
                // 重赋值只读变量：给出专门诊断，不落到通用「类型不匹配: 期望 const」。
                // 右值已在上面求值，保持解释器「先求值、后报错」的顺序。
                Emit(OpCode.Pop);
                var readonlyMsg = $"不能修改 const 变量 '{varName}'（只读变量不可重新赋值）";
                Emit(OpCode.ThrowError, new object[] { "type", readonlyMsg });
                return null;
            }

            // DEBUG: 输出类型注解信息
            // Console.WriteLine($"[DEBUG] Variable: {varName}, TypeAnnotation: '{typeToCheck}'");

            // 如果没有显式类型注解，尝试查找变量的已知类型
            if (string.IsNullOrEmpty(typeToCheck) && _compiler.IsLocalVariable(varName))
            {
                typeToCheck = _compiler.GetLocalType(varName);
                // const 标记不是值类型约束
                if (DeletionAnalysis.IsConstAnnotation(typeToCheck)) typeToCheck = "";
            }
            else if (string.IsNullOrEmpty(typeToCheck) && _compiler.IsCapturedVariable(varName))
            {
                // 闭包写回外层带注解变量：注解由编译闭包时从外层声明快照而来（G1）
                typeToCheck = _compiler.GetCapturedVariableType(varName);
            }
            else if (string.IsNullOrEmpty(typeToCheck) && _compiler.IsGlobalVariable(varName) &&
                     !_compiler.IsCapturedVariable(varName))
            {
                // 全局绑定的后续写入持续遵守声明注解（含函数体写全局，G1/R06）；
                // `const` 前缀只是只读标记，取剩余部分作为类型约束。
                typeToCheck = _compiler.GetGlobalVariableType(varName);
                if (DeletionAnalysis.IsConstAnnotation(typeToCheck))
                    typeToCheck = typeToCheck!["const".Length..].Trim();
            }

            // 检查是否有类型注解
            if (!string.IsNullOrEmpty(typeToCheck))
            {
                // 绑定注解已被运行期 del 清除时跳过检查；带注解的显式声明永远检查。
                int? skipClearedJump = null;
                if (skipWhenCleared)
                {
                    var clearedOperand = _compiler.IsLocalVariable(varName)
                        ? (object)_compiler.GetLocalIndex(varName)
                        : varName;
                    Emit(OpCode.LoadAnnotationCleared, clearedOperand);
                    skipClearedJump = GetCurrentPosition();
                    Emit(OpCode.JumpIfTrue, -1);
                }

                // 类型不匹配时 AssertType 先弹出栈顶值再抛结构化 TypeError，
                // throw 展开后不会残留副本顶替调用方的操作数。
                Emit(OpCode.AssertType, new object[] { typeToCheck, varName });

                if (skipClearedJump is not null)
                {
                    PatchJump(skipClearedJump.Value, GetCurrentPosition());
                }
            }

            // 检查是否是局部变量
            if (_compiler.IsLocalVariable(varName))
            {
                int localIndex = _compiler.GetLocalIndex(varName);

                // 如果有显式类型注解，更新变量类型
                if (!string.IsNullOrEmpty(declaredAnnotation))
                {
                    _compiler.DeclareLocalVariable(varName, declaredAnnotation);
                }

                Emit(OpCode.StoreLocal, localIndex);
                if (hasOwnAnnotation)
                {
                    Emit(OpCode.MarkAnnotationActive, localIndex);
                }
            }
            else if (_compiler.IsCapturedVariable(varName))
            {
                // 闭包捕获来的变量：走环境按名写入，运行期会写进与外层共用的共享单元，
                // 因此闭包内的赋值对外层可见（这是闭包写回外层局部变量的实现基础）
                Emit(OpCode.StoreGlobal, varName);
                if (hasOwnAnnotation)
                {
                    Emit(OpCode.MarkAnnotationActive, varName);
                }
            }
            else if (_compiler.IsGlobalVariable(varName))
            {
                // 全局变量更新；带注解的赋值同时把类型记进编译器，供泛型调用点推断
                if (!string.IsNullOrEmpty(declaredAnnotation))
                {
                    _compiler.DeclareGlobalVariable(varName, declaredAnnotation);
                }

                Emit(OpCode.StoreGlobal, varName);
                if (hasOwnAnnotation)
                {
                    Emit(OpCode.MarkAnnotationActive, varName);
                }
            }
            else if (_compiler.IsClassField(varName))
            {
                // 字段赋值：this.field <- value 或 类级静态字段 <- value
                // SetField期望栈布局(从栈顶到栈底): value, object
                // 当前栈布局：value（在栈顶），先压入接收者再交换。
                EmitBareFieldStoreTarget(varName);
            }
            else if (_compiler.IsImportedName(varName))
            {
                // 从其它模块导入的名字（plain import / 选择性导入）：与解释器一致，
                // 赋值写回原绑定而不是新声明的局部变量，否则模块函数写入不会落到提供方存储（Todo 2456）
                Emit(OpCode.StoreGlobal, varName);
                if (hasOwnAnnotation)
                {
                    Emit(OpCode.MarkAnnotationActive, varName);
                }
            }
            else
            {
                // 新变量：根据作用域决定是全局变量还是局部变量
                // 参考解释器模式：主函数顶层的变量应该是全局变量
                if (_compiler.IsInMainFunctionTopLevel())
                {
                    // 在主函数顶层：声明为全局变量（顺带记录类型注解，供泛型调用点推断）
                    _compiler.DeclareGlobalVariable(varName, declaredAnnotation);
                    Emit(OpCode.StoreGlobal, varName);
                    if (hasOwnAnnotation)
                    {
                        Emit(OpCode.MarkAnnotationActive, varName);
                    }
                }
                else
                {
                    // 在其他作用域：声明为局部变量
                    int localIndex = _compiler.DeclareLocalVariable(varName, declaredAnnotation);
                    Emit(OpCode.StoreLocal, localIndex);
                }
            }

            // `const` 是绑定级标记：写入完成后登记到最近绑定所在作用域，
            // 只影响该绑定的后续写入，不随变量名跨函数泄漏。
            _compiler.RecordNameOfTypeHint(varName, ResolveNameOfAssignedType(node.Value));
            if (isConstDeclaration)
            {
                _compiler.MarkReadonly(varName);
            }
        }
        else
        {
            // 索引/成员访问赋值: array[i] <- value 或 obj.field <- value
            var leftExpr = node.LeftExpression;

            if (leftExpr is Operation { Left: LangId { IdName: "array_destruct" }, Opera: LangTokenType.LeftBracket }
                arrayDestruct)
            {
                // 数组解构赋值: [a, b] <- 序列
                // RHS 只求值一次，先由共享 Runtime 校验类型与长度并取齐元素，
                // 长度不足时在写任何目标之前抛 INVALID_OPERATION_ERROR。
                var identifiersStr = arrayDestruct.Right?.ToString()
                                     ?? throw new InvalidOperationError(node, "数组解构赋值需要有效的标识符列表");
                var identStrs = identifiersStr.Split(',');

                node.Value.Accept(this);
                Emit(OpCode.LoadConst, _compiler.AddConstant(identStrs.Length));
                Emit(OpCode.CallNative, new object[] { 2, "__array_destructure_fixed" });

                int tempLocalIndex = _compiler.AllocateLocal("<temp_array_destruct>");
                Emit(OpCode.StoreLocal, tempLocalIndex);

                for (int i = 0; i < identStrs.Length; i++)
                {
                    // "null" 是空槽/弃元占位（解析器把 `_` 编码为 null）
                    var identName = identStrs[i].Trim();
                    if (identName is "null" or "" or "_") continue;

                    Emit(OpCode.LoadLocal, tempLocalIndex);
                    Emit(OpCode.LoadConst, _compiler.AddConstant(i));
                    Emit(OpCode.GetIndex);
                    // 写回与其余绑定共用：const 守卫 + 既有类型注解检查
                    EmitBindingWriteBack(identName);
                }

                _compiler.FreeLocal(tempLocalIndex);
            }
            else if (leftExpr is Operation { Left: LangId { IdName: "object_destruct" }, Opera: LangTokenType.LeftBrace }
                     objectDestruct)
            {
                // 对象解构赋值: {name, age} <- person
                // RHS 只求值一次，存进临时槽后经 Runtime 统一入口按解释器基线读取实例字段。
                var propertiesStr = objectDestruct.Right?.ToString()
                                    ?? throw new InvalidOperationError(node, "对象解构赋值需要有效的属性列表");
                var propStrs = propertiesStr.Split(',');

                node.Value.Accept(this);

                int tempLocalIndex = _compiler.AllocateLocal("<temp_object_destruct>");
                Emit(OpCode.StoreLocal, tempLocalIndex);

                foreach (var propStr in propStrs)
                {
                    var propStrTrimmed = propStr.Trim();
                    string propName, aliasName;

                    if (propStrTrimmed.Contains(":"))
                    {
                        var parts = propStrTrimmed.Split(':');
                        propName = parts[0].Trim();
                        aliasName = parts[1].Trim();
                    }
                    else
                    {
                        propName = propStrTrimmed;
                        aliasName = propStrTrimmed;
                    }

                    Emit(OpCode.LoadLocal, tempLocalIndex);
                    Emit(OpCode.LoadConst, _compiler.AddConstant(propName));
                    Emit(OpCode.CallNative, new object[] { 2, "__object_destruct_field" });

                    // 显式别名 `_` 是弃元：属性读取仍然执行，只丢弃结果。
                    if (propStrTrimmed.Contains(":") && aliasName == "_")
                    {
                        Emit(OpCode.Pop);
                        continue;
                    }

                    if (_compiler.IsReadonlyName(aliasName))
                    {
                        Emit(OpCode.Pop);
                        Emit(OpCode.ThrowError, new object[]
                        {
                            "type", $"不能修改 const 变量 '{aliasName}'（只读变量不可重新赋值）"
                        });
                        continue;
                    }

                    if (_compiler.IsLocalVariable(aliasName))
                    {
                        Emit(OpCode.StoreLocal, _compiler.GetLocalIndex(aliasName));
                    }
                    else if (_compiler.IsCapturedVariable(aliasName))
                    {
                        Emit(OpCode.StoreGlobal, aliasName);
                    }
                    else if (_compiler.IsGlobalVariable(aliasName))
                    {
                        Emit(OpCode.StoreGlobal, aliasName);
                    }
                    else if (_compiler.IsClassField(aliasName))
                    {
                        // 字段赋值：this.field <- value（SetField 期望栈顶为 value、其下为对象）。
                        // 静态字段的对象是类元数据（本类或 mixin 静态外壳），不加载 this。
                        if (_compiler.IsStaticClassField(aliasName))
                        {
                            Emit(OpCode.LoadGlobal, _compiler.GetStaticFieldOwner(aliasName)!);
                        }
                        else
                        {
                            Emit(OpCode.LoadLocal, 0);
                        }

                        Emit(OpCode.Swap);
                        Emit(OpCode.SetField, aliasName);
                    }
                    else if (_compiler.IsInMainFunctionTopLevel())
                    {
                        _compiler.DeclareGlobalVariable(aliasName);
                        Emit(OpCode.StoreGlobal, aliasName);
                    }
                    else
                    {
                        int newLocal = _compiler.DeclareLocalVariable(aliasName);
                        Emit(OpCode.StoreLocal, newLocal);
                    }
                }

                _compiler.FreeLocal(tempLocalIndex);
            }
            else if (leftExpr is SliceExpression or SliceLangValue)
            {
                // 切片赋值: xs[start:end] <- values。VM 里列表是 List<object>、数组是 CLR 数组、
                // 字符串是 string，没有解释器的 ILangList 包装，统一交给共享运行期助手，
                // 由它按解释器语义完成替换/插入/删除与错误表面。
                EmitSliceAssignment(node, leftExpr);
            }
            else if (leftExpr is NestedSliceExpression nestedSliceTarget)
            {
                // 嵌套切片赋值: matrix[0][start:end] <- values
                EmitNestedSliceAssignment(node, nestedSliceTarget);
            }
            else if (Runtime.LiteralCollectionRuntimeFactory.TryCreateIndex(leftExpr, out var listItem))
            {
                // 简单索引赋值: array[index] <- value
                // SetIndex期望栈布局(从栈顶到栈底): value, index, collection
                // 所以我们需要按相反顺序压栈: collection, index, value

                // 加载集合
                listItem.ListId.Accept(this);

                // 加载索引
                listItem.Key.Accept(this);

                // 加载值
                node.Value.Accept(this);

                // 发出SetIndex指令
                Emit(OpCode.SetIndex);
            }
            else if (Runtime.LiteralCollectionRuntimeFactory.TryCreateNestedIndex(leftExpr, out var nestedIndexAccess))
            {
                // 嵌套索引赋值: array[i][j] <- value
                // 需要分解为两步：
                // 1. temp <- array[i]  (获取内层数组)
                // 2. temp[j] <- value  (设置内层数组的元素)

                // 加载基础表达式 (可能是 LangListItem 或另一个 NestedIndexAccess)
                nestedIndexAccess.BaseExpression.Accept(this);

                // 加载嵌套索引
                nestedIndexAccess.NestedIndex.Accept(this);

                // 加载值
                node.Value.Accept(this);

                // 设置索引
                Emit(OpCode.SetIndex);
            }
            else if (leftExpr is Operation { Opera: LangTokenType.Dot } operation)
            {
                // 成员访问赋值: obj.field <- value 或 super.field <- value

                // 获取字段名
                string fieldName;
                if (operation.Right is LangId rightId)
                {
                    fieldName = rightId.IdName;
                }
                else if (operation.Right is ClassMemberId rightClassMemberId)
                {
                    fieldName = rightClassMemberId.IdName;
                }
                else if (Runtime.LiteralCollectionRuntimeFactory.TryCreateIndex(operation.Right, out var nestedListItem))
                {
                    // 这是索引赋值：obj.field[index] <- value
                    // 例如：this.groups[key] <- newGroup
                    // 这应该被处理为索引赋值，而不是成员访问赋值

                    // 实际上，this.groups[key] 应该被解析为 LangListItem(Operation(this, Dot, groups), key)
                    // 但是解析器将其解析为 Operation(this, Dot, LangListItem(groups, key))

                    // 我们需要重新构造正确的表达式：
                    // 1. 加载 this.groups
                    operation.Left?.Accept(this);  // 加载 this
                    Emit(OpCode.GetField, nestedListItem.ListId.IdName);  // 加载 groups 字段

                    // 2. 加载索引
                    nestedListItem.Key.Accept(this);

                    // 3. 加载值
                    node.Value.Accept(this);

                    // 4. 执行 SetIndex 指令
                    Emit(OpCode.SetIndex);

                    // 直接返回，不执行后面的 SetField 逻辑
                    return null;
                }
                else
                {
                    // 字节码模式目前只支持简单的成员访问（obj.field）
                    // 不支持复杂的成员访问表达式（如 obj.method().field）
                    throw new NotSupportedException($"字节码模式下不支持的成员访问右侧类型: {operation.Right?.GetType().Name}，只支持简单标识符");
                }

                // 检查是否是 super.field <- value
                if (operation.Left is SuperExpression)
                {
                    // super.field <- value
                    // SetSuperField期望栈布局(从栈顶到栈底): value, this

                    // 加载 this (通过访问 SuperExpression,它会发出 LoadSuper 指令)
                    operation.Left.Accept(this);

                    // 加载值
                    node.Value.Accept(this);

                    // 发出SetSuperField指令
                    Emit(OpCode.SetSuperField, fieldName);
                }
                else
                {
                    // obj.field <- value
                    // SetField期望栈布局(从栈顶到栈底): value, object
                    // 所以我们需要按相反顺序压栈: object, value

                    // 加载对象
                    operation.Left?.Accept(this);

                    // 加载值
                    node.Value.Accept(this);

                    // 发出SetField指令
                    Emit(OpCode.SetField, fieldName);
                }
            }
            else if (leftExpr is TupleLiteralExpression or TupleLangValue)
            {
                // 元组解构赋值: (a, b) <- (1, 2)
                // RHS 只求值一次，每层先经共享 Runtime 取齐并校验，再写回目标，
                // 长度不足时目标保持原值。
                var elements = leftExpr is TupleLiteralExpression syntax
                    ? syntax.Elements
                    : ((TupleLangValue)leftExpr).Elements;

                node.Value.Accept(this);
                EmitStagedTuplePattern(elements, "<temp_tuple_destruct>");
            }
            else if (leftExpr != null)
            {
                // 字节码模式目前只支持以下赋值类型：
                // 1. 简单变量赋值 (x <- value)
                // 2. 索引赋值 (arr[i] <- value)
                // 3. 成员访问赋值 (obj.field <- value)
                // 4. 元组解构赋值 ((a, b) <- value)
                throw new NotSupportedException($"字节码模式下不支持的赋值左侧表达式类型: {leftExpr.GetType().Name}");
            }
        }

        return null;
    }

    /// <summary>
    /// 生成元组解构的一层：栈顶为来源值，先经共享 Runtime 校验长度并取齐元素，
    /// 再把整棵嵌套模式预校验一遍，最后按模式写回。这样后续嵌套分支校验失败时，
    /// 本层与更外层已取出的目标都还没写入，失败保持原子。
    /// </summary>
    /// <summary>
    /// 生成切片赋值 <c>xs[start:end] &lt;- values</c> 的字节码。
    /// 目标集合、起止边界、步长与边界标记、右侧值按序压栈后由
    /// <c>__slice_assign</c> 原生助手调用 <see cref="Old8Lang.Execution.SliceAssignmentRuntime"/>，
    /// 语义与解释器一致。
    /// </summary>
    private void EmitSliceAssignment(SetStatement node, LangExpression target)
    {
        var slice = target is SliceExpression syntax
            ? Runtime.LiteralCollectionRuntimeFactory.CreateSlice(syntax)
            : (SliceLangValue)target;

        EmitSliceAssignmentCore(node, slice.Id, slice.Start, slice.End, slice.Step);
    }

    /// <summary>嵌套切片赋值 <c>matrix[0][start:end] &lt;- values</c>：内层集合按表达式求出后复用同一助手。</summary>
    private void EmitNestedSliceAssignment(SetStatement node, NestedSliceExpression nested)
    {
        EmitSliceAssignmentCore(node, nested.Target, nested.Start, nested.End, nested.Step);
    }

    private void EmitSliceAssignmentCore(SetStatement node, LangExpression collectionExpr,
        LangExpression? start, LangExpression? end, LangExpression? step)
    {
        collectionExpr.Accept(this);
        EmitSliceBound(start, 0);
        EmitSliceBound(end, 0);
        EmitSliceBound(step, 1);
        Emit(start is not null ? OpCode.LoadTrue : OpCode.LoadFalse);
        Emit(end is not null ? OpCode.LoadTrue : OpCode.LoadFalse);
        node.Value.Accept(this);

        Emit(OpCode.CallNative, new object[] { 7, "__slice_assign" });
        Emit(OpCode.Pop);
    }

    /// <summary>为切片写入压入一个整数边界；表达式为 null 时用 <paramref name="fallback"/> 占位。</summary>
    private void EmitSliceBound(LangExpression? bound, int fallback)
    {
        if (bound is null)
        {
            Emit(OpCode.LoadConst, _compiler.AddConstant(fallback));
            return;
        }

        bound.Accept(this);
    }

    private void EmitStagedTuplePattern(IReadOnlyList<LangExpression> pattern, string tempName)
    {
        Emit(OpCode.LoadConst, _compiler.AddConstant(pattern.Count));
        Emit(OpCode.CallNative, new object[] { 2, "__tuple_destructure_fixed" });

        int stagedLocal = _compiler.AllocateLocal(tempName);
        Emit(OpCode.StoreLocal, stagedLocal);

        EmitValidateNestedTupleBranches(pattern, stagedLocal);

        for (int i = 0; i < pattern.Count; i++)
        {
            Emit(OpCode.LoadLocal, stagedLocal);
            Emit(OpCode.LoadConst, _compiler.AddConstant(i));
            Emit(OpCode.GetIndex);

            switch (pattern[i])
            {
                case LangId id:
                    // `_` 位置：弃元，只取出元素后丢弃
                    if (id.IdName == "_")
                    {
                        Emit(OpCode.Pop);
                        break;
                    }

                    EmitBindingWriteBack(id.IdName);
                    break;

                case TupleLiteralExpression nested:
                    EmitStagedTuplePattern(nested.Elements, "<temp_nested_destruct>");
                    break;

                case TupleLangValue nested:
                    EmitStagedTuplePattern(nested.Elements, "<temp_nested_destruct>");
                    break;

                default:
                    _compiler.FreeLocal(stagedLocal);
                    throw new NotSupportedException("元组解构赋值只支持变量名和嵌套元组");
            }
        }

        _compiler.FreeLocal(stagedLocal);
    }

    /// <summary>
    /// 写回之前的嵌套预校验：对整棵嵌套元组模式逐层调用共享长度校验，但不写任何目标。
    /// 任一层元素不足都会在第一次写入前抛出同样的错误。
    /// </summary>
    private void EmitValidateNestedTupleBranches(IReadOnlyList<LangExpression> pattern, int stagedLocal)
    {
        for (int i = 0; i < pattern.Count; i++)
        {
            var nested = pattern[i] switch
            {
                TupleLiteralExpression nestedPattern => nestedPattern.Elements,
                TupleLangValue nestedPattern => (IReadOnlyList<LangExpression>)nestedPattern.Elements,
                _ => null
            };
            if (nested is null) continue;

            Emit(OpCode.LoadLocal, stagedLocal);
            Emit(OpCode.LoadConst, _compiler.AddConstant(i));
            Emit(OpCode.GetIndex);
            Emit(OpCode.LoadConst, _compiler.AddConstant(nested.Count));
            Emit(OpCode.CallNative, new object[] { 2, "__tuple_destructure_fixed" });
            int nestedStaged = _compiler.AllocateLocal("<temp_validate_nested_tuple>");
            Emit(OpCode.StoreLocal, nestedStaged);
            EmitValidateNestedTupleBranches(nested, nestedStaged);
            _compiler.FreeLocal(nestedStaged);
        }
    }

    /// <summary>
    /// 生成数组剩余解构 <c>[head, ..tail] &lt;- 来源</c> 的字节码：
    /// 来源只求值一次，经共享运行时校验长度并暂存定长元素与独立尾部列表，再逐个写回目标。
    /// </summary>
    private void EmitRestDestructuring(SetStatement node, ArrayDestructuringPattern pattern)
    {
        node.Value.Accept(this);
        Emit(OpCode.LoadConst, _compiler.AddConstant(pattern.Targets.Count));
        Emit(OpCode.LoadConst, _compiler.AddConstant(!pattern.Rest.IsDiscard));
        Emit(OpCode.CallNative, new object[] { 3, "__rest_destructure" });

        int stagedLocal = _compiler.AllocateLocal("<temp_rest_destruct>");
        Emit(OpCode.StoreLocal, stagedLocal);

        for (int index = 0; index < pattern.Targets.Count; index++)
        {
            var target = pattern.Targets[index];
            if (target.IsDiscard) continue;

            Emit(OpCode.LoadLocal, stagedLocal);
            Emit(OpCode.LoadConst, _compiler.AddConstant(index));
            Emit(OpCode.GetIndex);
            EmitBindingWriteBack(target.Name);
        }

        if (!pattern.Rest.IsDiscard)
        {
            Emit(OpCode.LoadLocal, stagedLocal);
            Emit(OpCode.LoadConst, _compiler.AddConstant(pattern.Targets.Count));
            Emit(OpCode.GetIndex);
            EmitBindingWriteBack(pattern.Rest.Name);
        }

        _compiler.FreeLocal(stagedLocal);
    }

    /// <summary>
    /// 把栈顶值写回一个已绑定/待绑定的名字：先做与普通赋值一致的只读与注解守卫，
    /// 再按目标变量的实际存储位置发写回指令（局部槽 → 闭包捕获的共享单元 → 全局表 →
    /// 主函数顶层新全局 → 其余作用域新局部）。
    /// 栈约定：进入时栈顶是待写入值，退出时该值已被消费。
    /// </summary>
    /// <remarks>
    /// 解构（<c>[head, ..tail] &lt;- 来源</c>）与 select 接收分支（<c>case v from ch</c>）
    /// 都走这条统一路径。此前 select 只认局部槽，命中全局/捕获变量时会新开一个局部槽，
    /// 结果值留在函数里出不去。
    /// </remarks>
    private void EmitBindingWriteBack(string name)
    {
        if (_compiler.IsReadonlyName(name))
        {
            // 与普通赋值一致：先移除待写入值再抛结构化 TypeError，避免残留栈值。
            Emit(OpCode.Pop);
            var readonlyMsg = $"不能修改 const 变量 '{name}'（只读变量不可重新赋值）";
            Emit(OpCode.ThrowError, new object[] { "type", readonlyMsg });
            return;
        }

        // 已绑定变量沿用其声明注解：解构/接收写入与普通赋值一样受既有类型约束。
        EmitBindingTypeCheck(name);

        if (_compiler.IsLocalVariable(name))
        {
            Emit(OpCode.StoreLocal, _compiler.GetLocalIndex(name));
        }
        else if (_compiler.IsCapturedVariable(name))
        {
            Emit(OpCode.StoreGlobal, name);
        }
        else if (_compiler.IsGlobalVariable(name))
        {
            Emit(OpCode.StoreGlobal, name);
        }
        else if (_compiler.IsClassField(name))
        {
            // SetField 期望栈顶为 value、其下为对象
            EmitBareFieldStoreTarget(name);
        }
        else if (_compiler.IsInMainFunctionTopLevel())
        {
            _compiler.DeclareGlobalVariable(name);
            Emit(OpCode.StoreGlobal, name);
        }
        else
        {
            Emit(OpCode.StoreLocal, _compiler.DeclareLocalVariable(name));
        }
    }

    /// <summary>
    /// 裸名读取当前类（含父类链）的字段。
    /// </summary>
    /// <remarks>
    /// 实例字段走 <c>this.field</c>；静态字段走声明类的类级存储
    /// （<c>LoadGlobal 声明类</c> + <c>GetField</c>），不复制字段。
    /// 在实例方法体内若子类用同名声明的实例字段遮蔽父类静态字段，实例字段优先。
    /// 静态方法体没有 <c>this</c>，静态字段必须按类级路径访问。
    /// </remarks>
    private void EmitBareFieldLoad(string name)
    {
        var staticOwner = _compiler.GetStaticFieldOwner(name);
        var prefersInstanceField = _compiler.IsInstanceFieldInClassChain(name) &&
                                   _compiler.IsCompilingClassMethodBody;

        if (staticOwner is not null && !prefersInstanceField)
        {
            Emit(OpCode.LoadGlobal, staticOwner);
        }
        else
        {
            // 实例字段：加载 this（实例方法的第一个局部变量）
            Emit(OpCode.LoadLocal, 0);
        }

        Emit(OpCode.GetField, name);
    }

    /// <summary>
    /// 裸名写入当前类（含父类链）的字段；进入时栈顶是待写入值，退出时值已写入字段。
    /// </summary>
    private void EmitBareFieldStoreTarget(string name)
    {
        var staticOwner = _compiler.GetStaticFieldOwner(name);
        var prefersInstanceField = _compiler.IsInstanceFieldInClassChain(name) &&
                                   _compiler.IsCompilingClassMethodBody;

        if (staticOwner is not null && !prefersInstanceField)
        {
            Emit(OpCode.LoadGlobal, staticOwner);
        }
        else
        {
            Emit(OpCode.LoadLocal, 0);
        }

        // SetField 期望栈布局（从栈顶到栈底）：value, object
        Emit(OpCode.Swap);
        Emit(OpCode.SetField, name);
    }

    /// <summary>
    /// 写回目标若已带类型注解（局部/捕获/全局），在写回前做与普通赋值一致的检查；
    /// 注解可能已被运行期 del 清除，此时按无注解处理。
    /// 栈要求：进入时栈顶为待写入值，退出时该值仍在栈顶。
    /// </summary>
    private void EmitBindingTypeCheck(string name)
    {
        string? typeToCheck = null;
        if (_compiler.IsLocalVariable(name))
        {
            typeToCheck = _compiler.GetLocalType(name);
        }
        else if (_compiler.IsCapturedVariable(name))
        {
            typeToCheck = _compiler.GetCapturedVariableType(name);
        }
        else if (_compiler.IsGlobalVariable(name))
        {
            typeToCheck = _compiler.GetGlobalVariableType(name);
        }

        if (DeletionAnalysis.IsConstAnnotation(typeToCheck))
            typeToCheck = typeToCheck!["const".Length..].Trim();

        if (string.IsNullOrEmpty(typeToCheck)) return;

        var clearedOperand = _compiler.IsLocalVariable(name)
            ? (object)_compiler.GetLocalIndex(name)
            : name;
        Emit(OpCode.LoadAnnotationCleared, clearedOperand);
        int skipClearedJump = GetCurrentPosition();
        Emit(OpCode.JumpIfTrue, -1);

        // AssertType 不匹配时先弹出栈顶值再抛结构化 TypeError（同普通赋值守卫），
        // 匹配时原值留在栈上供后续 Store 消费。
        Emit(OpCode.AssertType, new object[] { typeToCheck, name });

        PatchJump(skipClearedJump, GetCurrentPosition());
    }


}
