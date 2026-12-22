using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.Error.Enhanced;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Execution;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>类方法体 IL 发射辅助：方法声明记录、方法体/默认值发射与初始化器重载生成。</summary>
internal static class ClassMethodBodyIlEmitter
{
        internal sealed record DeclaredClassMethod(
        ClassMemberId MemberId,
        FuncLangValue FuncValue,
        MethodAttributes Attributes,
        MethodBuilder MethodBuilder,
        LocalManager MethodLocal,
        List<Type> ParameterTypes,
        Type ReturnType);

    /// <summary>
    /// 内部方法，用于定义方法
    /// </summary>
    /// <param name="typeBuilder">类型构建器</param>
    /// <param name="memberId">成员ID</param>
    /// <param name="funcValue">函数值</param>
    /// <param name="local">局部变量管理器</param>
    /// <param name="attributes">方法属性</param>
    /// <returns>方法构建器</returns>
    internal static MethodBuilder DefineMethodInternal(TypeBuilder typeBuilder, ClassMemberId memberId, FuncLangValue funcValue,
        LocalManager local, MethodAttributes attributes)
    {
        var declared = DeclareMethodInternal(typeBuilder, memberId, funcValue, local, attributes);
        EmitDeclaredMethodBody(typeBuilder, declared, local);
        return declared.MethodBuilder;
    }

    internal static DeclaredClassMethod DeclareMethodInternal(
        TypeBuilder typeBuilder,
        ClassMemberId memberId,
        FuncLangValue funcValue,
        LocalManager local,
        MethodAttributes attributes)
    {
        string methodName = memberId.IdName;

        // 创建一个新的LocalManager实例，继承外部的函数、类、字段与预登记方法表
        var methodLocal = new LocalManager
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            InClassEnv = typeBuilder,
            CurrentConstructorBuilder = local.CurrentConstructorBuilder,
            Globals = local.Globals,
            BuildingClassMethods = local.BuildingClassMethods,
            ClassMethodDefaults = local.ClassMethodDefaults,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule,
            // 方法体是嵌套具名函数捕获分析的「本函数赋值集合」来源：缺少它时，
            // 声明被提升到同块赋值语句之前编译，闭包预扫描看不到稍后会赋值的局部变量。
            OwnBody = funcValue.BlockStatement
        };

        foreach (var kvp in local.DelegateVar)
        {
            methodLocal.DelegateVar[kvp.Key] = kvp.Value;
        }

        foreach (var kvp in local.GlobalStaticClasses)
        {
            methodLocal.GlobalStaticClasses[kvp.Key] = kvp.Value;
        }

        foreach (var kvp in local.ClassVar)
        {
            methodLocal.ClassVar[kvp.Key] = kvp.Value;
        }

        foreach (var kvp in local.FieldVar)
        {
            methodLocal.FieldVar[kvp.Key] = kvp.Value;
        }

        foreach (var alias in local.ModuleAliases)
        {
            methodLocal.ModuleAliases.Add(alias);
        }

        foreach (var (alias, exports) in local.ModuleAliasExports)
        {
            methodLocal.ModuleAliasExports[alias] = exports;
        }

        // 获取参数类型与参数名（不包含 this，this 是隐式的）
        var parameterTypes = new List<Type>();
        var parameterNames = new List<string>();

        if (funcValue.Ids is not null)
        {
            foreach (var paramId in funcValue.Ids)
            {
                Type paramType;
                try
                {
                    paramType = paramId.Accept(new TypeInferenceVisitor(methodLocal))!;
                }
                catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    paramType = typeof(object);
                }

                parameterTypes.Add(paramType);
                parameterNames.Add(paramId.IdName);
                methodLocal.LocalVarTypes[paramId.IdName] = paramType;
            }
        }

        Type returnType;
        try
        {
            returnType = funcValue.Accept(new TypeInferenceVisitor(methodLocal))!;
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            returnType = typeof(void);
        }

        // int? / bool? 等可空值类型返回没有 CLR 载体，改用 object 承载 null。
        returnType = IlReturnTypeHelper.Resolve(funcValue.Id, returnType);

        var methodBuilder = typeBuilder.DefineMethod(
            methodName,
            attributes,
            returnType,
            [.. parameterTypes]);

        // 把形参名写入 CLR 元数据，使类方法调用的命名实参能按参数名重排。
        // 带默认值的形参同时标记 Optional，使运行期反射（如 CreateInstance）能区分
        // 必需参数与可省略参数。
        if (funcValue.Ids is not null)
        {
            for (var i = 0; i < funcValue.Ids.Count; i++)
            {
                var parameterAttributes = funcValue.Ids[i].DefaultValue is not null
                    ? ParameterAttributes.Optional
                    : ParameterAttributes.None;
                methodBuilder.DefineParameter(i + 1, parameterAttributes, funcValue.Ids[i].IdName);
            }
        }

        var isStatic = (attributes & MethodAttributes.Static) != 0;

        // 登记默认值表达式，供 IL 调用点省略带默认值的实参时补全。
        var defaults = new LangExpression?[funcValue.Ids?.Count ?? 0];
        if (funcValue.Ids is not null)
        {
            for (var i = 0; i < funcValue.Ids.Count; i++)
            {
                defaults[i] = funcValue.Ids[i].DefaultValue;
            }
        }

        local.RegisterClassMethodDefaults(typeBuilder, new ClassMethodDefaults(
            methodName,
            defaults,
            isStatic));

        local.RegisterBuildingClassMethod(typeBuilder, new PendingClassMethod(
            methodBuilder,
            methodName,
            [.. parameterTypes],
            [.. parameterNames],
            returnType,
            isStatic));

        if (methodName == "init")
        {
            local.CurrentInitMethodBuilder = methodBuilder;
        }

        return new DeclaredClassMethod(memberId, funcValue, attributes, methodBuilder, methodLocal, parameterTypes, returnType);
    }

    internal static void EmitDeclaredMethodBody(
        TypeBuilder typeBuilder,
        DeclaredClassMethod declared,
        LocalManager local)
    {
        var methodName = declared.MemberId.IdName;
        var funcValue = declared.FuncValue;
        var attributes = declared.Attributes;
        var methodBuilder = declared.MethodBuilder;
        var methodLocal = declared.MethodLocal;
        var parameterTypes = declared.ParameterTypes;
        var returnType = declared.ReturnType;

        methodLocal.CurrentInitMethodBuilder = local.CurrentInitMethodBuilder;

        // 创建方法的IL生成器
        var methodIl = methodBuilder.GetILGenerator(64 * 1024);

        // ReturnStatement 使用此类型校验并转换返回值，包括 object 到值类型的拆箱。
        methodLocal.ReturnTypeAnnotation = funcValue.Id?.AssumptionType?.Trim();
        if (returnType != typeof(void))
        {
            methodLocal.ReturnValueLocal = methodIl.DeclareLocal(returnType);
        }

        // 处理方法参数
        // 对于实例方法，参数索引从 1 开始（0 是 this）
        // 对于静态方法，参数索引从 0 开始
        var isStaticMethod = (attributes & MethodAttributes.Static) != 0;
        int paramIndex = isStaticMethod ? 0 : 1;
        var parameterLocals = new List<LocalBuilder>();
        if (funcValue.Ids is not null)
        {
            int paramTypeIndex = 0;
            foreach (var paramId in funcValue.Ids)
            {
                var paramType = parameterTypes[paramTypeIndex];
                var localVar = methodIl.DeclareLocal(paramType);
                parameterLocals.Add(localVar);

                methodIl.Emit(OpCodes.Ldarg, paramIndex);
                methodIl.Emit(OpCodes.Stloc, localVar);

                methodLocal.AddLocalVar(paramId.IdName, localVar);

                paramIndex++;
                paramTypeIndex++;
            }
        }

        // 规约入口检查：先入口不变量再 requires，位于函数体处理区之外。
        funcValue.EnsureContractsBound();
        var methodContract = funcValue.Contract;
        var ownerContract = funcValue.OwnerContract;
        Dictionary<int, LocalBuilder>? contractSnapshots = null;
        Action<ILGenerator>? contractLoadThis = null;
        Func<string, FieldInfo?>? contractResolveField = null;
        if (methodContract is not null || ownerContract is not null)
        {
            if (!isStaticMethod)
            {
                contractLoadThis = il => il.Emit(OpCodes.Ldarg_0);
                contractResolveField = name =>
                    methodLocal.FieldVar.TryGetValue(name, out var field) ? field : null;
            }

            if (methodContract is not null)
            {
                contractSnapshots = Runtime.Contracts.ContractIlEmitter.EmitParameterSnapshots(
                    methodIl, methodContract,
                    index => il =>
                    {
                        var local = index < parameterLocals.Count ? parameterLocals[index] : null;
                        if (local is not null)
                            il.Emit(OpCodes.Ldloc, local);
                        else
                            il.Emit(OpCodes.Ldarg, index + (isStaticMethod ? 0 : 1));
                    });
            }

            Runtime.Contracts.ContractIlEmitter.EmitEntryChecks(
                methodIl, methodContract, ownerContract, contractSnapshots,
                contractLoadThis, contractResolveField,
                isConstructor: methodName == "init" && !isStaticMethod);
        }

        // catch 块里被赋值的变量需要 object 槽位承载异常值。
        methodLocal.CatchAssignedVariables.UnionWith(CatchAssignmentScanner.Collect(funcValue.BlockStatement));

        // 方法体统一包一层 try/finally：各模式函数入口都必须隔离调用者的异常处理器上下文，
        // 并保证正常返回与异常展开都执行 defer 延迟动作栈（LIFO）。return 改用 Leave 跳到出口。
        var hasDefer = DeferStatementScanner.ContainsDefer(funcValue.BlockStatement);
        methodLocal.ReturnLabel = methodIl.DefineLabel();
        methodIl.BeginExceptionBlock();
        // 纯计算方法（无 try/throw）保持无分配入口：不登记调用帧，避免每次调用分配。
        var functionScopeLocal = ErrorSyntaxScanner.ContainsTryOrThrow(funcValue.BlockStatement)
            ? LangErrorBridge.EmitBeginFunctionScope(methodIl,
                funcValue.Id?.IdName ?? methodName, funcValue.Position)
            : LangErrorBridge.EmitBeginFunctionScope(methodIl);

        var isInstanceInit = methodName == "init" && (attributes & MethodAttributes.Static) == 0;
        if (isInstanceInit)
            methodIl.BeginExceptionBlock();

        // 生成方法体的IL代码
        funcValue.BlockStatement.Accept(RuntimeVisitors.CreateCompiler(methodIl, methodLocal));

        var lastStatement = funcValue.BlockStatement.Count > 0
            ? funcValue.BlockStatement[^1]
            : null;

        if (lastStatement is not ReturnStatement)
        {
            if (methodLocal.ReturnValueLocal is not null)
            {
                EmitDefaultIlValue(methodIl, methodLocal.ReturnValueLocal.LocalType);
                methodIl.Emit(OpCodes.Stloc, methodLocal.ReturnValueLocal);
            }

            methodIl.Emit(OpCodes.Leave, methodLocal.ReturnLabel.Value);
        }

        if (isInstanceInit)
        {
            methodIl.BeginCatchBlock(typeof(Exception));
            methodIl.Emit(OpCodes.Ldarg_0);
            methodIl.Emit(OpCodes.Call,
                typeof(PropertyInitGuard).GetMethod(
                    nameof(PropertyInitGuard.End))!);
            methodIl.Emit(OpCodes.Rethrow);
            methodIl.EndExceptionBlock();
        }

        methodIl.BeginFinallyBlock();
        if (hasDefer)
        {
            methodLocal.IsInFinallyBlock = true;
            methodLocal.GenerateDeferIL(methodIl);
            methodLocal.IsInFinallyBlock = false;
        }

        LangErrorBridge.EmitDisposeFunctionScope(methodIl, functionScopeLocal);
        methodIl.EndExceptionBlock();

        methodIl.MarkLabel(methodLocal.ReturnLabel!.Value);

        // 规约出口检查：正常返回且 finally 收束后先 ensures 再出口不变量。
        if (methodContract is not null || ownerContract is not null)
        {
            Action<ILGenerator>? loadResult =
                methodContract is { HasResultValue: true } && methodLocal.ReturnValueLocal is not null
                    ? il => Runtime.Contracts.ContractIlEmitter.EmitLoadLocalScalar(
                        il, methodLocal.ReturnValueLocal, methodContract.ReturnKind)
                    : null;
            Runtime.Contracts.ContractIlEmitter.EmitExitChecks(
                methodIl, methodContract, ownerContract, contractSnapshots,
                loadResult, contractLoadThis, contractResolveField);
        }

        if (methodLocal.ReturnValueLocal is not null)
        {
            methodIl.Emit(OpCodes.Ldloc, methodLocal.ReturnValueLocal);
        }

        methodIl.Emit(OpCodes.Ret);

        if (ClassConstructorAndInterfaceEmitter.OperatorNames.Contains(methodName))
        {
            ClassConstructorAndInterfaceEmitter.GenerateOperatorBridge(typeBuilder, methodName, methodBuilder, [.. parameterTypes], returnType);
        }

        if (methodName == "init")
        {
            local.CurrentInitMethodBuilder = methodBuilder;
            DefineInitializerOverloads(typeBuilder, methodBuilder, parameterTypes, returnType,
                attributes, funcValue, methodLocal);
        }
    }

    /// <summary>为「方法体走到末尾且声明了返回值」的情形压入默认值。</summary>
    internal static void EmitDefaultIlValue(ILGenerator il, Type type)
    {
        if (type == typeof(int) || type == typeof(bool) || type == typeof(char))
        {
            il.Emit(OpCodes.Ldc_I4_0);
        }
        else if (type == typeof(long))
        {
            il.Emit(OpCodes.Ldc_I8, 0L);
        }
        else if (type == typeof(double))
        {
            il.Emit(OpCodes.Ldc_R8, 0.0);
        }
        else if (type.IsValueType)
        {
            var tmp = il.DeclareLocal(type);
            il.Emit(OpCodes.Ldloca, tmp);
            il.Emit(OpCodes.Initobj, type);
            il.Emit(OpCodes.Ldloc, tmp);
        }
        else
        {
            il.Emit(OpCodes.Ldnull);
        }
    }

    /// <summary>
    /// 为带默认参数的 <c>init</c> 生成「前缀重载」。
    /// </summary>
    /// <remarks>
    /// 例如 <c>init(name:string, age: 18, email: "")</c> 会额外生成
    /// <c>init(name)</c> 与 <c>init(name, age)</c>，内部补上默认值后调用完整实现。
    /// 这样类实例化路径按实参个数就能找到匹配的构造，不必在调用点补默认值。
    /// </remarks>
    internal static void DefineInitializerOverloads(
        TypeBuilder typeBuilder,
        MethodBuilder fullMethod,
        List<Type> parameterTypes,
        Type returnType,
        MethodAttributes attributes,
        FuncLangValue funcValue,
        LocalManager local)
    {
        if (funcValue.Ids is null || funcValue.Ids.Count == 0)
        {
            return;
        }

        var hasDefault = false;
        var requiredCount = 0;
        foreach (var id in funcValue.Ids)
        {
            if (id.DefaultValue is null)
            {
                requiredCount++;
            }
            else
            {
                hasDefault = true;
            }
        }

        if (!hasDefault)
        {
            return;
        }

        for (var supplied = requiredCount; supplied < funcValue.Ids.Count; supplied++)
        {
            var suppliedParameterTypes = new Type[supplied];
            for (var i = 0; i < supplied; i++)
            {
                suppliedParameterTypes[i] = parameterTypes[i];
            }

            var overload = typeBuilder.DefineMethod(
                fullMethod.Name,
                attributes & ~MethodAttributes.NewSlot | MethodAttributes.HideBySig,
                returnType,
                suppliedParameterTypes);

            var il = overload.GetILGenerator(64 * 1024);
            il.Emit(OpCodes.Ldarg_0);
            for (var i = 0; i < supplied; i++)
            {
                il.Emit(OpCodes.Ldarg, i + 1);
            }

            var defaultLocal = new LocalManager
            {
                FilePath = local.FilePath,
                Interpreter = local.Interpreter,
                InClassEnv = typeBuilder,
                Globals = local.Globals,
                CompilationSession = local.CompilationSession,
                SessionModuleProvider = local.SessionModuleProvider,
                DynamicAssembly = local.DynamicAssembly,
                DynamicModule = local.DynamicModule
            };
            foreach (var kvp in local.ClassVar)
                defaultLocal.ClassVar[kvp.Key] = kvp.Value;
            foreach (var kvp in local.FieldVar)
                defaultLocal.FieldVar[kvp.Key] = kvp.Value;

            for (var i = supplied; i < funcValue.Ids.Count; i++)
            {
                var defaultExpression = funcValue.Ids[i].DefaultValue!;
                defaultExpression.Accept(RuntimeVisitors.CreateCompiler(il, defaultLocal));

                var defaultValueType = defaultExpression.Accept(new TypeInferenceVisitor(defaultLocal)) ?? typeof(object);
                var targetType = parameterTypes[i];
                if (targetType == typeof(object) && defaultValueType.IsValueType)
                {
                    il.Emit(OpCodes.Box, defaultValueType);
                }
                else if (targetType.IsValueType && defaultValueType == typeof(object))
                {
                    il.Emit(OpCodes.Unbox_Any, targetType);
                }
            }

            il.Emit(OpCodes.Call, fullMethod);
            if (returnType != typeof(void))
            {
                il.Emit(OpCodes.Pop);
            }

            il.Emit(OpCodes.Ret);
        }
    }
}
