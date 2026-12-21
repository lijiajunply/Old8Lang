using Old8Lang.AST.Expression;
using Old8Lang.Syntax;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 特殊语句
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitSelectStatement(SelectStatement node)
    {
        MarkPosition(node);
        // Select 语句（Channel 多路选择）
        // 实现轮询策略：
        // 1. 循环检查所有 case
        // 2. 如果任意 case 就绪，执行对应块并退出
        // 3. 如果有 default 且所有 case 未就绪，执行 default 并退出
        // 4. 否则短暂休眠后继续循环

        int loopStart = GetCurrentPosition();
        int loopEnd = -1; // 稍后修补
        int allCasesClosedVarIndex = _compiler.AllocateLocal("$select_all_closed_" + loopStart);

        // 遍历所有 case
        Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(true));
        Emit(OpCode.StoreLocal, allCasesClosedVarIndex);

        foreach (var selectCase in node.Cases)
        {
            if (selectCase.IsReceive)
            {
                // 接收 case: 尝试非阻塞接收
                // 栈布局: channelId, timeoutMs -> ChannelReceiveResult

                // 加载 channelId
                selectCase.ChannelExpression.Accept(this);

                // 加载超时时间 0（非阻塞）
                Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(0));

                // 调用 ChannelTryReceive
                Emit(OpCode.ChannelTryReceive);

                // 结果在栈顶，需要检查 Success 属性
                // 由于虚拟机不支持直接访问对象属性，我们需要使用 CallNative
                // 暂时使用简化方案：将 ChannelReceiveResult 存储到临时变量

                // 分配临时局部变量存储结果
                int resultVarIndex = _compiler.AllocateLocal("$temp_result_" + GetCurrentPosition());
                Emit(OpCode.StoreLocal, resultVarIndex);

                // 如果通道已关闭，跳过此 case，并保留 allCasesClosed 为 true。
                Emit(OpCode.LoadLocal, resultVarIndex);
                Emit(OpCode.GetField, "IsChannelClosed");
                int checkSuccessIndex = GetCurrentPosition();
                Emit(OpCode.JumpIfFalse, -1);

                int skipClosedCaseIndex = GetCurrentPosition();
                Emit(OpCode.Jump, -1);

                PatchJump(checkSuccessIndex, GetCurrentPosition());

                // 只要通道未关闭，就说明不是 “所有 case 都关闭”。
                Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(false));
                Emit(OpCode.StoreLocal, allCasesClosedVarIndex);

                // 加载结果并检查 Success（通过 GetField）
                Emit(OpCode.LoadLocal, resultVarIndex);
                Emit(OpCode.GetField, "Success");

                // 如果 Success == false，跳过此 case
                int skipCaseIndex = GetCurrentPosition();
                Emit(OpCode.JumpIfFalse, -1);

                // Success == true: 设置变量（如果有）并执行块；`_` 是弃元，不建立绑定
                if (selectCase.VariableName != null && selectCase.VariableName != "_")
                {
                    // 获取 Value 字段
                    Emit(OpCode.LoadLocal, resultVarIndex);
                    Emit(OpCode.GetField, "Value");

                    // 按目标变量的实际存储位置写回：局部槽、闭包捕获的共享单元、全局表。
                    // 只认局部槽会让函数体内的接收值留在新开的局部里，返回后外层/全局看不到。
                    EmitBindingWriteBack(selectCase.VariableName);
                }

                // 执行 case 块
                selectCase.BlockStatement.Accept(this);

                // 跳转到循环结束
                int jumpToEndIndex = GetCurrentPosition();
                Emit(OpCode.Jump, -1);
                if (loopEnd == -1)
                {
                    loopEnd = jumpToEndIndex;
                }

                // 修补跳过此 case 的跳转
                PatchJump(skipCaseIndex, GetCurrentPosition());
                PatchJump(skipClosedCaseIndex, GetCurrentPosition());
            }
            else
            {
                // 发送 case: 尝试非阻塞发送
                // 栈布局: channelId, value, timeoutMs -> bool

                // 已关闭的通道不参与发送，并保持 allCasesClosed 为 true。
                selectCase.ChannelExpression.Accept(this);
                Emit(OpCode.ChannelIsClosed);
                int checkSendCaseOpenIndex = GetCurrentPosition();
                Emit(OpCode.JumpIfFalse, -1);

                int skipClosedSendCaseIndex = GetCurrentPosition();
                Emit(OpCode.Jump, -1);

                PatchJump(checkSendCaseOpenIndex, GetCurrentPosition());

                Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(false));
                Emit(OpCode.StoreLocal, allCasesClosedVarIndex);

                // 加载 channelId
                selectCase.ChannelExpression.Accept(this);

                // 加载要发送的值
                selectCase.SendValueExpression!.Accept(this);

                // 加载超时时间 0（非阻塞）
                Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(0));

                // 调用 ChannelTrySend
                Emit(OpCode.ChannelTrySend);

                // 如果返回 false，跳过此 case
                int skipCaseIndex = GetCurrentPosition();
                Emit(OpCode.JumpIfFalse, -1);

                // 返回 true: 执行 case 块
                selectCase.BlockStatement.Accept(this);

                // 跳转到循环结束
                int jumpToEndIndex = GetCurrentPosition();
                Emit(OpCode.Jump, -1);
                if (loopEnd == -1)
                {
                    loopEnd = jumpToEndIndex;
                }

                // 修补跳过此 case 的跳转
                PatchJump(skipCaseIndex, GetCurrentPosition());
                PatchJump(skipClosedSendCaseIndex, GetCurrentPosition());
            }
        }

        // 所有 case 都未就绪
        if (node.DefaultCase != null)
        {
            // 有 default 分支：执行 default 并退出
            node.DefaultCase.Accept(this);

            // 跳转到循环结束
            int jumpToEndIndex = GetCurrentPosition();
            Emit(OpCode.Jump, -1);
            if (loopEnd == -1)
            {
                loopEnd = jumpToEndIndex;
            }
        }
        else
        {
            Emit(OpCode.LoadLocal, allCasesClosedVarIndex);
            int continuePollingIndex = GetCurrentPosition();
            Emit(OpCode.JumpIfFalse, -1);

            Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(
                "select 语句中所有 Channel 已关闭，无法进行任何操作"));
            Emit(OpCode.Throw);

            PatchJump(continuePollingIndex, GetCurrentPosition());

            // 无 default 分支：休眠 1ms 后继续轮询
            // Thread.Sleep(1)
            Emit(OpCode.LoadConst, _compiler.ConstantPool.AddConstant(1));

            // 调用原生函数 Sleep
            Emit(OpCode.CallNative, new object[] { 1, "Sleep" });

            // 继续循环
            Emit(OpCode.Jump, loopStart);
        }

        // 修补所有跳转到循环结束的指令
        int actualLoopEnd = GetCurrentPosition();
        if (loopEnd != -1)
        {
            // 遍历所有指令，修补跳转到 loopEnd 的指令
            for (int i = loopStart; i < actualLoopEnd; i++)
            {
                var instruction = _instructions[i];
                if (instruction is { OpCode: OpCode.Jump, Operand: -1 })
                {
                    PatchJump(i, actualLoopEnd);
                }
            }
        }

        return null;
    }


    public Instruction? VisitDeferStatement(DeferStatement node)
    {
        MarkPosition(node);
        // defer 体编译为零参数闭包，注册时压入帧内动作栈：
        // 循环内每次迭代都重新构造闭包（捕获当轮的变量单元），因此互不覆盖；
        // 函数出口由 ExecuteDefers 在独立调用帧中逐个执行，defer 体内出现
        // return/throw 也不会误触外层 using 的 finally。
        var deferName = _compiler.CurrentClassName is { } deferOwnerClass
            ? $"{deferOwnerClass}.<defer_{Guid.NewGuid():N}>"
            : $"<defer_{Guid.NewGuid():N}>";
        var body = node.Statement as BlockStatement ?? new BlockStatement([node.Statement]);
        var capturedVars = AnalyzeClosureCaptures(body, []);
        _compiler.CompileFunction(deferName, [], [], [], body, -1, capturedVars, "", null, node.Position);
        EmitClosureOrFunction(_compiler.GetFunctionIndex(deferName), capturedVars);
        Emit(OpCode.DeferClosure);
        return null;
    }


    public Instruction? VisitEnumInit(EnumInit node)
    {
        MarkPosition(node);
        // 计算枚举成员的实际值
        var enumValues = new Dictionary<string, int>();
        int currentValue = 0;

        foreach (var (memberName, memberValueExpr) in node.Members)
        {
            if (memberValueExpr is not null)
            {
                // 有显式赋值：与解释器一致，接受整数字面量与整型常量表达式（如 1 + 2）。
                if (Old8Lang.TypeSystem.EnumMemberValueEvaluator.TryEvaluate(memberValueExpr, out var intValue))
                {
                    currentValue = intValue;
                }
                else
                {
                    throw new SyntaxError(node.Position, $"枚举成员 '{memberName}' 的值必须是整数常量");
                }
            }

            // 检查成员名是否重复
            if (!enumValues.TryAdd(memberName, currentValue))
            {
                throw new DuplicateNameError(node, memberName, "枚举成员");
            }

            currentValue++; // 下一个未赋值的成员值自动递增
        }

        // 将枚举名称添加到常量池
        var enumNameIndex = _compiler.ConstantPool.AddConstant(node.EnumName);

        // 将成员信息添加到常量池（成员名和值的数组）
        var memberData = new object[enumValues.Count * 2];
        int index = 0;
        foreach (var kvp in enumValues)
        {
            memberData[index++] = kvp.Key; // 成员名
            memberData[index++] = kvp.Value; // 成员值
        }

        var memberDataIndex = _compiler.ConstantPool.AddConstant(memberData);

        // 发出 DefineEnum 指令
        Emit(OpCode.DefineEnum, new object[] { enumNameIndex, enumValues.Count, memberDataIndex });

        return null;
    }


    public Instruction? VisitExternStatement(ExternStatement node)
    {
        MarkPosition(node);
        // 使用反射获取 ExternStatement 的私有字段
        var nodeType = node.GetType();
        var bindingFlags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;

        var dllNameField = nodeType.GetField("_dllName", bindingFlags);
        var dllName = dllNameField?.GetValue(node) as string
                      ?? throw new InvalidOperationException("无法获取 DLL 名称");

        var functionsField = nodeType.GetField("_functions", bindingFlags);
        var functions = functionsField?.GetValue(node) as List<ExternFunctionDeclaration>
                        ?? throw new InvalidOperationException("无法获取函数列表");

        var externTypeField = nodeType.GetField("_externType", bindingFlags);
        var externType = externTypeField != null
            ? (ExternType)externTypeField.GetValue(node)!
            : ExternType.NativeDll;

        var defaultCallingConventionField = nodeType.GetField("_defaultCallingConvention", bindingFlags);
        var defaultCallingConvention = defaultCallingConventionField != null
            ? (CallingConventionType)defaultCallingConventionField.GetValue(node)!
            : CallingConventionType.Cdecl;

        // 为每个 extern 函数生成 LoadExtern 指令
        foreach (var funcDecl in functions)
        {
            var targetName = funcDecl.Alias ?? funcDecl.FunctionName;

            // 将 DLL 名称、函数名称和 extern 类型添加到常量池
            var dllNameIndex = _compiler.ConstantPool.AddConstant(dllName);
            var funcNameIndex = _compiler.ConstantPool.AddConstant(funcDecl.FunctionName);
            var externTypeIndex = _compiler.ConstantPool.AddConstant((int)externType);

            // 获取调用约定
            var callingConv = funcDecl.CallingConvention != CallingConventionType.Cdecl
                ? funcDecl.CallingConvention
                : defaultCallingConvention;
            var callingConvIndex = _compiler.ConstantPool.AddConstant((int)callingConv);

            // 将函数签名信息序列化为字符串（如果存在）
            string? signatureStr = null;
            if (funcDecl.FunctionSignature != null)
            {
                var sig = funcDecl.FunctionSignature.GetFuncValue();
                var paramTypes = sig.Ids?.Select(p => p.AssumptionType).ToList() ?? [];
                var returnType = sig.Id?.AssumptionType ?? "void";
                signatureStr = $"{string.Join(",", paramTypes)}:{returnType}";
            }

            var signatureIndex = signatureStr != null
                ? _compiler.ConstantPool.AddConstant(signatureStr)
                : _compiler.ConstantPool.AddConstant("");

            // 生成 LoadExtern 指令
            // 操作数格式: [dllNameIndex, funcNameIndex, externTypeIndex, callingConvIndex, signatureIndex]
            var operands = new[] { dllNameIndex, funcNameIndex, externTypeIndex, callingConvIndex, signatureIndex };
            Emit(OpCode.LoadExtern, operands);

            // 将加载的 extern 函数存储到全局变量
            // 注意: StoreGlobal 的操作数是字符串，不是索引
            Emit(OpCode.StoreGlobal, targetName);
        }

        return null;
    }


    public Instruction? VisitFileHeaderDirective(FileHeaderDirective node)
    {
        MarkPosition(node);
        // 文件头指令在字节码模式下不需要生成代码
        return null;
    }


    public Instruction? VisitUsingStatement(UsingStatement node)
    {
        MarkPosition(node);
        // Using 语句：自动资源管理
        // 实现策略：使用 try-finally 结构，在 finally 块中调用 DisposeResource

        // 1. 执行资源表达式，获取资源ID
        node.ResourceExpression.Accept(this);

        // 2. 将资源存储到局部变量（`_` 是弃元，改用不可见临时槽位，不建立可读绑定）
        var usingBindingName = node.VariableName == "_" ? null : node.VariableName;
        var resourceLocalIndex =
            _compiler.AllocateLocal(usingBindingName ?? "<using_resource>");

        // 存储资源到局部变量
        Emit(OpCode.StoreLocal, resourceLocalIndex);

        // 3. 记录 try 块的起始位置
        int tryStart = _instructions.Count;

        // 4. 执行 using 块
        node.BlockStatement.Accept(this);

        // 5. 记录 try 块的结束位置
        int tryEnd = _instructions.Count;

        // 6. 生成 finally 块
        int finallyStart = _instructions.Count;

        // 加载资源ID
        Emit(OpCode.LoadLocal, resourceLocalIndex);

        // 调用 DisposeResource 指令释放资源
        Emit(OpCode.DisposeResource);

        // 7. 记录 finally 块的结束位置
        int finallyEnd = _instructions.Count;

        // 8. 创建异常表条目
        var exceptionEntry = new ExceptionTableEntry
        {
            TryStart = tryStart,
            TryEnd = tryEnd,
            CatchStart = -1, // 没有 catch 块
            CatchEnd = -1,
            FinallyStart = finallyStart,
            FinallyEnd = finallyEnd,
            ExceptionType = null,
            ExceptionVariable = null,
            ExceptionVariableIndex = -1
        };

        // 9. 将异常表条目添加到当前函数的异常表
        _compiler.AddExceptionTableEntry(exceptionEntry);

        return null;
    }

    /// <summary>
    /// 编译接口定义
    /// </summary>
    /// <summary>
    /// 递归处理嵌套类
    /// </summary>
    private void ProcessNestedClasses(TypeTemplate typeTemplate)
    {
        // 处理实例成员中的嵌套类
        foreach (var (_, memberExpr) in typeTemplate.Variates)
        {
            if (memberExpr is TypeTemplate nestedTypeTemplate)
            {
                // 创建带有完整路径的嵌套类名称
                var fullNestedClassName = typeTemplate.ClassName + "." + nestedTypeTemplate.ClassName;

                // 创建新的 TypeTemplate，使用完整的类名
                var updatedNestedTemplate = new TypeTemplate(
                    fullNestedClassName,
                    nestedTypeTemplate.Variates,
                    nestedTypeTemplate.StaticVariates,
                    nestedTypeTemplate.ParentClassName,
                    nestedTypeTemplate.IsMixin,
                    nestedTypeTemplate.MixinNames,
                    nestedTypeTemplate.ImplementsNames,
                    nestedTypeTemplate.IsInterface,
                    nestedTypeTemplate.IsAbstract,
                    nestedTypeTemplate.GenericParameters,
                    nestedTypeTemplate.ParentGenericTypeParameters,
                    nestedTypeTemplate.Position
                );

                // 递归编译嵌套类
                var nestedClassInit = ClassInitRuntimeExtensions.CreateForTemplate(updatedNestedTemplate);
                nestedClassInit.Accept(this);
            }
        }

        // 处理静态成员中的嵌套类
        foreach (var (_, memberExpr) in typeTemplate.StaticVariates)
        {
            if (memberExpr is TypeTemplate nestedTypeTemplate)
            {
                // 创建带有完整路径的嵌套类名称
                var fullNestedClassName = typeTemplate.ClassName + "." + nestedTypeTemplate.ClassName;

                // 创建新的 TypeTemplate，使用完整的类名
                var updatedNestedTemplate = new TypeTemplate(
                    fullNestedClassName,
                    nestedTypeTemplate.Variates,
                    nestedTypeTemplate.StaticVariates,
                    nestedTypeTemplate.ParentClassName,
                    nestedTypeTemplate.IsMixin,
                    nestedTypeTemplate.MixinNames,
                    nestedTypeTemplate.ImplementsNames,
                    nestedTypeTemplate.IsInterface,
                    nestedTypeTemplate.IsAbstract,
                    nestedTypeTemplate.GenericParameters,
                    nestedTypeTemplate.ParentGenericTypeParameters,
                    nestedTypeTemplate.Position
                );

                // 递归编译嵌套类
                var nestedClassInit = ClassInitRuntimeExtensions.CreateForTemplate(updatedNestedTemplate);
                nestedClassInit.Accept(this);
            }
        }
    }

    /// <summary>
    /// 已编译接口的模板，按接口名缓存。
    /// </summary>
    /// <remarks>
    /// 字节码格式里的接口只登记名字与方法签名，运行期没有「回退查接口实现」的分派路径；
    /// 因此这里留着模板，在编译类时把接口默认方法（含父接口的）并进类的方法表，
    /// 与 IL 后端 MergeMixinMembers 的做法一致：类自身同名方法优先，先声明的接口优先。
    /// </remarks>
    private readonly Dictionary<string, TypeTemplate> _interfaceTemplates = new(StringComparer.Ordinal);

    private void CompileInterfaceDefinition(TypeTemplate typeTemplate)
    {
        var interfaceName = typeTemplate.ClassName;
        var methods = new List<string>();

        // 只登记方法签名：默认方法不写进接口元数据，避免改动字节码格式
        foreach (var (memberId, memberExpr) in typeTemplate.Variates)
        {
            if (memberExpr is FuncLangValue)
            {
                methods.Add(memberId.IdName);
            }
        }

        _interfaceTemplates[interfaceName] = typeTemplate;

        // 在编译器中注册接口定义
        _compiler.DeclareInterface(interfaceName, methods, typeTemplate.ImplementsNames);

        // 类可能写在接口之前（同一文件里接口声明在下方），
        // 这些类声明时还拿不到默认方法，这里按已知模板补合并一次。
        foreach (var classMetadata in _compiler.DeclaredClasses)
        {
            if (!classMetadata.InterfaceNames.Contains(interfaceName))
            {
                continue;
            }

            var allInterfaces = classMetadata.InterfaceNames
                .Concat(classMetadata.ImplementsInterfaces)
                .Distinct(StringComparer.Ordinal);
            _compiler.AppendInterfaceDefaultMethods(classMetadata.Name,
                FilterOutMixinMethods(classMetadata.Mixins,
                    CollectInterfaceDefaultMethods(allInterfaces)));
        }
    }

    /// <summary>
    /// 去掉已由 mixin 提供的方法名：mixin 成员优先于接口默认方法（与 IL 的合并顺序一致）。
    /// </summary>
    private List<(string methodName, FuncLangValue funcValue)> FilterOutMixinMethods(
        IEnumerable<string> mixinNames,
        List<(string methodName, FuncLangValue funcValue)> defaultMethods)
    {
        var mixinMethodNames = _compiler.CollectMixinMethodNames(mixinNames);
        if (mixinMethodNames.Count == 0)
        {
            return defaultMethods;
        }

        return defaultMethods.Where(d => !mixinMethodNames.Contains(d.methodName)).ToList();
    }

    /// <summary>
    /// 收集一组接口（含其父接口）中带方法体的方法，供并入实现类的类方法表。
    /// </summary>
    /// <remarks>
    /// 抽象声明（只有签名、没有方法体）在语法上同样是空块，无法与 `func f() {}` 区分，
    /// 因此只收集确实写了语句的方法：未实现该方法的类调用时仍按原有的「方法未找到」处理。
    /// 遍历顺序与 IL 的 MergeTemplate 一致（先父接口、后自身，同名先到者生效），
    /// 这样多接口同名默认方法的解析结果与 IL 模式相同。
    /// </remarks>
    private List<(string methodName, FuncLangValue funcValue)> CollectInterfaceDefaultMethods(
        IEnumerable<string> interfaceNames)
    {
        var defaults = new List<(string, FuncLangValue)>();
        var collectedNames = new HashSet<string>(StringComparer.Ordinal);
        var visitedInterfaces = new HashSet<string>(StringComparer.Ordinal);

        void Collect(TypeTemplate interfaceTemplate)
        {
            if (!visitedInterfaces.Add(interfaceTemplate.ClassName))
            {
                return;
            }

            var parentNames = new List<string>();
            if (!string.IsNullOrEmpty(interfaceTemplate.ParentClassName))
            {
                parentNames.Add(interfaceTemplate.ParentClassName);
            }

            parentNames.AddRange(interfaceTemplate.ImplementsNames);
            parentNames.AddRange(interfaceTemplate.MixinNames);

            foreach (var parentName in parentNames)
            {
                if (_interfaceTemplates.TryGetValue(parentName, out var parentTemplate))
                {
                    Collect(parentTemplate);
                }
            }

            foreach (var (memberId, memberExpr) in interfaceTemplate.Variates)
            {
                if (memberExpr is not FuncLangValue { BlockStatement: { Total: > 0 } } funcValue)
                {
                    continue;
                }

                if (collectedNames.Add(memberId.IdName))
                {
                    defaults.Add((memberId.IdName, funcValue));
                }
            }
        }

        foreach (var interfaceName in interfaceNames)
        {
            if (_interfaceTemplates.TryGetValue(interfaceName, out var interfaceTemplate))
            {
                Collect(interfaceTemplate);
            }
        }

        return defaults;
    }

    /// <summary>
    /// 编译 Mixin 定义
    /// </summary>
    private void CompileMixinDefinition(TypeTemplate typeTemplate)
    {
        string mixinName = typeTemplate.ClassName;
        var fields = new List<(string fieldName, string fieldType, LangExpression? initialValue, AccessModifier accessModifier)>();
        var methods = new List<(string methodName, FuncLangValue funcValue)>();
        var staticFields = new List<(string fieldName, string fieldType, LangExpression initialValue, AccessModifier accessModifier)>();
        var staticMethods = new List<(string methodName, FuncLangValue funcValue, AccessModifier accessModifier)>();

        // 提取 Mixin 字段和方法
        foreach (var (memberId, memberExpr) in typeTemplate.Variates)
        {
            if (memberExpr is FuncLangValue funcValue)
            {
                methods.Add((memberId.IdName, funcValue));
            }
            else if (memberExpr is not TypeTemplate)
            {
                var fieldType = memberId.AssumptionType ?? "";
                var accessModifier = GetAccessModifier(memberId.Modifiers);
                fields.Add((memberId.IdName, fieldType, memberExpr, accessModifier));
            }
        }

        // 静态成员不进入混入实例，但 `MixinName.member` 要能像类静态成员一样访问，
        // 因此单独登记为混入同名的「静态外壳」类（见 DeclareMixinStaticHolder）。
        foreach (var (memberId, memberExpr) in typeTemplate.StaticVariates)
        {
            if (memberExpr is FuncLangValue funcValue)
            {
                staticMethods.Add((memberId.IdName, funcValue, GetAccessModifier(memberId.Modifiers)));
            }
            else if (memberExpr is not TypeTemplate)
            {
                var fieldType = memberId.AssumptionType ?? "";
                staticFields.Add((memberId.IdName, fieldType, memberExpr, GetAccessModifier(memberId.Modifiers)));
            }
        }

        // `mixin B extends A` 的父 mixin 记在 ParentClassName 上（与类 extends 同一条语法），
        // 只读 MixinNames 会漏掉它，导致父 mixin 的字段与方法既不进实例也不参与分派。
        // 顺序：`with` 列表中靠后者优先，`extends` 父 mixin 优先级最低（与解释器一致）。
        var parentMixins = new List<string>();
        for (var i = typeTemplate.MixinNames.Count - 1; i >= 0; i--)
        {
            if (!parentMixins.Contains(typeTemplate.MixinNames[i]))
            {
                parentMixins.Add(typeTemplate.MixinNames[i]);
            }
        }

        if (!string.IsNullOrEmpty(typeTemplate.ParentClassName) &&
            !parentMixins.Contains(typeTemplate.ParentClassName))
        {
            parentMixins.Add(typeTemplate.ParentClassName);
        }

        // 静态成员挂在混入同名类型上，使 `MixinName.count` / `MixinName.method()` 与类静态访问一致。
        // 先登记外壳：mixin 方法体里的裸名静态字段要按外壳解析（DeclareMixin 会读取它）。
        _compiler.DeclareMixinStaticHolder(mixinName, staticFields, staticMethods);

        // 在编译器中注册 Mixin 定义（含字段与父 Mixin）
        _compiler.DeclareMixin(mixinName, methods, fields, parentMixins);
    }

    /// <summary>
    /// 应用装饰器到函数
    /// </summary>
    private void ApplyDecorators(string funcName, List<FunctionDecorator> decorators)
    {
        // 1. 加载原始函数
        int funcIndex = _compiler.GetFunctionIndex(funcName);
        Emit(OpCode.MakeFunction, funcIndex);

        // 2. 从下到上应用装饰器
        for (int i = decorators.Count - 1; i >= 0; i--)
        {
            var decorator = decorators[i];
            ApplySingleDecorator(decorator);
        }

        // 3. 存储最终函数
        Emit(OpCode.StoreGlobal, funcName);
    }

    /// <summary>
    /// 应用单个装饰器
    /// </summary>
    private void ApplySingleDecorator(FunctionDecorator decorator)
    {
        // 栈顶是目标函数

        if (decorator.Arguments is { Count: > 0 })
        {
            // 带参数的装饰器：decorator(args...)(targetFunc)

            // 1. 加载装饰器函数
            Emit(OpCode.LoadGlobal, decorator.Name);

            // 2. 计算装饰器参数
            foreach (var arg in decorator.Arguments)
            {
                arg.Accept(this);
            }

            // 3. 调用装饰器函数获取包装器
            Emit(OpCode.CallDynamic, decorator.Arguments.Count);

            // 4. 交换栈顶两个元素（包装器和目标函数）
            // 栈：[targetFunc, wrapper] -> [wrapper, targetFunc]
            Emit(OpCode.Swap);

            // 5. 调用包装器
            Emit(OpCode.CallDynamic, 1);
        }
        else
        {
            // 无参数的装饰器：decorator(targetFunc)

            // 1. 加载装饰器函数
            Emit(OpCode.LoadGlobal, decorator.Name);

            // 2. 交换栈顶两个元素
            // 栈：[targetFunc, decorator] -> [decorator, targetFunc]
            Emit(OpCode.Swap);

            // 3. 调用装饰器
            Emit(OpCode.CallDynamic, 1);
        }

        // 栈顶现在是装饰后的函数
    }

    /// <summary>
    /// 将 AccessModifierType 转换为 AccessModifier
    /// </summary>
    private AccessModifier GetAccessModifier(HashSet<AccessModifierType> modifiers)
    {
        if (modifiers.Contains(AccessModifierType.Private))
        {
            return AccessModifier.Private;
        }

        if (modifiers.Contains(AccessModifierType.Protected))
        {
            return AccessModifier.Protected;
        }

        return AccessModifier.Public;
    }
}
