using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;

namespace Old8Lang.Compiler.Specialization;

/// <summary>
/// 泛型类特化器，用于为泛型类创建具体的类型特化版本
/// </summary>
public static class GenericClassSpecializer
{
    /// <summary>
    /// 为泛型类创建特化版本
    /// </summary>
    /// <param name="typeTemplate">泛型类模板</param>
    /// <param name="typeArguments">类型参数映射（泛型参数名 -> 具体类型）</param>
    /// <param name="local">局部管理器</param>
    /// <returns>特化后的Type</returns>
    public static Type CreateSpecialization(
        TypeTemplate typeTemplate,
        Dictionary<string, Type> typeArguments,
        LocalManager local)
    {
        if (!typeTemplate.IsGeneric || typeTemplate.GenericParameters is null)
        {
            throw new ArgumentException("类必须是泛型类");
        }

        // 构建特化键。union 的声明身份来自源文件位置，同名但不同模块/文件的
        // 声明必须各自缓存并生成独立 CLR 类型，否则标签身份会串用。
        var typeArgNames = typeTemplate.GenericParameters
            .Select(p => typeArguments.TryGetValue(p.Name, out var type) ? type.Name : "Object")
            .ToArray();
        var identitySuffix = BuildIdentitySuffix(typeTemplate);
        var specializationKey = $"{typeTemplate.ClassName}${string.Join("_", typeArgNames)}{identitySuffix}";

        // 检查是否已经存在特化
        if (local.GenericClassSpecializations.TryGetValue(specializationKey, out var existingType))
        {
            return existingType;
        }

        // 确保有动态模块
        local.EnsureDynamicModule();

        // 创建类型解析器
        var resolver = new GenericTypeResolver(typeArguments, local, local.Interpreter,
            currentTemplate: typeTemplate);

        // 验证泛型约束（使用新的约束验证器）
        if (typeTemplate.GenericParameters != null)
        {
            foreach (var param in typeTemplate.GenericParameters)
            {
                if (typeArguments.TryGetValue(param.Name, out var actualType))
                {
                    var validationResult = GenericConstraintValidator.ValidateWithDotNetType(
                        param,
                        actualType,
                        typeArguments,
                        local.Interpreter?.Manager);

                    if (!validationResult.IsValid)
                    {
                        throw new TypeError(typeTemplate.Position, validationResult.ErrorMessage ?? "类型参数不满足泛型约束");
                    }
                }
            }
        }

        // 解析父类（无显式父类时默认继承 LangObject，以支持运算符重载）
        Type parentType = typeof(Runtime.LangObject);
        if (!string.IsNullOrEmpty(typeTemplate.ParentClassName))
        {
            var parentName = typeTemplate.ParentClassName;

            // 1. 查找父类 TypeTemplate
            TypeTemplate? parentTemplate = null;
            if (local.GenericClasses.TryGetValue(parentName, out var pTemp))
            {
                parentTemplate = pTemp;
            }
            // 2. 如果是泛型类模板，需要特化
            if (parentTemplate is { IsGeneric: true })
            {
                // 构建父类的类型参数映射：写出的实参按位置绑定到父类参数，
                // 缺少实参的类型参数按动态类型处理（object 特化）。
                // 非泛型子类继承裸泛型父类的入口不经过本类特化，
                // 但这里仍保持同一条规则，供省略实参的泛型子类（class C<T> extends Box 之外
                // 的实参个数不足形态）使用。
                var parentParameters = parentTemplate.GenericParameters!;
                var declaredArguments = typeTemplate.ParentGenericTypeParameters;
                var parentTypeArgs = new Dictionary<string, Type>();

                for (var i = 0; i < parentParameters.Count; i++)
                {
                    var paramName = parentParameters[i].Name;
                    if (declaredArguments is not null && i < declaredArguments.Count)
                    {
                        var argName = declaredArguments[i];

                        // 解析 argName
                        // 优先从当前类的 typeArguments 查找（T -> int）
                        parentTypeArgs[paramName] = typeArguments.TryGetValue(argName, out var t)
                            ? t
                            // 尝试作为具体类型解析
                            : resolver.ResolveType(argName);
                    }
                    else
                    {
                        // 未绑定类型参数：按动态类型处理
                        parentTypeArgs[paramName] = typeof(object);
                    }
                }

                // 递归特化父类
                parentType = CreateSpecialization(parentTemplate, parentTypeArgs, local);
            }
            // 3. 检查是否是已编译的类
            else if (local.ClassVar.TryGetValue(parentName, out var pType))
            {
                parentType = pType;
            }
        }

        // 创建特化的类类型
        var typeBuilder = local.DynamicModule.DefineType(
            $"{typeTemplate.ClassName}_{string.Join("_", typeArgNames)}{identitySuffix}",
            TypeAttributes.Public | TypeAttributes.Class,
            parentType);

        // 缓存特化类型（提前缓存以支持递归引用）
        local.GenericClassSpecializations[specializationKey] = typeBuilder;
        Type? specializedType = null;

        try
        {
            // 生成类的字段和方法
            GenerateSpecializedClassMembers(typeTemplate, typeBuilder, resolver, local);

            // 创建类型并将缓存更新为最终类型。
            var unionTypeArguments = typeTemplate.IsUnion
                ? typeTemplate.GenericParameters?
                    .Select(parameter => typeArguments.TryGetValue(parameter.Name, out var actualType)
                        ? actualType.Name
                        : "object")
                    .ToArray() ?? []
                : [];
            IReadOnlyList<AST.Statement.UnionTagSyntax> unionTags = typeTemplate.UnionTags;
            if (typeTemplate.IsUnion && typeTemplate.GenericParameters is { Count: > 0 } unionParameters)
            {
                var tagTypeMapping = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var parameter in unionParameters)
                {
                    if (typeArguments.TryGetValue(parameter.Name, out var actualType))
                    {
                        tagTypeMapping[parameter.Name] =
                            Execution.UnionRuntime.NormalizeTypeArgumentName(
                                Runtime.VMReflectionHelper.DescribeTypeName(actualType));
                    }
                }

                unionTags = typeTemplate.UnionTags
                    .Select(tag => new AST.Statement.UnionTagSyntax(
                        tag.Name,
                        tag.Fields.Select(field => new AST.Statement.UnionTagFieldSyntax(
                            field.Name,
                            Execution.UnionRuntime.ResolveTypeParameters(field.Type, tagTypeMapping),
                            field.Position)).ToArray(),
                        tag.Position))
                    .ToArray();
            }
            if (typeTemplate.IsUnion)
                Execution.UnionRuntime.ApplyIlUnionMetadata(
                    typeBuilder,
                    typeTemplate.ClassName,
                    unionTags,
                    typeTemplate.DeclarationIdentity,
                    unionTypeArguments);
            specializedType = typeBuilder.CreateType();
            local.CommitClassMethodDefaults(typeBuilder, specializedType);
            local.GenericClassSpecializations[specializationKey] = specializedType;
            if (typeTemplate.IsRecord)
                Runtime.RecordRuntime.RegisterIlRecord(specializedType, typeTemplate.RecordFields);
            if (typeTemplate.IsUnion)
                Execution.UnionRuntime.RegisterIlUnion(
                    specializedType,
                    typeTemplate.ClassName,
                    unionTags,
                    typeTemplate.DeclarationIdentity,
                    unionTypeArguments);

            // 接口/Mixin 不进入 CLR 继承关系，is/as 对接口目标按类元数据判定（见 IlInterfaceRegistry）。
            // 泛型特化会生成新的运行时类型，必须按模板重新登记类名/接口/Mixin，
            // 否则 `Box<int>() is Tagged` 在 IL 模式恒为 false（解释器为 true）。
            RegisterAssignableTypeNames(typeTemplate, specializedType);

            return specializedType;
        }
        catch
        {
            // 失败的 TypeBuilder 不应作为有效特化留在当前编译上下文中。
            local.GenericClassSpecializations.Remove(specializationKey);
            throw;
        }
        finally
        {
            // 持久化模式下 CreateType() 仍返回已创建的 TypeBuilder，后续实例化还需按它取构造器/init。
            if (specializedType is not TypeBuilder)
            {
                local.GenericClassConstructors.Remove(typeBuilder);
                local.GenericClassInitializers.Remove(typeBuilder);
            }
        }
    }

    private static string BuildIdentitySuffix(TypeTemplate typeTemplate)
    {
        if (!typeTemplate.IsUnion || typeTemplate.DeclarationIdentity is not string identity ||
            string.IsNullOrEmpty(identity))
        {
            return string.Empty;
        }

        // FNV-1a 64 位：同名 union 不同声明位置得到稳定且互异的类型名后缀。
        ulong hash = 14695981039346656037UL;
        foreach (var ch in identity)
        {
            hash ^= ch;
            hash *= 1099511628211UL;
        }

        return $"__u{hash:x16}";
    }

    /// <summary>
    /// 把泛型模板声明的可赋值类型名（类名 + implements + with）登记到 IL 接口运行时表。
    /// </summary>
    /// <remarks>
    /// 语义与普通类声明处的登记（<c>CompilerVisitor</c> 的 ClassInit）一致：
    /// 特化类型自身是一个新的 CLR 类型，登记表按运行时类型索引，因此需要单独登记一次。
    /// </remarks>
    private static void RegisterAssignableTypeNames(TypeTemplate typeTemplate, Type specializedType)
    {
        var assignableNames = new List<string>(
            typeTemplate.ImplementsNames.Count + typeTemplate.MixinNames.Count + 1)
        {
            typeTemplate.ClassName
        };
        assignableNames.AddRange(typeTemplate.ImplementsNames);
        assignableNames.AddRange(typeTemplate.MixinNames);

        Runtime.IlInterfaceRegistry.Register(specializedType, assignableNames.ToArray());
    }

    /// <summary>
    /// 生成特化类的成员（字段和方法）
    /// </summary>
    private static void GenerateSpecializedClassMembers(
        TypeTemplate typeTemplate,
        TypeBuilder typeBuilder,
        GenericTypeResolver resolver,
        LocalManager local)
    {
        // 1. 生成实例字段与静态字段
        var fieldMap = new Dictionary<string, FieldBuilder>();
        // 泛型类的静态成员属于未特化的类本身（解释器、虚拟机都按模板名共享一份存储）。
        // 若类名已生成只含静态成员的外壳类型，特化类型不再各存一份，
        // 而是登记外壳的静态字段，让 this.count / 非限定访问也写到同一处。
        var staticFieldMap = new Dictionary<string, FieldInfo>();
        var staticShell = local.ClassVar.GetValueOrDefault(typeTemplate.ClassName);
        foreach (var (memberId, memberExpr, isStatic) in typeTemplate.Variates
                     .Select(pair => (pair.Key, pair.Value, false))
                     .Concat(typeTemplate.StaticVariates.Select(pair => (pair.Key, pair.Value, true))))
        {
            // 跳过方法（FuncLangValue）
            if (memberExpr is FuncLangValue)
                continue;

            if (isStatic && staticShell is not null)
            {
                var shellField = staticShell.GetField(
                    memberId.IdName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (shellField is { IsStatic: true })
                {
                    staticFieldMap[memberId.IdName] = shellField;
                    continue;
                }
            }

            // 解析字段类型
            var fieldType = ResolveFieldType(memberId, resolver);

            // 创建字段
            var fieldAttributes = memberId.HasModifier(AccessModifierType.Private)
                ? FieldAttributes.Private
                : FieldAttributes.Public;
            if (isStatic)
            {
                fieldAttributes |= FieldAttributes.Static;
            }
            var fieldBuilder = typeBuilder.DefineField(
                memberId.IdName,
                fieldType,
                fieldAttributes);

            fieldMap[memberId.IdName] = fieldBuilder;
        }

        GenerateStaticFieldInitializer(typeTemplate, typeBuilder, resolver, local, fieldMap);

        // 2. 生成构造函数
        local.GenericClassConstructors[typeBuilder] = GenerateConstructor(
            typeTemplate, typeBuilder, resolver, local, fieldMap);

        // 3. 先声明全部实例方法与静态方法，再生成方法体：
        // 实例方法体内调用同类的静态工厂（如 Result.Ok/Err），静态方法体内也可能调用其他静态方法，
        // 必须让双方在各自方法体编译前都已在 BuildingClassMethods 中登记。
        var instanceDeclarations = DeclareInstanceMethods(typeTemplate, typeBuilder, resolver, local,
            fieldMap, staticFieldMap);
        var staticDeclarations = DeclareStaticMethods(typeTemplate, typeBuilder, resolver, local,
            fieldMap, staticFieldMap);
        GenerateInstanceMethodBodies(typeTemplate, instanceDeclarations, typeBuilder, resolver, local,
            fieldMap, staticFieldMap);
        GenerateStaticMethodBodies(typeTemplate, staticDeclarations, typeBuilder, resolver, local,
            fieldMap, staticFieldMap);
    }

    /// <summary>
    /// 解析字段类型
    /// </summary>
    private static Type ResolveFieldType(ClassMemberId memberId, GenericTypeResolver resolver)
    {
        if (!string.IsNullOrEmpty(memberId.AssumptionType))
        {
            return resolver.ResolveType(memberId.AssumptionType);
        }
        return typeof(object);
    }

    /// <summary>
    /// 为泛型特化类型发射静态字段初始化器。CLR 对 object 静态字段只给 null，
    /// 不能丢失模板中诸如 <c>count &lt;- 0</c> 的显式初始值。
    /// </summary>
    private static void GenerateStaticFieldInitializer(
        TypeTemplate typeTemplate,
        TypeBuilder typeBuilder,
        GenericTypeResolver resolver,
        LocalManager local,
        Dictionary<string, FieldBuilder> fieldMap)
    {
        var initializers = typeTemplate.StaticVariates
            .Where(pair => pair.Value is not FuncLangValue && fieldMap.TryGetValue(pair.Key.IdName, out var field) && field.IsStatic)
            .ToList();
        if (initializers.Count == 0)
        {
            return;
        }

        var initializer = typeBuilder.DefineTypeInitializer();
        var ilGenerator = initializer.GetILGenerator();
        var initializerLocal = CreateMethodLocalManager(local, resolver, typeBuilder, fieldMap,
            currentTypeTemplate: typeTemplate);

        foreach (var (memberId, expression) in initializers)
        {
            var field = fieldMap[memberId.IdName];
            expression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, initializerLocal));
            var valueType = expression.Accept(new TypeInferenceVisitor(initializerLocal)) ?? typeof(object);
            if (field.FieldType == typeof(object) && valueType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, valueType);
            }
            else if (field.FieldType.IsValueType && valueType == typeof(object))
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, field.FieldType);
            }

            ilGenerator.Emit(OpCodes.Stsfld, field);
        }

        ilGenerator.Emit(OpCodes.Ret);
    }

    /// <summary>
    /// 生成构造函数
    /// </summary>
    private static ConstructorBuilder GenerateConstructor(
        TypeTemplate typeTemplate,
        TypeBuilder typeBuilder,
        GenericTypeResolver resolver,
        LocalManager local,
        Dictionary<string, FieldBuilder> fieldMap)
    {
        var constructor = typeBuilder.DefineConstructor(
            MethodAttributes.Public,
            CallingConventions.Standard,
            Type.EmptyTypes);

        var ctorIL = constructor.GetILGenerator();

        // 调用基类构造函数
        ctorIL.Emit(OpCodes.Ldarg_0);
        
        var parentCtor = typeBuilder.BaseType?.GetConstructor(Type.EmptyTypes)
                         ?? typeBuilder.BaseType?.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                             .FirstOrDefault(ctor => ctor.GetParameters().Length == 0)
                         ?? typeof(object).GetConstructor(Type.EmptyTypes)!;
        ctorIL.Emit(OpCodes.Call, parentCtor);

        // 初始化所有字段为默认值
        foreach (var (fieldName, fieldBuilder) in fieldMap)
        {
            // 静态字段不能经实例写入（stfld 对静态字段生成的 IL 无效）；
            // 有外壳时静态字段本就不在 fieldMap 中，这里只需排除退回路径。
            if (fieldBuilder.IsStatic)
            {
                continue;
            }

            ctorIL.Emit(OpCodes.Ldarg_0);
            GenericIlEmitHelpers.EmitDefaultValue(ctorIL, fieldBuilder.FieldType);
            ctorIL.Emit(OpCodes.Stfld, fieldBuilder);
        }

        // 模板里的实例字段初值（如 `val:E <- 3`）必须在构造函数里求值，
        // 否则特化类只有 CLR 默认值（0/null），与解释器/VM 的初值语义不一致（批次 44）。
        // 父类字段的初值由其特化类的构造函数负责，这里只处理本类声明的字段。
        GenerateInstanceFieldInitializers(typeTemplate, ctorIL, resolver, local, typeBuilder, fieldMap);

        ctorIL.Emit(OpCodes.Ret);
        return constructor;
    }

    /// <summary>
    /// 在构造函数里写入本类声明字段的显式初值（模板表达式按特化映射编译）。
    /// </summary>
    private static void GenerateInstanceFieldInitializers(
        TypeTemplate typeTemplate,
        ILGenerator ctorIL,
        GenericTypeResolver resolver,
        LocalManager local,
        TypeBuilder typeBuilder,
        Dictionary<string, FieldBuilder> fieldMap)
    {
        var initializerLocal = CreateMethodLocalManager(local, resolver, typeBuilder, fieldMap,
            currentTypeTemplate: typeTemplate);
        foreach (var (memberId, expression) in typeTemplate.Variates)
        {
            if (expression is FuncLangValue ||
                !fieldMap.TryGetValue(memberId.IdName, out var field) ||
                field.IsStatic)
            {
                continue;
            }

            // 未初始化字段的占位 null 不能写进值类型字段（与普通类构造函数一致）。
            if (expression is ILiteralSyntax { Kind: LiteralKind.Null } && field.FieldType.IsValueType)
            {
                continue;
            }

            ctorIL.Emit(OpCodes.Ldarg_0);
            expression.Accept(RuntimeVisitors.CreateCompiler(ctorIL, initializerLocal));

            var valueType = expression.Accept(new TypeInferenceVisitor(initializerLocal)) ?? typeof(object);
            if (field.FieldType == typeof(object) && valueType.IsValueType)
            {
                ctorIL.Emit(OpCodes.Box, valueType);
            }
            else if (field.FieldType.IsValueType && valueType == typeof(object))
            {
                ctorIL.Emit(OpCodes.Unbox_Any, field.FieldType);
            }

            ctorIL.Emit(OpCodes.Stfld, field);
        }
    }

    /// <summary>
    /// 生成实例方法（两遍：先声明并预登记所有 MethodBuilder，再生成方法体）
    /// </summary>
    private sealed record SpecializedMethodDeclaration(
        FuncLangValue FuncValue,
        MethodBuilder MethodBuilder,
        Type[] ParamTypes,
        Type ReturnType);

    /// <summary>
    /// 声明实例方法并预登记到 BuildingClassMethods；方法体在全部方法声明完成后生成。
    /// </summary>
    private static List<SpecializedMethodDeclaration> DeclareInstanceMethods(
        TypeTemplate typeTemplate,
        TypeBuilder typeBuilder,
        GenericTypeResolver resolver,
        LocalManager local,
        Dictionary<string, FieldBuilder> fieldMap,
        Dictionary<string, FieldInfo> staticFieldMap)
    {
        var declared = new List<SpecializedMethodDeclaration>();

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

            declared.Add(new SpecializedMethodDeclaration(funcValue, methodBuilder, parameterTypes, returnType));
        }

        return declared;
    }

    /// <summary>
    /// 生成已声明的实例方法体。
    /// </summary>
    private static void GenerateInstanceMethodBodies(
        TypeTemplate typeTemplate,
        List<SpecializedMethodDeclaration> declared,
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

            if (AST.Statement.ClassInitRuntimeExtensions.OperatorNames.Contains(methodBuilder.Name))
            {
                AST.Statement.ClassInitRuntimeExtensions.GenerateOperatorBridge(
                    typeBuilder, methodBuilder.Name, methodBuilder, parameterTypes, returnType);
            }
        }
    }

    /// <summary>
    /// 生成泛型特化类型的静态方法。泛型模板把这类成员保存在 StaticVariates，
    /// 必须与普通类的静态成员一样生成真正的 CLR static 方法。
    /// </summary>
    private static List<SpecializedMethodDeclaration> DeclareStaticMethods(
        TypeTemplate typeTemplate,
        TypeBuilder typeBuilder,
        GenericTypeResolver resolver,
        LocalManager local,
        Dictionary<string, FieldBuilder> fieldMap,
        Dictionary<string, FieldInfo> staticFieldMap)
    {
        var declared = new List<SpecializedMethodDeclaration>();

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

            declared.Add(new SpecializedMethodDeclaration(funcValue, methodBuilder, parameterTypes, returnType));
        }

        return declared;
    }

    /// <summary>
    /// 生成已声明的静态方法体。
    /// </summary>
    private static void GenerateStaticMethodBodies(
        TypeTemplate typeTemplate,
        List<SpecializedMethodDeclaration> declared,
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
    private static Type ResolveMethodReturnType(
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

        return FuncLangValue.GetItemType(funcValue.BlockStatement, methodLocal);
    }

    /// <summary>
    /// 创建方法的局部管理器
    /// </summary>
    private static LocalManager CreateMethodLocalManager(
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
    private static void GenerateMethodBody(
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
                typeof(Old8Lang.Execution.PropertyInitGuard).GetMethod(
                    nameof(Old8Lang.Execution.PropertyInitGuard.End))!);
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
