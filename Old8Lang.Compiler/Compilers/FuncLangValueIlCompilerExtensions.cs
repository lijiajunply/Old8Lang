using System.Reflection.Emit;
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
            var sourceType = i < expectedTypeInfos?.Count ? expectedTypeInfos[i] : null;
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
        IReadOnlyList<FuncLangValueCaptureCellEmitter.CapturedLocalValue> capturedValues)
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
        var returnType = FuncReturnTypeInferenceHelper.GetItemType(func.BlockStatement, funcLocal);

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
            ? Error.Enhanced.LangErrorBridge.EmitBeginFunctionScope(methodIl,
                func.Id?.IdName ?? "anonymous", func.Position)
            : Error.Enhanced.LangErrorBridge.EmitBeginFunctionScope(methodIl);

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
        Error.Enhanced.LangErrorBridge.EmitDisposeFunctionScope(methodIl, functionScopeLocal);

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
        IReadOnlyList<FuncLangValueCaptureCellEmitter.CapturedLocalValue> capturedValues,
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

        var capturedValues = FuncLangValueCaptureCellEmitter.PrepareSharedCaptureCells(ilGenerator, local, FuncLangValueCaptureCellEmitter.GetCapturedLocalValues(local));
        if (local.IsPersistedAssemblyMode && local.PersistedTypeBuilder is not null)
        {
            var persistedMethod = Compiler.Persistence.PersistedAssemblyHelper.EmitPersistedLambdaClosure(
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
        IReadOnlyList<FuncLangValueCaptureCellEmitter.CapturedLocalValue> capturedValues)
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
                FuncLangValueCaptureCellEmitter.EmitLoadCapturedSourceValue(ilGenerator, local, capturedValues[i]);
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
            FuncLangValueCaptureCellEmitter.EmitCaptureArray(ilGenerator, local, capturedValues);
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
        IReadOnlyList<FuncLangValueCaptureCellEmitter.CapturedLocalValue> capturedValues)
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
            FuncLangValueCaptureCellEmitter.EmitCaptureArray(ilGenerator, local, capturedValues);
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
            FuncLangValueCaptureCellEmitter.EmitCaptureArray(ilGenerator, local, capturedValues);
            fallbackSession.EmitCreateClosureInvoke(ilGenerator);
            return;
        }

        ilGenerator.Emit(OpCodes.Ldc_I4, template.Id);
        FuncLangValueCaptureCellEmitter.EmitCaptureArray(ilGenerator, local, capturedValues);
        ilGenerator.Emit(OpCodes.Call,
            typeof(CompiledDelegateRegistry).GetMethod(nameof(CompiledDelegateRegistry.CreateClosure))!);
    }
}

