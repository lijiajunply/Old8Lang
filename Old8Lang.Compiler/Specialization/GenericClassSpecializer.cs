using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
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
                            UnionRuntime.NormalizeTypeArgumentName(
                                Runtime.VMReflectionHelper.DescribeTypeName(actualType));
                    }
                }

                unionTags = [.. typeTemplate.UnionTags
                    .Select(tag => new AST.Statement.UnionTagSyntax(
                        tag.Name,
                        [.. tag.Fields.Select(field => new AST.Statement.UnionTagFieldSyntax(
                            field.Name,
                            UnionRuntime.ResolveTypeParameters(field.Type, tagTypeMapping),
                            field.Position))],
                        tag.Position))];
            }
            if (typeTemplate.IsUnion)
                UnionRuntime.ApplyIlUnionMetadata(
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
                UnionRuntime.RegisterIlUnion(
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

        Runtime.IlInterfaceRegistry.Register(specializedType, [.. assignableNames]);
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
        var instanceDeclarations = GenericClassMethodEmitter.DeclareInstanceMethods(typeTemplate, typeBuilder, resolver, local,
            fieldMap, staticFieldMap);
        var staticDeclarations = GenericClassMethodEmitter.DeclareStaticMethods(typeTemplate, typeBuilder, resolver, local,
            fieldMap, staticFieldMap);
        GenericClassMethodEmitter.GenerateInstanceMethodBodies(typeTemplate, instanceDeclarations, typeBuilder, resolver, local,
            fieldMap, staticFieldMap);
        GenericClassMethodEmitter.GenerateStaticMethodBodies(typeTemplate, staticDeclarations, typeBuilder, resolver, local,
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
        var initializerLocal = GenericClassMethodEmitter.CreateMethodLocalManager(local, resolver, typeBuilder, fieldMap,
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
        foreach (var (_, fieldBuilder) in fieldMap)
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
        var initializerLocal = GenericClassMethodEmitter.CreateMethodLocalManager(local, resolver, typeBuilder, fieldMap,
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
    internal sealed record SpecializedMethodDeclaration(
        FuncLangValue FuncValue,
        MethodBuilder MethodBuilder,
        Type[] ParamTypes,
        Type ReturnType);
}

