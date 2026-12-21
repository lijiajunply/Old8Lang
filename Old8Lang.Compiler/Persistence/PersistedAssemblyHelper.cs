using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Compiler.Persistence;

/// <summary>
/// 持久化 CLI DLL 模式下的 IL 发射辅助：
/// 负责将顶层全局变量映射为静态字段、将函数值与 Lambda 闭包映射为原生 .NET 委托与显示类，
/// 彻底解耦内存态 RuntimeGlobals 与 CompiledDelegateRegistry。
/// </summary>
internal static class PersistedAssemblyHelper
{
    private static int _closureCounter;

    /// <summary>
    /// 发射读取顶层跨函数变量的 IL（内存模式走 RuntimeGlobals，持久化模式走静态字段 Ldsfld）。
    /// </summary>
    public static void EmitLoadGlobal(ILGenerator il, LocalManager local, string name, Type slotType)
    {
        if (!local.IsPersistedAssemblyMode || local.PersistedTypeBuilder is null)
        {
            RuntimeGlobals.EmitLoad(il, name, slotType);
            return;
        }

        var field = GetOrCreateGlobalField(local, name, slotType);
        il.Emit(OpCodes.Ldsfld, field);
        // 可删除的顶层变量用 object 字段承载删除标记单例；先检查再按调用方类型还原。
        if (local.MayBeDeleted(name))
        {
            DeletedBindingRuntime.EmitEnsureNotDeleted(il, name);
        }

        // 字段类型在首次定义后固定；后续动态赋值可能将分析槽位拓宽为 object。
        // 与 RuntimeGlobals.EmitLoad 一样，读取必须留下调用方按 slotType 推断的栈类型。
        IlTypeCoercion.Emit(il, field.FieldType, slotType);
    }

    /// <summary>
    /// 发射写入顶层跨函数变量的 IL（内存模式走 RuntimeGlobals，持久化模式走静态字段 Stsfld）。
    /// </summary>
    public static void EmitStoreGlobal(ILGenerator il, LocalManager local, string name, Type slotType, Type? valueType)
    {
        if (!local.IsPersistedAssemblyMode || local.PersistedTypeBuilder is null)
        {
            RuntimeGlobals.EmitStore(il, name, slotType, valueType ?? typeof(object));
            return;
        }

        var field = GetOrCreateGlobalField(local, name, slotType);
        IlTypeCoercion.Emit(il, valueType ?? typeof(object), field.FieldType);
        il.Emit(OpCodes.Stsfld, field);
    }

    /// <summary>
    /// 获取或懒创建持久化顶层静态字段。
    /// </summary>
    public static FieldBuilder GetOrCreateGlobalField(LocalManager local, string name, Type slotType)
    {
        if (local.PersistedGlobalFields.TryGetValue(name, out var existing))
        {
            return existing;
        }

        var fieldType = slotType == typeof(void) ? typeof(object) : slotType;
        // 可删除的顶层变量必须在字段中容纳删除标记单例，因此固定用 object 承载。
        if (local.MayBeDeleted(name))
        {
            fieldType = typeof(object);
        }

        var field = local.PersistedTypeBuilder!.DefineField(
            $"__global_{name}",
            fieldType,
            FieldAttributes.Public | FieldAttributes.Static);
        local.PersistedGlobalFields[name] = field;
        return field;
    }

    /// <summary>
    /// 将静态方法包装为标准 .NET Func/Action 委托压栈（持久化模式下替代 CompiledDelegateRegistry.Get）。
    /// </summary>
    public static void EmitStaticMethodDelegate(ILGenerator il, MethodInfo method)
    {
        var paramTypes = method.GetParameters().Select(p => p.ParameterType).ToArray();
        var delegateType = BuildDelegateType(paramTypes, method.ReturnType);
        var delegateCtor = delegateType.GetConstructor([typeof(object), typeof(IntPtr)])!;

        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ldftn, method);
        il.Emit(OpCodes.Newobj, delegateCtor);
    }

    /// <summary>
    /// 持久化模式下将 Lambda 闭包发射为原生静态方法（无捕获）或嵌套显示类实例方法（有捕获），
    /// 并构造标准 Func/Action 委托压栈，完全不依赖 CompiledDelegateRegistry。
    /// </summary>
    public static MethodInfo EmitPersistedLambdaClosure(
        FuncLangValue func,
        ILGenerator il,
        LocalManager local,
        string methodName,
        IReadOnlyList<FuncLangValueIlCompilerExtensions.CapturedLocalValue> capturedValues)
    {
        var entryType = local.PersistedTypeBuilder!;
        int closureId = Interlocked.Increment(ref _closureCounter);

        // 先构建子 LocalManager 并推断参数与返回类型
        var funcLocal = CreateChildLocalManager(local);
        var paramNameSet = new HashSet<string>(func.Ids!.Select(id => id.IdName), StringComparer.Ordinal);
        for (int i = 0; i < capturedValues.Count; i++)
        {
            if (paramNameSet.Contains(capturedValues[i].Name))
            {
                continue;
            }

            funcLocal.LocalVarTypes[capturedValues[i].Name] = capturedValues[i].Type;
        }

        FuncLangValueIlCompilerExtensions.CopyCapturedDelegateSignatures(
            local, funcLocal, capturedValues, paramNameSet);

        var expectedParamTypes = local.ExpectedLambdaParamTypes.Count > 0
            ? local.ExpectedLambdaParamTypes.Peek()
            : null;
        var parameterTypes = new Type[func.Ids!.Count];
        for (int i = 0; i < func.Ids.Count; i++)
        {
            var item = func.Ids[i];
            var expectedType = expectedParamTypes is not null && i < expectedParamTypes.Length
                ? expectedParamTypes[i]
                : null;
            parameterTypes[i] = FuncLangValueIlCompilerExtensions.ResolveParameterType(item, funcLocal, expectedType);

            // lambda 的弃元形参不建立绑定，也不参与类型推断。
            if (!func.IsDiscardLambdaParameter(i))
            {
                funcLocal.LocalVarTypes[item.IdName] = parameterTypes[i];
            }
        }

        var returnType = FuncLangValue.GetItemType(func.BlockStatement, funcLocal);
        var delegateType = BuildDelegateType(parameterTypes, returnType);
        var delegateCtor = delegateType.GetConstructor([typeof(object), typeof(IntPtr)])!;

        if (capturedValues.Count == 0)
        {
            // 无捕获变量：直接发射为入口类的 static 方法。
            // 异步状态机是独立类型，会从 MoveNext 直接 ldftn 到这里，必须是 public。
            var staticLambda = entryType.DefineMethod(
                $"__lambda_{methodName}_{closureId}",
                MethodAttributes.Public | MethodAttributes.Static,
                returnType,
                parameterTypes);

            var lambdaIl = staticLambda.GetILGenerator(64 * 1024);
            funcLocal.ReturnValueLocal = returnType == typeof(void) ? null : lambdaIl.DeclareLocal(returnType);
            for (int i = 0; i < func.Ids.Count; i++)
            {
                if (func.IsDiscardLambdaParameter(i))
                {
                    continue;
                }

                var paramLocal = lambdaIl.DeclareLocal(parameterTypes[i]);
                funcLocal.AddLocalVar(func.Ids[i].IdName, paramLocal);
                lambdaIl.Emit(OpCodes.Ldarg, i);
                lambdaIl.Emit(OpCodes.Stloc, paramLocal);
                funcLocal.EmitMarkDeletionFlagValid(lambdaIl, func.Ids[i].IdName);
            }

            func.BlockStatement.Accept(RuntimeVisitors.CreateCompiler(lambdaIl, funcLocal));
            EnsureReturn(func.BlockStatement, lambdaIl, returnType);

            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Ldftn, staticLambda);
            il.Emit(OpCodes.Newobj, delegateCtor);
            return staticLambda;
        }

        // 有捕获变量：生成标准嵌套显示类 <>c__DisplayClass_{id}。
        // 异步状态机是模块级独立类型，MoveNext 需要在同模块内 newobj 这个显示类，
        // 持久化程序集按真实可见性做访问检查，因此这里不能再用 NestedPrivate。
        var displayClass = entryType.DefineNestedType(
            $"<>c__DisplayClass_{closureId}",
            TypeAttributes.NestedPublic | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            typeof(object));

        var displayCtor = displayClass.DefineDefaultConstructor(MethodAttributes.Public);
        var environmentField = displayClass.DefineField(
            "__environment", typeof(object[]), FieldAttributes.Public);

        var invokeMethod = displayClass.DefineMethod(
            "Invoke",
            MethodAttributes.Public,
            returnType,
            parameterTypes);
        var invokeIl = invokeMethod.GetILGenerator(64 * 1024);

        // 捕获读写直接使用环境槽位；不能把值复制到普通局部变量而丢失调用间状态。
        var environmentLocal = invokeIl.DeclareLocal(typeof(object[]));
        funcLocal.CapturedEnvironmentLocal = environmentLocal;
        funcLocal.ReturnValueLocal = returnType == typeof(void) ? null : invokeIl.DeclareLocal(returnType);
        invokeIl.Emit(OpCodes.Ldarg_0);
        invokeIl.Emit(OpCodes.Ldfld, environmentField);
        invokeIl.Emit(OpCodes.Stloc, environmentLocal);
        for (int i = 0; i < capturedValues.Count; i++)
        {
            var cap = capturedValues[i];
            if (!paramNameSet.Contains(cap.Name))
                funcLocal.CapturedLocals[cap.Name] = new CapturedLocal(i, cap.Type, IsCell: cap.IsCell);
        }

        // 加载 Lambda 自身形参（实例方法 arg0 是 this，形参从 arg1 开始）
        for (int i = 0; i < func.Ids.Count; i++)
        {
            if (func.IsDiscardLambdaParameter(i))
            {
                continue;
            }

            var paramLocal = invokeIl.DeclareLocal(parameterTypes[i]);
            funcLocal.AddLocalVar(func.Ids[i].IdName, paramLocal);
            invokeIl.Emit(OpCodes.Ldarg, i + 1);
            invokeIl.Emit(OpCodes.Stloc, paramLocal);
            funcLocal.EmitMarkDeletionFlagValid(invokeIl, func.Ids[i].IdName);
        }

        func.BlockStatement.Accept(RuntimeVisitors.CreateCompiler(invokeIl, funcLocal));
        EnsureReturn(func.BlockStatement, invokeIl, returnType);

        displayClass.CreateType();

        // 每个委托实例拥有自己的环境数组；嵌套捕获沿用内存编译的快照语义。
        il.Emit(OpCodes.Newobj, displayCtor);
        il.Emit(OpCodes.Dup);
        FuncLangValueIlCompilerExtensions.EmitCaptureArray(il, local, capturedValues);
        il.Emit(OpCodes.Stfld, environmentField);

        il.Emit(OpCodes.Ldftn, invokeMethod);
        il.Emit(OpCodes.Newobj, delegateCtor);
        return invokeMethod;
    }

    /// <summary>
    /// 为持久化模式下的子函数/Lambda 复制共享上下文。
    /// </summary>
    public static LocalManager CreateChildLocalManager(LocalManager parent)
    {
        var child = new LocalManager
        {
            FilePath = parent.FilePath,
            Interpreter = parent.Interpreter,
            Globals = parent.Globals,
            InClassEnv = parent.InClassEnv,
            BuildingClassMethods = parent.BuildingClassMethods,
            DynamicAssembly = parent.DynamicAssembly,
            DynamicModule = parent.DynamicModule,
            IsPersistedAssemblyMode = parent.IsPersistedAssemblyMode,
            PersistedTypeBuilder = parent.PersistedTypeBuilder,
            PersistedGlobalFields = parent.PersistedGlobalFields,
            PersistedStaticMethods = parent.PersistedStaticMethods,
            CompiledMethods = parent.CompiledMethods
        };

        foreach (var (k, v) in parent.GlobalStaticClasses) child.GlobalStaticClasses[k] = v;
        foreach (var (k, v) in parent.DelegateVar) child.DelegateVar.TryAdd(k, v);
        foreach (var (k, v) in parent.ClassVar) child.ClassVar.TryAdd(k, v);
        foreach (var (k, v) in parent.FuncParameters) child.FuncParameters.TryAdd(k, v);
        foreach (var (k, v) in parent.GenericFunctions) child.GenericFunctions.TryAdd(k, v);
        foreach (var (k, v) in parent.GenericClasses) child.GenericClasses.TryAdd(k, v);
        foreach (var (k, v) in parent.FieldVar) child.FieldVar.TryAdd(k, v);
        child.InheritLocalVarAnnotations(parent);

        return child;
    }

    internal static Type BuildDelegateType(Type[] paramTypes, Type returnType)
    {
        if (returnType == typeof(void))
        {
            return paramTypes.Length switch
            {
                0 => typeof(Action),
                1 => typeof(Action<>).MakeGenericType(paramTypes),
                2 => typeof(Action<,>).MakeGenericType(paramTypes),
                3 => typeof(Action<,,>).MakeGenericType(paramTypes),
                4 => typeof(Action<,,,>).MakeGenericType(paramTypes),
                5 => typeof(Action<,,,,>).MakeGenericType(paramTypes),
                6 => typeof(Action<,,,,,>).MakeGenericType(paramTypes),
                7 => typeof(Action<,,,,,,>).MakeGenericType(paramTypes),
                8 => typeof(Action<,,,,,,,>).MakeGenericType(paramTypes),
                _ => throw new NotSupportedException($"不支持超过 8 个参数的 Action 委托（当前: {paramTypes.Length}）")
            };
        }

        Type[] allTypes = [.. paramTypes, returnType];
        return paramTypes.Length switch
        {
            0 => typeof(Func<>).MakeGenericType(allTypes),
            1 => typeof(Func<,>).MakeGenericType(allTypes),
            2 => typeof(Func<,,>).MakeGenericType(allTypes),
            3 => typeof(Func<,,,>).MakeGenericType(allTypes),
            4 => typeof(Func<,,,,>).MakeGenericType(allTypes),
            5 => typeof(Func<,,,,,>).MakeGenericType(allTypes),
            6 => typeof(Func<,,,,,,>).MakeGenericType(allTypes),
            7 => typeof(Func<,,,,,,,>).MakeGenericType(allTypes),
            8 => typeof(Func<,,,,,,,,>).MakeGenericType(allTypes),
            _ => throw new NotSupportedException($"不支持超过 8 个参数的 Func 委托（当前: {paramTypes.Length}）")
        };
    }

    private static void EnsureReturn(BlockStatement body, ILGenerator il, Type returnType)
    {
        var lastStatement = body.Count > 0 ? body[^1] : null;
        if (lastStatement is ReturnStatement)
        {
            return;
        }

        if (returnType != typeof(void))
        {
            EmitDefaultValue(il, returnType);
        }
        il.Emit(OpCodes.Ret);
    }

    private static void EmitDefaultValue(ILGenerator il, Type type)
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
}
