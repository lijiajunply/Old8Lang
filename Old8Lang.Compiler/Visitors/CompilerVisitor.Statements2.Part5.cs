using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using System.Reflection.Emit;
using Old8Lang.Compiler.Helpers;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AsyncGeneration;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Execution;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using System.Reflection;

namespace Old8Lang.AST.Visitor;

partial class CompilerVisitor
{
    private Dictionary<string, Type> CompileNestedClasses(ClassInit node, LocalManager local)
    {
        var nestedTypes = new Dictionary<string, Type>(StringComparer.Ordinal);
        var template = node.GetTypeTemplate();

        foreach (var memberExpr in EnumerateTemplateMembers(template))
        {
            if (memberExpr is not TypeTemplate nestedTemplate)
            {
                continue;
            }

            var qualifiedName = template.ClassName + "." + nestedTemplate.ClassName;
            if (!local.ClassVar.ContainsKey(qualifiedName))
            {
                var qualifiedTemplate = new TypeTemplate(
                    qualifiedName,
                    nestedTemplate.Variates,
                    nestedTemplate.StaticVariates,
                    nestedTemplate.ParentClassName,
                    nestedTemplate.IsMixin,
                    nestedTemplate.MixinNames,
                    nestedTemplate.ImplementsNames,
                    nestedTemplate.IsInterface,
                    nestedTemplate.IsAbstract,
                    nestedTemplate.GenericParameters,
                    nestedTemplate.ParentGenericTypeParameters,
                    nestedTemplate.Position);

                var nestedInit = ClassInitRuntimeExtensions.CreateForTemplate(qualifiedTemplate);
                nestedInit.Accept(this);
            }

            if (local.ClassVar.TryGetValue(qualifiedName, out var nestedType) && nestedType is Type completedType)
            {
                nestedTypes[nestedTemplate.ClassName] = completedType;
            }
        }

        return nestedTypes;
    }

    /// <summary>
    /// 为泛型类生成一个非泛型的「静态外壳」类型。
    /// </summary>
    /// <remarks>
    /// 泛型类的静态成员属于未特化的类本身：解释器把 <c>Holder.count</c> 解析到同一个
    /// TypeTemplate，两种特化都读写同一份存储。IL 的泛型类只登记模板、不生成类型，
    /// 因此 <c>Holder.count</c> / <c>Holder.bump()</c> 会被当成未声明变量。
    /// 这里为模板生成只含静态字段与静态方法的同名类型，并登记到 <see cref="LocalManager.ClassVar"/>，
    /// 让类名的静态访问和普通类一样解析；特化类型随后复用外壳的静态字段，实现跨特化共享。
    /// 静态成员签名或方法体引用类型参数时（无法在不特化的前提下编译）不生成外壳，退回旧行为。
    /// </remarks>
    private void TryDefineGenericStaticShell(ClassInit node, LocalManager local)
    {
        var template = node.GetTypeTemplate();
        var className = template.ClassName;

        // 没有静态成员就不生成外壳：否则同名非泛型类型会抢占类名解析，
        // 使 Box<T> 这类只有实例方法的泛型类在 'Box(...)' 调用时找不到实例方法。
        if (template.StaticVariates.Count == 0)
        {
            return;
        }

        if (local.ClassVar.ContainsKey(className))
        {
            return;
        }

        if (!GenericStaticMembersAreTypeParameterFree(template))
        {
            return;
        }

        try
        {
            var shellTemplate = new TypeTemplate(
                className,
                new Dictionary<ClassMemberId, LangExpression>(),
                template.StaticVariates,
                null,
                false,
                null,
                null,
                false,
                false,
                null,
                null,
                template.Position);
            var shellInit = ClassInitRuntimeExtensions.CreateForTemplate(shellTemplate);
            shellInit.Accept(this);
        }
        catch (Exception)
        {
            // 外壳只是解析入口；生成失败时撤销登记，让静态成员仍按原路径（经特化类型）处理。
            local.ClassVar.Remove(className);
        }
    }

    /// <summary>
    /// 判断泛型类的静态成员签名是否完全不含类型参数。
    /// </summary>
    private static bool GenericStaticMembersAreTypeParameterFree(TypeTemplate template)
    {
        if (template.GenericParameters is not { Count: > 0 } genericParameters)
        {
            return true;
        }

        var parameterNames = genericParameters.Select(parameter => parameter.Name).ToHashSet(StringComparer.Ordinal);

        bool ReferencesTypeParameter(string? annotation)
        {
            if (string.IsNullOrWhiteSpace(annotation))
            {
                return false;
            }

            var tokens = annotation.Split(
                ['<', '>', ',', '?', '[', ']', '(', ')', '.', ' ', '\t'],
                StringSplitOptions.RemoveEmptyEntries);
            return tokens.Any(parameterNames.Contains);
        }

        foreach (var (memberId, memberExpr) in template.StaticVariates)
        {
            if (ReferencesTypeParameter(memberId.AssumptionType))
            {
                return false;
            }

            if (memberExpr is not FuncLangValue funcValue)
            {
                continue;
            }

            if (ReferencesTypeParameter(funcValue.Id?.AssumptionType))
            {
                return false;
            }

            if (funcValue.Ids is { } parameters &&
                parameters.Any(parameter => ReferencesTypeParameter(parameter.AssumptionType)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 访问 FuncInit 节点（编译器）
    /// </summary>
    public object? VisitFuncInit(FuncInit node)
    {

        // 验证 params 参数的合法性
        node.ValidateParamsParameter();

        // 生成器 / 泛型等提前返回路径也先完成规约绑定与声明合法性校验。
        node.GetFuncValue().EnsureContractsBound();

        // 应用装饰器（如果有）
        // 在 IL 模式下，我们需要在编译时应用装饰器
        // 策略：使用解释器执行装饰器函数，获取包装后的函数，然后编译包装后的函数
        var funcToCompile = node.GetFuncValue();
        if (funcToCompile.Decorators is { Count: > 0 })
        {
            // 需要一个 VariateManager 来执行装饰器
            // 从 LocalManager 的 Interpreter 获取 VariateManager
            if (local.Interpreter?.Manager is not null)
            {
                funcToCompile = FuncInitRuntimeExtensions.ApplyDecoratorsForCompiler(node.GetFuncValue(), local);
            }
            else
            {
                throw new CompilerException("IL 模式下应用装饰器需要解释器上下文", node.Position);
            }
        }

        // 参数/返回类型的推断已由 Compiler.Compile 在整棵程序上完成，
        // 结果通过 local.InferredFunctionParamTypes / InferredFunctionReturnTypes 提供。
        // 这里不再做逐函数推断：局部推断看不到调用点，且会清空共享的约束上下文。

        // 验证函数类型注解完整性（IL 模式要求）；同步生成器返回类型由编译器确定为 IlSyncGenerator
        var isSyncGenerator = ContainsYieldStatement(funcToCompile.BlockStatement);
        if (!isSyncGenerator)
        {
            node.ValidateTypeAnnotations(local);
        }

        // 获取方法的名称
        var methodName = funcToCompile.Id!.IdName;

        // 对于泛型函数，只注册定义，不生成IL
        // 泛型函数的代码生成会在实例化时由 GenericMethodSpecializer 处理
        if (funcToCompile.IsGeneric)
        {
            local.GenericFunctions[methodName] = funcToCompile;
            // 同时也需要注册到 DelegateVar，以便能够被识别为函数（虽然不能直接调用）
            // 但为了避免被当作普通函数调用（没有泛型参数），我们只在 GenericFunctions 中注册
            // FunctionCallExpression 会检查 GenericFunctions
            return null;
        }

        if (funcToCompile.Method is not null)
        {
            local.DelegateVar.Add(methodName, funcToCompile.Method);
            return null;
        }

        // 使用参数的类型注解来确定参数类型
        // 对于 params 参数，类型应该是数组类型（已经是 array<T>）
        var parameterTypes = funcToCompile.Ids!.Select(item =>
        {
            var resolved = item.Accept(new TypeInferenceVisitor(local));
            // 可空值类型形参用 object 承载 null 与已装箱的值；引用可空类型维持原表示。
            return resolved is null ? null : IlReturnTypeHelper.ResolveStorage(resolved, item.AssumptionType);
        }).ToArray();

        // 消费程序级推断得到的参数类型；显式注解与默认值始终优先。
        if (TypeInferenceConfig.Instance.EnableTypeInference &&
            local.InferredFunctionParamTypes.TryGetValue(methodName, out var inferredParameterTypes) &&
            inferredParameterTypes.Length == parameterTypes.Length)
        {
            for (var i = 0; i < parameterTypes.Length; i++)
            {
                var parameterId = funcToCompile.Ids![i];
                if (!string.IsNullOrEmpty(parameterId.AssumptionType) || parameterId.DefaultValue is not null)
                    continue;

                if (inferredParameterTypes[i] is { } inferredParameterType)
                    parameterTypes[i] = inferredParameterType;
            }
        }

        // 创建一个新的LocalManager实例，专门用于函数体的IL生成
        // 这样可以避免函数内部的局部变量与外部的局部变量冲突
        // 但需要保留DelegateVar、ClassVar等全局信息，以便函数内部可以调用其他函数
        var funcLocal = new LocalManager()
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            Globals = local.Globals,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            IsPersistedAssemblyMode = local.IsPersistedAssemblyMode,
            PersistedTypeBuilder = local.PersistedTypeBuilder,
            PersistedGlobalFields = local.PersistedGlobalFields,
            PersistedStaticMethods = local.PersistedStaticMethods,
            GenericSpecializations = local.GenericSpecializations,
            GenericClassSpecializations = local.GenericClassSpecializations,
            GenericClassConstructors = local.GenericClassConstructors,
            GenericClassInitializers = local.GenericClassInitializers,
            OwnBody = funcToCompile.BlockStatement
        };

        funcLocal.InheritLocalVarAnnotations(local);

        // 复制全局信息：委托、类、全局静态类、泛型函数
        foreach (var (key, value) in local.DelegateVar)
        {
            funcLocal.DelegateVar[key] = value;
        }

        foreach (var (key, value) in local.ClassVar)
        {
            funcLocal.ClassVar[key] = value;
        }

        foreach (var (key, value) in local.GlobalStaticClasses)
        {
            funcLocal.GlobalStaticClasses[key] = value;
        }

        foreach (var (key, value) in local.FuncParameters)
        {
            funcLocal.FuncParameters[key] = value;
        }

        foreach (var (key, value) in local.GenericFunctions)
        {
            funcLocal.GenericFunctions[key] = value;
        }

        foreach (var (key, value) in local.GenericClasses)
        {
            funcLocal.GenericClasses[key] = value;
        }

        // 模块别名也在函数体的独立 DynamicMethod 里可见：模块内 `import "./x" as m` 后，
        // 函数体里的 `m.member` 与顶层同口径按该模块自己的导出快照解析。
        foreach (var alias in local.ModuleAliases)
        {
            funcLocal.ModuleAliases.Add(alias);
        }

        foreach (var (alias, exports) in local.ModuleAliasExports)
        {
            funcLocal.ModuleAliasExports[alias] = exports;
        }

        // 先处理参数，将它们添加到funcLocal中，这样GetItemType才能正确推断返回类型
        for (var i = 0; i < funcToCompile.Ids!.Count; i++)
        {
            var id = funcToCompile.Ids[i];
            if (id.IdName == "_") continue; // `_` 形参是弃元，不建立绑定也不参与推断
            var paramType = parameterTypes[i];
            // 创建一个临时的LocalBuilder来表示参数
            // 注意：这里我们不能使用真正的LocalBuilder，因为还没有创建ILGenerator
            // 所以我们使用一个占位符，稍后会替换
            funcLocal.LocalVarTypes[id.IdName] = paramType!;
            var annotation = id.AssumptionType;
            if (!string.IsNullOrWhiteSpace(annotation))
            {
                var resolvedAnnotation = local.CurrentGenericTypeResolver?.ResolveAnnotation(annotation) ?? annotation;
                funcLocal.LocalVarAnnotations[id.IdName] = resolvedAnnotation;
                funcLocal.LogicalVarTypes[id.IdName] =
                    ResolveAnnotationTypeInfo(resolvedAnnotation, local) ??
                    ClrTypeLowering.FromClrType(paramType);
            }
            else
            {
                funcLocal.LogicalVarTypes[id.IdName] = ClrTypeLowering.FromClrType(paramType);
            }
        }

        // 优先使用显式声明的返回类型
        // 如果类型注解存在但OutputType返回null/object，则仍尝试推断（用于兼容性）
        var returnType = funcToCompile.Id?.Accept(new TypeInferenceVisitor(local));
        var hasExplicitReturnType = !string.IsNullOrEmpty(funcToCompile.Id?.AssumptionType);
        if (!hasExplicitReturnType &&
            TypeInferenceConfig.Instance.EnableTypeInference &&
            local.InferredFunctionReturnTypes.TryGetValue(methodName, out var inferredReturnType))
        {
            // 程序级推断合并了所有 return 分支，比 GetItemType 只看第一个 return 更准确。
            returnType = inferredReturnType;
        }
        else if (returnType is null || returnType == typeof(object))
        {
            // 如果OutputType无法解析，尝试从函数体推断
            returnType = FuncLangValue.GetItemType(funcToCompile.BlockStatement, funcLocal);
        }

        // int? / bool? 等可空值类型返回没有 CLR 载体，改用 object 承载 null，
        // 否则 return null 会在返回路径对空引用 unbox.any 而抛 NRE。
        returnType = IlReturnTypeHelper.Resolve(funcToCompile.Id, returnType);

        // 同步生成器函数：返回 IlSyncGenerator（惰性状态机）
        if (isSyncGenerator)
        {
            returnType = typeof(IlSyncGenerator);
        }

        // 装饰器应用后的函数体是解释器里构造的 wrapper 闭包（自由变量不在当前
        // IL 作用域），直接编译会解析不到被装饰函数。这里改为生成转发委托：
        // 运行期按名字调用解释器管理器里已装饰好的函数。
        // 装饰器可以改变返回值类型（例如 int -> string），因此非 void 转发委托统一返回 object。
        if (node.GetFuncValue().Decorators is { Count: > 0 })
        {
            var forwarderReturnType = returnType == typeof(void) ? typeof(void) : typeof(object);
            var forwarder = new DynamicMethod(
                methodName,
                forwarderReturnType,
                parameterTypes!,
                true);

            var forwarderIl = forwarder.GetILGenerator();
            forwarderIl.Emit(OpCodes.Ldstr, methodName);
            forwarderIl.Emit(OpCodes.Ldc_I4, parameterTypes!.Length);
            forwarderIl.Emit(OpCodes.Newarr, typeof(object));
            for (var index = 0; index < parameterTypes.Length; index++)
            {
                forwarderIl.Emit(OpCodes.Dup);
                forwarderIl.Emit(OpCodes.Ldc_I4, index);
                forwarderIl.Emit(OpCodes.Ldarg, index);
                var parameterType = parameterTypes[index]!;
                if (parameterType.IsValueType)
                {
                    forwarderIl.Emit(OpCodes.Box, parameterType);
                }

                forwarderIl.Emit(OpCodes.Stelem_Ref);
            }

            forwarderIl.Emit(OpCodes.Call,
                typeof(IlRuntimeFunctions).GetMethod(nameof(IlRuntimeFunctions.InvokeByName))!);

            if (forwarderReturnType == typeof(void))
            {
                forwarderIl.Emit(OpCodes.Pop);
            }

            forwarderIl.Emit(OpCodes.Ret);

            var forwarderKey = methodName;
            if (funcToCompile.Ids is not null)
            {
                forwarderKey = $"{methodName}${string.Join("_", parameterTypes.Select(t => t!.Name))}";
            }

            RegisterFunctionBinding(local, forwarderKey, forwarder);
            if (funcToCompile.Ids is not null)
            {
                RegisterFunctionParameters(local, forwarderKey, funcToCompile.Ids);
            }

            RegisterCompiledFunctionReflection(forwarder, methodName, funcToCompile);

            return null;
        }

        // 嵌套具名函数引用外层局部变量/形参：独立 DynamicMethod 看不到这些绑定，
        // 函数体内会解析失败（R10）。与 lambda 一致改为闭包编译，并把委托绑定到
        // 当前局部槽位，调用点沿用已有的局部委托直调路径。
        if (!isSyncGenerator &&
            !local.IsTopLevelScope &&
            local.AsyncStateMachineGenerator is null &&
            TryEmitNamedFunctionClosure(ilGenerator, local, funcToCompile, methodName, parameterTypes))
        {
            return null;
        }

        // 【修复递归调用】在编译函数体之前，先将函数注册到 DelegateVar
        // 这样递归调用时就能找到自己的方法引用
        var delegateKey = methodName;
        if (funcToCompile.Ids is not null)
        {
            var paramTypeNames = string.Join("_", parameterTypes!.Select(t => t!.Name));
            delegateKey = $"{methodName}${paramTypeNames}";
        }

        // 定义新的方法（持久化模式下定义在 PersistedTypeBuilder 上作为 public static 方法）
        System.Reflection.MethodInfo compiledFuncMethod;
        ILGenerator methodIl;
        if (local.IsPersistedAssemblyMode && local.PersistedTypeBuilder is not null)
        {
            var methodBuilder = local.PersistedTypeBuilder.DefineMethod(
                methodName,
                System.Reflection.MethodAttributes.Public | System.Reflection.MethodAttributes.Static,
                returnType,
                parameterTypes!);
            compiledFuncMethod = methodBuilder;
            methodIl = methodBuilder.GetILGenerator(64 * 1024);
            local.PersistedStaticMethods[delegateKey] = methodBuilder;
        }
        else
        {
            var dynamicMethod = new DynamicMethod(
                methodName,
                returnType,
                parameterTypes!,
                true
            );
            IlDebugMap.Current?.RegisterMethod(dynamicMethod);
            compiledFuncMethod = dynamicMethod;
            methodIl = dynamicMethod.GetILGenerator();
        }

        // 先注册到 local.DelegateVar（外部作用域）
        RegisterFunctionBinding(local, delegateKey, compiledFuncMethod);

        // 登记函数反射元数据：IL 模式把函数当值传给 GetFunctionInfo 时按 MethodInfo 还原名称/形参。
        RegisterCompiledFunctionReflection(compiledFuncMethod, methodName, funcToCompile);

        // 同时注册到 funcLocal.DelegateVar（函数内部作用域），支持递归调用
        funcLocal.DelegateVar.TryAdd(delegateKey, compiledFuncMethod);

        // 对于泛型函数，也需要注册基础版本
        if (funcToCompile.IsGeneric)
        {
            RegisterFunctionBinding(local, methodName, compiledFuncMethod);
            funcLocal.DelegateVar.TryAdd(methodName, compiledFuncMethod);
            local.GenericFunctions[methodName] = funcToCompile;
        }

        // 清空funcLocal
        funcLocal.LocalVar.Clear();

        if (isSyncGenerator)
        {
            for (var i = 0; i < funcToCompile.Ids!.Count; i++)
            {
                var id = funcToCompile.Ids[i];
                if (id.IdName == "_") continue; // `_` 形参是弃元，不建立局部变量
                var paramType = parameterTypes[i];
                var localVar = methodIl.DeclareLocal(paramType!);
                funcLocal.AddLocalVar(id.IdName, localVar);
                methodIl.Emit(OpCodes.Ldarg, i);
                methodIl.Emit(OpCodes.Stloc, localVar);
            }

            funcToCompile.GenerateSyncGeneratorMethodBody(methodIl, funcLocal);

            if (funcToCompile.Ids is not null)
            {
                RegisterFunctionParameters(local, delegateKey, funcToCompile.Ids);
            }

            return null;
        }

        // 处理参数：注册到 ArgumentIndices，不生成 IL 副本；`_` 形参是弃元，不注册。
        for (var i = 0; i < funcToCompile.Ids!.Count; i++)
        {
            var id = funcToCompile.Ids[i];
            if (id.IdName == "_") continue;
            // 记录参数索引
            funcLocal.ArgumentIndices[id.IdName] = i;
        }

        // 可删除的形参在函数入口视为有效；后续赋值与删除会更新标志位。
        foreach (var argumentName in funcLocal.ArgumentIndices.Keys)
        {
            funcLocal.EmitMarkDeletionFlagValid(methodIl, argumentName);
        }

        // 为支持defer，使用try-finally包装函数体
        // 声明返回值局部变量（如果需要）
        funcLocal.ReturnTypeAnnotation = funcToCompile.Id?.AssumptionType?.Trim();
        if (returnType != typeof(void))
        {
            funcLocal.ReturnValueLocal = methodIl.DeclareLocal(returnType);
        }

        // 创建函数结束标签
        var endLabel = methodIl.DefineLabel();
        funcLocal.ReturnLabel = endLabel;

        // 规约入口检查：快照规约引用的标量形参，在进入函数体前检查 requires。
        funcToCompile.EnsureContractsBound();
        var functionContract = funcToCompile.Contract;
        var ownerContract = funcToCompile.OwnerContract;
        Dictionary<int, LocalBuilder>? contractSnapshots = null;
        Action<ILGenerator>? contractLoadThis = null;
        Func<string, FieldInfo?>? contractResolveField = null;
        if (functionContract is not null || ownerContract is not null)
        {
            if (ownerContract is not null || functionContract is { HasImplicitThis: true })
            {
                contractLoadThis = il => il.Emit(OpCodes.Ldarg_0);
                contractResolveField = name =>
                    funcLocal.FieldVar.TryGetValue(name, out var field) ? field : null;
            }

            if (functionContract is not null)
            {
                contractSnapshots = Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitParameterSnapshots(
                    methodIl, functionContract,
                    index => il => il.Emit(OpCodes.Ldarg, index));
            }

            Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitEntryChecks(
                methodIl, functionContract, ownerContract, contractSnapshots,
                contractLoadThis, contractResolveField,
                isConstructor: functionContract?.IsConstructor ?? false);
        }

        // 开始 try-finally 块
        methodIl.BeginExceptionBlock();
        // 纯计算函数（无 try/throw）保持无分配入口：不登记调用帧，避免每次调用分配。
        var functionScopeLocal = ErrorSyntaxScanner.ContainsTryOrThrow(funcToCompile.BlockStatement)
            ? LangErrorBridge.EmitBeginFunctionScope(methodIl,
                funcToCompile.Id?.IdName ?? methodName, funcToCompile.Position)
            : LangErrorBridge.EmitBeginFunctionScope(methodIl);

        // --perf 时在函数入口记录一次函数级采样（退出在 finally 中配对，异常路径也会执行）。
        if (Old8Lang.Compiler.IlCompilerOptions.FunctionProfilingEnabled)
        {
            methodIl.Emit(OpCodes.Ldstr, methodName);
            methodIl.Emit(OpCodes.Call,
                typeof(Old8Lang.Compiler.IlFunctionProfiler).GetMethod(nameof(Old8Lang.Compiler.IlFunctionProfiler.Enter))!);
        }

        // 生成方法体的 IL 代码
        funcLocal.CatchAssignedVariables.UnionWith(CatchAssignmentScanner.Collect(funcToCompile.BlockStatement));
        funcToCompile.BlockStatement.Accept(new CompilerVisitor(methodIl, funcLocal));

        // 检查函数体的最后一个语句是否是 ReturnStatement
        var lastStatement = funcToCompile.BlockStatement.Count > 0
            ? funcToCompile.BlockStatement[^1]
            : null;

        // 如果最后一个语句不是 ReturnStatement，提供默认返回值
        if (lastStatement is not ReturnStatement)
        {
            if (returnType != typeof(void))
            {
                // 为有返回值的函数提供默认值并存储到ReturnValueLocal
                if (returnType.IsValueType)
                {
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
                        var defaultLocal = methodIl.DeclareLocal(returnType);
                        methodIl.Emit(OpCodes.Ldloca, defaultLocal);
                        methodIl.Emit(OpCodes.Initobj, returnType);
                        methodIl.Emit(OpCodes.Ldloc, defaultLocal);
                    }
                }
                else
                {
                    methodIl.Emit(OpCodes.Ldnull);
                }

                methodIl.Emit(OpCodes.Stloc, funcLocal.ReturnValueLocal!);
            }

            methodIl.Emit(OpCodes.Leave, endLabel);
        }

        // Finally 块：执行 defer 语句
        methodIl.BeginFinallyBlock();
        funcLocal.IsInFinallyBlock = true;
        funcLocal.GenerateDeferIL(methodIl);
        funcLocal.IsInFinallyBlock = false;
        LangErrorBridge.EmitDisposeFunctionScope(methodIl, functionScopeLocal);

        // 与入口的 Enter 配对：正常返回与异常展开都会经过 finally。
        if (Old8Lang.Compiler.IlCompilerOptions.FunctionProfilingEnabled)
        {
            methodIl.Emit(OpCodes.Call,
                typeof(Old8Lang.Compiler.IlFunctionProfiler).GetMethod(nameof(Old8Lang.Compiler.IlFunctionProfiler.Exit))!);
        }

        methodIl.EndExceptionBlock();

        // 标记函数结束位置
        methodIl.MarkLabel(endLabel);

        // 规约出口检查：所有正常返回与 finally 完成后、加载返回值前检查 ensures / 类型不变量。
        if (functionContract is not null || ownerContract is not null)
        {
            Action<ILGenerator>? loadResult = functionContract is { HasResultValue: true } && funcLocal.ReturnValueLocal is not null
                ? il => Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitLoadLocalScalar(
                    il, funcLocal.ReturnValueLocal, functionContract.ReturnKind)
                : null;
            Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitExitChecks(
                methodIl, functionContract, ownerContract, contractSnapshots,
                loadResult, contractLoadThis, contractResolveField);
        }

        // 加载返回值并返回
        if (returnType != typeof(void))
        {
            methodIl.Emit(OpCodes.Ldloc, funcLocal.ReturnValueLocal!);
        }

        methodIl.Emit(OpCodes.Ret);

        // 注意：函数已经在编译函数体之前注册到 DelegateVar（第160-181行）
        // 这里只需要存储函数的参数列表信息，用于支持默认参数
        if (funcToCompile.Ids is not null)
        {
            RegisterFunctionParameters(local, delegateKey, funcToCompile.Ids);

            // 对于泛型函数，也存储基础版本的参数信息
            if (funcToCompile.IsGeneric)
            {
                RegisterFunctionParameters(local, methodName, funcToCompile.Ids);
            }
        }
    
    
        return null;
    }

} 
