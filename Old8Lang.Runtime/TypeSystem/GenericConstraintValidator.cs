using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 约束验证结果
/// </summary>
public class ConstraintValidationResult
{
    /// <summary>
    /// 验证是否成功
    /// </summary>
    public bool IsValid { get; }

    /// <summary>
    /// 错误消息（如果验证失败）
    /// </summary>
    public string? ErrorMessage { get; }

    /// <summary>
    /// 失败的约束（如果验证失败）
    /// </summary>
    public GenericConstraint? FailedConstraint { get; }

    private ConstraintValidationResult(bool isValid, string? errorMessage = null, GenericConstraint? failedConstraint = null)
    {
        IsValid = isValid;
        ErrorMessage = errorMessage;
        FailedConstraint = failedConstraint;
    }

    /// <summary>
    /// 创建成功结果
    /// </summary>
    public static ConstraintValidationResult Success() => new(true);

    /// <summary>
    /// 创建失败结果
    /// </summary>
    public static ConstraintValidationResult Failure(string errorMessage, GenericConstraint? failedConstraint = null)
        => new(false, errorMessage, failedConstraint);
}

/// <summary>
/// 泛型约束验证器
/// 用于验证类型参数是否满足泛型约束
/// </summary>
public static class GenericConstraintValidator
{
    /// <summary>
    /// Old8Lang 中的值类型列表
    /// </summary>
    private static readonly HashSet<string> ValueTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "int", "double", "bool", "char",
        "Int32", "Double", "Boolean", "Char",
        "IntLangValue", "DoubleLangValue", "BoolLangValue", "CharLangValue"
    };

    /// <summary>
    /// 验证泛型参数的所有约束
    /// </summary>
    /// <param name="genericParam">泛型参数定义</param>
    /// <param name="actualType">实际类型信息</param>
    /// <param name="typeArgumentMapping">类型参数映射（用于类型参数约束）</param>
    /// <param name="manager">变量管理器（用于查找类型定义）</param>
    /// <returns>验证结果</returns>
    public static ConstraintValidationResult Validate(
        GenericParameter genericParam,
        ITypeInfo actualType,
        Dictionary<string, ITypeInfo>? typeArgumentMapping,
        VariateManager? manager)
    {
        if (genericParam.StructuredConstraints is null || genericParam.StructuredConstraints.Count == 0)
        {
            return ConstraintValidationResult.Success();
        }

        foreach (var constraint in genericParam.StructuredConstraints)
        {
            var result = ValidateSingleConstraint(constraint, actualType, typeArgumentMapping, manager, genericParam.Name);
            if (!result.IsValid)
            {
                return result;
            }
        }

        return ConstraintValidationResult.Success();
    }

    /// <summary>
    /// 验证单个约束
    /// </summary>
    private static ConstraintValidationResult ValidateSingleConstraint(
        GenericConstraint constraint,
        ITypeInfo actualType,
        Dictionary<string, ITypeInfo>? typeArgumentMapping,
        VariateManager? manager,
        string genericParamName)
    {
        return constraint.Kind switch
        {
            GenericConstraintKind.New => ValidateNewConstraint(actualType, manager, genericParamName),
            GenericConstraintKind.Class => ValidateClassConstraint(actualType, genericParamName),
            GenericConstraintKind.Struct => ValidateStructConstraint(actualType, genericParamName),
            GenericConstraintKind.TypeName => ValidateTypeNameConstraint(constraint, actualType, manager, genericParamName),
            GenericConstraintKind.TypeParameter => ValidateTypeParameterConstraint(constraint, actualType, typeArgumentMapping, manager, genericParamName),
            _ => ConstraintValidationResult.Success()
        };
    }

    /// <summary>
    /// 验证 new() 约束
    /// 检查类型是否有无参构造函数（init 方法）
    /// </summary>
    private static ConstraintValidationResult ValidateNewConstraint(
        ITypeInfo actualType,
        VariateManager? manager,
        string genericParamName)
    {
        var typeName = actualType.Name;

        // 值类型总是满足 new() 约束
        if (IsValueType(typeName))
        {
            return ConstraintValidationResult.Success();
        }

        // 检查是否是 Old8Lang 类
        if (manager != null)
        {
            var typeTemplate = FindTypeTemplate(typeName, manager);
            if (typeTemplate != null)
            {
                // 检查是否有无参 init 方法
                if (HasParameterlessInit(typeTemplate))
                {
                    return ConstraintValidationResult.Success();
                }

                return ConstraintValidationResult.Failure(
                    $"类型 '{typeName}' 不满足泛型参数 '{genericParamName}' 的 new() 约束：类型没有无参构造函数（init 方法）",
                    GenericConstraint.CreateNew());
            }
        }

        // 检查 .NET 类型
        var dotNetType = GetDotNetType(typeName);
        if (dotNetType != null)
        {
            // 检查是否有无参公共构造函数
            var hasParameterlessCtor = dotNetType.GetConstructor(Type.EmptyTypes) != null;
            if (hasParameterlessCtor)
            {
                return ConstraintValidationResult.Success();
            }

            return ConstraintValidationResult.Failure(
                $"类型 '{typeName}' 不满足泛型参数 '{genericParamName}' 的 new() 约束：类型没有无参构造函数",
                GenericConstraint.CreateNew());
        }

        // 未知类型，默认通过（可能是动态类型）
        return ConstraintValidationResult.Success();
    }

    /// <summary>
    /// 验证 class 约束
    /// 检查类型是否是引用类型
    /// </summary>
    private static ConstraintValidationResult ValidateClassConstraint(
        ITypeInfo actualType,
        string genericParamName)
    {
        var typeName = actualType.Name;

        // 值类型不满足 class 约束
        if (IsValueType(typeName))
        {
            return ConstraintValidationResult.Failure(
                $"类型 '{typeName}' 不满足泛型参数 '{genericParamName}' 的 class 约束：'{typeName}' 是值类型，不是引用类型",
                GenericConstraint.CreateClass());
        }

        return ConstraintValidationResult.Success();
    }

    /// <summary>
    /// 验证 struct 约束
    /// 检查类型是否是值类型
    /// </summary>
    private static ConstraintValidationResult ValidateStructConstraint(
        ITypeInfo actualType,
        string genericParamName)
    {
        var typeName = actualType.Name;

        // 只有值类型满足 struct 约束
        if (!IsValueType(typeName))
        {
            return ConstraintValidationResult.Failure(
                $"类型 '{typeName}' 不满足泛型参数 '{genericParamName}' 的 struct 约束：'{typeName}' 不是值类型",
                GenericConstraint.CreateStruct());
        }

        return ConstraintValidationResult.Success();
    }

    /// <summary>
    /// 验证类型名称约束（接口或基类）
    /// </summary>
    private static ConstraintValidationResult ValidateTypeNameConstraint(
        GenericConstraint constraint,
        ITypeInfo actualType,
        VariateManager? manager,
        string genericParamName)
    {
        var constraintTypeName = constraint.TypeName!;
        var actualTypeName = actualType.Name;

        // 检查是否是同一类型
        if (string.Equals(actualTypeName, constraintTypeName, StringComparison.OrdinalIgnoreCase))
        {
            return ConstraintValidationResult.Success();
        }

        // 检查 Old8Lang 类型系统：继承链、接口实现（含父类型/父接口的传递闭包）与鸭子类型。
        // manager 可能为空（函数式泛型调用的推断路径），此时仍可从类型注册表查到已声明的类型。
        if (LanguageTypeSatisfies(actualTypeName, constraintTypeName, manager))
        {
            return ConstraintValidationResult.Success();
        }

        // 检查 .NET 类型兼容性
        var actualDotNetType = GetDotNetType(actualTypeName);
        var constraintDotNetType = GetDotNetType(constraintTypeName);

        if (actualDotNetType != null && constraintDotNetType != null)
        {
            if (constraintDotNetType.IsAssignableFrom(actualDotNetType))
            {
                return ConstraintValidationResult.Success();
            }
        }

        // 使用 ITypeInfo 的兼容性检查
        var constraintTypeInfo = manager?.Interpreter?.TypeAnnotationManager?.GetTypeFamily().GetType(constraintTypeName);
        if (constraintTypeInfo != null && actualType.IsCompatibleWith(constraintTypeInfo))
        {
            return ConstraintValidationResult.Success();
        }

        return ConstraintValidationResult.Failure(
            $"类型 '{actualTypeName}' 不满足泛型参数 '{genericParamName}' 的约束 '{constraintTypeName}'：类型没有实现接口或继承自该基类",
            constraint);
    }

    /// <summary>
    /// 按语言的类型声明关系检查实际类型是否满足类型名称约束。
    /// 支持同名类型、继承链、显式 implements、父类型实现的接口、父接口的传递闭包，
    /// 以及没有显式 implements 时的鸭子类型方法匹配。
    /// </summary>
    private static bool LanguageTypeSatisfies(
        string actualTypeName,
        string constraintTypeName,
        VariateManager? manager)
    {
        var actualTypeTemplate = FindTypeTemplate(actualTypeName, manager);
        if (actualTypeTemplate is null)
        {
            return false;
        }

        if (TemplateAssignableTo(actualTypeTemplate, constraintTypeName, manager, new HashSet<string>(StringComparer.OrdinalIgnoreCase)))
        {
            return true;
        }

        // 鸭子类型检查：检查类是否实现了接口的所有方法
        var constraintTypeTemplate = FindTypeTemplate(constraintTypeName, manager);
        return constraintTypeTemplate is { IsInterface: true } &&
               ImplementsInterfaceMethods(actualTypeTemplate, constraintTypeTemplate, manager);
    }

    /// <summary>
    /// 检查类型模板的可赋值关系：本类型、父类链、已实现接口及其父接口。
    /// </summary>
    private static bool TemplateAssignableTo(
        TypeTemplate actual,
        string targetName,
        VariateManager? manager,
        HashSet<string> visited)
    {
        if (!visited.Add(actual.ClassName))
        {
            return false;
        }

        if (string.Equals(actual.ClassName, targetName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 显式实现的接口；接口的父接口同样记录在 ImplementsNames 中
        foreach (var interfaceName in actual.ImplementsNames)
        {
            if (string.Equals(interfaceName, targetName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var interfaceTemplate = FindTypeTemplate(interfaceName, manager);
            if (interfaceTemplate is not null &&
                TemplateAssignableTo(interfaceTemplate, targetName, manager, visited))
            {
                return true;
            }
        }

        if (actual.ParentClassName is null)
        {
            return false;
        }

        if (string.Equals(actual.ParentClassName, targetName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var parentTemplate = FindTypeTemplate(actual.ParentClassName, manager);
        return parentTemplate is not null && TemplateAssignableTo(parentTemplate, targetName, manager, visited);
    }

    /// <summary>
    /// 检查类是否实现了接口的所有方法（鸭子类型检查）
    /// </summary>
    private static bool ImplementsInterfaceMethods(
        TypeTemplate classTemplate,
        TypeTemplate interfaceTemplate,
        VariateManager? manager)
    {
        // 收集接口的所有方法（包括父接口）
        var interfaceMethods = new HashSet<string>();
        CollectInterfaceMethodNames(interfaceTemplate, manager, interfaceMethods, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        // 如果接口没有方法，任何类型都满足约束
        if (interfaceMethods.Count == 0)
        {
            return true;
        }

        // 收集类的所有方法（包括父类继承的方法）
        var classMethods = new HashSet<string>();
        CollectClassMethodNames(classTemplate, manager, classMethods, new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        // 检查类是否实现了接口的所有方法
        return interfaceMethods.All(m => classMethods.Contains(m));
    }

    /// <summary>
    /// 收集接口声明的全部方法名（含父接口）。
    /// </summary>
    private static void CollectInterfaceMethodNames(
        TypeTemplate interfaceTemplate,
        VariateManager? manager,
        HashSet<string> methodNames,
        HashSet<string> visited)
    {
        if (!visited.Add(interfaceTemplate.ClassName))
        {
            return;
        }

        foreach (var (memberId, memberExpr) in interfaceTemplate.Variates)
        {
            if (memberExpr is FuncLangValue or MethodOverloadList)
            {
                methodNames.Add(memberId.IdName);
            }
        }

        foreach (var parentInterfaceName in interfaceTemplate.ImplementsNames)
        {
            var parentInterface = FindTypeTemplate(parentInterfaceName, manager);
            if (parentInterface is not null)
            {
                CollectInterfaceMethodNames(parentInterface, manager, methodNames, visited);
            }
        }

        if (interfaceTemplate.ParentClassName is not null &&
            FindTypeTemplate(interfaceTemplate.ParentClassName, manager) is { } parent)
        {
            CollectInterfaceMethodNames(parent, manager, methodNames, visited);
        }
    }

    /// <summary>
    /// 收集类可调用的全部实例/静态方法名（含父类继承的方法）。
    /// </summary>
    private static void CollectClassMethodNames(
        TypeTemplate classTemplate,
        VariateManager? manager,
        HashSet<string> methodNames,
        HashSet<string> visited)
    {
        if (!visited.Add(classTemplate.ClassName))
        {
            return;
        }

        foreach (var (memberId, memberExpr) in classTemplate.Variates)
        {
            if (memberExpr is FuncLangValue or MethodOverloadList)
            {
                methodNames.Add(memberId.IdName);
            }
        }

        foreach (var (memberId, memberExpr) in classTemplate.StaticVariates)
        {
            if (memberExpr is FuncLangValue or MethodOverloadList)
            {
                methodNames.Add(memberId.IdName);
            }
        }

        if (classTemplate.ParentClassName is not null &&
            FindTypeTemplate(classTemplate.ParentClassName, manager) is { } parent)
        {
            CollectClassMethodNames(parent, manager, methodNames, visited);
        }
    }

    /// <summary>
    /// 验证类型参数约束（T: U）
    /// </summary>
    private static ConstraintValidationResult ValidateTypeParameterConstraint(
        GenericConstraint constraint,
        ITypeInfo actualType,
        Dictionary<string, ITypeInfo>? typeArgumentMapping,
        VariateManager? manager,
        string genericParamName)
    {
        var constraintTypeParamName = constraint.TypeName!;

        // 从类型参数映射中获取约束类型参数的实际类型
        if (typeArgumentMapping == null || !typeArgumentMapping.TryGetValue(constraintTypeParamName, out var constraintActualType))
        {
            // 如果找不到映射，可能是约束引用了未解析的类型参数
            return ConstraintValidationResult.Failure(
                $"无法验证泛型参数 '{genericParamName}' 的类型参数约束 '{constraintTypeParamName}'：找不到类型参数 '{constraintTypeParamName}' 的实际类型",
                constraint);
        }

        // 检查 actualType 是否兼容 constraintActualType
        if (actualType.IsCompatibleWith(constraintActualType))
        {
            return ConstraintValidationResult.Success();
        }

        // 支持 Old8Lang 继承链/接口与 .NET 类型的跨类型参数约束（例如 where T: U）
        var typeNameCheck = ValidateTypeNameConstraint(
            GenericConstraint.CreateTypeName(constraintActualType.Name),
            actualType,
            manager,
            genericParamName);
        if (typeNameCheck.IsValid)
        {
            return ConstraintValidationResult.Success();
        }

        return ConstraintValidationResult.Failure(
            $"类型 '{actualType.Name}' 不满足泛型参数 '{genericParamName}' 的类型参数约束 '{constraintTypeParamName}'：'{actualType.Name}' 不兼容 '{constraintActualType.Name}'",
            constraint);
    }

    /// <summary>
    /// 检查类型是否是值类型
    /// </summary>
    private static bool IsValueType(string typeName)
    {
        return ValueTypes.Contains(typeName);
    }

    /// <summary>
    /// 查找类型模板
    /// </summary>
    private static TypeTemplate? FindTypeTemplate(string typeName, VariateManager? manager)
    {
        // 优先从变量管理器（当前解释器作用域）查找
        if (manager is not null && manager.GetAny(new LangId(typeName)) is TypeTemplate scopedTemplate)
        {
            return scopedTemplate;
        }

        // 退回全局类型注册表（解释器/编译器声明阶段登记的类型）
        return TypeTemplate.FindType(typeName);
    }

    /// <summary>
    /// 检查类型是否有无参 init 方法
    /// </summary>
    private static bool HasParameterlessInit(TypeTemplate typeTemplate)
    {
        foreach (var (memberId, memberExpr) in typeTemplate.Variates)
        {
            if (memberId.IdName != "init")
            {
                continue;
            }

            // 单个 init
            if (memberExpr is FuncLangValue funcValue && HasNoRequiredParameters(funcValue))
            {
                return true;
            }

            // 重载的 init（多个 init 会被合并成 MethodOverloadList）
            if (memberExpr is MethodOverloadList overloadList &&
                overloadList.Overloads.Any(HasNoRequiredParameters))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 函数是否没有必需参数（无参或所有参数都有默认值）。
    /// </summary>
    private static bool HasNoRequiredParameters(FuncLangValue funcValue)
    {
        return funcValue.Ids is null ||
               funcValue.Ids.Count == 0 ||
               funcValue.Ids.All(id => id.DefaultValue != null);
    }

    /// <summary>
    /// 获取 .NET 类型
    /// </summary>
    private static Type? GetDotNetType(string typeName)
    {
        return typeName.ToLowerInvariant() switch
        {
            "int" or "int32" => typeof(int),
            "double" => typeof(double),
            "bool" or "boolean" => typeof(bool),
            "char" => typeof(char),
            "string" => typeof(string),
            "object" => typeof(object),
            "list" => typeof(List<object>),
            "dictionary" or "dict" => typeof(Dictionary<object, object>),
            // 语言层约束名（`where T: comparable`）不是 CLR 类型名。
            "comparable" or "icomparable" => typeof(IComparable),
            _ => Type.GetType(typeName)
        };
    }

    /// <summary>
    /// 错误消息里的类型名走语言层写法，避免暴露 CLR 名称（如 `Object`）。
    /// </summary>
    private static string ToLanguageTypeName(Type type)
    {
        if (type == typeof(int)) return "int";
        if (type == typeof(double)) return "double";
        if (type == typeof(string)) return "string";
        if (type == typeof(bool)) return "bool";
        if (type == typeof(char)) return "char";
        if (type == typeof(object)) return "object";
        return type.Name;
    }

    /// <summary>
    /// 验证泛型参数的所有约束（使用 .NET Type）
    /// </summary>
    public static ConstraintValidationResult ValidateWithDotNetType(
        GenericParameter genericParam,
        Type actualType,
        Dictionary<string, Type>? typeArgumentMapping,
        VariateManager? manager = null)
    {
        if (genericParam.StructuredConstraints is null || genericParam.StructuredConstraints.Count == 0)
        {
            return ConstraintValidationResult.Success();
        }

        foreach (var constraint in genericParam.StructuredConstraints)
        {
            var result = ValidateSingleConstraintWithDotNetType(constraint, actualType, typeArgumentMapping, manager, genericParam.Name);
            if (!result.IsValid)
            {
                return result;
            }
        }

        return ConstraintValidationResult.Success();
    }

    /// <summary>
    /// 验证单个约束（使用 .NET Type）
    /// </summary>
    private static ConstraintValidationResult ValidateSingleConstraintWithDotNetType(
        GenericConstraint constraint,
        Type actualType,
        Dictionary<string, Type>? typeArgumentMapping,
        VariateManager? manager,
        string genericParamName)
    {
        return constraint.Kind switch
        {
            GenericConstraintKind.New => ValidateNewConstraintWithDotNetType(actualType, genericParamName),
            GenericConstraintKind.Class => ValidateClassConstraintWithDotNetType(actualType, genericParamName),
            GenericConstraintKind.Struct => ValidateStructConstraintWithDotNetType(actualType, genericParamName),
            GenericConstraintKind.TypeName => ValidateTypeNameConstraintWithDotNetType(constraint, actualType, manager, genericParamName),
            GenericConstraintKind.TypeParameter => ValidateTypeParameterConstraintWithDotNetType(constraint, actualType, typeArgumentMapping, manager, genericParamName),
            _ => ConstraintValidationResult.Success()
        };
    }

    private static ConstraintValidationResult ValidateNewConstraintWithDotNetType(Type actualType, string genericParamName)
    {
        // 值类型总是满足 new() 约束
        if (actualType.IsValueType)
        {
            return ConstraintValidationResult.Success();
        }

        // 检查是否有无参公共构造函数
        var hasParameterlessCtor = actualType.GetConstructor(Type.EmptyTypes) != null;
        if (hasParameterlessCtor)
        {
            return ConstraintValidationResult.Success();
        }

        return ConstraintValidationResult.Failure(
            $"类型 '{ToLanguageTypeName(actualType)}' 不满足泛型参数 '{genericParamName}' 的 new() 约束：类型没有无参构造函数",
            GenericConstraint.CreateNew());
    }

    private static ConstraintValidationResult ValidateClassConstraintWithDotNetType(Type actualType, string genericParamName)
    {
        if (actualType.IsValueType)
        {
            return ConstraintValidationResult.Failure(
                $"类型 '{ToLanguageTypeName(actualType)}' 不满足泛型参数 '{genericParamName}' 的 class 约束：'{ToLanguageTypeName(actualType)}' 是值类型，不是引用类型",
                GenericConstraint.CreateClass());
        }

        return ConstraintValidationResult.Success();
    }

    private static ConstraintValidationResult ValidateStructConstraintWithDotNetType(Type actualType, string genericParamName)
    {
        if (!actualType.IsValueType || actualType == typeof(void))
        {
            return ConstraintValidationResult.Failure(
                $"类型 '{ToLanguageTypeName(actualType)}' 不满足泛型参数 '{genericParamName}' 的 struct 约束：'{ToLanguageTypeName(actualType)}' 不是值类型",
                GenericConstraint.CreateStruct());
        }

        return ConstraintValidationResult.Success();
    }

    private static ConstraintValidationResult ValidateTypeNameConstraintWithDotNetType(
        GenericConstraint constraint,
        Type actualType,
        VariateManager? manager,
        string genericParamName)
    {
        var constraintTypeName = constraint.TypeName!;
        var constraintType = GetDotNetType(constraintTypeName);

        if (constraintType != null && constraintType.IsAssignableFrom(actualType))
        {
            return ConstraintValidationResult.Success();
        }

        // .NET 类型不匹配时，回退到语言层声明关系（继承链 / implements / 父接口），
        // 解释器与 IL 模式共用同一套判定，避免用户类被误拒。
        if (LanguageTypeSatisfies(actualType.Name, constraintTypeName, manager))
        {
            return ConstraintValidationResult.Success();
        }

        return ConstraintValidationResult.Failure(
            $"类型 '{ToLanguageTypeName(actualType)}' 不满足泛型参数 '{genericParamName}' 的约束 '{constraintTypeName}'：类型没有实现接口或继承自该基类",
            constraint);
    }

    private static ConstraintValidationResult ValidateTypeParameterConstraintWithDotNetType(
        GenericConstraint constraint,
        Type actualType,
        Dictionary<string, Type>? typeArgumentMapping,
        VariateManager? manager,
        string genericParamName)
    {
        var constraintTypeParamName = constraint.TypeName!;

        if (typeArgumentMapping == null || !typeArgumentMapping.TryGetValue(constraintTypeParamName, out var constraintActualType))
        {
            return ConstraintValidationResult.Failure(
                $"无法验证泛型参数 '{genericParamName}' 的类型参数约束 '{constraintTypeParamName}'：找不到类型参数的实际类型",
                constraint);
        }

        if (constraintActualType.IsAssignableFrom(actualType))
        {
            return ConstraintValidationResult.Success();
        }

        // 支持语言层继承链/接口约束（例如 where T: U，U 解析到语言基类）
        if (LanguageTypeSatisfies(actualType.Name, constraintActualType.Name, manager))
        {
            return ConstraintValidationResult.Success();
        }

        return ConstraintValidationResult.Failure(
            $"类型 '{actualType.Name}' 不满足泛型参数 '{genericParamName}' 的类型参数约束 '{constraintTypeParamName}'",
            constraint);
    }
}
