using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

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
        var asyncMethods = new List<(string methodName, AsyncFuncLangValue funcValue, bool isStatic, AccessModifier accessModifier)>();
        foreach (var (memberId, memberExpr) in typeTemplate.StaticVariates)
        {
            if (memberExpr is FuncLangValue funcValue)
            {
                methods.Add((memberId.IdName, funcValue, true, GetAccessModifier(memberId.Modifiers)));
            }
            else if (memberExpr is AsyncFuncLangValue asyncFuncValue)
            {
                asyncMethods.Add((memberId.IdName, asyncFuncValue, true, GetAccessModifier(memberId.Modifiers)));
            }
            else if (memberExpr is not TypeTemplate)
            {
                staticFields.Add((memberId.IdName, memberId.AssumptionType ?? "", memberExpr,
                    GetAccessModifier(memberId.Modifiers)));
            }
        }

        if (staticFields.Count == 0 && methods.Count == 0 && asyncMethods.Count == 0)
        {
            return;
        }

        // 静态初值不支持时由 DeclareClass 直接抛出，与普通类静态字段的行为保持一致。
        _compiler.DeclareClass(className, [], staticFields, methods, null, position: typeTemplate.Position,
            isUnion: typeTemplate.IsUnion,
            unionTags: typeTemplate.IsUnion ? ToUnionTagMetadata(typeTemplate.UnionTags) : null,
            unionDeclarationName: typeTemplate.IsUnion ? typeTemplate.ClassName : null,
            unionIdentity: typeTemplate.DeclarationIdentity,
            asyncMethods: asyncMethods);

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
                if (memberExpr is not (FuncLangValue or AsyncFuncLangValue or MethodOverloadList))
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
            var asyncMethods = new List<(string methodName, AsyncFuncLangValue funcValue, bool isStatic, AccessModifier accessModifier)>();

            // 实例方法
            foreach (var (memberId, memberExpr) in typeTemplate.Variates)
            {
                var accessModifier = GetAccessModifier(memberId.Modifiers);
                if (memberExpr is FuncLangValue funcValue)
                {
                    // 创建方法的特化版本（替换类型参数）
                    var specializedMethod = CreateSpecializedMethod(funcValue, typeMapping);
                    methods.Add((memberId.IdName, specializedMethod, false, accessModifier));
                }
                else if (memberExpr is MethodOverloadList overloadList)
                {
                    foreach (var overload in overloadList.Overloads)
                        methods.Add((memberId.IdName, CreateSpecializedMethod(overload, typeMapping), false, accessModifier));
                }
                else if (memberExpr is AsyncFuncLangValue asyncFuncValue)
                {
                    asyncMethods.Add((memberId.IdName,
                        CreateSpecializedAsyncMethod(asyncFuncValue, typeMapping), false, accessModifier));
                }
            }

            // 静态方法
            foreach (var (memberId, memberExpr) in typeTemplate.StaticVariates)
            {
                var accessModifier = GetAccessModifier(memberId.Modifiers);
                if (memberExpr is FuncLangValue funcValue)
                {
                    var specializedMethod = CreateSpecializedMethod(funcValue, typeMapping);
                    methods.Add((memberId.IdName, specializedMethod, true, accessModifier));
                }
                else if (memberExpr is MethodOverloadList overloadList)
                {
                    foreach (var overload in overloadList.Overloads)
                        methods.Add((memberId.IdName, CreateSpecializedMethod(overload, typeMapping), true, accessModifier));
                }
                else if (memberExpr is AsyncFuncLangValue asyncFuncValue)
                {
                    asyncMethods.Add((memberId.IdName,
                        CreateSpecializedAsyncMethod(asyncFuncValue, typeMapping), true, accessModifier));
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
                        ? [.. typeTemplate.RecordFields.Select(f => new RecordFieldMetadata
                            { Name = f.Name, TypeName = ReplaceTypeParameters(f.Type, typeMapping) })]
                        : null,
                    isUnion: typeTemplate.IsUnion,
                    unionTags: typeTemplate.IsUnion ? ToUnionTagMetadata(typeTemplate.UnionTags, typeMapping) : null,
                    unionDeclarationName: typeTemplate.IsUnion ? typeTemplate.ClassName : null,
                    unionIdentity: typeTemplate.DeclarationIdentity,
                    unionTypeArguments: typeTemplate.IsUnion ? [.. typeArguments] : null,
                    asyncMethods: asyncMethods);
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
        return [.. typeArguments.Select(typeArg =>
        {
            var resolvedType = ResolveSimpleTypeName(typeArg);
            return ReplaceTypeParameters(resolvedType, _compiler.CurrentTypeParameterMapping);
        })];
    }

    private List<UnionTagMetadata> ToUnionTagMetadata(
        IEnumerable<Statement.UnionTagSyntax> tags,
        Dictionary<string, string>? typeMapping = null) =>
        [.. tags.Select(tag => new UnionTagMetadata
        {
            Name = tag.Name,
            Fields = [.. tag.Fields.Select(field => new UnionTagFieldMetadata
            {
                Name = field.Name,
                TypeName = typeMapping is { Count: > 0 }
                    ? ReplaceTypeParameters(field.Type, typeMapping)
                    : field.Type
            })]
        })];

    /// <summary>
    /// 确保泛型类的某个特化版本已生成，返回特化类名（ClassName$Type1_Type2_...）。
    /// </summary>
    /// <summary>
    /// 把裸泛型类名注解（如 <c>Box</c>）解析为按默认类型实参特化的类名（如 <c>Box$string</c>）。
    /// 仅当模板所有类型参数都有默认类型时生效。
    /// </summary>
    private string? ResolveDefaultGenericClassAnnotation(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation))
            return annotation;
        var text = annotation.Trim();
        var prefix = string.Empty;
        if (text.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            prefix = text[..6];
            text = text[6..].Trim();
        }

        var nullable = text.EndsWith("?");
        var baseName = nullable ? text[..^1].Trim() : text;
        var suffix = nullable ? "?" : string.Empty;
        var genericStart = baseName.IndexOf('<');
        if (genericStart > 0 && baseName.EndsWith('>'))
        {
            // 只写了部分实参的注解（Pair<int>）与补齐默认类型后的写法指向同一特化。
            var genericName = baseName[..genericStart].Trim();
            var provided = Old8Lang.TypeSystem.TypeAliasRuntime.SplitTopLevel(baseName[(genericStart + 1)..^1], ',');
            if (_compiler.GenericClasses.TryGetValue(genericName, out var partialTemplate) &&
                partialTemplate.GenericParameters is { } partialParameters &&
                provided.Count < partialParameters.Count)
            {
                var filled = Old8Lang.TypeSystem.GenericDefaultResolver.Fill(partialParameters,
                    [.. provided.Select(static argument => argument.Trim())], partialTemplate.Position);
                return $"{prefix}{genericName}<{string.Join(", ", filled)}>{suffix}";
            }

            return annotation;
        }

        if (!_compiler.GenericClasses.TryGetValue(baseName, out var template) ||
            template.GenericParameters is not { Count: > 0 } parameters ||
            parameters.Any(parameter => parameter.DefaultType is null))
        {
            return annotation;
        }

        var typeArguments = Old8Lang.TypeSystem.GenericDefaultResolver.Fill(
            parameters, [], template.Position);
        var specialized = EnsureSpecializedClass(baseName, typeArguments);
        return prefix + specialized + suffix;
    }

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
    private bool TryCompileBareGenericStaticCall(Operation node, SourcePosition callPosition)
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
        EmitDotAccessBody(staticCall, false, callPosition);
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
            var (defaultValues, defaultInitializerIndices) =
                _compiler.PrepareParameterDefaults(specializedFuncName, specializedFunc.Ids);

            // 编译特化函数
            _compiler.CompileFunction(
                specializedFuncName,
                paramNames,
                paramTypes,
                defaultValues,
                specializedFunc.BlockStatement,
                returnType: specializedFunc.Id?.AssumptionType ?? "",
                discardParameters: ComputeDiscardParameters(specializedFunc.Ids),
                declarationPosition: specializedFunc.Position,
                defaultInitializerIndices: defaultInitializerIndices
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
    /// <param name="node">参数。</param>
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
}


