using System.Reflection.Emit;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;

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
            return parameter.Accept(new TypeInferenceVisitor(funcLocal)) ?? typeof(object);
        }

        return expectedType ?? typeof(object);
    }

    /// <summary>
    /// 把匿名函数 / lambda 编译成 <see cref="DynamicMethod"/>（不注册到 DelegateVar）。
    /// </summary>
    internal static DynamicMethod BuildLambdaDynamicMethod(
        this FuncLangValue func,
        LocalManager local,
        string methodName,
        IReadOnlyList<CapturedLocalValue> capturedValues)
    {
        // 创建一个新的 LocalManager 实例，专门用于函数体的 IL 生成
        var funcLocal = new LocalManager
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
            DynamicModule = local.DynamicModule
        };

        foreach (var (key, value) in local.GlobalStaticClasses)
            funcLocal.GlobalStaticClasses[key] = value;

        // 继承外层的函数委托表：让 lambda 体内可以按名字调用已定义的函数
        // （例如 `spawn(f).Then((r:int) -> spawn(g))` 里的 g）。
        foreach (var (key, value) in local.DelegateVar)
        {
            funcLocal.DelegateVar.TryAdd(key, value);
        }

        foreach (var (key, value) in local.FuncParameters)
        {
            funcLocal.FuncParameters.TryAdd(key, value);
        }

        foreach (var (key, value) in local.FieldVar)
        {
            funcLocal.FieldVar.TryAdd(key, value);
        }

        var paramNameSet = new HashSet<string>(func.Ids!.Select(id => id.IdName), StringComparer.Ordinal);
        for (var i = 0; i < capturedValues.Count; i++)
        {
            var captured = capturedValues[i];
            if (paramNameSet.Contains(captured.Name))
            {
                continue;
            }

            funcLocal.CapturedLocals[captured.Name] = new CapturedLocal(i, captured.Type);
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
            funcLocal.LocalVarTypes[func.Ids[i].IdName] = parameterTypes[i]!;
        }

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
            var paramType = parameterTypes[i];
            var localVar = methodIl.DeclareLocal(paramType!);
            funcLocal.AddLocalVar(func.Ids[i].IdName, localVar);
            methodIl.Emit(OpCodes.Ldarg, i + 1);
            methodIl.Emit(OpCodes.Stloc, localVar);
        }

        // 生成方法体的 IL 代码
        func.BlockStatement.Accept(RuntimeVisitors.CreateCompiler(methodIl, funcLocal));

        // 检查函数体的最后一个语句是否是 ReturnStatement
        var lastStatement = func.BlockStatement.Count > 0 ? func.BlockStatement[^1] : null;
        if (lastStatement is not ReturnStatement)
        {
            EmitDefaultReturn(methodIl, returnType);
        }

        return dynamicMethod;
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
        var capturedValues = GetCapturedLocalValues(local);
        if (local.IsPersistedAssemblyMode && local.PersistedTypeBuilder is not null)
        {
            return Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitPersistedLambdaClosure(
                func, ilGenerator, local, methodName, capturedValues);
        }

        var displayTemplate = ClosureDisplayClassFactory.TryBuild(func, local, methodName, capturedValues);
        if (displayTemplate is not null)
        {
            var environmentLocal = EmitDisplayClosureCreation(ilGenerator, local, displayTemplate, capturedValues);
            TryAdoptSharedCaptureEnvironment(local, capturedValues, environmentLocal);
            return displayTemplate.InvokeMethod;
        }

        var dynamicMethod = func.BuildLambdaDynamicMethod(local, methodName, capturedValues);
        var template = local.CompilationSession is CompilationSession session
            ? session.RegisterClosureTemplate(dynamicMethod)
            : CompiledDelegateRegistry.RegisterClosureTemplate(dynamicMethod);
        var fallbackEnvironmentLocal = EmitClosureCreation(ilGenerator, local, template, capturedValues);
        TryAdoptSharedCaptureEnvironment(local, capturedValues, fallbackEnvironmentLocal);
        return dynamicMethod;
    }

    private static LocalBuilder? EmitDisplayClosureCreation(
        ILGenerator ilGenerator,
        LocalManager local,
        DisplayClosureTemplate template,
        IReadOnlyList<CapturedLocalValue> capturedValues)
    {
        var delegateCtor = template.DelegateType.GetConstructor([typeof(object), typeof(IntPtr)])
                           ?? throw new InvalidOperationException(
                               $"委托类型 '{template.DelegateType}' 缺少 (object, IntPtr) 构造函数");

        if (template.Constructor is not null && template.EnvironmentField is not null)
        {
            ilGenerator.Emit(OpCodes.Newobj, template.Constructor);
            ilGenerator.Emit(OpCodes.Dup);
            var environmentLocal = EmitCaptureArrayOrReuse(ilGenerator, local, capturedValues);
            ilGenerator.Emit(OpCodes.Stfld, template.EnvironmentField);
            ilGenerator.Emit(OpCodes.Ldftn, template.InvokeMethod);
            ilGenerator.Emit(OpCodes.Newobj, delegateCtor);
            return environmentLocal;
        }

        ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Ldftn, template.InvokeMethod);
        ilGenerator.Emit(OpCodes.Newobj, delegateCtor);
        return null;
    }

    /// <summary>
    /// 发射创建 lambda 闭包的 IL，并把捕获槽位打包成 object[]。
    /// 模板支持开放委托时，运行期只分配转发器和强类型委托，避免逐次反射绑定。
    /// </summary>
    internal static LocalBuilder? EmitClosureCreation(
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
            var openEnvironmentLocal = EmitCaptureArrayOrReuse(ilGenerator, local, capturedValues);
            ilGenerator.Emit(OpCodes.Newobj, invokerCtor);
            // 对泛型实例 dup 后再 ldftn 会被 CLR 验证器拒绝，改用强类型局部变量中转。
            var invokerLocal = ilGenerator.DeclareLocal(template.InvokerType);
            ilGenerator.Emit(OpCodes.Stloc, invokerLocal);
            ilGenerator.Emit(OpCodes.Ldloc, invokerLocal);
            ilGenerator.Emit(OpCodes.Ldftn, invokerMethod);
            ilGenerator.Emit(OpCodes.Newobj, delegateCtor);
            return openEnvironmentLocal;
        }

        if (local.CompilationSession is CompilationSession fallbackSession)
        {
            fallbackSession.EmitCreateClosurePrefix(ilGenerator, template.Id);
            var sessionEnvLocal = EmitCaptureArrayOrReuse(ilGenerator, local, capturedValues);
            fallbackSession.EmitCreateClosureInvoke(ilGenerator);
            return sessionEnvLocal;
        }

        ilGenerator.Emit(OpCodes.Ldc_I4, template.Id);
        var environmentLocal = EmitCaptureArrayOrReuse(ilGenerator, local, capturedValues);
        ilGenerator.Emit(OpCodes.Call,
            typeof(CompiledDelegateRegistry).GetMethod(nameof(CompiledDelegateRegistry.CreateClosure))!);
        return environmentLocal;
    }

    /// <summary>
    /// 发射捕获数组；若当前函数已有共享环境且捕获项与槽位完全一致，则直接复用同一数组，
    /// 让多个闭包与外层共享写入。新数组会保存到局部槽位并返回其 LocalBuilder。
    /// </summary>
    private static LocalBuilder? EmitCaptureArrayOrReuse(
        ILGenerator ilGenerator,
        LocalManager local,
        IReadOnlyList<CapturedLocalValue> capturedValues)
    {
        if (TryEmitSharedEnvironmentLoad(ilGenerator, local, capturedValues))
        {
            return null;
        }

        EmitCaptureArray(ilGenerator, local, capturedValues);
        if (capturedValues.Count == 0)
        {
            return null;
        }

        var environmentLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Dup);
        ilGenerator.Emit(OpCodes.Stloc, environmentLocal);
        return environmentLocal;
    }

    private static bool TryEmitSharedEnvironmentLoad(
        ILGenerator ilGenerator,
        LocalManager local,
        IReadOnlyList<CapturedLocalValue> capturedValues)
    {
        if (local.SharedCaptureEnvironmentLocal is not { } sharedEnvironment ||
            capturedValues.Count == 0 ||
            local.SharedCaptureSlots.Count != capturedValues.Count)
        {
            return false;
        }

        for (var i = 0; i < capturedValues.Count; i++)
        {
            if (!local.SharedCaptureSlots.TryGetValue(capturedValues[i].Name, out var index) || index != i)
            {
                return false;
            }
        }

        ilGenerator.Emit(OpCodes.Ldloc, sharedEnvironment);
        return true;
    }

    /// <summary>
    /// 函数顶层直线代码创建闭包后，把本次捕获的局部变量/形参改走共享环境数组，
    /// 使闭包写回后外层直接读取能读到新值。控制流内部创建的闭包保持快照语义，
    /// 避免运行时未走到创建点时共享数组尚未初始化。
    /// </summary>
    private static void TryAdoptSharedCaptureEnvironment(
        LocalManager local,
        IReadOnlyList<CapturedLocalValue> capturedValues,
        LocalBuilder? environmentLocal)
    {
        if (environmentLocal is null ||
            local.SharedCaptureEnvironmentLocal is not null ||
            local.BlockDepth > 1)
        {
            return;
        }

        var redirects = new List<(string Name, int Index, Type Type)>();
        for (var i = 0; i < capturedValues.Count; i++)
        {
            var captured = capturedValues[i];
            if (captured.Name == "this" ||
                local.CapturedLocals.ContainsKey(captured.Name) ||
                (!local.LocalVar.ContainsKey(captured.Name) &&
                 !local.ArgumentIndices.ContainsKey(captured.Name)))
            {
                continue;
            }

            redirects.Add((captured.Name, i, captured.Type));
        }

        if (redirects.Count == 0)
        {
            return;
        }

        foreach (var (name, index, type) in redirects)
        {
            local.SharedCapturedLocals[name] = new CapturedLocal(index, type);
            local.SharedCaptureSlots[name] = index;
        }

        local.SharedCaptureEnvironmentLocal = environmentLocal;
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
            if (captured.Name == "this" && captured.Local is null)
            {
                // 当前类实例方法的 this 位于参数 0；若由嵌套 lambda 创建，
                // 则先从外层闭包槽位取得已捕获的 this。
                if (local.TryGetCapturedLocal("this", out var outerThis))
                {
                    local.EmitLoadCapturedEnvironment(ilGenerator);
                    ilGenerator.Emit(OpCodes.Ldc_I4, outerThis.Index);
                    ilGenerator.Emit(OpCodes.Ldelem_Ref);
                    if (outerThis.Type.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Unbox_Any, outerThis.Type);
                    }
                    else if (outerThis.Type != typeof(object) && outerThis.Type is not TypeBuilder)
                    {
                        ilGenerator.Emit(OpCodes.Castclass, outerThis.Type);
                    }
                }
                else
                {
                    ilGenerator.Emit(OpCodes.Ldarg_0);
                }
            }
            else if (local.AsyncStateMachineGenerator is not null &&
                     local.AsyncStateMachineGenerator.TryLoadVariable(ilGenerator, captured.Name))
            {
                // 当前位于异步状态机 MoveNext 内，变量已提升为状态机字段并由 TryLoadVariable 压栈
            }
            else if (local.TryGetSharedCapturedLocal(captured.Name, out var sharedCaptured))
            {
                // 已经改走共享环境：读取当前值，而不是创建闭包时快照下来的旧局部槽位。
                local.EmitLoadSharedCaptureEnvironment(ilGenerator);
                ilGenerator.Emit(OpCodes.Ldc_I4, sharedCaptured.Index);
                ilGenerator.Emit(OpCodes.Ldelem_Ref);
                if (sharedCaptured.Type.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, sharedCaptured.Type);
                }
                else if (sharedCaptured.Type != typeof(object) && sharedCaptured.Type is not TypeBuilder)
                {
                    ilGenerator.Emit(OpCodes.Castclass, sharedCaptured.Type);
                }
            }
            else if (captured.Local is not null)
            {
                ilGenerator.Emit(OpCodes.Ldloc, captured.Local);
            }
            else if (local.ArgumentIndices.TryGetValue(captured.Name, out var capturedArgIndex))
            {
                // 形参没有 LocalBuilder，直接从参数槽位取值做成闭包快照
                ilGenerator.Emit(OpCodes.Ldarg, capturedArgIndex);
            }
            else if (local.TryGetCapturedLocal(captured.Name, out var outerCaptured))
            {
                // 外层闭包已经捕获过：从当前闭包环境数组里取出，再打包进新闭包。
                // 环境数组是 object[]，值类型必须拆箱（castclass 对 int/bool 这类会产出无效 IL）。
                local.EmitLoadCapturedEnvironment(ilGenerator);
                ilGenerator.Emit(OpCodes.Ldc_I4, outerCaptured.Index);
                ilGenerator.Emit(OpCodes.Ldelem_Ref);
                if (outerCaptured.Type.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, outerCaptured.Type);
                }
                else if (outerCaptured.Type != typeof(object) && outerCaptured.Type is not TypeBuilder)
                {
                    ilGenerator.Emit(OpCodes.Castclass, outerCaptured.Type);
                }
            }
            else
            {
                throw new InvalidOperationException($"无法捕获变量 '{captured.Name}'");
            }

            if (captured.Type.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, captured.Type);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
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
    /// 一个捕获槽位：局部变量名、对应的 <see cref="LocalBuilder"/> 与类型。
    /// </summary>
    internal sealed record CapturedLocalValue(string Name, LocalBuilder? Local, Type Type);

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
