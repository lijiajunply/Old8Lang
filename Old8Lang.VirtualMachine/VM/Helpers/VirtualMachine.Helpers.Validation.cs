using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>
/// VirtualMachine - 类型验证
/// </summary>
public partial class VirtualMachine
{
    /// <summary>
    /// 校验类实例化是否补齐了接口声明的全部方法；接口与 mixin 直接实例化由调用路径按 NAME_ERROR 拒绝。
    /// </summary>
    private readonly HashSet<ClassMetadata> _validatedInstantiableClasses =
        new(ReferenceEqualityComparer.Instance);
    private long _moduleTypeNameIndexVersion = -1;
    private HashSet<string>? _moduleDeclaredTypeNames;

    /// <summary>
    /// 模块可能声明了同名类/接口/mixin 时，类型断言必须走可见性解析，
    /// 不能只按 ClassInstanceLayout 名称匹配绕过跨模块隔离。
    /// </summary>
    private bool NeedsVisibleClassResolution(string typeName)
    {
        var version = _moduleRegistry.Version;
        if (version == 0) return false;
        if (_moduleTypeNameIndexVersion != version)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
            {
                var file = _moduleRegistry.GetModule(moduleName)?.BytecodeFile;
                if (file is null) continue;
                foreach (var cls in file.Classes) names.Add(cls.Name);
                foreach (var iface in file.Interfaces) names.Add(iface.Name);
                foreach (var mixin in file.Mixins) names.Add(mixin.Name);
            }

            _moduleDeclaredTypeNames = names;
            _moduleTypeNameIndexVersion = version;
        }

        if (_moduleDeclaredTypeNames is null || _moduleDeclaredTypeNames.Count == 0) return false;
        return _moduleDeclaredTypeNames.Contains(typeName.TrimEnd('?'));
    }

    private readonly Dictionary<(ClassMetadata Class, string Field), (ClassMetadata Owner, FieldMetadata Field)>
        _resolvedInstanceFields = new();

    private bool TryResolveInstanceField(ClassMetadata classMetadata, string fieldName,
        out ClassMetadata owner, out FieldMetadata field)
    {
        var key = (classMetadata, fieldName);
        if (_resolvedInstanceFields.TryGetValue(key, out var cached))
        {
            owner = cached.Owner;
            field = cached.Field;
            return true;
        }

        var classFile = ResolveClassFile(classMetadata);
        foreach (var (current, _) in GetClassHierarchyWithFiles(classMetadata, classFile))
        {
            var found = current.Fields.FirstOrDefault(candidate => candidate.Name == fieldName);
            if (found is null) continue;
            owner = current;
            field = found;
            _resolvedInstanceFields[key] = (current, found);
            return true;
        }

        owner = null!;
        field = null!;
        return false;
    }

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
        var callerClassName = DeclaringClassNameFromFunction(callFrame.Function);
        if (callerClassName is null) return false;
        return callerClassName == declaringClassName ||
               (allowDerived && IsSubclassOf(callerClassName, declaringClassName));
    }

    /// <summary>从函数名解析其所属类：普通方法为「类.方法」，默认值初始化函数为「&lt;default:类.方法#…&gt;」。</summary>
    private static string? DeclaringClassNameFromFunction(FunctionMetadata function)
    {
        var funcName = function.Name;
        if (funcName.StartsWith("<field_default:", StringComparison.Ordinal))
        {
            var end = funcName.EndsWith('>') ? funcName.Length - 1 : funcName.Length;
            var owner = funcName["<field_default:".Length..end];
            var ownerDot = owner.LastIndexOf('.');
            return ownerDot > 0 ? owner[..ownerDot] : null;
        }

        if (funcName.StartsWith("<default:", StringComparison.Ordinal))
        {
            var end = funcName.IndexOfAny(['#', '@']);
            if (end < 0) end = funcName.Length;
            var owner = funcName["<default:".Length..end];
            var ownerDot = owner.LastIndexOf('.');
            return ownerDot > 0 ? owner[..ownerDot] : null;
        }

        var dotIndex = funcName.LastIndexOf('.');
        return dotIndex > 0 ? funcName[..dotIndex] : null;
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

    private object? ValidateFieldType(string className, string fieldName, object? value, Instruction instruction,
        ClassMetadata? objectClass = null)
    {
        var classMetadata = objectClass ?? _bytecodeFile.Classes.FirstOrDefault(c => c.Name == className);
        if (classMetadata == null)
            return value;

        var classFile = FindClassModule(classMetadata)?.BytecodeFile ?? _bytecodeFile;
        var fieldMetadata = GetClassHierarchyWithFiles(classMetadata, classFile)
            .SelectMany(entry => entry.Metadata.Fields)
            .FirstOrDefault(field => field.Name == fieldName);
        return fieldMetadata != null
            ? ValidateFieldType(classMetadata, fieldMetadata, value, instruction)
            : value;
    }

    /// <summary>属性写入前按访问器形参注解校验并转换值，失败时不进入访问器。</summary>
    private object? ValidateConstrainedPropertyValue(MethodMetadata setter, string propertyName, object? value,
        Instruction instruction)
    {
        var annotation = setter.Function.ParameterTypes.LastOrDefault();
        if (string.IsNullOrWhiteSpace(annotation)) return value;
        if (!CheckTypeMatch(annotation, value))
            throw new TypeError(GetPosition(instruction), annotation, GetValueTypeName(value),
                $"属性 '{propertyName}' 类型不匹配");
        var coerced = CoerceDoubleObjectValue(annotation, value);
        RegisterAnnotatedCollection(coerced, annotation);
        return coerced;
    }

    /// <summary>
    /// 校验字段初始化默认值（含 <c>int → double</c> 提升与字段初值类型检查）。
    /// 未显式初始化（null）的字段保持 null，不在此处拒绝。
    /// </summary>
    private object? ValidateFieldInitializerValue(FieldMetadata field, object? value,
        string ownerName, Dictionary<string, string>? genericTypeMapping, SourcePosition position)
    {
        if (string.IsNullOrEmpty(field.TypeName)) return value;
        var fieldTypeName = field.TypeName;
        if (genericTypeMapping is { Count: > 0 } mapping &&
            !string.Equals(TypeAliasRuntime.ReplaceTypeParameters(fieldTypeName, mapping), fieldTypeName,
                StringComparison.Ordinal))
        {
            if (mapping.Values.Any(v => v.Contains('<'))) return value;
            fieldTypeName = ResolveGenericType(fieldTypeName, mapping);
        }

        if (TypeAliasRuntime.MayRequireValidation(fieldTypeName))
            TypeAliasRuntime.ValidateValueAt(fieldTypeName,
                InstanceMethods.Core.IlValueBridge.Wrap(value), position, field.Name);
        if (!CheckTypeMatch(fieldTypeName, value))
        {
            throw new TypeError(position, fieldTypeName, GetValueTypeName(value),
                $"字段 '{ownerName}.{field.Name}' 类型不匹配");
        }

        var coerced = CoerceDoubleObjectValue(fieldTypeName, value);
        RegisterAnnotatedCollection(coerced, fieldTypeName);
        return coerced;
    }

    private object? ValidateFieldType(ClassMetadata classMetadata, FieldMetadata field, object? value,
        Instruction instruction, ClassMetadata? genericContext = null)
    {
        if (string.IsNullOrEmpty(field.TypeName))
            return value;

        var context = genericContext ?? classMetadata;
        var fieldTypeName = field.TypeName;
        if (context.GenericTypeMapping is { Count: > 0 } mapping &&
            !string.Equals(TypeAliasRuntime.ReplaceTypeParameters(fieldTypeName, mapping), fieldTypeName,
                StringComparison.Ordinal))
        {
            var hasNestedGenericMapping = context.GenericTypeMapping.Values.Any(v => v.Contains('<'));
            if (hasNestedGenericMapping)
                return value;

            fieldTypeName = ResolveGenericType(fieldTypeName, context.GenericTypeMapping);
        }

        if (!CheckTypeMatch(fieldTypeName, value))
        {
            var actualType = GetValueTypeName(value);
            throw new TypeError(
                GetPosition(instruction),
                fieldTypeName,
                actualType,
                $"字段 '{context.Name}.{field.Name}' 类型不匹配"
            );
        }

        var coerced = CoerceDoubleObjectValue(fieldTypeName, value);
        RegisterAnnotatedCollection(coerced, fieldTypeName);
        return coerced;
    }

    private static void RegisterAnnotatedCollection(object? value, string? annotation)
    {
        if (value is null || string.IsNullOrWhiteSpace(annotation)) return;
        NativeNullableListTypeStore.RegisterValidated(value, annotation);
        NativeListElementAnnotationStore.RegisterValidated(value, annotation);
    }

    /// <summary>
    /// 验证静态字段赋值类型
    /// </summary>
    private object? ValidateStaticFieldType(ClassMetadata classMetadata, string fieldName, object? value,
        Instruction instruction)
    {
        var fieldMetadata = classMetadata.StaticFields.FirstOrDefault(f => f.Name == fieldName);
        if (fieldMetadata == null || string.IsNullOrEmpty(fieldMetadata.TypeName))
            return value;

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

        var coerced = CoerceDoubleObjectValue(fieldMetadata.TypeName, value);
        RegisterAnnotatedCollection(coerced, fieldMetadata.TypeName);
        return coerced;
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
