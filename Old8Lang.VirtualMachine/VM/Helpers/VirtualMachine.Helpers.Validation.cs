using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>
/// VirtualMachine - 类型验证
/// </summary>
public partial class VirtualMachine
{
    private void ValidateConstructorParameterTypes(FunctionMetadata function, object?[] args, string className)
    {
        // 如果没有参数类型信息，跳过检查
        if (function.ParameterTypes == null || function.ParameterTypes.Count == 0)
            return;

        for (int i = 0; i < Math.Min(args.Length, function.ParameterTypes.Count); i++)
        {
            var expectedType = function.ParameterTypes[i];

            // 如果没有类型注解（空字符串），跳过检查
            if (string.IsNullOrEmpty(expectedType))
                continue;

            var actualValue = args[i];

            // 使用 CheckTypeMatch 进行类型检查
            if (!CheckTypeMatch(expectedType, actualValue))
            {
                var actualType = GetValueTypeName(actualValue);
                var paramName = i < function.Parameters.Count ? function.Parameters[i] : $"参数{i}";
                throw new TypeError(
                    new SourcePosition(0, 0),
                    expectedType,
                    actualType,
                    $"构造函数 '{className}' 的参数 '{paramName}' 类型不匹配"
                );
            }
        }
    }

    /// <summary>
    /// 验证实例/静态字段的访问权限（private / protected）。
    /// </summary>
    private void ValidateFieldAccess(string className, string fieldName, bool isStatic, Instruction instruction,
        ClassMetadata? objectClass = null)
    {
        var startClass = objectClass ?? FindClassMetadata(className);
        if (startClass == null) return;

        var moduleClasses = FindClassModule(startClass)?.BytecodeFile.Classes;
        ClassMetadata? declaringClass = null;
        FieldMetadata? fieldMetadata = null;
        var currentClass = startClass;
        while (currentClass != null)
        {
            var list = isStatic ? currentClass.StaticFields : currentClass.Fields;
            fieldMetadata = list.FirstOrDefault(f => f.Name == fieldName);
            if (fieldMetadata != null)
            {
                declaringClass = currentClass;
                break;
            }

            if (!string.IsNullOrEmpty(currentClass.BaseClassName))
            {
                var baseClassName = currentClass.BaseClassName;
                currentClass = moduleClasses?.FirstOrDefault(candidate => candidate.Name == baseClassName)
                    ?? FindClassMetadata(baseClassName);
            }
            else
            {
                break;
            }
        }

        if (fieldMetadata != null && declaringClass != null)
            ValidateFieldAccess(declaringClass, fieldMetadata, instruction);
    }

    private void ValidateFieldAccess(ClassMetadata declaringClass, FieldMetadata field, Instruction instruction)
    {
        if (field.AccessModifier == AccessModifier.Public)
        {
            return;
        }

        var allowDerived = field.AccessModifier == AccessModifier.Protected;
        if (IsAccessAllowedFromCallStack(declaringClass.Name, allowDerived))
        {
            return;
        }

        var modifierName = field.AccessModifier == AccessModifier.Private ? "private" : "protected";
        throw new AccessViolationError(GetPosition(instruction), field.Name, declaringClass.Name, modifierName);
    }

    private ClassMetadata? FindClassMetadata(string className)
    {
        var metadata = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == className);
        if (metadata != null) return metadata;
        _buildUsedExternalClass = true;
        return TryResolveClassByName(className, out var importedClass) ? importedClass : null;
    }

    private void ValidatePropertyAccessorAccess(ClassMetadata declaringClass, MethodMetadata method,
        Instruction instruction, string? displayName = null)
    {
        if (method.AccessModifier == AccessModifier.Public)
            return;
        var allowDerived = method.AccessModifier == AccessModifier.Protected;
        if (IsAccessAllowedFromCallStack(declaringClass.Name, allowDerived))
            return;
        var modifierName = method.AccessModifier == AccessModifier.Private ? "private" : "protected";
        throw new AccessViolationError(GetPosition(instruction), displayName ?? method.Name, declaringClass.Name, modifierName);
    }

    private bool IsAccessAllowedFromCallStack(string declaringClassName, bool allowDerived)
    {
        if (!CallStack.TryPeek(out var callFrame)) return false;
        var funcName = callFrame.Function.Name;
        var dotIndex = funcName?.IndexOf('.') ?? -1;
        if (dotIndex > 0)
        {
            var callerClassName = funcName![..dotIndex];
            return callerClassName == declaringClassName ||
                   (allowDerived && IsSubclassOf(callerClassName, declaringClassName));
        }

        return false;
    }

    private bool IsSubclassOf(string candidateClassName, string baseClassName)
    {
        var current = FindClassMetadata(candidateClassName);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (current != null && !string.IsNullOrEmpty(current.BaseClassName))
        {
            if (!visited.Add(current.Name)) break;
            if (current.BaseClassName == baseClassName) return true;
            current = FindClassMetadata(current.BaseClassName);
        }

        return false;
    }

    /// <summary>
    /// 沿类层级查找属性 getter：派生类先声明者优先，未命中再上溯父类。
    /// </summary>
    private (ClassMetadata DeclaringClass, MethodMetadata Getter)? FindPropertyGetterInHierarchy(
        ClassMetadata startClass, string propertyName)
    {
        if (!HasDeclaredPropertyAccessor(startClass) && string.IsNullOrEmpty(startClass.BaseClassName))
            return null;
        var classFile = ResolveClassFile(startClass);
        if (!HierarchyDeclaresPropertyAccessor(startClass, classFile))
            return null;
        var getterName = AST.PropertyRuntime.GetterName(propertyName);
        foreach (var (metadata, _) in GetClassHierarchyWithFiles(startClass, classFile))
        {
            var getter = metadata.Methods.FirstOrDefault(m => m.Name == getterName);
            if (getter is not null)
                return (metadata, getter);
        }

        return null;
    }

    /// <summary>
    /// 沿类层级查找属性 setter/init setter：派生类先声明者优先，未命中再上溯父类。
    /// </summary>
    private (ClassMetadata DeclaringClass, MethodMetadata Setter)? FindPropertyAccessorInHierarchy(
        ClassMetadata startClass, string propertyName)
    {
        if (!HasDeclaredPropertyAccessor(startClass) && string.IsNullOrEmpty(startClass.BaseClassName))
            return null;
        var classFile = ResolveClassFile(startClass);
        if (!HierarchyDeclaresPropertyAccessor(startClass, classFile))
            return null;
        var setterName = AST.PropertyRuntime.SetterName(propertyName);
        var initSetterName = AST.PropertyRuntime.InitSetterName(propertyName);
        foreach (var (metadata, _) in GetClassHierarchyWithFiles(startClass, classFile))
        {
            var setter = metadata.Methods.FirstOrDefault(m => m.Name == setterName || m.Name == initSetterName);
            if (setter is not null)
                return (metadata, setter);
        }

        return null;
    }


    private static bool HasDeclaredPropertyAccessor(ClassMetadata metadata)
    {
        foreach (var method in metadata.Methods)
        {
            if (method.Name.StartsWith(AST.PropertyRuntime.FieldPrefix, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    /// <summary>
    /// 热路径快速过滤：普通类的字段读写不构造属性名、不遍历层级迭代器。
    /// </summary>
    private bool HierarchyDeclaresPropertyAccessor(ClassMetadata startClass, BytecodeFile startFile)
    {
        var current = startClass;
        var currentFile = startFile;
        var guard = 0;
        while (current != null && guard++ < 64)
        {
            foreach (var method in current.Methods)
            {
                if (method.Name.StartsWith(AST.PropertyRuntime.FieldPrefix, StringComparison.Ordinal))
                    return true;
            }

            if (string.IsNullOrEmpty(current.BaseClassName))
                return false;
            var parent = ResolveDirectParent(current, currentFile);
            if (parent == null)
                return false;
            current = parent.Value.ParentClass;
            currentFile = parent.Value.ParentFile;
        }

        return false;
    }

    /// <summary>
    /// 验证字段赋值类型
    /// </summary>

    private void ValidateFieldType(string className, string fieldName, object? value, Instruction instruction,
        ClassMetadata? objectClass = null)
    {
        // 查找类元数据
        var classMetadata = objectClass ?? _bytecodeFile.Classes.FirstOrDefault(c => c.Name == className);
        if (classMetadata == null)
            return;

        var classFile = FindClassModule(classMetadata)?.BytecodeFile ?? _bytecodeFile;
        var fieldMetadata = GetClassHierarchyWithFiles(classMetadata, classFile)
            .SelectMany(entry => entry.Metadata.Fields)
            .FirstOrDefault(field => field.Name == fieldName);
        if (fieldMetadata != null)
            ValidateFieldType(classMetadata, fieldMetadata, value, instruction);
    }

    /// <summary>属性写入前校验别名、精化与强类型约束，失败时不进入访问器。</summary>
    private void ValidateConstrainedPropertyValue(MethodMetadata setter, string propertyName, object? value,
        Instruction instruction)
    {
        var annotation = setter.Function.ParameterTypes.LastOrDefault();
        if (!Old8Lang.TypeSystem.TypeAliasRuntime.MayRequireValidation(annotation) ||
            CheckTypeMatch(annotation!, value))
            return;
        throw new TypeError(GetPosition(instruction), annotation!, GetValueTypeName(value),
            $"属性 '{propertyName}' 类型不匹配");
    }

    private void ValidateFieldType(ClassMetadata classMetadata, FieldMetadata field, object? value, Instruction instruction)
    {
        if (string.IsNullOrEmpty(field.TypeName))
            return;

        // 如果字段类型包含泛型类型参数，尝试从类的泛型类型映射中替换
        var fieldTypeName = field.TypeName;
        // 特化类的字段类型已完成实参替换（如 list<int>），只有仍含类型参数时才需要映射。
        if (classMetadata.GenericTypeMapping is { Count: > 0 } mapping &&
            !string.Equals(Old8Lang.TypeSystem.TypeAliasRuntime.ReplaceTypeParameters(fieldTypeName, mapping), fieldTypeName,
                StringComparison.Ordinal))
        {
            // 检查 GenericTypeMapping 中是否包含泛型类型参数（如 Wrapper<T>）
            // 这是编译器的一个 bug，会导致类型解析错误
            // 作为临时变通方案，如果检测到这种情况，跳过类型检查
            bool hasNestedGenericMapping = classMetadata.GenericTypeMapping.Values.Any(v => v.Contains('<'));
            if (hasNestedGenericMapping)
            {
                // 跳过类型检查，因为编译器生成的 GenericTypeMapping 可能不正确
                return;
            }

            // 使用类的泛型类型映射替换字段类型中的泛型类型参数
            fieldTypeName = ResolveGenericType(fieldTypeName, classMetadata.GenericTypeMapping);
        }

        // 检查类型匹配
        if (!CheckTypeMatch(fieldTypeName, value))
        {
            var actualType = GetValueTypeName(value);
            throw new TypeError(
                GetPosition(instruction),
                fieldTypeName,
                actualType,
                $"字段 '{classMetadata.Name}.{field.Name}' 类型不匹配"
            );
        }
    }

    /// <summary>
    /// 验证静态字段赋值类型
    /// </summary>

    private void ValidateStaticFieldType(ClassMetadata classMetadata, string fieldName, object? value, Instruction instruction)
    {
        // 查找静态字段元数据
        var fieldMetadata = classMetadata.StaticFields.FirstOrDefault(f => f.Name == fieldName);
        if (fieldMetadata == null || string.IsNullOrEmpty(fieldMetadata.TypeName))
            return;

        // 检查类型匹配
        if (!CheckTypeMatch(fieldMetadata.TypeName, value))
        {
            var actualType = GetValueTypeName(value);
            throw new TypeError(
                GetPosition(instruction),
                fieldMetadata.TypeName,
                actualType,
                $"静态字段 '{classMetadata.Name}.{fieldName}' 类型不匹配"
            );
        }
    }

    /// <summary>
    /// 验证逻辑运算符的操作数类型
    /// </summary>

    private void ValidateLogicalOperand(VmValue value, string operatorName, Instruction instruction)
    {
        if (value.Kind == VmValueKind.Bool)
            return;

        if (value.Kind == VmValueKind.Object && value.ObjectRef is BoolLangValue)
            return;

        var actualType = GetValueTypeName(value);
        throw new TypeError(
            GetPosition(instruction),
            "bool",
            actualType,
            $"逻辑运算符 '{operatorName}' 的操作数必须是布尔类型"
        );
    }

    /// <summary>
    /// 执行函数并获取结果（用于异步调用与运算符重载分发）
    /// </summary>
    public object? ExecuteFunctionAndGetResult(FunctionMetadata function, object?[] args)
    {
        return ExecuteFunctionAndGetResult(function, args, constantPool: null);
    }

    public object? ExecuteFunctionAndGetResult(
        FunctionMetadata function,
        object?[] args,
        ConstantPool? constantPool)
    {
        // worker VM 在任务线程上执行时也必须能通过 VMContext 回查自身，
        // 否则异步数据流等需要回调 VM 的全局函数会拿不到上下文。
        var previousVm = VMContext.CurrentVM;
        VMContext.CurrentVM = this;
        try
        {
            int stackBefore = Stack.Count;
            CallFunction(function, args, constantPool);
            return Stack.Count > stackBefore ? Stack.PopObject() : null;
        }
        finally
        {
            VMContext.CurrentVM = previousVm;
        }
    }

    public object? ExecuteClosureAndGetResult(
        FunctionMetadata function,
        object?[] args,
        ClosureEnvironment closureEnvironment,
        ConstantPool? closureConstantPool = null)
    {
        var previousVm = VMContext.CurrentVM;
        VMContext.CurrentVM = this;
        try
        {
            CallClosureFunction(function, args, closureEnvironment, closureConstantPool);
            return Stack.Count > 0 ? Stack.PopObject() : null;
        }
        finally
        {
            VMContext.CurrentVM = previousVm;
        }
    }
}

/// <summary>
/// 虚拟机异常包装类
/// 用于在C#异常机制中传递Old8Lang的异常对象
/// </summary>
public sealed class VmException : Exception, Old8Lang.Runtime.IlSupport.ILanguageThrow
{
    private readonly object? _value;

    public VmException(object? value)
        : base(string.Empty)
    {
        _value = value;
    }

    public object? Value => _value;

    public override string Message => field ??= BuildMessage(_value);

    private static string BuildMessage(object? value)
    {
        if (value == null) return "null";
        if (value is LangValueType langValue) return langValue.ToDisplayString();
        return value.ToString() ?? "";
    }
}

/// <summary>
/// 对象相等性比较器 - 用于 GroupBy 操作的键比较
/// </summary>
internal class ObjectEqualityComparer : IEqualityComparer<object>
{
    public new bool Equals(object? x, object? y)
    {
        if (ReferenceEquals(x, y)) return true;
        if (x == null || y == null) return false;

        // 使用对象的 Equals 方法进行比较
        return x.Equals(y);
    }

    public int GetHashCode(object obj)
    {
        return obj?.GetHashCode() ?? 0;
    }

}
