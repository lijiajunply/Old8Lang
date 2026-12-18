using System.Diagnostics.CodeAnalysis;
using System.Reflection.Emit;
using Old8Lang.AsyncGeneration;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Execution;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// <see cref="FuncLangValue"/> 的 IL 后端辅助：lambda 方法体生成与闭包捕获槽位发射。
/// </summary>
/// <remarks>
/// 这些成员原先是 Runtime 中的 <c>FuncLangValue</c> partial；它们只被 IL 后端使用，
/// 因此改为 <c>Old8Lang.Compiler</c> 中的扩展方法，Runtime 不再包含 IL 发射代码。
/// </remarks>
internal static class FuncLangValueIlCompilerExtensions
{
    /// <summary>
    /// 解析函数或 lambda 形参的静态类型。
    /// 无显式类型注解且无默认值时不得通过 <see cref="TypeInferenceVisitor"/> 查询外层局部变量或顶层 <c>Globals</c>，
    /// 否则同名外层变量的类型会被误用到形参上。
    /// </summary>
    internal static Type ResolveParameterType(LangId parameter, LocalManager funcLocal, Type? expectedType = null)
    {
        if (!string.IsNullOrEmpty(parameter.AssumptionType) || parameter.DefaultValue is not null)
        {
            var resolved = parameter.Accept(new TypeInferenceVisitor(funcLocal));
            if (resolved is null)
            {
                return typeof(object);
            }

            // int? / bool? 等可空值类型没有 CLR 载体：统一用 object 承载 null 与已装箱的值，
            // 否则调用点传 null 会对值类型形参 unbox 崩溃。
            return IlReturnTypeHelper.ResolveStorage(resolved, parameter.AssumptionType);
        }

        return expectedType ?? typeof(object);
    }

    /// <summary>
    /// 为 lambda / 闭包函数体创建继承外层上下文的子 <see cref="LocalManager"/>。
    /// </summary>
    internal static LocalManager CreateChildLocalManager(LocalManager local, BlockStatement? ownBody)
    {
        var child = new LocalManager
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            Globals = local.Globals,
            InClassEnv = local.InClassEnv,
            BuildingClassMethods = local.BuildingClassMethods,
            IsInDynamicMethod = true,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule,
            GenericSpecializations = local.GenericSpecializations,
            GenericClassSpecializations = local.GenericClassSpecializations,
            GenericClassConstructors = local.GenericClassConstructors,
            GenericClassInitializers = local.GenericClassInitializers,
            OwnBody = ownBody
        };

        child.InheritLocalVarAnnotations(local);

        foreach (var (key, value) in local.GlobalStaticClasses)
            child.GlobalStaticClasses[key] = value;

        // 继承外层的函数委托表、形参与字段绑定，函数体内才能按名字调用外层函数或类成员。
        foreach (var (key, value) in local.DelegateVar)
            child.DelegateVar.TryAdd(key, value);

        foreach (var (key, value) in local.FuncParameters)
            child.FuncParameters.TryAdd(key, value);

        foreach (var (key, value) in local.FieldVar)
            child.FieldVar.TryAdd(key, value);

        // 闭包/匿名函数体里构造类或调用泛型函数时，需要看到外层已声明的类型与泛型绑定，
        // 否则会退回解释器桥接，得到与 IL 类实例不兼容的值。
        foreach (var (key, value) in local.ClassVar)
            child.ClassVar.TryAdd(key, value);

        foreach (var (key, value) in local.GenericFunctions)
            child.GenericFunctions.TryAdd(key, value);

        foreach (var (key, value) in local.GenericClasses)
            child.GenericClasses.TryAdd(key, value);

        return child;
    }

    /// <summary>
    /// 把调用点函数签名模式解析出的源类型写到 Lambda 形参注解/逻辑类型，
    /// 让 Lambda 体内的嵌套泛型调用能看到 list&lt;User&gt; 这类被 CLR 擦除的元素类型。
    /// </summary>
    internal static void ApplyLambdaParameterSourceTypes(
        FuncLangValue func,
        LocalManager funcLocal,
        IReadOnlyList<ITypeInfo?>? expectedTypeInfos)
    {
        if (func.Ids is null)
        {
            return;
        }

        for (var i = 0; i < func.Ids.Count; i++)
        {
            if (func.IsDiscardLambdaParameter(i))
            {
                continue;
            }

            var parameter = func.Ids[i];
            var sourceType = i < expectedTypeInfos?.Count ? expectedTypeInfos![i] : null;
            var annotation = !string.IsNullOrWhiteSpace(parameter.AssumptionType)
                ? parameter.AssumptionType.Trim()
                : sourceType?.Name;
            if (string.IsNullOrWhiteSpace(annotation))
            {
                continue;
            }

            funcLocal.LocalVarAnnotations[parameter.IdName] = annotation;
            if (sourceType is not null &&
                string.Equals(sourceType.Name, annotation, StringComparison.Ordinal))
            {
                funcLocal.LogicalVarTypes[parameter.IdName] = sourceType;
            }
            else
            {
                funcLocal.LogicalVarTypes[parameter.IdName] = new PrimitiveTypeInfo(annotation);
            }
        }
    }

    /// <summary>
    /// 把 anonymous 函数 / lambda 编译成 <see cref="DynamicMethod"/>（不注册到 DelegateVar）。
    /// </summary>
    internal static DynamicMethod BuildLambdaDynamicMethod(
        this FuncLangValue func,
        LocalManager local,
        string methodName,
        IReadOnlyList<CapturedLocalValue> capturedValues)
    {
        var funcLocal = CreateChildLocalManager(local, func.BlockStatement);

        var paramNameSet = new HashSet<string>(func.Ids!.Select(id => id.IdName), StringComparer.Ordinal);
        for (var i = 0; i < capturedValues.Count; i++)
        {
            var captured = capturedValues[i];
            if (paramNameSet.Contains(captured.Name))
            {
                continue;
            }

            funcLocal.CapturedLocals[captured.Name] = new CapturedLocal(i, captured.Type, IsCell: captured.IsCell);
            funcLocal.LocalVarTypes[captured.Name] = captured.Type;
        }

        CopyCapturedDelegateSignatures(local, funcLocal, capturedValues, paramNameSet);

        // 使用参数的类型注解来确定参数类型；无注解且无默认值时支持从外层期望委托签名反向推断，
        // 避免无注解形参被同名外层/顶层全局变量（Globals）误推断出错误类型。
        var expectedParamTypes = local.ExpectedLambdaParamTypes.Count > 0
            ? local.ExpectedLambdaParamTypes.Peek()
            : null;
        var parameterTypes = new Type?[func.Ids!.Count];
        for (var i = 0; i < func.Ids.Count; i++)
        {
            var expectedType = expectedParamTypes is not null && i < expectedParamTypes.Length
                ? expectedParamTypes[i]
                : null;
            parameterTypes[i] = ResolveParameterType(func.Ids[i], funcLocal, expectedType);
        }

        // 先处理参数，将它们添加到 funcLocal 中，这样 GetItemType 才能正确推断返回类型
        for (var i = 0; i < func.Ids!.Count; i++)
        {
            // lambda 的弃元形参不建立绑定，也不参与类型推断。
            if (!func.IsDiscardLambdaParameter(i))
            {
                funcLocal.LocalVarTypes[func.Ids[i].IdName] = parameterTypes[i]!;
            }
        }

        ApplyLambdaParameterSourceTypes(func, funcLocal,
            local.ExpectedLambdaParamTypeInfos.Count > 0 ? local.ExpectedLambdaParamTypeInfos.Peek() : null);

        // 获取返回类型
        var returnType = FuncLangValue.GetItemType(func.BlockStatement, funcLocal);

        // 定义新的方法
        var dynamicMethod = new DynamicMethod(
            methodName,
            returnType,
            [typeof(object[]), .. parameterTypes!],
            true);
        var methodIl = dynamicMethod.GetILGenerator();
        funcLocal.ReturnValueLocal = returnType == typeof(void) ? null : methodIl.DeclareLocal(returnType);

        // 处理参数
        for (var i = 0; i < func.Ids!.Count; i++)
        {
            if (func.IsDiscardLambdaParameter(i))
            {
                continue;
            }

            var paramType = parameterTypes[i];
            var localVar = methodIl.DeclareLocal(paramType!);
            funcLocal.AddLocalVar(func.Ids[i].IdName, localVar);
            methodIl.Emit(OpCodes.Ldarg, i + 1);
            methodIl.Emit(OpCodes.Stloc, localVar);
            funcLocal.EmitMarkDeletionFlagValid(methodIl, func.Ids[i].IdName);
        }

        // 生成方法体的 IL 代码。所有返回都经 ReturnLabel 汇合，
        // 这样 try/catch/finally 保护区域内的 return 会发射 leave 而不是非法的 ret。
        var hasDefer = DeferStatementScanner.ContainsDefer(func.BlockStatement);
        funcLocal.ReturnLabel = methodIl.DefineLabel();
        methodIl.BeginExceptionBlock();
        // 纯计算函数（无 try/throw）保持无分配入口：不登记调用帧，避免每次调用分配。
        var functionScopeLocal = ErrorSyntaxScanner.ContainsTryOrThrow(func.BlockStatement)
            ? Old8Lang.Error.Enhanced.LangErrorBridge.EmitBeginFunctionScope(methodIl,
                func.Id?.IdName ?? "anonymous", func.Position)
            : Old8Lang.Error.Enhanced.LangErrorBridge.EmitBeginFunctionScope(methodIl);

        func.BlockStatement.Accept(RuntimeVisitors.CreateCompiler(methodIl, funcLocal));

        // 检查函数体的最后一个语句是否是 ReturnStatement
        var lastStatement = func.BlockStatement.Count > 0 ? func.BlockStatement[^1] : null;
        if (lastStatement is not ReturnStatement)
        {
            if (funcLocal.ReturnValueLocal is not null)
            {
                EmitDefaultReturnValue(methodIl, funcLocal.ReturnValueLocal.LocalType);
                methodIl.Emit(OpCodes.Stloc, funcLocal.ReturnValueLocal);
            }

            methodIl.Emit(OpCodes.Leave, funcLocal.ReturnLabel.Value);
        }

        methodIl.BeginFinallyBlock();
        if (hasDefer)
        {
            funcLocal.IsInFinallyBlock = true;
            funcLocal.GenerateDeferIL(methodIl);
            funcLocal.IsInFinallyBlock = false;
        }
        Old8Lang.Error.Enhanced.LangErrorBridge.EmitDisposeFunctionScope(methodIl, functionScopeLocal);

        methodIl.EndExceptionBlock();

        methodIl.MarkLabel(funcLocal.ReturnLabel!.Value);
        if (funcLocal.ReturnValueLocal is not null)
        {
            methodIl.Emit(OpCodes.Ldloc, funcLocal.ReturnValueLocal);
        }

        methodIl.Emit(OpCodes.Ret);

        return dynamicMethod;
    }

    /// <summary>压入一个返回类型的默认值（不发射 <c>ret</c>）。</summary>
    internal static void EmitDefaultReturnValue(ILGenerator methodIl, Type returnType)
    {
        if (returnType.IsValueType)
        {
            if (returnType == typeof(int) || returnType == typeof(bool) || returnType == typeof(char))
            {
                methodIl.Emit(OpCodes.Ldc_I4_0);
            }
            else if (returnType == typeof(double))
            {
                methodIl.Emit(OpCodes.Ldc_R8, 0.0);
            }
            else
            {
                var defaultValueLocal = methodIl.DeclareLocal(returnType);
                methodIl.Emit(OpCodes.Ldloca, defaultValueLocal);
                methodIl.Emit(OpCodes.Initobj, returnType);
                methodIl.Emit(OpCodes.Ldloc, defaultValueLocal);
            }
        }
        else
        {
            methodIl.Emit(OpCodes.Ldnull);
        }
    }

    /// <summary>
    /// 仅传播实际捕获且未被形参遮蔽的委托签名；调用点仍检查运行期委托类型。
    /// </summary>
    internal static void CopyCapturedDelegateSignatures(
        LocalManager parent,
        LocalManager child,
        IReadOnlyList<CapturedLocalValue> capturedValues,
        HashSet<string> parameterNames)
    {
        foreach (var captured in capturedValues)
        {
            if (parameterNames.Contains(captured.Name) ||
                !typeof(Delegate).IsAssignableFrom(captured.Type) ||
                !parent.LocalDelegateTypes.TryGetValue(captured.Name, out var delegateType) ||
                !parent.LocalDelegateReturnTypes.TryGetValue(captured.Name, out var returnType))
            {
                continue;
            }

            child.LocalDelegateTypes[captured.Name] = delegateType;
            child.LocalDelegateReturnTypes[captured.Name] = returnType;
        }
    }

    /// <summary>
    /// 发射创建 lambda 闭包的 IL，并把捕获槽位打包成 object[]。
    /// </summary>
    internal static System.Reflection.MethodInfo EmitLambdaClosure(
        this FuncLangValue func,
        ILGenerator ilGenerator,
        LocalManager local,
        string methodName)
    {
        // 匿名 lambda 的 CLR 方法名加唯一后缀：反射表以「方法名+形参类型」为键，
        // 同签名的多个 lambda 都叫 lambda 时会互相覆盖（对外的描述名仍是 <lambda>）。
        var effectiveMethodName = func.Id?.IdName is { Length: > 0 } idName
            ? idName
            : $"{methodName}${Interlocked.Increment(ref AnonymousLambdaCounter)}";

        var capturedValues = PrepareSharedCaptureCells(ilGenerator, local, GetCapturedLocalValues(local));
        if (local.IsPersistedAssemblyMode && local.PersistedTypeBuilder is not null)
        {
            var persistedMethod = Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitPersistedLambdaClosure(
                func, ilGenerator, local, effectiveMethodName, capturedValues);
            RegisterFunctionReflection(func, persistedMethod);
            return persistedMethod;
        }

        var displayTemplate = ClosureDisplayClassFactory.TryBuild(func, local, effectiveMethodName, capturedValues);
        if (displayTemplate is not null)
        {
            EmitDisplayClosureCreation(ilGenerator, local, displayTemplate, capturedValues);
            RegisterFunctionReflection(func, displayTemplate.InvokeMethod);
            return displayTemplate.InvokeMethod;
        }

        var dynamicMethod = func.BuildLambdaDynamicMethod(local, effectiveMethodName, capturedValues);
        var template = local.CompilationSession is CompilationSession session
            ? session.RegisterClosureTemplate(dynamicMethod)
            : CompiledDelegateRegistry.RegisterClosureTemplate(dynamicMethod);
        EmitClosureCreation(ilGenerator, local, template, capturedValues);
        RegisterFunctionReflection(func, dynamicMethod);
        return dynamicMethod;
    }

    private static int AnonymousLambdaCounter;

    /// <summary>
    /// 把 lambda/嵌套函数的形参元数据登记到运行期反射表，供 <c>GetFunctionInfo</c> 还原。
    /// 匿名函数在三种模式统一报告为 <c>&lt;lambda&gt;</c>。
    /// </summary>
    private static void RegisterFunctionReflection(FuncLangValue func, System.Reflection.MethodInfo method)
    {
        var parameters = func.Ids?.Select(id => id.IdName).ToList() ?? [];
        FunctionReflectionRegistry.Register(
            method,
            func.Id?.IdName ?? "<lambda>",
            parameters,
            func.Ids?.Any(id => id.DefaultValue != null) ?? false,
            func.IsGeneric);
    }

    private static void EmitDisplayClosureCreation(
        ILGenerator ilGenerator,
        LocalManager local,
        DisplayClosureTemplate template,
        IReadOnlyList<CapturedLocalValue> capturedValues)
    {
        var delegateCtor = template.DelegateType.GetConstructor([typeof(object), typeof(IntPtr)])
                           ?? throw new InvalidOperationException(
                               $"委托类型 '{template.DelegateType}' 缺少 (object, IntPtr) 构造函数");

        if (template.Constructor is not null && template.DirectFields is { Length: > 0 } directFields)
        {
            ilGenerator.Emit(OpCodes.Newobj, template.Constructor);
            for (var i = 0; i < capturedValues.Count; i++)
            {
                ilGenerator.Emit(OpCodes.Dup);
                EmitLoadCapturedSourceValue(ilGenerator, local, capturedValues[i]);
                ilGenerator.Emit(OpCodes.Stfld, directFields[i]);
            }
            ilGenerator.Emit(OpCodes.Ldftn, template.InvokeMethod);
            ilGenerator.Emit(OpCodes.Newobj, delegateCtor);
            return;
        }

        if (template.Constructor is not null && template.EnvironmentField is not null)
        {
            ilGenerator.Emit(OpCodes.Newobj, template.Constructor);
            ilGenerator.Emit(OpCodes.Dup);
            EmitCaptureArray(ilGenerator, local, capturedValues);
            ilGenerator.Emit(OpCodes.Stfld, template.EnvironmentField);
            ilGenerator.Emit(OpCodes.Ldftn, template.InvokeMethod);
            ilGenerator.Emit(OpCodes.Newobj, delegateCtor);
            return;
        }

        ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Ldftn, template.InvokeMethod);
        ilGenerator.Emit(OpCodes.Newobj, delegateCtor);
    }

    /// <summary>
    /// 发射创建 lambda 闭包的 IL，并把捕获槽位打包成 object[]。
    /// 模板支持开放委托时，运行期只分配转发器和强类型委托，避免逐次反射绑定。
    /// </summary>
    internal static void EmitClosureCreation(
        ILGenerator ilGenerator,
        LocalManager local,
        CompiledDelegateRegistry.ClosureTemplate template,
        IReadOnlyList<CapturedLocalValue> capturedValues)
    {
        if (template.OpenBody is not null &&
            template.BodyDelegateType is not null &&
            template.InvokerType is not null &&
            template.InvokerType.GetConstructor([template.BodyDelegateType, typeof(object[])]) is { } invokerCtor &&
            template.InvokerType.GetMethod("Invoke") is { } invokerMethod &&
            template.DelegateType.GetConstructor([typeof(object), typeof(IntPtr)]) is { } delegateCtor)
        {
            if (local.CompilationSession is CompilationSession openSession)
            {
                openSession.EmitLoadOpenBody(ilGenerator, template.Id);
            }
            else
            {
                ilGenerator.Emit(OpCodes.Ldc_I4, template.Id);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(CompiledDelegateRegistry).GetMethod(nameof(CompiledDelegateRegistry.GetOpenBody))!);
            }

            ilGenerator.Emit(OpCodes.Castclass, template.BodyDelegateType);
            EmitCaptureArray(ilGenerator, local, capturedValues);
            ilGenerator.Emit(OpCodes.Newobj, invokerCtor);
            // 对泛型实例 dup 后再 ldftn 会被 CLR 验证器拒绝，改用强类型局部变量中转。
            var invokerLocal = ilGenerator.DeclareLocal(template.InvokerType);
            ilGenerator.Emit(OpCodes.Stloc, invokerLocal);
            ilGenerator.Emit(OpCodes.Ldloc, invokerLocal);
            ilGenerator.Emit(OpCodes.Ldftn, invokerMethod);
            ilGenerator.Emit(OpCodes.Newobj, delegateCtor);
            return;
        }

        if (local.CompilationSession is CompilationSession fallbackSession)
        {
            fallbackSession.EmitCreateClosurePrefix(ilGenerator, template.Id);
            EmitCaptureArray(ilGenerator, local, capturedValues);
            fallbackSession.EmitCreateClosureInvoke(ilGenerator);
            return;
        }

        ilGenerator.Emit(OpCodes.Ldc_I4, template.Id);
        EmitCaptureArray(ilGenerator, local, capturedValues);
        ilGenerator.Emit(OpCodes.Call,
            typeof(CompiledDelegateRegistry).GetMethod(nameof(CompiledDelegateRegistry.CreateClosure))!);
    }

    /// <summary>
    /// 在创建闭包前为可共享的外层局部变量/形参准备 <c>object[1]</c> 共享捕获单元（Cell）。
    /// - 已升级的变量直接复用同一 Cell（即使当前闭包位于控制流或 return 内）；
    /// - 来自外层闭包的 Cell 变量直接透传同一 Cell 引用，支持多层嵌套闭包共享写回；
    /// - 仅在函数顶层直线代码（<c>BlockDepth &lt;= 1</c> 且非直接 <c>return</c> 表达式、非异步状态机）
    ///   为尚未共享的新局部变量/形参创建新 Cell，从而同时支持同函数内多个闭包的增量共享，
    ///   并保留无共享场景下的直存显示类优化。
    /// </summary>
    internal static List<CapturedLocalValue> PrepareSharedCaptureCells(
        ILGenerator ilGenerator,
        LocalManager local,
        List<CapturedLocalValue> capturedValues)
    {
        if (capturedValues.Count == 0)
        {
            return capturedValues;
        }

        var canPromoteNewCells =
            local.BlockDepth <= 1 &&
            !local.IsCompilingReturnExpression &&
            local.AsyncStateMachineGenerator is null;

        var resolved = new List<CapturedLocalValue>(capturedValues.Count);
        foreach (var captured in capturedValues)
        {
            if (local.TryGetSharedCapturedLocal(captured.Name, out var existingShared))
            {
                resolved.Add(captured with { Type = existingShared.Type, IsCell = true });
                continue;
            }

            if (local.TryGetCapturedLocal(captured.Name, out var outerCaptured) && outerCaptured.IsCell)
            {
                resolved.Add(captured with { Type = outerCaptured.Type, IsCell = true });
                continue;
            }

            // 异步状态机：被闭包捕获的已提升变量改用状态机字段里的 object[1] 单元，
            // MoveNext 与闭包读写同一份存储，闭包写回才能跨 await 可见。
            if (local.AsyncStateMachineGenerator is AsyncStateMachineGenerator asyncState &&
                asyncState.IsCaptureCellVariable(captured.Name))
            {
                // 形参等尚未经过赋值语句的变量：单元可能还是 null，捕获前先按当前值分配。
                asyncState.EmitEnsureCaptureCellInitialized(ilGenerator, captured.Name);
                local.SharedCapturedLocals[captured.Name] = new SharedCapturedLocal(
                    null, captured.Type, asyncState.GetOrCreateCaptureCellField(captured.Name));
                resolved.Add(captured with { IsCell = true });
                continue;
            }

            if (canPromoteNewCells &&
                captured.Name != "this" &&
                !local.CapturedLocals.ContainsKey(captured.Name) &&
                (local.LocalVar.ContainsKey(captured.Name) || local.ArgumentIndices.ContainsKey(captured.Name)))
            {
                var cellLocal = ilGenerator.DeclareLocal(typeof(object[]));
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
                ilGenerator.Emit(OpCodes.Newarr, typeof(object));
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
                EmitLoadCapturedSourceValueAsObject(ilGenerator, local, captured);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
                ilGenerator.Emit(OpCodes.Stloc, cellLocal);

                local.SharedCapturedLocals[captured.Name] = new SharedCapturedLocal(cellLocal, captured.Type);
                resolved.Add(captured with { IsCell = true });
                continue;
            }

            resolved.Add(captured);
        }

        return resolved;
    }

    internal static void EmitCaptureArray(
        ILGenerator ilGenerator,
        LocalManager local,
        IReadOnlyList<CapturedLocalValue> capturedValues)
    {
        ilGenerator.Emit(OpCodes.Ldc_I4, capturedValues.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var i = 0; i < capturedValues.Count; i++)
        {
            var captured = capturedValues[i];
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);

            if (captured.IsCell)
            {
                if (local.TryGetSharedCapturedLocal(captured.Name, out var shared))
                {
                    local.EmitLoadSharedCaptureCell(ilGenerator, shared);
                }
                else if (local.TryGetCapturedLocal(captured.Name, out var outerCaptured) && outerCaptured.IsCell)
                {
                    local.EmitLoadCapturedCellRef(ilGenerator, outerCaptured);
                }
                else
                {
                    throw new InvalidOperationException($"共享捕获单元 '{captured.Name}' 尚未初始化");
                }
            }
            else
            {
                EmitLoadCapturedSourceValueAsObject(ilGenerator, local, captured);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }
    }

    private static void EmitLoadCapturedSourceValue(
        ILGenerator ilGenerator,
        LocalManager local,
        CapturedLocalValue captured)
    {
        if (captured.Name == "this" && captured.Local is null)
        {
            // 当前类实例方法的 this 位于参数 0；若由嵌套 lambda 创建，
            // 则先从外层闭包槽位取得已捕获的 this。
            if (local.TryGetCapturedLocal("this", out var outerThis))
            {
                local.EmitLoadCapturedLocal(ilGenerator, outerThis);
            }
            else
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
            }
        }
        else if (local.AsyncStateMachineGenerator is { } asyncState &&
                 asyncState.TryLoadVariable(ilGenerator, captured.Name))
        {
            // 当前位于异步状态机 MoveNext 内，变量已提升为状态机字段并由 TryLoadVariable 压栈。
            // 可能被 `del` 时先检查有效性字段，避免把已删除的绑定捕获进闭包。
            asyncState.EmitCheckDeletionValid(ilGenerator, captured.Name);
        }
        else if (local.TryGetSharedCapturedLocal(captured.Name, out var sharedCaptured))
        {
            // 已经升级为共享捕获单元：读取当前值，而不是创建闭包前快照下来的旧局部槽位。
            local.EmitLoadSharedCapturedLocalGuarded(ilGenerator, captured.Name, sharedCaptured);
        }
        else if (captured.Local is not null)
        {
            local.EmitCheckDeletionFlag(ilGenerator, captured.Name);
            ilGenerator.Emit(OpCodes.Ldloc, captured.Local);
        }
        else if (local.ArgumentIndices.TryGetValue(captured.Name, out var capturedArgIndex))
        {
            // 形参没有 LocalBuilder，直接从参数槽位取值做成闭包快照
            local.EmitCheckDeletionFlag(ilGenerator, captured.Name);
            ilGenerator.Emit(OpCodes.Ldarg, capturedArgIndex);
        }
        else if (local.TryGetCapturedLocal(captured.Name, out var outerCaptured))
        {
            // 外层闭包已经捕获过：从外层闭包槽位（直存字段或环境数组）取出，再打包进新闭包。
            local.EmitLoadCapturedLocalGuarded(ilGenerator, captured.Name, outerCaptured);
        }
        else
        {
            throw new InvalidOperationException($"无法捕获变量 '{captured.Name}'");
        }
    }

    /// <summary>
    /// 闭包创建时读取捕获源值并统一装箱为 <see cref="object"/>。
    /// 已删除的绑定以删除标记占位而不是在此抛出：捕获列表覆盖整个词法作用域，
    /// 若在删除后创建「不引用该绑定」的闭包也抛错，删除语义会波及其它闭包。
    /// 闭包体内真正读取该名称时仍由读取守卫抛错。
    /// </summary>
    private static void EmitLoadCapturedSourceValueAsObject(
        ILGenerator ilGenerator,
        LocalManager local,
        CapturedLocalValue captured)
    {
        if (captured.Name == "this" && captured.Local is null)
        {
            EmitLoadCapturedSourceValue(ilGenerator, local, captured);
            EmitBoxOrCastObject(ilGenerator, captured.Type);
            return;
        }

        if (local.AsyncStateMachineGenerator is AsyncStateMachineGenerator asyncState &&
            asyncState.TryLoadVariableSnapshotObject(ilGenerator, captured.Name))
        {
            return;
        }

        if (local.TryGetSharedCapturedLocal(captured.Name, out var sharedCaptured))
        {
            // 共享单元里已删除时为删除标记，直接透传该值。
            local.EmitLoadSharedCaptureCell(ilGenerator, sharedCaptured);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            ilGenerator.Emit(OpCodes.Ldelem_Ref);
            return;
        }

        if (captured.Local is not null)
        {
            if (EmitsDeletedSnapshotBranch(local, captured.Name, out var flag))
            {
                EmitDeletedSnapshotBranch(ilGenerator, flag,
                    () => ilGenerator.Emit(OpCodes.Ldloc, captured.Local), captured.Type);
                return;
            }

            ilGenerator.Emit(OpCodes.Ldloc, captured.Local);
            EmitBoxOrCastObject(ilGenerator, captured.Type);
            return;
        }

        if (local.ArgumentIndices.TryGetValue(captured.Name, out var capturedArgIndex))
        {
            if (EmitsDeletedSnapshotBranch(local, captured.Name, out var argFlag))
            {
                EmitDeletedSnapshotBranch(ilGenerator, argFlag,
                    () => ilGenerator.Emit(OpCodes.Ldarg, capturedArgIndex), captured.Type);
                return;
            }

            ilGenerator.Emit(OpCodes.Ldarg, capturedArgIndex);
            EmitBoxOrCastObject(ilGenerator, captured.Type);
            return;
        }

        if (local.TryGetCapturedLocal(captured.Name, out var outerCaptured))
        {
            // 快照不做删除检查：外层槽位里的删除标记原样带入新闭包。
            local.EmitLoadCapturedLocal(ilGenerator, outerCaptured);
            EmitBoxOrCastObject(ilGenerator, captured.Type);
            return;
        }

        throw new InvalidOperationException($"无法捕获变量 '{captured.Name}'");
    }

    private static bool EmitsDeletedSnapshotBranch(
        LocalManager local,
        string name,
        [NotNullWhen(true)] out LocalBuilder? flag)
    {
        flag = null;
        return local.MayBeDeleted(name) &&
               local.TryGetDeletionValidityFlag(name, out flag);
    }

    private static void EmitDeletedSnapshotBranch(
        ILGenerator ilGenerator,
        LocalBuilder flag,
        Action emitLoadValue,
        Type valueType)
    {
        var loadValue = ilGenerator.DefineLabel();
        var done = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Ldloc, flag);
        ilGenerator.Emit(OpCodes.Brtrue, loadValue);
        DeletedBindingRuntime.EmitLoadSentinel(ilGenerator);
        ilGenerator.Emit(OpCodes.Castclass, typeof(object));
        ilGenerator.Emit(OpCodes.Br, done);
        ilGenerator.MarkLabel(loadValue);
        emitLoadValue();
        EmitBoxOrCastObject(ilGenerator, valueType);
        ilGenerator.MarkLabel(done);
    }

    private static void EmitBoxOrCastObject(ILGenerator ilGenerator, Type type)
    {
        if (type.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, type);
        }
        else if (type != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Castclass, typeof(object));
        }
    }

    /// <summary>
    /// 收集当前 IL 作用域需要打包进闭包的局部变量。
    /// </summary>
    internal static List<CapturedLocalValue> GetCapturedLocalValues(LocalManager local)
    {
        var captured = local.LocalVar
            .Select(pair => new CapturedLocalValue(pair.Key, pair.Value, pair.Value.LocalType))
            .ToList();

        // 形参不在 LocalVar 里（走 ArgumentIndices），但闭包同样要能读取它们：
        // 例如 `func makeAdder(n:int) -> function { return (x:int) -> x + n }`。
        // 这里登记成「无 LocalBuilder 的捕获槽位」，由 EmitLambdaClosure 用 ldarg 取值。
        foreach (var (argumentName, _) in local.ArgumentIndices)
        {
            if (captured.Any(value => value.Name == argumentName))
            {
                continue;
            }

            var argumentType = local.LocalVarTypes.TryGetValue(argumentName, out var registered)
                ? registered
                : typeof(object);
            captured.Add(new CapturedLocalValue(argumentName, null, argumentType ?? typeof(object)));
        }

        // 外层闭包已经捕获的变量，嵌套 lambda 也要能继续引用（再打包进新闭包）
        foreach (var (capturedName, capturedLocal) in local.CapturedLocals)
        {
            if (capturedName == "this" || captured.Any(value => value.Name == capturedName))
            {
                continue;
            }

            captured.Add(new CapturedLocalValue(capturedName, null, capturedLocal.Type));
        }

        // 已升级/预建的共享捕获单元即使还没有对应 LocalBuilder（声明提升阶段先于赋值语句），
        // 也必须进入捕获列表，否则闭包体解析不到该名字（R10）。
        foreach (var (sharedName, sharedLocal) in local.SharedCapturedLocals)
        {
            if (sharedName == "this" || captured.Any(value => value.Name == sharedName))
            {
                continue;
            }

            captured.Add(new CapturedLocalValue(sharedName, sharedLocal.CellLocal, sharedLocal.Type));
        }

        // 异步状态机中没有 LocalBuilder 局部变量：已提升的变量也必须进入捕获列表，
        // 否则闭包体解析不到该名称（只读引用直接报「变量未声明」）。
        if (local.AsyncStateMachineGenerator is AsyncStateMachineGenerator asyncHoisted)
        {
            foreach (var (hoistedName, hoistedType) in asyncHoisted.GetHoistedVariables())
            {
                if (hoistedName == "this" || captured.Any(value => value.Name == hoistedName))
                {
                    continue;
                }

                captured.Add(new CapturedLocalValue(hoistedName, null, hoistedType));
            }
        }

        if (local.InClassEnv is not null && captured.All(value => value.Name != "this"))
        {
            // DynamicMethod 不能将尚未完成的 TypeBuilder 用作 castclass 目标；
            // 字段解析仍由 InClassEnv / FieldVar 保留，捕获槽位只需保存 object。
            var thisType = local.InClassEnv is TypeBuilder ? typeof(object) : local.InClassEnv;
            captured.Add(new CapturedLocalValue("this", null, thisType));
        }

        return captured;
    }

    /// <summary>
    /// 一个捕获槽位：局部变量名、对应的 <see cref="LocalBuilder"/>、静态类型及是否经由共享 Cell 引用传递。
    /// </summary>
    internal sealed record CapturedLocalValue(string Name, LocalBuilder? Local, Type Type, bool IsCell = false);

    /// <summary>
    /// 为没有显式 return 的函数体补一段默认返回。
    /// </summary>
    internal static void EmitDefaultReturn(ILGenerator methodIl, Type returnType)
    {
        if (returnType == typeof(void))
        {
            methodIl.Emit(OpCodes.Ret);
            return;
        }

        if (returnType.IsValueType)
        {
            // 根据返回类型生成不同的默认值
            if (returnType == typeof(int))
            {
                methodIl.Emit(OpCodes.Ldc_I4_0);
            }
            else if (returnType == typeof(double))
            {
                methodIl.Emit(OpCodes.Ldc_R8, 0.0);
            }
            else if (returnType == typeof(bool))
            {
                methodIl.Emit(OpCodes.Ldc_I4_0);
            }
            else
            {
                // 对于其他值类型，初始化并加载默认值
                var defaultValueLocal = methodIl.DeclareLocal(returnType);
                methodIl.Emit(OpCodes.Ldloca, defaultValueLocal);
                methodIl.Emit(OpCodes.Initobj, returnType);
                methodIl.Emit(OpCodes.Ldloc, defaultValueLocal);
            }
        }
        else
        {
            // 引用类型返回 null
            methodIl.Emit(OpCodes.Ldnull);
        }

        methodIl.Emit(OpCodes.Ret);
    }
}
