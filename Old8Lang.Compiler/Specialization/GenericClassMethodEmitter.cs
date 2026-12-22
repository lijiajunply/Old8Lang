using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;

namespace Old8Lang.Compiler.Specialization;

/// <summary>泛型类特化的方法声明与 IL 方法体发射辅助。</summary>
internal static class GenericClassMethodEmitter
{
    /// <summary>
    /// 声明实例方法并预登记到 BuildingClassMethods；方法体在全部方法声明完成后生成。
    /// </summary>
    internal static List<GenericClassSpecializer.SpecializedMethodDeclaration> DeclareInstanceMethods(
        TypeTemplate typeTemplate,
        TypeBuilder typeBuilder,
        GenericTypeResolver resolver,
        LocalManager local,
        Dictionary<string, FieldBuilder> fieldMap,
        Dictionary<string, FieldInfo> staticFieldMap)
    {
        var declared = new List<GenericClassSpecializer.SpecializedMethodDeclaration>();

        foreach (var (memberId, memberExpr) in typeTemplate.Variates.OrderBy(pair => pair.Key.IdName == "init" ? 0 : 1))
        {
            if (memberExpr is not FuncLangValue funcValue)
                continue;

            var parameterTypes = resolver.ResolveParameterTypes(funcValue.Ids!);
            var parameterNames = funcValue.Ids?.Select(id => id.IdName).ToArray() ?? [];
            var returnType = ResolveMethodReturnType(
                typeTemplate, funcValue, resolver, typeBuilder, local, fieldMap, staticFieldMap, parameterTypes);

            // 与普通类的 DefineMethods 一致：特化类的实例方法也必须是 virtual（不带 NewSlot）。
            // 否则同签名重写父类方法时 CLR 不会占同一虚表槽位，父类方法体内的
            // this.method()/裸名调用（callvirt 到父类槽位）会静态跑到父类实现上，
            // 而解释器/VM 按运行期接收者分派（批次 43）。
            var methodAttributes = MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig;

            var methodBuilder = typeBuilder.DefineMethod(
                memberId.IdName,
                methodAttributes,
                returnType,
                parameterTypes);

            for (var i = 0; i < parameterNames.Length; i++)
            {
                // 带默认值的形参标记 Optional，使运行期反射能识别必需参数。
                var parameterAttributes = funcValue.Ids is not null && i < funcValue.Ids.Count &&
                                          funcValue.Ids[i].DefaultValue is not null
                    ? ParameterAttributes.Optional
                    : ParameterAttributes.None;
                methodBuilder.DefineParameter(i + 1, parameterAttributes, parameterNames[i]);
            }

            local.RegisterBuildingClassMethod(typeBuilder, new PendingClassMethod(
                methodBuilder,
                memberId.IdName,
                parameterTypes,
                parameterNames,
                returnType,
                IsStatic: false));

            local.RegisterClassMethodDefaults(typeBuilder, new ClassMethodDefaults(
                memberId.IdName,
                funcValue.Ids?.Select(param => param.DefaultValue).ToArray() ?? [],
                IsStatic: false));

            if (memberId.IdName == "init")
            {
                local.GenericClassInitializers[typeBuilder] = methodBuilder;
            }

            declared.Add(new GenericClassSpecializer.SpecializedMethodDeclaration(funcValue, methodBuilder, parameterTypes, returnType));
        }

        return declared;
    }

    /// <summary>
    /// 生成已声明的实例方法体。
    /// </summary>
    internal static void GenerateInstanceMethodBodies(
        TypeTemplate typeTemplate,
        List<GenericClassSpecializer.SpecializedMethodDeclaration> declared,
        TypeBuilder typeBuilder,
        GenericTypeResolver resolver,
        LocalManager local,
        Dictionary<string, FieldBuilder> fieldMap,
        Dictionary<string, FieldInfo> staticFieldMap)
    {
        foreach (var (funcValue, methodBuilder, parameterTypes, returnType) in declared)
        {
            var methodIL = methodBuilder.GetILGenerator();
            var methodLocal = CreateMethodLocalManager(local, resolver, typeBuilder, fieldMap, staticFieldMap,
                currentTypeTemplate: typeTemplate);
            GenerateMethodBody(funcValue, methodIL, methodLocal, parameterTypes, returnType);

            if (AST.Statement.ClassConstructorAndInterfaceEmitter.OperatorNames.Contains(methodBuilder.Name))
            {
                AST.Statement.ClassConstructorAndInterfaceEmitter.GenerateOperatorBridge(
                    typeBuilder, methodBuilder.Name, methodBuilder, parameterTypes, returnType);
            }
        }
    }

    /// <summary>
    /// 生成泛型特化类型的静态方法。泛型模板把这类成员保存在 StaticVariates，
    /// 必须与普通类的静态成员一样生成真正的 CLR static 方法。
    /// </summary>
    internal static List<GenericClassSpecializer.SpecializedMethodDeclaration> DeclareStaticMethods(
        TypeTemplate typeTemplate,
        TypeBuilder typeBuilder,
        GenericTypeResolver resolver,
        LocalManager local,
        Dictionary<string, FieldBuilder> fieldMap,
        Dictionary<string, FieldInfo> staticFieldMap)
    {
        var declared = new List<GenericClassSpecializer.SpecializedMethodDeclaration>();

        foreach (var (memberId, memberExpr) in typeTemplate.StaticVariates)
        {
            if (memberExpr is not FuncLangValue funcValue)
            {
                continue;
            }

            var parameterTypes = resolver.ResolveParameterTypes(funcValue.Ids!);
            var parameterNames = funcValue.Ids?.Select(id => id.IdName).ToArray() ?? [];
            var returnType = ResolveMethodReturnType(
                typeTemplate, funcValue, resolver, typeBuilder, local, fieldMap, staticFieldMap, parameterTypes);
            var methodBuilder = typeBuilder.DefineMethod(
                memberId.IdName,
                MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
                returnType,
                parameterTypes);

            for (var i = 0; i < parameterNames.Length; i++)
            {
                // 带默认值的形参标记 Optional，使运行期反射能识别必需参数。
                var parameterAttributes = funcValue.Ids is not null && i < funcValue.Ids.Count &&
                                          funcValue.Ids[i].DefaultValue is not null
                    ? ParameterAttributes.Optional
                    : ParameterAttributes.None;
                methodBuilder.DefineParameter(i + 1, parameterAttributes, parameterNames[i]);
            }

            local.RegisterBuildingClassMethod(typeBuilder, new PendingClassMethod(
                methodBuilder,
                memberId.IdName,
                parameterTypes,
                parameterNames,
                returnType,
                IsStatic: true));

            local.RegisterClassMethodDefaults(typeBuilder, new ClassMethodDefaults(
                memberId.IdName,
                funcValue.Ids?.Select(param => param.DefaultValue).ToArray() ?? [],
                IsStatic: true));

            declared.Add(new GenericClassSpecializer.SpecializedMethodDeclaration(funcValue, methodBuilder, parameterTypes, returnType));
        }

        return declared;
    }

    /// <summary>
    /// 生成已声明的静态方法体。
    /// </summary>
    internal static void GenerateStaticMethodBodies(
        TypeTemplate typeTemplate,
        List<GenericClassSpecializer.SpecializedMethodDeclaration> declared,
        TypeBuilder typeBuilder,
        GenericTypeResolver resolver,
        LocalManager local,
        Dictionary<string, FieldBuilder> fieldMap,
        Dictionary<string, FieldInfo> staticFieldMap)
    {
        foreach (var (funcValue, methodBuilder, parameterTypes, returnType) in declared)
        {
            var methodLocal = CreateMethodLocalManager(local, resolver, typeBuilder, fieldMap, staticFieldMap,
                currentTypeTemplate: typeTemplate);
            GenerateMethodBody(funcValue, methodBuilder.GetILGenerator(), methodLocal,
                parameterTypes, returnType, isStatic: true);
        }
    }

    /// <summary>
    /// 计算特化方法的 CLR 返回类型。
    /// </summary>
    /// <remarks>
    /// 有显式 <c>-&gt; T</c> 注解时按注解解析；缺少注解时按函数体 return 表达式推断，
    /// 与普通类 <c>DefineMethods</c> 的规则一致。若不推断而按「无注解即 void」处理，
    /// 方法体内 return 的值会被丢弃，调用点也会被当成无返回值表达式拒绝。
    /// </remarks>
    internal static Type ResolveMethodReturnType(
        TypeTemplate typeTemplate,
        FuncLangValue funcValue,
        GenericTypeResolver resolver,
        TypeBuilder typeBuilder,
        LocalManager local,
        Dictionary<string, FieldBuilder> fieldMap,
        Dictionary<string, FieldInfo>? staticFieldMap,
        Type[] parameterTypes)
    {
        var annotation = funcValue.Id?.AssumptionType;
        if (!string.IsNullOrWhiteSpace(annotation))
        {
            return AST.Statement.IlReturnTypeHelper.Resolve(
                funcValue.Id,
                resolver.ResolveReturnType(annotation));
        }

        var methodLocal = CreateMethodLocalManager(local, resolver, typeBuilder, fieldMap, staticFieldMap,
            currentTypeTemplate: typeTemplate);
        if (funcValue.Ids is not null)
        {
            for (var i = 0; i < funcValue.Ids.Count && i < parameterTypes.Length; i++)
            {
                methodLocal.LocalVarTypes[funcValue.Ids[i].IdName] = parameterTypes[i];
            }
        }

        return FuncReturnTypeInferenceHelper.GetItemType(funcValue.BlockStatement, methodLocal);
    }

    /// <summary>
    /// 创建方法的局部管理器
    /// </summary>
    internal static LocalManager CreateMethodLocalManager(
        LocalManager local,
        GenericTypeResolver resolver,
        TypeBuilder typeBuilder,
        Dictionary<string, FieldBuilder> fieldMap,
        Dictionary<string, FieldInfo>? staticFieldMap = null,
        TypeTemplate? currentTypeTemplate = null)
    {
        var methodLocal = new LocalManager
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            GenericClassSpecializations = local.GenericClassSpecializations,
            GenericClassConstructors = local.GenericClassConstructors,
            GenericClassInitializers = local.GenericClassInitializers,
            BuildingClassMethods = local.BuildingClassMethods,
            CurrentGenericTypeResolver = resolver,
            InClassEnv = typeBuilder,
            Globals = local.Globals
        };

        // 复制全局信息
        foreach (var (key, value) in local.DelegateVar)
            methodLocal.DelegateVar[key] = value;
        foreach (var (key, value) in local.ClassVar)
            methodLocal.ClassVar[key] = value;
        foreach (var (key, value) in local.GlobalStaticClasses)
            methodLocal.GlobalStaticClasses[key] = value;
        foreach (var (key, value) in local.GenericFunctions)
            methodLocal.GenericFunctions[key] = value;
        foreach (var (key, value) in local.GenericClasses)
            methodLocal.GenericClasses[key] = value;
        // 特化方法体（如 union 标签的合成工厂 `Box<T>.Tag(...)`）里的裸泛型类名
        // 必须绑定到正在特化的模板；别名导入后根 local 的同名表项可能已被后导入模块覆盖。
        if (currentTypeTemplate is not null)
            methodLocal.GenericClasses[currentTypeTemplate.ClassName] = currentTypeTemplate;
        foreach (var alias in local.ModuleAliases)
            methodLocal.ModuleAliases.Add(alias);
        foreach (var (alias, exports) in local.ModuleAliasExports)
            methodLocal.ModuleAliasExports[alias] = exports;

        // 添加字段信息
        foreach (var (fieldName, fieldBuilder) in fieldMap)
            methodLocal.FieldVar[fieldName] = fieldBuilder;
        // 外壳的静态字段（this.count / 非限定访问要按静态字段发射 ldsfld/stsfld）
        if (staticFieldMap is not null)
        {
            foreach (var (fieldName, field) in staticFieldMap)
                methodLocal.FieldVar.TryAdd(fieldName, field);
        }

        // 获取父类字段
        if (typeBuilder.BaseType != null && typeBuilder.BaseType != typeof(object))
        {
            var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var parentFields = typeBuilder.BaseType.GetFields(flags);
            foreach (var field in parentFields)
            {
                methodLocal.FieldVar.TryAdd(field.Name, field);
            }
        }

        return methodLocal;
    }

    /// <summary>
    /// 生成方法体
    /// </summary>
    internal static void GenerateMethodBody(
        FuncLangValue funcValue,
        ILGenerator methodIL,
        LocalManager methodLocal,
        Type[] parameterTypes,
        Type returnType,
        bool isStatic = false)
    {
        methodLocal.ReturnTypeAnnotation = methodLocal.CurrentGenericTypeResolver is not null
            ? methodLocal.CurrentGenericTypeResolver.ResolveReturnTypeAnnotation(funcValue.Id?.AssumptionType)
            : funcValue.Id?.AssumptionType?.Trim();
        if (returnType != typeof(void))
        {
            methodLocal.ReturnValueLocal = methodIL.DeclareLocal(returnType);
        }

        // 处理参数：为方法创建参数局部变量
        // 实例方法的参数索引从 1 开始（0 是 this）；静态方法从 0 开始。
        int paramIndex = isStatic ? 0 : 1;
        if (funcValue.Ids is not null)
        {
            for (var i = 0; i < funcValue.Ids.Count; i++)
            {
                var id = funcValue.Ids[i];
                var paramType = parameterTypes[i];
                var localVar = methodIL.DeclareLocal(paramType);

                // 加载参数并存储到局部变量
                methodIL.Emit(OpCodes.Ldarg, paramIndex);
                methodIL.Emit(OpCodes.Stloc, localVar);

                // 将参数添加到LocalManager中
                methodLocal.AddLocalVar(id.IdName, localVar);

                paramIndex++;
            }
        }

        // 方法体包一层 try/finally：隔离调用者异常处理器并统一用 Leave 汇合返回。
        var endLabel = methodIL.DefineLabel();
        methodLocal.ReturnLabel = endLabel;
        methodIL.BeginExceptionBlock();
        // 纯计算方法（无 try/throw）保持无分配入口：不登记调用帧，避免每次调用分配。
        var functionScopeLocal = ErrorSyntaxScanner.ContainsTryOrThrow(funcValue.BlockStatement)
            ? LangErrorBridge.EmitBeginFunctionScope(methodIL,
                funcValue.Id?.IdName ?? "anonymous", funcValue.Position)
            : LangErrorBridge.EmitBeginFunctionScope(methodIL);

        var isInstanceInit = !isStatic && funcValue.Id?.IdName == "init";
        if (isInstanceInit)
            methodIL.BeginExceptionBlock();

        // 生成方法体的IL代码
        funcValue.BlockStatement.Accept(RuntimeVisitors.CreateCompiler(methodIL, methodLocal));

        // 检查方法体的最后一个语句是否是 ReturnStatement
        var lastStatement = funcValue.BlockStatement.Count > 0
            ? funcValue.BlockStatement[^1]
            : null;

        if (lastStatement is not AST.Statement.ReturnStatement)
        {
            if (methodLocal.ReturnValueLocal is not null)
            {
                GenericIlEmitHelpers.EmitDefaultValue(methodIL, returnType);
                methodIL.Emit(OpCodes.Stloc, methodLocal.ReturnValueLocal);
            }

            methodIL.Emit(OpCodes.Leave, endLabel);
        }

        if (isInstanceInit)
        {
            methodIL.BeginCatchBlock(typeof(Exception));
            methodIL.Emit(OpCodes.Ldarg_0);
            methodIL.Emit(OpCodes.Call,
                typeof(PropertyInitGuard).GetMethod(
                    nameof(PropertyInitGuard.End))!);
            methodIL.Emit(OpCodes.Rethrow);
            methodIL.EndExceptionBlock();
        }

        methodIL.BeginFinallyBlock();
        LangErrorBridge.EmitDisposeFunctionScope(methodIL, functionScopeLocal);
        methodIL.EndExceptionBlock();

        methodIL.MarkLabel(endLabel);
        if (returnType != typeof(void))
        {
            methodIL.Emit(OpCodes.Ldloc, methodLocal.ReturnValueLocal!);
        }

        methodIL.Emit(OpCodes.Ret);
    }
}
