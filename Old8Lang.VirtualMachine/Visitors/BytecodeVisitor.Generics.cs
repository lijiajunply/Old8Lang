using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 泛型支持
/// </summary>
public partial class BytecodeVisitor
{
    /// <summary>
    /// 为泛型类按类名登记一个只含静态成员的「外壳」类。
    /// </summary>
    /// <remarks>
    /// 泛型类的静态成员属于未特化的类本身（解释器按同一 TypeTemplate 共享存储）。
    /// 字节码模式此前只为特化类生成元数据，未特化类名在运行期没有全局值，
    /// <c>Holder.count</c> / <c>Holder.bump()</c> 会报 NAME_ERROR。
    /// 外壳类让类名和普通类一样解析为 ClassMetadata；特化类随后共享外壳的静态值字典。
    /// 静态初值必须是编译期常量，与普通类的静态字段一致；否则这里会和普通类一样直接报错，
    /// 而不是留下一个查不到字段的空壳让调用方收到误导性的 NAME_ERROR。
    /// </remarks>
    private void DeclareGenericStaticShell(TypeTemplate typeTemplate)
    {
        var className = typeTemplate.ClassName;
        if (_compiler.GetClassMetadata(className) != null)
        {
            return;
        }

        var staticFields = new List<(string fieldName, string fieldType, LangExpression initialValue, AccessModifier accessModifier)>();
        var methods = new List<(string methodName, FuncLangValue funcValue, bool isStatic, AccessModifier accessModifier)>();
        foreach (var (memberId, memberExpr) in typeTemplate.StaticVariates)
        {
            if (memberExpr is FuncLangValue funcValue)
            {
                methods.Add((memberId.IdName, funcValue, true, GetAccessModifier(memberId.Modifiers)));
            }
            else if (memberExpr is not TypeTemplate)
            {
                staticFields.Add((memberId.IdName, memberId.AssumptionType ?? "", memberExpr,
                    GetAccessModifier(memberId.Modifiers)));
            }
        }

        if (staticFields.Count == 0 && methods.Count == 0)
        {
            return;
        }

        // 静态初值不支持时由 DeclareClass 直接抛出，与普通类静态字段的行为保持一致。
        _compiler.DeclareClass(className, [], staticFields, methods, null, position: typeTemplate.Position,
            isUnion: typeTemplate.IsUnion,
            unionTags: typeTemplate.IsUnion ? ToUnionTagMetadata(typeTemplate.UnionTags) : null,
            unionDeclarationName: typeTemplate.IsUnion ? typeTemplate.ClassName : null,
            unionIdentity: typeTemplate.DeclarationIdentity);

        // 子类可能写在泛型父类之前：批处理登记子类时就会生成父类特化（Box$object），
        // 那一刻外壳还没有登记，特化类没机会共享外壳的静态值字典。
        // 外壳登记后回填共享，`IntBox.count` / `Box.count` 与特化类静态读写才指向同一份存储。
        if (staticFields.Count > 0 && _compiler.GetClassMetadata(className) is { } shellMetadata)
        {
            var specializationPrefix = className + "$";
            foreach (var metadata in _compiler.DeclaredClasses)
            {
                if (metadata.Name.StartsWith(specializationPrefix, StringComparison.Ordinal) &&
                    !ReferenceEquals(metadata.StaticFieldValues, shellMetadata.StaticFieldValues))
                {
                    metadata.StaticFieldValues = shellMetadata.StaticFieldValues;
                }
            }
        }
    }
    /// <summary>
    /// 生成泛型类的特化版本
    /// </summary>
    private void GenerateSpecializedClass(TypeTemplate typeTemplate, List<string> typeArguments, string specializedClassName,
        string templateKey)
    {
        // 创建类型参数映射
        var typeMapping = new Dictionary<string, string>();
        if (typeTemplate.GenericParameters != null)
        {
            for (int i = 0; i < Math.Min(typeArguments.Count, typeTemplate.GenericParameters.Count); i++)
            {
                var genericParamName = typeTemplate.GenericParameters[i].Name;
                var typeArgName = typeArguments[i];
                typeMapping[genericParamName] = typeArgName;
            }

            // 验证泛型约束
            ValidateGenericConstraints(typeTemplate.GenericParameters, typeMapping, typeTemplate);
        }

        // 保存当前的类型参数映射
        var previousTypeMapping = _compiler.CurrentTypeParameterMapping;
        try
        {
            // 设置新的类型参数映射
            _compiler.CurrentTypeParameterMapping = typeMapping;

            // 收集字段名称、类型、初始值和访问修饰符（从实例成员中提取）
            var fields = new List<(string fieldName, string fieldType, LangExpression? initialValue, AccessModifier accessModifier)>();
            foreach (var (memberId, memberExpr) in typeTemplate.Variates)
            {
                if (memberExpr is not FuncLangValue)
                {
                    // 这是一个字段，保存字段名、类型、初始值和访问修饰符
                    // 替换泛型类型参数（包括嵌套泛型）
                    var fieldType = memberId.AssumptionType ?? "";
                    if (!string.IsNullOrEmpty(fieldType))
                    {
                        fieldType = ReplaceTypeParameters(fieldType, typeMapping);
                    }
                    var accessModifier = GetAccessModifier(memberId.Modifiers);
                    fields.Add((memberId.IdName, fieldType, memberExpr, accessModifier));
                }
            }

            // 收集方法（从实例成员和静态成员中提取）
            var methods = new List<(string methodName, FuncLangValue funcValue, bool isStatic, AccessModifier accessModifier)>();

            // 实例方法
            foreach (var (memberId, memberExpr) in typeTemplate.Variates)
            {
                if (memberExpr is FuncLangValue funcValue)
                {
                    // 创建方法的特化版本（替换类型参数）
                    var specializedMethod = CreateSpecializedMethod(funcValue, typeMapping);
                    var accessModifier = GetAccessModifier(memberId.Modifiers);
                    methods.Add((memberId.IdName, specializedMethod, false, accessModifier));
                }
            }

            // 静态方法
            foreach (var (memberId, memberExpr) in typeTemplate.StaticVariates)
            {
                if (memberExpr is FuncLangValue funcValue)
                {
                    var specializedMethod = CreateSpecializedMethod(funcValue, typeMapping);
                    var accessModifier = GetAccessModifier(memberId.Modifiers);
                    methods.Add((memberId.IdName, specializedMethod, true, accessModifier));
                }
            }

            // 注册特化类。静态字段的元数据与初值由未特化类名的外壳承载（见 DeclareGenericStaticShell），
            // 特化类只共享外壳的静态值字典，避免每个特化重复声明同名字段。
            // 接口/Mixin 名必须随特化类一起登记：instanceof / as 的接口判定按类元数据匹配，
            // 漏传会让 `Box<int>() is Tagged` 在 VM 恒为 false（解释器为 true）。
            // 父类名同理不能漏：特化类的方法/字段查找、super 分派与实例字段布局都沿
            // BaseClassName 上溯，漏传会让 `class Derived<T> extends Base` 的特化看不到 Base 的成员。
            var parentClassName = ResolveSpecializedParentClassName(typeTemplate, typeMapping, specializedClassName);
            var previousTemplateKey = _compiler.SetActiveGenericTemplateKey(typeTemplate.ClassName, templateKey);
            try
            {
                _compiler.DeclareClass(specializedClassName, fields, [], methods, parentClassName,
                    typeTemplate.ImplementsNames, typeTemplate.MixinNames, typeTemplate.Position,
                    isRecord: typeTemplate.IsRecord,
                    recordFields: typeTemplate.IsRecord
                        ? typeTemplate.RecordFields.Select(f => new RecordFieldMetadata
                            { Name = f.Name, TypeName = ReplaceTypeParameters(f.Type, typeMapping) }).ToList()
                        : null,
                    isUnion: typeTemplate.IsUnion,
                    unionTags: typeTemplate.IsUnion ? ToUnionTagMetadata(typeTemplate.UnionTags, typeMapping) : null,
                    unionDeclarationName: typeTemplate.IsUnion ? typeTemplate.ClassName : null,
                    unionIdentity: typeTemplate.DeclarationIdentity,
                    unionTypeArguments: typeTemplate.IsUnion ? typeArguments.ToList() : null);
            }
            finally
            {
                _compiler.RestoreActiveGenericTemplateKey(typeTemplate.ClassName, previousTemplateKey);
            }

            // 让特化类与未特化类名的外壳共用同一份静态值存储，
            // 于是 Holder<int>.count、this.count、Holder.count 与另一个特化读写的是同一处。
            var shellMetadata = _compiler.GetClassMetadata(typeTemplate.ClassName);
            var specializedMetadata = _compiler.GetClassMetadata(specializedClassName);
            if (shellMetadata is not null && specializedMetadata is not null &&
                !ReferenceEquals(shellMetadata, specializedMetadata))
            {
                specializedMetadata.StaticFieldValues = shellMetadata.StaticFieldValues;
            }
        }
        finally
        {
            // 恢复之前的类型参数映射
            _compiler.CurrentTypeParameterMapping = previousTypeMapping;
        }
    }

    /// <summary>
    /// 计算泛型特化类的父类名（写入 <c>ClassMetadata.BaseClassName</c> 的值）。
    /// </summary>
    /// <remarks>
    /// 父类可能是普通类（<c>class Derived&lt;T&gt; extends Base</c>），也可能是泛型类
    /// （<c>class Derived&lt;T&gt; extends Base&lt;T&gt;</c>）。
    /// 前者直接沿用父类名；后者必须把 <c>ParentGenericTypeParameters</c> 按当前类型实参替换后，
    /// 指向对应的父类特化名（<c>Base$int</c>），并确保该特化已登记——否则父类的字段/方法
    /// 在运行期类表里查不到，子类特化的成员查找会直接 METHOD_NOT_FOUND / NAME_ERROR。
    /// 父类泛型实参个数与父类声明不匹配（或未写实参）时保持原样，回到修复前的行为。
    /// </remarks>
    private string? ResolveSpecializedParentClassName(
        TypeTemplate typeTemplate,
        IReadOnlyDictionary<string, string> typeMapping,
        string specializedClassName)
    {
        var parentName = typeTemplate.ParentClassName;
        if (string.IsNullOrEmpty(parentName))
        {
            return null;
        }

        if (!_compiler.GenericClasses.TryGetValue(parentName, out var parentTemplate) ||
            parentTemplate.GenericParameters is not { Count: > 0 } parentParameters)
        {
            return parentName;
        }

        var declaredArguments = typeTemplate.ParentGenericTypeParameters;
        if (declaredArguments is null || declaredArguments.Count != parentParameters.Count)
        {
            return parentName;
        }

        // 父类实参可能是子类自己的类型参数（T -> int），也可能已经是具体类型（string），
        // 与 IL 的 GenericClassSpecializer 同一条规则：先查当前映射，取不到就当具体类型。
        var parentArgumentNames = declaredArguments
            .Select(argument =>
            {
                var resolved = ResolveSimpleTypeName(argument);
                return typeMapping.GetValueOrDefault(resolved, resolved);
            })
            .ToList();

        // 自继承（class Node<T> extends Node<T>）时父类特化名就是自己，不能再递归生成。
        var parentSpecializedName = $"{parentName}${string.Join("_", parentArgumentNames)}";
        if (string.Equals(parentSpecializedName, specializedClassName, StringComparison.Ordinal))
        {
            return parentName;
        }

        return EnsureSpecializedClass(parentName, parentArgumentNames);
    }

    /// <summary>
    /// 非泛型类声明时写入 <c>ClassMetadata.BaseClassName</c> 的父类名。
    /// </summary>
    /// <remarks>
    /// 非泛型子类继承裸泛型父类（<c>class IntBox extends Box</c>）时没有类型参数可绑定，
    /// 父类模板的每个类型参数按动态类型处理，指向父类的 object 特化（<c>Box$object</c>）；
    /// 与 IL 的 <c>Box_Object</c> 和解释器的未绑定行为是同一条契约。
    /// 泛型子类的父链由 <see cref="ResolveSpecializedParentClassName"/> 在其特化时解析。
    /// </remarks>
    private string? ResolveDeclaredParentClassName(TypeTemplate typeTemplate)
    {
        var parentName = typeTemplate.ParentClassName;
        if (string.IsNullOrEmpty(parentName))
        {
            return null;
        }

        // 子类自身泛型：父链按 extends 实参/位置绑定在特化时解析。
        // 非泛型子类写显式实参（extends Box<int>）的形态已在解析期拒绝。
        if (typeTemplate.GenericParameters is { Count: > 0 } ||
            !_compiler.GenericClasses.TryGetValue(parentName, out var parentTemplate) ||
            parentTemplate.GenericParameters is not { Count: > 0 } parentParameters)
        {
            return parentName;
        }

        var typeArgumentNames = parentParameters.Select(_ => "object").ToList();
        try
        {
            return EnsureSpecializedClass(parentName, typeArgumentNames);
        }
        catch (Exception exception) when (exception is TypeError or ArgumentException)
        {
            throw new TypeError(typeTemplate.Position,
                $"泛型父类 '{parentName}' 的类型参数约束不接受默认动态（object）特化；" +
                $"请让子类声明类型参数（例如 class {typeTemplate.ClassName}<T> extends {parentName}<T>）" +
                $"或改为继承非泛型父类（{exception.Message}）");
        }
    }

    /// <summary>
    /// 解析泛型类静态入口 / 实例化写出的类型实参名（嵌套泛型上下文里把 T 换成实际类型）。
    /// </summary>
    private List<string> ResolveGenericTypeArgumentNames(IReadOnlyList<string> typeArguments)
    {
        return typeArguments.Select(typeArg =>
        {
            var resolvedType = ResolveSimpleTypeName(typeArg);
            return _compiler.CurrentTypeParameterMapping.GetValueOrDefault(resolvedType, resolvedType);
        }).ToList();
    }

    private List<UnionTagMetadata> ToUnionTagMetadata(
        IEnumerable<Old8Lang.AST.Statement.UnionTagSyntax> tags,
        Dictionary<string, string>? typeMapping = null) =>
        tags.Select(tag => new UnionTagMetadata
        {
            Name = tag.Name,
            Fields = tag.Fields.Select(field => new UnionTagFieldMetadata
            {
                Name = field.Name,
                TypeName = typeMapping is { Count: > 0 }
                    ? ReplaceTypeParameters(field.Type, typeMapping)
                    : field.Type
            }).ToList()
        }).ToList();

    /// <summary>
    /// 确保泛型类的某个特化版本已生成，返回特化类名（ClassName$Type1_Type2_...）。
    /// </summary>
    private string EnsureSpecializedClass(string className, List<string> typeArgumentNames)
    {
        className = _compiler.ResolveActiveGenericTemplateKey(className);
        var specializedClassName = $"{className}${string.Join("_", typeArgumentNames)}";
        if (!_compiler.IsClassName(specializedClassName))
        {
            GenerateSpecializedClass(_compiler.GenericClasses[className], typeArgumentNames, specializedClassName, className);
        }

        return specializedClassName;
    }

    /// <summary>
    /// 裸类名调用泛型类静态方法（<c>Holder.bump()</c>）：与 IL 模式一致，
    /// 按「全部类型参数 → object」的默认特化执行，不推断实参类型。
    /// </summary>
    /// <remarks>
    /// 静态方法形参注解里的 T 需要绑定到具体类型，否则按外壳上的裸 T 校验会误报类型错误。
    /// 约束不接受 object 时报与 IL 同口径的可读错误，要求写显式类型实参。
    /// </remarks>
    private bool TryCompileBareGenericStaticCall(Operation node)
    {
        if (node.Left is not LangId { IdName: var className } ||
            !_compiler.IsGenericClass(className) ||
            _compiler.IsLocalVariable(className) ||
            _compiler.IsGlobalVariable(className) ||
            _compiler.IsCapturedVariable(className) ||
            _compiler.IsClassField(className) ||
            CallSyntaxAdapter.Normalize(node.Right) is not Instance staticCall)
        {
            return false;
        }

        var typeTemplate = _compiler.GenericClasses[className];
        if (typeTemplate.GenericParameters is not { Count: > 0 } genericParameters)
        {
            return false;
        }

        var methodName = staticCall.Id.IdName;
        var isStaticMethod = typeTemplate.StaticVariates.Any(entry =>
            entry.Key.IdName == methodName && entry.Value is FuncLangValue);
        if (!isStaticMethod)
        {
            return false;
        }

        // 类体 / 泛型上下文里已有 T 的实际映射时沿用它，否则取默认 object 特化。
        var typeArgumentNames = genericParameters
            .Select(parameter => _compiler.CurrentTypeParameterMapping.GetValueOrDefault(parameter.Name, "object"))
            .ToList();

        string specializedClassName;
        try
        {
            specializedClassName = EnsureSpecializedClass(className, typeArgumentNames);
        }
        catch (Exception exception) when (exception is TypeError or ArgumentException)
        {
            throw new TypeError(node,
                $"泛型类 '{className}' 的泛型约束不接受默认 object 特化；" +
                $"请显式写出类型实参，例如 {className}<int>.{methodName}(...)（{exception.Message}）");
        }

        Emit(OpCode.LoadGlobal, specializedClassName);
        EmitDotAccessBody(staticCall, false);
        return true;
    }

    /// <summary>
    /// 生成泛型函数的特化版本
    /// </summary>
    private void GenerateSpecializedFunction(FuncLangValue genericFunc, List<string> typeArguments,
        string specializedFuncName, bool skipConstraintValidation = false)
    {
        // 创建类型参数映射
        var typeMapping = new Dictionary<string, string>();
        if (genericFunc.GenericParameters != null)
        {
            for (int i = 0; i < Math.Min(typeArguments.Count, genericFunc.GenericParameters.Count); i++)
            {
                var genericParamName = genericFunc.GenericParameters[i].Name;
                var typeArgName = typeArguments[i];
                typeMapping[genericParamName] = typeArgName;
            }

            // 验证泛型约束（动态占位特化跳过：占位名 any 不是真实类型，约束只能在运行期按实际值判断）
            if (!skipConstraintValidation)
                ValidateGenericConstraints(genericFunc.GenericParameters, typeMapping, genericFunc);
        }

        // 保存当前的类型参数映射
        var previousTypeMapping = _compiler.CurrentTypeParameterMapping;
        try
        {
            // 设置新的类型参数映射
            _compiler.CurrentTypeParameterMapping = typeMapping;

            // 创建特化函数
            var specializedFunc = CreateSpecializedMethod(genericFunc, typeMapping);

            // 提取参数名称
            var paramNames = specializedFunc.Ids?.Select(id => id.IdName).ToList() ?? [];
            var paramTypes = specializedFunc.Ids?.Select(id => id.AssumptionType ?? "").ToList() ?? [];

            // 提取默认参数值
            var defaultValues = new List<object?>();
            if (specializedFunc.Ids != null)
            {
                foreach (var param in specializedFunc.Ids)
                {
                    defaultValues.Add(EvaluateParameterDefaultValue(param.DefaultValue));
                }
            }

            // 编译特化函数
            _compiler.CompileFunction(
                specializedFuncName,
                paramNames,
                paramTypes,
                defaultValues,
                specializedFunc.BlockStatement,
                discardParameters: ComputeDiscardParameters(specializedFunc.Ids),
                declarationPosition: specializedFunc.Position
            );
        }
        finally
        {
            // 恢复之前的类型参数映射
            _compiler.CurrentTypeParameterMapping = previousTypeMapping;
        }
    }

    /// <summary>
    /// 验证泛型约束
    /// </summary>
    /// <param name="genericParameters">泛型参数列表</param>
    /// <param name="typeMapping">类型参数映射</param>
    private void ValidateGenericConstraints(List<GenericParameter> genericParameters,
        Dictionary<string, string> typeMapping, IOldLangTree node)
    {
        foreach (var param in genericParameters)
        {
            if (!param.HasConstraints || param.StructuredConstraints == null)
                continue;

            if (!typeMapping.TryGetValue(param.Name, out var actualTypeName))
                continue;

            foreach (var constraint in param.StructuredConstraints)
            {
                ValidateSingleConstraint(constraint, actualTypeName, param.Name, typeMapping, node);
            }
        }
    }

    /// <summary>
    /// 验证单个约束
    /// </summary>
    private void ValidateSingleConstraint(
        GenericConstraint constraint,
        string actualTypeName,
        string genericParamName,
        Dictionary<string, string> typeMapping,
        IOldLangTree node)
    {
        // 如果 actualTypeName 是另一个类型参数，尝试解析它
        var resolvedTypeName = actualTypeName;
        while (typeMapping.TryGetValue(resolvedTypeName, out var mappedType) && mappedType != resolvedTypeName)
        {
            resolvedTypeName = mappedType;
        }

        // 如果解析后仍然是类型参数（未映射），跳过验证
        // 这种情况发生在嵌套泛型中，内部类使用外部类的类型参数
        if (typeMapping.ContainsKey(resolvedTypeName) && typeMapping[resolvedTypeName] == resolvedTypeName)
        {
            // 类型参数未被映射到具体类型，跳过验证
            return;
        }

        switch (constraint.Kind)
        {
            case GenericConstraintKind.New:
                // new() 约束：检查类型是否有无参构造函数
                // 在虚拟机模式下，值类型总是满足 new() 约束
                if (!IsValueType(resolvedTypeName))
                {
                    // 对于引用类型，需要在运行时检查
                    // 这里只做基本检查，实际验证在实例化时进行
                }
                break;

            case GenericConstraintKind.Class:
                // class 约束：检查类型是否是引用类型
                if (IsValueType(resolvedTypeName))
                {
                    throw new TypeError(node,
                        $"类型 '{resolvedTypeName}' 不满足泛型参数 '{genericParamName}' 的 class 约束：'{resolvedTypeName}' 是值类型，不是引用类型");
                }
                break;

            case GenericConstraintKind.Struct:
                // struct 约束：检查类型是否是值类型
                if (!IsValueType(resolvedTypeName))
                {
                    throw new TypeError(node,
                        $"类型 '{resolvedTypeName}' 不满足泛型参数 '{genericParamName}' 的 struct 约束：'{resolvedTypeName}' 不是值类型");
                }
                break;

            case GenericConstraintKind.TypeName:
                // 类型名称约束：检查是否实现接口或继承基类
                var constraintTypeName = constraint.TypeName!;

                // 首先检查约束类型是否是接口
                if (_compiler.IsInterfaceName(constraintTypeName))
                {
                    // 接口约束：检查类是否实现了接口的所有方法（鸭子类型）
                    ValidateInterfaceConstraint(constraintTypeName, resolvedTypeName, genericParamName, node);
                }
                else if (IsComparableConstraintName(constraintTypeName))
                {
                    // 检查是否是可兼容的类型（例如 int 和 Int32）
                    var normalizedActual = NormalizeTypeName(resolvedTypeName);
                    var normalizedConstraint = NormalizeTypeName(constraintTypeName);

                    if (!string.Equals(normalizedActual, normalizedConstraint, StringComparison.OrdinalIgnoreCase)
                        && !SatisfiesBuiltInConstraint(normalizedConstraint, normalizedActual))
                    {
                        throw new TypeError(node,
                            $"类型 '{resolvedTypeName}' 不满足泛型参数 '{genericParamName}' 的类型约束 '{constraintTypeName}'");
                    }
                }
                else if (!IsLanguageTypeAssignable(resolvedTypeName, constraintTypeName))
                {
                    throw new ArgumentException(
                        $"类型 '{resolvedTypeName}' 不满足泛型参数 '{genericParamName}' 的约束 '{constraintTypeName}'：类型没有实现接口或继承自该基类");
                }
                break;

            case GenericConstraintKind.TypeParameter:
                // 类型参数约束：检查 T 是否兼容 U
                var constraintTypeParamName = constraint.TypeName!;
                if (typeMapping.TryGetValue(constraintTypeParamName, out var constraintActualTypeName))
                {
                    // 继续解析嵌套的类型参数映射，得到具体类型名（带环检测，避免映射成环时死循环）
                    var resolvedConstraintName = constraintActualTypeName;
                    var seenConstraintNames = new HashSet<string>(StringComparer.Ordinal) { resolvedConstraintName };
                    while (typeMapping.TryGetValue(resolvedConstraintName, out var mappedConstraint) &&
                           !string.Equals(mappedConstraint, resolvedConstraintName, StringComparison.Ordinal) &&
                           seenConstraintNames.Add(mappedConstraint))
                    {
                        resolvedConstraintName = mappedConstraint;
                    }

                    // 只有两侧都解析到具体类型时才判定，未解析的类型参数保持保守跳过
                    if (!IsLanguageTypeAssignable(resolvedTypeName, resolvedConstraintName) &&
                        IsResolvableLanguageType(resolvedTypeName) &&
                        IsResolvableLanguageType(resolvedConstraintName))
                    {
                        throw new ArgumentException(
                            $"类型 '{resolvedTypeName}' 不满足泛型参数 '{genericParamName}' 的类型参数约束 '{constraintTypeParamName}'");
                    }
                }
                break;
        }
    }

    /// <summary>
    /// 检查类型是否是值类型
    /// </summary>
    private bool IsValueType(string typeName)
    {
        var lowerTypeName = typeName.ToLowerInvariant();
        return lowerTypeName is "int" or "double" or "bool" or "char" or
            "int32" or "boolean" or "single" or "float" or "long" or "int64" or
            "short" or "int16" or "byte" or "sbyte" or "uint" or "uint32" or
            "ulong" or "uint64" or "ushort" or "uint16" or "decimal";
    }

    /// <summary>
    /// 判断约束名称是否是语言层的 comparable 伪约束（不是用户声明的类型）。
    /// </summary>
    private static bool IsComparableConstraintName(string typeName)
    {
        return typeName.Equals("comparable", StringComparison.OrdinalIgnoreCase) ||
               typeName.Equals("icomparable", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 判断类型是否支持比较（comparable 约束的实际判定，涵盖语言层内建可比较类型）。
    /// </summary>
    private static bool IsComparableTypeName(string typeName)
    {
        return NormalizeStaticTypeName(typeName) is
            "int" or "long" or "short" or "byte" or "uint" or "ulong" or "ushort" or
            "double" or "float" or "decimal" or "char" or "string" or "bool";
    }

    private static string NormalizeStaticTypeName(string typeName)
    {
        return typeName.ToLowerInvariant() switch
        {
            "int32" => "int",
            "int64" => "long",
            "int16" => "short",
            "uint32" => "uint",
            "uint64" => "ulong",
            "uint16" => "ushort",
            "single" => "float",
            "boolean" => "bool",
            var other => other
        };
    }

    /// <summary>
    /// 规范化类型名称（将别名转换为标准名称）
    /// </summary>
    private string NormalizeTypeName(string typeName)
    {
        var lowerTypeName = typeName.ToLowerInvariant();
        return lowerTypeName switch
        {
            "int" or "int32" => "int",
            "long" or "int64" => "long",
            "short" or "int16" => "short",
            "byte" => "byte",
            "sbyte" => "sbyte",
            "uint" or "uint32" => "uint",
            "ulong" or "uint64" => "ulong",
            "ushort" or "uint16" => "ushort",
            "double" => "double",
            "float" or "single" => "float",
            "bool" or "boolean" => "bool",
            "char" => "char",
            "string" => "string",
            "object" => "object",
            "decimal" => "decimal",
            _ => typeName // 保持原样
        };
    }

    /// <summary>
    /// 内建约束名（非用户接口、非 CLR 类型名）与标量类型的匹配。
    /// 与 <c>GenericConstraintValidator</c> 的 <c>comparable</c> → <see cref="IComparable"/> 映射保持一致。
    /// </summary>
    private static bool SatisfiesBuiltInConstraint(string normalizedConstraint, string normalizedActual)
    {
        return normalizedConstraint.ToLowerInvariant() switch
        {
            "comparable" or "icomparable" => normalizedActual is
                "int" or "long" or "short" or "byte" or "sbyte" or "uint" or "ulong" or "ushort"
                or "double" or "float" or "decimal" or "char" or "string",
            _ => false
        };
    }

    /// <summary>
    /// 按语言的类型声明关系判断实际类型是否可赋值给约束类型：
    /// 同名/别名、显式 implements、接口父接口闭包、父类链（父类实现的接口同样生效）。
    /// </summary>
    private bool IsLanguageTypeAssignable(string actualTypeName, string constraintTypeName)
    {
        if (string.Equals(actualTypeName, constraintTypeName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(NormalizeStaticTypeName(actualTypeName), NormalizeStaticTypeName(constraintTypeName),
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IsLanguageTypeAssignableCore(actualTypeName, constraintTypeName,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));
    }

    private bool IsLanguageTypeAssignableCore(string actualTypeName, string constraintTypeName, HashSet<string> visited)
    {
        if (!visited.Add(actualTypeName))
        {
            return false;
        }

        // 实际类型本身是接口时，允许经由父接口链满足约束
        if (InterfaceReaches(actualTypeName, constraintTypeName, new HashSet<string>(StringComparer.OrdinalIgnoreCase)))
        {
            return true;
        }

        var classMetadata = _compiler.GetClassMetadata(actualTypeName);
        if (classMetadata == null)
        {
            return false;
        }

        foreach (var interfaceName in classMetadata.InterfaceNames.Concat(classMetadata.ImplementsInterfaces))
        {
            if (InterfaceReaches(interfaceName, constraintTypeName, new HashSet<string>(StringComparer.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        if (string.Equals(classMetadata.BaseClassName, constraintTypeName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return classMetadata.BaseClassName is not null &&
               IsLanguageTypeAssignableCore(classMetadata.BaseClassName, constraintTypeName, visited);
    }

    /// <summary>
    /// 判断接口（含父接口闭包）是否到达目标类型名。
    /// </summary>
    private bool InterfaceReaches(string interfaceName, string targetName, HashSet<string> visited)
    {
        if (!visited.Add(interfaceName))
        {
            return false;
        }

        if (string.Equals(interfaceName, targetName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var interfaceMetadata = _compiler.GetInterfaceMetadata(interfaceName);
        if (interfaceMetadata == null)
        {
            return false;
        }

        return interfaceMetadata.ParentInterfaces.Any(parent =>
            InterfaceReaches(parent, targetName, visited));
    }

    /// <summary>
    /// 验证接口约束（鸭子类型检查）
    /// 检查类是否实现了接口的所有方法
    /// </summary>
    private void ValidateInterfaceConstraint(string interfaceName, string actualTypeName, string genericParamName,
        IOldLangTree node)
    {
        // 获取接口的所有方法（包括父接口的方法）
        var requiredMethods = _compiler.GetAllInterfaceMethods(interfaceName);
        if (requiredMethods.Count == 0)
        {
            // 接口没有方法，任何类型都满足约束
            return;
        }

        // 获取类的元数据
        var classMetadata = _compiler.GetClassMetadata(actualTypeName);
        if (classMetadata == null)
        {
            // 内建类型不可能实现用户声明的接口，直接判定不满足；
            // 未知类型（模块/尚未解析的类型）保持保守跳过。
            if (IsKnownNonClassTypeName(actualTypeName))
            {
                throw new ArgumentException(
                    $"类型 '{actualTypeName}' 不满足泛型参数 '{genericParamName}' 的约束 '{interfaceName}'：类型没有实现接口或继承自该基类");
            }

            // 类不存在，无法验证
            // 可能是基本类型或尚未定义的类型，跳过验证
            return;
        }

        // 收集类的所有可调用方法名（含父类继承的方法，与运行期方法查找一致）
        var classMethods = new HashSet<string>();
        CollectClassMethodNames(actualTypeName, classMethods, new HashSet<string>(StringComparer.Ordinal));

        // 检查类是否实现了接口的所有方法
        var missingMethods = requiredMethods.Where(m => !classMethods.Contains(m)).ToList();
        if (missingMethods.Count > 0)
        {
            throw new TypeError(node,
                $"类型 '{actualTypeName}' 不满足泛型参数 '{genericParamName}' 的接口约束 '{interfaceName}'：" +
                $"缺少方法 {string.Join(", ", missingMethods)}");
        }
    }

    /// <summary>
    /// 收集类可调用的全部方法名（含父类继承的方法）。
    /// </summary>
    private void CollectClassMethodNames(string className, HashSet<string> methodNames, HashSet<string> visited)
    {
        if (!visited.Add(className))
        {
            return;
        }

        var metadata = _compiler.GetClassMetadata(className);
        if (metadata == null)
        {
            return;
        }

        foreach (var method in metadata.Methods)
        {
            methodNames.Add(method.Name);
        }

        foreach (var method in metadata.StaticMethods)
        {
            methodNames.Add(method.Name);
        }

        if (metadata.BaseClassName is not null)
        {
            CollectClassMethodNames(metadata.BaseClassName, methodNames, visited);
        }
    }

    /// <summary>
    /// 判断类型名是否已解析到具体类型（内建类型、已声明的类或接口）。
    /// </summary>
    private bool IsResolvableLanguageType(string typeName)
    {
        return IsValueType(typeName) ||
               NormalizeStaticTypeName(typeName) is "string" or "object" or "any" ||
               _compiler.GetClassMetadata(typeName) != null ||
               _compiler.GetInterfaceMetadata(typeName) != null;
    }

    /// <summary>
    /// 判断类型名是否是已知的内建非类类型（不可能实现用户声明的接口）。
    /// </summary>
    private bool IsKnownNonClassTypeName(string typeName)
    {
        if (IsValueType(typeName))
        {
            return true;
        }

        return NormalizeStaticTypeName(typeName) is
            "string" or "object" or "list" or "dict" or "dictionary" or "tuple" or "array" or "function" or "any" or "null";
    }

    /// <summary>
    /// 创建方法的特化版本（替换类型参数）
    /// </summary>
    private FuncLangValue CreateSpecializedMethod(FuncLangValue originalMethod, Dictionary<string, string> typeMapping)
    {
        // 如果没有类型映射，直接返回原始方法
        if (typeMapping.Count == 0)
            return originalMethod;

        // 创建新的参数列表，替换类型参数
        List<LangId>? newIds = null;
        if (originalMethod.Ids != null)
        {
            newIds = new List<LangId>();
            foreach (var param in originalMethod.Ids)
            {
                var paramType = ReplaceTypeParameters(param.AssumptionType ?? "", typeMapping);
                // 创建新的参数，使用替换后的类型
                var newParam = new LangId(param.IdName, paramType, param.DefaultValue, param.IsParams, param.Position);
                newIds.Add(newParam);
            }
        }

        // 替换返回类型
        var returnType = ReplaceTypeParameters(originalMethod.Id?.AssumptionType ?? "", typeMapping);

        // 创建新的函数值，使用替换后的参数和返回类型
        var newId = originalMethod.Id != null
            ? new LangId(originalMethod.Id.IdName, returnType, originalMethod.Id.DefaultValue, originalMethod.Id.IsParams, originalMethod.Id.Position)
            : null;

        return new FuncLangValue(newId, newIds ?? [], originalMethod.BlockStatement);
    }

    /// <summary>
    /// 解析简单类型名称
    /// </summary>
    private string ResolveSimpleTypeName(string typeName)
    {
        // 将Old8Lang类型名称转换为字节码表示
        return typeName.ToLower() switch
        {
            "int" => "int",
            "string" => "string",
            "double" => "double",
            "bool" => "bool",
            "char" => "char",
            "void" => "void",
            "object" => "object",
            _ => typeName
        };
    }

    /// <summary>
    /// 替换类型字符串中的类型参数（支持嵌套泛型）
    /// 例如：SortedList<T> + {T: Number} => SortedList<Number>
    /// </summary>
    private string ReplaceTypeParameters(string typeName, Dictionary<string, string> typeMapping)
    {
        if (string.IsNullOrEmpty(typeName) || typeMapping.Count == 0)
            return typeName;

        // 可空注解 T?：先替换基础类型再补回 ?，否则 T? 整体匹配不到映射
        if (typeName.EndsWith('?'))
        {
            var replacedBase = ReplaceTypeParameters(typeName[..^1].Trim(), typeMapping);
            return replacedBase.EndsWith('?') ? replacedBase : replacedBase + "?";
        }

        // 如果类型名称不包含泛型参数标记，直接检查是否需要替换
        if (!typeName.Contains('<') && !typeName.Contains('$'))
        {
            return typeMapping.TryGetValue(typeName, out var mappedType) ? mappedType : typeName;
        }

        // 处理泛型类型：ClassName<T1, T2, ...>
        if (typeName.Contains('<'))
        {
            var genericStart = typeName.IndexOf('<');
            var genericEnd = typeName.LastIndexOf('>');

            if (genericStart > 0 && genericEnd > genericStart)
            {
                var baseName = typeName.Substring(0, genericStart);
                var typeArgs = typeName.Substring(genericStart + 1, genericEnd - genericStart - 1);

                // 分割类型参数并递归替换
                var typeArgList = SplitGenericTypeArgs(typeArgs);
                var replacedTypeArgs = typeArgList.Select(arg => ReplaceTypeParameters(arg.Trim(), typeMapping)).ToArray();

                return $"{baseName}<{string.Join(", ", replacedTypeArgs)}>";
            }
        }

        // 处理特化类型：ClassName$T1_T2_...
        if (typeName.Contains('$'))
        {
            var dollarIndex = typeName.IndexOf('$');
            var baseName = typeName.Substring(0, dollarIndex);
            var typeArgs = typeName.Substring(dollarIndex + 1);

            // 分割类型参数并替换
            var typeArgList = typeArgs.Split('_');
            var replacedTypeArgs = typeArgList.Select(arg =>
                typeMapping.TryGetValue(arg, out var mappedType) ? mappedType : arg
            ).ToArray();

            return $"{baseName}${string.Join("_", replacedTypeArgs)}";
        }

        return typeName;
    }

    /// <summary>
    /// 分割泛型类型参数（考虑嵌套泛型）
    /// 例如：T, List<U>, Dict<K, V> => ["T", "List<U>", "Dict<K, V>"]
    /// </summary>
    private List<string> SplitGenericTypeArgs(string typeArgs)
    {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        int depth = 0;

        foreach (var ch in typeArgs)
        {
            if (ch == '<')
            {
                depth++;
                current.Append(ch);
            }
            else if (ch == '>')
            {
                depth--;
                current.Append(ch);
            }
            else if (ch == ',' && depth == 0)
            {
                result.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString());
        }

        return result;
    }

    // ===== 普通调用点的泛型类型实参推断 =====

    /// <summary>
    /// 省略类型参数的调用点在编译期无法确定类型实参时，写进特化名的动态占位类型名。
    /// </summary>
    /// <remarks>
    /// 虚拟机按动态类型执行，特化体里的 T 只用于形参/返回注解和运行期 <c>IsType</c> 校验；
    /// 映射成 <c>any</c> 后这些校验恒真，等价于解释器按实参实际值实例化泛型函数的效果，
    /// 因此同一份 <c>f$any</c> 特化可以服务任意运行期类型，不必在运行期再生成特化。
    /// </remarks>
    private const string DynamicTypeArgumentPlaceholder = "any";

    /// <summary>
    /// 确保泛型函数的特化版本已生成（同一次编译内每个特化只生成一次）。
    /// </summary>
    /// <remarks>
    /// 递归泛型函数（特化体里再次调用同一份特化）在编译期会重新进入生成流程：
    /// <see cref="BytecodeCompiler.GetFunctionIndex"/> 此时还查不到尚未注册完的函数，
    /// 因此用编译器级的「正在生成」标记让内层调用直接按名字发指令，避免无限递归生成。
    /// 函数元数据会在外层特化编译完成后入表，运行期按名字即可解析到。
    /// </remarks>
    private void EnsureSpecializedFunction(FuncLangValue genericFunc, IReadOnlyList<string> typeArguments,
        string specializedFuncName, bool skipConstraintValidation = false)
    {
        if (_compiler.GetFunctionIndex(specializedFuncName) != -1)
            return;

        if (!_compiler.TryBeginSpecializingFunction(specializedFuncName))
            return;

        try
        {
            GenerateSpecializedFunction(genericFunc, typeArguments.ToList(), specializedFuncName,
                skipConstraintValidation);
        }
        finally
        {
            _compiler.EndSpecializingFunction(specializedFuncName);
        }
    }

    /// <summary>
    /// 尽量在编译期确定表达式的静态类型名（内建类型用小写名，用户类型用原类型名）。
    /// </summary>
    /// <remarks>
    /// 只使用编译期可靠的证据：字面量、变量/形参/全局变量的类型注解、当前泛型特化的类型映射。
    /// 拿不到时返回 <c>null</c>，由调用方决定是退回动态分派还是报「请写显式类型参数」。
    /// </remarks>
    private string? TryGetStaticTypeName(LangExpression expression)
    {
        switch (expression)
        {
            case IntLangValue:
                return "int";
            case DoubleLangValue:
                return "double";
            case StringLangValue:
                return "string";
            case BoolLangValue:
                return "bool";
            case CharLangValue:
                return "char";
            case ScalarLiteralExpression literal:
                return literal.Kind switch
                {
                    LiteralKind.Int => "int",
                    LiteralKind.Double => "double",
                    LiteralKind.String => "string",
                    LiteralKind.RawString => "string",
                    LiteralKind.Bool => "bool",
                    LiteralKind.Char => "char",
                    _ => null
                };
            case Instance call:
                // 类构造表达式（Widget()）的静态类型就是类名，VM 函数表里没有构造函数的返回注解。
                if (_compiler.IsClassName(call.Id.IdName))
                    return call.Id.IdName;
                return GetCallReturnTypeName(call);
            case CallExpression call:
                // 类构造表达式（Widget()）在语法树里是 CallExpression，静态类型就是类名。
                if (_compiler.IsClassName(call.Id.IdName))
                    return call.Id.IdName;
                return GetCallReturnTypeName(call);
            case LangId id:
            {
                if (!TryGetIdentifierStaticTypeName(id, out var typeName))
                    return null;

                // 泛型函数体里形参注解仍是 T，按当前特化映射换成实际类型（T -> double）
                typeName = ReplaceTypeParameters(typeName, _compiler.CurrentTypeParameterMapping);
                return ResolveSimpleTypeName(typeName);
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// 取一组实参的静态类型名（拿不到的位置为 <c>null</c>），供重载选择使用。
    /// </summary>
    private List<string?> GetStaticArgumentTypeNames(IReadOnlyList<LangExpression> arguments)
    {
        var typeNames = new List<string?>(arguments.Count);
        foreach (var argument in arguments)
        {
            typeNames.Add(TryGetStaticTypeName(argument));
        }

        return typeNames;
    }

    /// <summary>
    /// 把函数调用的返回类型注解解析成静态类型名；没有注解或推断不出时返回 <c>null</c>。
    /// </summary>
    /// <remarks>
    /// 泛型函数在特化前不在函数表里（<see cref="BytecodeCompiler.GetFunctionReturnType"/> 查不到），
    /// 这里先按同一套规则推断内层调用的类型实参，再把返回注解里的 T 换成实际类型，
    /// 使 <c>wrap(identity(42))</c> 这类嵌套调用也能作为推断来源。
    /// </remarks>
    private string? GetCallReturnTypeName(Instance call) =>
        GetCallReturnTypeName(call.Id.IdName, call.Ids, call.Id.AssumptionType);

    /// <summary>
    /// 把 <see cref="CallExpression"/> 的返回类型注解解析成静态类型名；推断不出时返回 <c>null</c>。
    /// </summary>
    private string? GetCallReturnTypeName(CallExpression call) =>
        GetCallReturnTypeName(call.Id.IdName, call.Arguments, call.Id.AssumptionType);

    private string? GetCallReturnTypeName(
        string functionName,
        IReadOnlyList<LangExpression>? arguments,
        string callAnnotation = "")
    {
        // 构造函数调用 Class(...) 的静态类型就是类名本身。
        // 这里先于函数表查询，与调用生成时「类构造优先」的判定保持一致。
        if (_compiler.GetClassMetadata(functionName) is { } classMetadata)
            return classMetadata.Name;

        if (TryGetDeclaredCallableReturnTypeName(functionName, arguments?.Count, callAnnotation) is { } callableReturn)
            return callableReturn;

        var returnType = _compiler.GetFunctionReturnType(functionName);
        if (!string.IsNullOrEmpty(returnType))
            return ResolveSimpleTypeName(ReplaceTypeParameters(returnType, _compiler.CurrentTypeParameterMapping));

        if (!_compiler.IsGenericFunction(functionName) || arguments is null)
            return null;

        var genericFunc = _compiler.GenericFunctions[functionName];
        var annotation = genericFunc.Id?.AssumptionType;
        if (string.IsNullOrEmpty(annotation))
            return null;

        var typeArguments = TryInferTypeArgumentNames(genericFunc.GenericParameters, genericFunc.Ids, arguments,
            out var usesDynamicPlaceholder);
        // 动态占位不是可用的静态返回类型：让上层调用点自己退回动态占位或报错
        if (typeArguments is null || usesDynamicPlaceholder)
            return null;

        var mapping = new Dictionary<string, string>();
        for (var i = 0; i < genericFunc.GenericParameters!.Count && i < typeArguments.Count; i++)
            mapping[genericFunc.GenericParameters[i].Name] = typeArguments[i];

        return ResolveSimpleTypeName(ReplaceTypeParameters(annotation, mapping));
    }

    private string? TryGetDeclaredCallableReturnTypeName(string name, int? argumentCount, string annotation)
    {
        if (!TryGetIdentifierStaticTypeName(new LangId(name, annotation), out var typeName))
            return null;

        typeName = ReplaceTypeParameters(typeName.Trim(), _compiler.CurrentTypeParameterMapping);
        if (!TypeChecker.TryGetFunctionReturnType(typeName, argumentCount, out var returnType))
            return null;

        return ResolveSimpleTypeName(ReplaceTypeParameters(returnType, _compiler.CurrentTypeParameterMapping));
    }

    /// <summary>
    /// 按最近绑定解析标识符的静态类型注解；无注解的局部/形参/捕获变量仍遮蔽外层与全局同名绑定。
    /// </summary>
    private bool TryGetIdentifierStaticTypeName(LangId id, out string typeName)
    {
        var name = id.IdName;
        typeName = id.AssumptionType ?? "";
        if (!string.IsNullOrEmpty(typeName))
            return true;

        if (_compiler.IsLocalVariable(name))
        {
            typeName = _compiler.GetLocalType(name);
            if (!string.IsNullOrEmpty(typeName))
                return true;
            if (_compiler.IsParameter(name))
            {
                typeName = _compiler.GetParameterType(name);
                if (!string.IsNullOrEmpty(typeName))
                    return true;
            }

            typeName = _compiler.GetLocalBindingNameOfTypeHint(name);
            return !string.IsNullOrEmpty(typeName);
        }

        if (_compiler.IsCapturedVariable(name))
        {
            typeName = _compiler.GetCapturedVariableType(name);
            return !string.IsNullOrEmpty(typeName);
        }

        if (_compiler.IsParameter(name))
        {
            typeName = _compiler.GetParameterType(name);
            return !string.IsNullOrEmpty(typeName);
        }

        if (_compiler.IsGlobalVariable(name))
        {
            typeName = _compiler.GetGlobalVariableType(name);
            if (!string.IsNullOrEmpty(typeName))
                return true;
            typeName = _compiler.GetNameOfTypeHint(name);
            return !string.IsNullOrEmpty(typeName);
        }

        typeName = _compiler.GetNameOfTypeHint(name);
        return !string.IsNullOrEmpty(typeName);
    }

    /// <summary>
    /// 用一个形参注解模式匹配实参的静态类型名，把推出来的类型实参写进 <paramref name="mapping"/>。
    /// </summary>
    /// <returns>无法统一（例如 T 同时出现 int 与 string）时返回 false。</returns>
    private bool TryMatchGenericPattern(string pattern, string actualTypeName,
        HashSet<string> genericParameterNames, Dictionary<string, string> mapping)
    {
        pattern = pattern.Trim();
        actualTypeName = actualTypeName.Trim();
        if (pattern.Length == 0 || actualTypeName.Length == 0)
            return true;

        // 1. 形参本身就是类型参数：T
        if (genericParameterNames.Contains(pattern))
        {
            if (mapping.TryGetValue(pattern, out var existing))
            {
                if (string.Equals(existing, actualTypeName, StringComparison.OrdinalIgnoreCase))
                    return true;

                // f<T>(a:T, b:T) 传 int 与 double 时 T 取 double（与 TypeUnifier 的数值提升一致），
                // int 与 string 这类无法统一的组合直接判定推断失败。
                var promoted = PromoteNumericTypeNames(existing, actualTypeName);
                if (promoted is null)
                    return false;

                mapping[pattern] = promoted;
                return true;
            }

            mapping[pattern] = actualTypeName;
            return true;
        }

        // 2. 形参是泛型形状：List<T> / SortedList<T, U>
        var patternOpen = pattern.IndexOf('<');
        if (patternOpen < 0)
            return true; // 具体类型形参无需推断，兼容性交给运行期

        var patternBase = pattern[..patternOpen].Trim();
        var actualOpen = actualTypeName.IndexOf('<');
        if (actualOpen < 0)
            return true; // 实参静态类型不是泛型形状，不作为反例

        var actualBase = actualTypeName[..actualOpen].Trim();
        if (!string.Equals(patternBase, actualBase, StringComparison.OrdinalIgnoreCase))
            return true;

        var patternClose = pattern.LastIndexOf('>');
        var actualClose = actualTypeName.LastIndexOf('>');
        if (patternClose < patternOpen || actualClose < actualOpen)
            return true;

        var patternArgs = SplitGenericTypeArgs(pattern[(patternOpen + 1)..patternClose]);
        var actualArgs = SplitGenericTypeArgs(actualTypeName[(actualOpen + 1)..actualClose]);
        if (patternArgs.Count != actualArgs.Count)
            return false;

        for (var i = 0; i < patternArgs.Count; i++)
        {
            if (!TryMatchGenericPattern(patternArgs[i], actualArgs[i], genericParameterNames, mapping))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 合并两次推断结果：同类型保持，整型/浮点混合按 double 提升，其余组合返回 <c>null</c>。
    /// </summary>
    private static string? PromoteNumericTypeNames(string first, string second)
    {
        static bool IsNumeric(string name) => name is "int" or "long" or "short" or "byte" or "float" or "double" or "decimal";

        if (!IsNumeric(first) || !IsNumeric(second))
            return null;

        if (first is "double" or "float" or "decimal" || second is "double" or "float" or "decimal")
            return "double";
        if (first == "long" || second == "long")
            return "long";

        return "int";
    }

    /// <summary>
    /// 复用共享泛型推断：VM 侧补上类/record 元数据与现有静态类型名兜底，
    /// 使 Lambda 形参/成员访问和 record 实参参与同一套模式匹配。
    /// </summary>
    private List<string>? TryInferTypeArgumentNamesShared(
        IReadOnlyList<GenericParameter> genericParameters,
        IReadOnlyList<LangId> parameterIds,
        IReadOnlyList<LangExpression> arguments)
    {
        var fallbackTypes = new List<ITypeInfo?>(arguments.Count);
        foreach (var argument in arguments)
        {
            var staticTypeName = TryGetStaticTypeName(argument);
            fallbackTypes.Add(string.IsNullOrWhiteSpace(staticTypeName)
                ? null
                : new PrimitiveTypeInfo(staticTypeName));
        }

        var inference = new GenericTypeInference(
            new TypeAnnotationManager(new Old8Lang.Interpreter.VariateManager()))
        {
            ClassTypeResolver = name =>
                _compiler.GetClassMetadata(name) is not null ? new ClassTypeInfo(name) : null,
            MemberTypeResolver = (owner, member) => ResolveVmMemberType(owner.Name, member),
            IdentifierTypeResolver = id =>
            {
                var typeName = TryGetStaticTypeName(id);
                return string.IsNullOrWhiteSpace(typeName) ? null : new PrimitiveTypeInfo(typeName);
            },
            FunctionResolver = name =>
                _compiler.GenericFunctions.TryGetValue(name, out var function) ? function : null,
            CallReturnTypeResolver = (name, arguments, _) =>
            {
                var returnTypeName = GetCallReturnTypeName(name, arguments);
                return string.IsNullOrWhiteSpace(returnTypeName) ? null : new PrimitiveTypeInfo(returnTypeName);
            }
        };
        var mapping = inference.InferTypeArgumentsFromSyntax(
            genericParameters,
            parameterIds,
            arguments.ToList(),
            null,
            fallbackTypes);
        if (mapping is null)
        {
            return null;
        }

        var genericParameterNames = genericParameters.Select(p => p.Name).ToHashSet();
        var typeArguments = new List<string>(genericParameters.Count);
        foreach (var parameter in genericParameters)
        {
            if (!mapping.TryGetValue(parameter.Name, out var typeInfo) ||
                string.IsNullOrWhiteSpace(typeInfo.Name) ||
                genericParameterNames.Contains(typeInfo.Name))
            {
                return null;
            }

            typeArguments.Add(typeInfo.Name);
        }

        return typeArguments;
    }

    private ITypeInfo? ResolveVmMemberType(string ownerName, string memberName)
    {
        var genericStart = ownerName.IndexOf('<');
        var baseName = genericStart > 0 ? ownerName[..genericStart].Trim() : ownerName.Trim();
        var metadata = _compiler.GetClassMetadata(baseName);
        if (metadata is null)
        {
            return null;
        }

        foreach (var field in metadata.RecordFields)
        {
            if (field.Name == memberName)
            {
                return string.IsNullOrWhiteSpace(field.TypeName) || field.TypeName == "Dynamic"
                    ? new PrimitiveTypeInfo("any")
                    : new PrimitiveTypeInfo(field.TypeName);
            }
        }

        foreach (var field in metadata.Fields)
        {
            if (field.Name == memberName || field.Name == PropertyRuntime.BackingFieldName(memberName))
            {
                if (!string.IsNullOrWhiteSpace(field.TypeName) && field.TypeName != "Dynamic")
                {
                    return new PrimitiveTypeInfo(field.TypeName);
                }
            }
        }

        var getterName = PropertyRuntime.GetterName(memberName);
        foreach (var method in metadata.Methods)
        {
            if (method.Name == getterName && !string.IsNullOrWhiteSpace(method.Function.ReturnType) &&
                method.Function.ReturnType != "Dynamic")
            {
                return new PrimitiveTypeInfo(method.Function.ReturnType);
            }
        }

        return null;
    }

    /// <summary>
    /// 按形参注解与实参静态类型推断一套类型实参名；推断不完整时返回 <c>null</c>。
    /// </summary>
    /// <param name="usesDynamicPlaceholder">
    /// 是否用 <see cref="DynamicTypeArgumentPlaceholder"/> 补了编译期无法确定的类型实参
    /// （变量实参等）。为 true 时调用方应生成动态占位特化并跳过约束校验。
    /// </param>
    private List<string>? TryInferTypeArgumentNames(IReadOnlyList<GenericParameter>? genericParameters,
        IReadOnlyList<LangId>? parameterIds, IReadOnlyList<LangExpression> arguments,
        out bool usesDynamicPlaceholder)
    {
        usesDynamicPlaceholder = false;
        if (genericParameters is not { Count: > 0 } || parameterIds is null)
            return null;

        var sharedResult = TryInferTypeArgumentNamesShared(genericParameters, parameterIds, arguments);
        if (sharedResult is not null)
        {
            return sharedResult;
        }

        var genericParameterNames = genericParameters.Select(parameter => parameter.Name).ToHashSet();
        var mapping = new Dictionary<string, string>();

        // 形参注解就是类型参数本身（`x:T`）、但实参的静态类型编译期未知（变量实参等）：
        // 记下来，稍后用动态占位补，交给运行期的 IsType 按实际值校验。
        var runtimeOnlyParameters = new HashSet<string>();

        var argumentCount = Math.Min(arguments.Count, parameterIds.Count);
        for (var i = 0; i < argumentCount; i++)
        {
            var annotation = parameterIds[i].AssumptionType;
            if (string.IsNullOrEmpty(annotation))
                continue;

            var actualTypeName = TryGetStaticTypeName(arguments[i]);
            if (actualTypeName is null)
            {
                var trimmedAnnotation = annotation.Trim();
                if (genericParameterNames.Contains(trimmedAnnotation))
                    runtimeOnlyParameters.Add(trimmedAnnotation);
                continue;
            }

            // 实参静态类型仍是未映射的泛型参数名时不参与推断
            if (genericParameterNames.Contains(actualTypeName))
                continue;

            if (!TryMatchGenericPattern(annotation, actualTypeName, genericParameterNames, mapping))
                return null;
        }

        var typeArguments = new List<string>(genericParameters.Count);
        foreach (var parameter in genericParameters)
        {
            if (mapping.TryGetValue(parameter.Name, out var typeName) && !string.IsNullOrEmpty(typeName))
            {
                typeArguments.Add(typeName);
                continue;
            }

            // 注解牵涉到该类型参数、只是实参静态类型未知：退回动态占位特化，
            // 与解释器按运行期实参类型实例化泛型函数的行为一致。
            if (runtimeOnlyParameters.Contains(parameter.Name))
            {
                typeArguments.Add(DynamicTypeArgumentPlaceholder);
                usesDynamicPlaceholder = true;
                continue;
            }

            return null;
        }

        return typeArguments;
    }

    /// <summary>
    /// 生成省略类型参数的泛型函数调用：<c>second(1, 2.5)</c>。
    /// </summary>
    private void EmitImplicitGenericFunctionCall(Instance node, string funcName)
    {
        var genericFunc = _compiler.GenericFunctions[funcName];
        var typeArguments = TryInferTypeArgumentNames(genericFunc.GenericParameters, genericFunc.Ids, node.Ids,
            out var usesDynamicPlaceholder);
        if (typeArguments is null)
        {
            throw new InvalidOperationError(node,
                $"无法推断泛型函数 '{funcName}' 的类型参数",
                $"请使用显式类型参数调用，例如 {funcName}<int>(...)");
        }

        var specializedFuncName = $"{funcName}${string.Join("_", typeArguments)}";
        EnsureSpecializedFunction(genericFunc, typeArguments, specializedFuncName,
            skipConstraintValidation: usesDynamicPlaceholder);

        if (CallSpreadRuntime.HasSpread(node.Ids) || node.NamedArgs is { Count: > 0 })
        {
            EmitCallSpreadArguments(node.Ids, node.NamedArgs, specializedFuncName,
                _compiler.GetFunctionIndex(specializedFuncName), dynamicKind: false);
            return;
        }

        // 生成调用参数的字节码
        IReadOnlyDictionary<string, ITypeInfo>? inferredTypeInfos = null;
        if (genericFunc.GenericParameters is not null)
        {
            var mapping = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal);
            for (var i = 0; i < genericFunc.GenericParameters.Count && i < typeArguments.Count; i++)
            {
                mapping[genericFunc.GenericParameters[i].Name] = new PrimitiveTypeInfo(typeArguments[i]);
            }

            inferredTypeInfos = mapping;
        }

        for (var i = 0; i < node.Ids.Count; i++)
        {
            var argument = node.Ids[i];
            List<string>? expectedLambdaParamTypes = null;
            if (argument is FuncLangValue or LambdaExpression &&
                genericFunc.Ids is not null && i < genericFunc.Ids.Count)
            {
                expectedLambdaParamTypes = GenericTypeInference.ResolveFunctionParameterTypes(
                    genericFunc.Ids[i].AssumptionType, inferredTypeInfos);
            }

            if (expectedLambdaParamTypes is not null)
            {
                _compiler.ExpectedLambdaParamTypeNames.Push(expectedLambdaParamTypes);
            }

            try
            {
                argument.Accept(this);
            }
            finally
            {
                if (expectedLambdaParamTypes is not null)
                {
                    _compiler.ExpectedLambdaParamTypeNames.Pop();
                }
            }
        }

        // 生成函数调用字节码（与显式类型参数调用一致：按特化函数名发 Call）
        Emit(OpCode.Call, new object[] { node.Ids.Count, specializedFuncName });
    }

}

