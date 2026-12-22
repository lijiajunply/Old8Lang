using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;

namespace Old8Lang.Compiler.Specialization;

/// <summary>
/// 泛型方法特化器，用于为泛型函数创建具体的类型特化版本
/// </summary>
public static class GenericMethodSpecializer
{
    /// <summary>
    /// 从调用参数类型推断泛型类型参数
    /// </summary>
    public static Dictionary<string, Type>? InferTypeArguments(
        FuncLangValue funcValue,
        List<Type> argTypes,
        LocalManager local)
    {
        if (!funcValue.IsGeneric || funcValue.GenericParameters is null)
        {
            return null;
        }

        var typeArgMapping = new Dictionary<string, Type>();
        var funcIds = funcValue.Ids ?? [];

        // 检查参数数量（暂时只处理位置参数，忽略默认参数的复杂情况）
        // 如果实际参数少于函数参数，可能是用了默认参数，这会增加推断难度
        // 简单起见，我们只使用提供的参数进行推断
        
        for (int i = 0; i < argTypes.Count && i < funcIds.Count; i++)
        {
            var paramId = funcIds[i];
            var paramTypeAnnotation = paramId.AssumptionType;
            if (string.IsNullOrEmpty(paramTypeAnnotation)) continue;

            var argType = argTypes[i];
            MatchTypePattern(paramTypeAnnotation, argType, typeArgMapping);
        }

        // 检查是否所有泛型参数都已推断
        foreach (var genericParam in funcValue.GenericParameters)
        {
            if (!typeArgMapping.ContainsKey(genericParam.Name))
            {
                // 无法推断所有类型参数
                return null;
            }
        }

        return typeArgMapping;
    }

    /// <summary>
    /// 基于调用 AST 复用共享泛型推断（含 Lambda 签名与 record/类成员），
    /// 并返回保留集合元素类型的源类型名，避免 IL 侧 CLR 容器降级丢失 list&lt;User&gt;。
    /// </summary>
    public static InferredGenericTypeArguments? InferTypeArgumentsDetailed(
        FuncLangValue funcValue,
        List<LangExpression> callArguments,
        LocalManager local)
    {
        if (!funcValue.IsGeneric || funcValue.GenericParameters is null)
        {
            return null;
        }

        var fallbackTypes = new List<ITypeInfo?>(callArguments.Count);
        foreach (var argument in callArguments)
        {
            if (argument is LambdaExpression)
            {
                fallbackTypes.Add(null);
                continue;
            }

            var inferredType = argument.Accept(new TypeInferenceVisitor(local));
            fallbackTypes.Add(inferredType is null ? null : ClrTypeLowering.FromClrType(inferredType));
        }

        var manager = local.Interpreter?.TypeAnnotationManager ??
                      new TypeAnnotationManager(local.Interpreter?.Manager ??
                                                new Interpreter.VariateManager());
        var inference = new GenericTypeInference(manager)
        {
            ClassTypeResolver = name =>
                local.ClassVar.TryGetValue(name, out var classType)
                    ? ClrTypeLowering.FromClrType(classType)
                    : null,
            IdentifierTypeResolver = id => ResolveLocalSourceType(local, id),
            MemberTypeResolver = (owner, member) => ResolveClrMemberType(local, owner.Name, member),
            FunctionResolver = name =>
                local.GenericFunctions.TryGetValue(name, out var function) ? function : null
        };
        var syntaxMapping = inference.InferTypeArgumentsFromSyntax(
            funcValue.GenericParameters,
            funcValue.Ids,
            callArguments,
            local.Interpreter?.Manager,
            fallbackTypes);
        if (syntaxMapping is null)
        {
            return null;
        }

        var result = new Dictionary<string, Type>();
        var sourceNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var genericParameter in funcValue.GenericParameters)
        {
            if (!syntaxMapping.TryGetValue(genericParameter.Name, out var inferredTypeInfo))
            {
                return null;
            }

            var sourceName = FormatSourceTypeName(inferredTypeInfo);
            sourceNames[genericParameter.Name] = sourceName;
            result[genericParameter.Name] = ResolveClrTypeName(sourceName, local);
        }

        return new InferredGenericTypeArguments(result, sourceNames);
    }

    /// <summary>
    /// 兼容旧调用点：只返回 CLR 类型映射。
    /// </summary>
    public static Dictionary<string, Type>? InferTypeArguments(
        FuncLangValue funcValue,
        List<LangExpression> callArguments,
        LocalManager local) =>
        InferTypeArgumentsDetailed(funcValue, callArguments, local)?.Types;

    /// <summary>
    /// 从 IL 局部元数据还原调用实参的源类型（含显式注解与逻辑集合元素类型）。
    /// </summary>
    internal static ITypeInfo? ResolveLocalSourceType(LocalManager local, LangId id)
    {
        if (local.NarrowedVarTypes.TryGetValue(id.IdName, out var narrowed))
        {
            return ClrTypeLowering.FromClrType(narrowed);
        }

        var annotation = local.GetEffectiveLocalAnnotation(id.IdName);
        if (string.IsNullOrWhiteSpace(annotation) &&
            local.Globals is { } globals &&
            globals.IsGlobalScoped(id.IdName))
        {
            annotation = globals.GetScopedAnnotation(id.IdName);
        }

        if (!string.IsNullOrWhiteSpace(annotation))
        {
            return ResolveSourceAnnotation(annotation, local);
        }

        if (local.LogicalVarTypes.TryGetValue(id.IdName, out var logical))
        {
            return logical;
        }

        if (local.LocalVarTypes.TryGetValue(id.IdName, out var localType))
        {
            return ClrTypeLowering.FromClrType(localType);
        }

        return null;
    }

    internal static ITypeInfo ResolveSourceAnnotation(string annotation, LocalManager local)
    {
        var trimmed = annotation.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["const".Length..].Trim();
        }

        return local.Interpreter?.TypeAnnotationManager?.GetTypeFamily().GetType(trimmed)
               ?? new PrimitiveTypeInfo(trimmed);
    }

    private static string FormatSourceTypeName(ITypeInfo typeInfo)
    {
        switch (typeInfo)
        {
            case GenericTypeInfo { IsGenericInstance: true, TypeArguments: not null } generic:
            {
                var ordered = generic.TypeParameters
                    .Where(generic.TypeArguments.ContainsKey)
                    .Select(parameter => FormatSourceTypeName(generic.TypeArguments[parameter]))
                    .ToList();
                if (ordered.Count == generic.TypeParameters.Count && ordered.Count > 0)
                {
                    return $"{generic.Name}<{string.Join(", ", ordered)}>";
                }

                return $"{generic.Name}<{string.Join(", ", generic.TypeArguments.Values.Select(FormatSourceTypeName))}>";
            }
            case NullableTypeInfo nullable:
                return $"{FormatSourceTypeName(nullable.UnderlyingType)}?";
            case UnionTypeInfo union:
                return string.Join(" | ", union.Members.Select(FormatSourceTypeName));
            case PrimitiveTypeInfo primitive:
                return primitive.Name;
            case ClassTypeInfo classInfo:
                return classInfo.Name;
            case InterfaceTypeInfo interfaceInfo:
                return interfaceInfo.Name;
            default:
                return typeInfo.Name;
        }
    }

    public static string BuildSpecializationKey(
        string funcName,
        IEnumerable<string> typeArgNames) =>
        $"{funcName}${string.Join("_", typeArgNames)}";

    private static Type ResolveClrTypeName(string typeName, LocalManager local)
    {
        var trimmed = typeName.Trim();
        var nullableIndex = trimmed.IndexOf('?');
        if (nullableIndex > 0)
        {
            trimmed = trimmed[..nullableIndex].Trim();
        }

        var genericStart = trimmed.IndexOf('<');
        var baseName = genericStart > 0 ? trimmed[..genericStart].Trim() : trimmed;
        if (local.ClassVar.TryGetValue(baseName, out var classType))
        {
            return classType;
        }

        if (genericStart > 0)
        {
            return baseName.ToLowerInvariant() switch
            {
                "list" => typeof(List<object>),
                "array" => typeof(object[]),
                "dict" or "dictionary" => typeof(Dictionary<object, object>),
                _ => typeof(object)
            };
        }

        var lowered = ClrTypeLowering.ToClrType(new PrimitiveTypeInfo(trimmed));
        return lowered == typeof(object) && baseName != "object"
            ? typeof(object)
            : lowered;
    }

    private static ITypeInfo? ResolveClrMemberType(LocalManager local, string ownerName, string memberName)
    {
        var genericStart = ownerName.IndexOf('<');
        var baseName = genericStart > 0 ? ownerName[..genericStart].Trim() : ownerName.Trim();
        if (!local.ClassVar.TryGetValue(baseName, out var ownerType) &&
            !local.ClassVar.TryGetValue(ownerName, out ownerType))
        {
            return null;
        }

        try
        {
            if (ownerType is TypeBuilder pendingOwner &&
                local.BuildingClassMethods.TryGetValue(pendingOwner, out var pendingMethods))
            {
                var pendingGetter = pendingMethods.FirstOrDefault(method =>
                    method.Name == PropertyRuntime.GetterName(memberName));
                if (pendingGetter is not null)
                {
                    return ClrTypeLowering.FromClrType(pendingGetter.ReturnType);
                }

                var pendingField = local.FieldVar.GetValueOrDefault(memberName);
                return pendingField is null ? null : ClrTypeLowering.FromClrType(pendingField.FieldType);
            }

            var getter = ownerType.GetMethod(PropertyRuntime.GetterName(memberName),
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static,
                null, Type.EmptyTypes, null);
            if (getter is not null)
            {
                return ClrTypeLowering.FromClrType(getter.ReturnType);
            }

            var field = ownerType.GetField(memberName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            if (field is not null)
            {
                return ClrTypeLowering.FromClrType(field.FieldType);
            }

            var property = ownerType.GetProperty(memberName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            return property is null ? null : ClrTypeLowering.FromClrType(property.PropertyType);
        }
        catch (Exception caughtException) when (caughtException is TargetInvocationException or AmbiguousMatchException or ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
            return null;
        }
    }

    /// <summary>
    /// 按形参注解与实参类型推断泛型类型参数。
    /// </summary>
    public static Dictionary<string, Type>? InferTypeArgumentsFromAnnotations(
        IReadOnlyList<string?> parameterAnnotations,
        IReadOnlyList<Type> argumentTypes)
    {
        var mapping = new Dictionary<string, Type>();
        for (var i = 0; i < argumentTypes.Count && i < parameterAnnotations.Count; i++)
        {
            var annotation = parameterAnnotations[i];
            if (string.IsNullOrEmpty(annotation))
            {
                continue;
            }

            MatchTypePattern(annotation, argumentTypes[i], mapping);
        }

        return mapping.Count == 0 ? null : mapping;
    }

    private static bool MatchTypePattern(string pattern, Type actualType, Dictionary<string, Type> mapping)
    {
        pattern = pattern.Trim();
        
        // 1. 单个泛型参数 "T"
        if (IsGenericParamName(pattern))
        {
            if (mapping.TryGetValue(pattern, out var existingType))
            {
                if (existingType == actualType)
                {
                    return true;
                }

                // f<T>(a:T, b:T) 传 int 与 double 时 T 应取 double（数值提升），
                // int 与 string 这类无法统一的组合仍返回 false，调用点退回动态路径。
                var merged = TypeUnifier.FindCommonType(existingType, actualType);
                if (merged != typeof(object) && merged != typeof(void))
                {
                    mapping[pattern] = merged;
                    return true;
                }

                return false;
            }
            mapping[pattern] = actualType;
            return true;
        }

        // 2. 泛型类型 "List<T>"
        var patternGenericStart = pattern.IndexOf('<');
        if (patternGenericStart != -1 && actualType.IsGenericType)
        {
            var patternBaseName = pattern.Substring(0, patternGenericStart).Trim();
            
            // 检查基础类型名称是否匹配 (例如 "List" 匹配 "List`1")
            // System.Type 的 Name 通常是 "List`1"
            var actualTypeName = actualType.Name;
            var backtickIndex = actualTypeName.IndexOf('`');
            var actualBaseName = backtickIndex != -1 ? actualTypeName.Substring(0, backtickIndex) : actualTypeName;

            if (patternBaseName != actualBaseName)
            {
                return false;
            }

            // 提取泛型参数
            var patternGenericEnd = pattern.LastIndexOf('>');
            if (patternGenericEnd == -1) return false;
            
            var patternGenericArgsStr = pattern.Substring(patternGenericStart + 1, patternGenericEnd - patternGenericStart - 1);
            var patternArgs = SplitGenericArguments(patternGenericArgsStr);
            
            var actualArgs = actualType.GetGenericArguments();

            if (patternArgs.Count != actualArgs.Length) return false;

            for (int i = 0; i < patternArgs.Count; i++)
            {
                if (!MatchTypePattern(patternArgs[i], actualArgs[i], mapping))
                {
                    return false;
                }
            }

            return true;
        }

        // 3. 数组 "T[]" 或 "int[]"
        if (pattern.EndsWith("[]") && actualType.IsArray)
        {
            var elementPattern = pattern.Substring(0, pattern.Length - 2);
            var actualElementType = actualType.GetElementType();
            return actualElementType != null && MatchTypePattern(elementPattern, actualElementType, mapping);
        }

        return false;
    }

    private static bool IsGenericParamName(string name)
    {
        // 简单判断：大写字母开头，不包含特殊字符
        return !string.IsNullOrEmpty(name) && 
               char.IsUpper(name[0]) && 
               !name.Contains('<') && 
               !name.Contains('[') &&
               name != "List" && name != "Dictionary"; // 排除常见类型名
    }

    private static List<string> SplitGenericArguments(string args) => GenericArgumentTextSplitter.Split(args);

    /// <summary>
    /// 计算特化方法的 CLR 返回类型。
    /// </summary>
    /// <remarks>
    /// 调用点发射与类型推断必须得到同一个返回类型：前者按它决定是否补压 <c>VoidLangValue</c>，
    /// 后者按它决定语句丢弃是否 <c>pop</c>。两边各算一次容易在注解校正上漂移，这里统一入口。
    /// 缺少返回注解时按函数体 return 表达式推断，与普通函数一致，而不是当作 void。
    /// </remarks>
    public static Type ResolveSpecializedReturnType(FuncLangValue funcValue, GenericTypeResolver resolver,
        LocalManager local)
    {
        var annotation = funcValue.Id?.AssumptionType;
        if (!string.IsNullOrWhiteSpace(annotation))
        {
            return AST.Statement.IlReturnTypeHelper.Resolve(
                funcValue.Id,
                resolver.ResolveReturnType(annotation));
        }

        var inferenceLocal = CreateInferenceLocal(local, resolver);
        var parameterTypes = resolver.ResolveParameterTypes(funcValue.Ids ?? []);
        if (funcValue.Ids is not null)
        {
            for (var i = 0; i < funcValue.Ids.Count && i < parameterTypes.Length; i++)
            {
                var parameterId = funcValue.Ids[i];
                inferenceLocal.LocalVarTypes[parameterId.IdName] = parameterTypes[i];
                var parameterAnnotation = resolver.ResolveAnnotation(parameterId.AssumptionType);
                if (!string.IsNullOrWhiteSpace(parameterAnnotation))
                {
                    inferenceLocal.LocalVarAnnotations[parameterId.IdName] = parameterAnnotation;
                    inferenceLocal.LogicalVarTypes[parameterId.IdName] =
                        ResolveSourceAnnotation(parameterAnnotation, local);
                }
                else
                {
                    inferenceLocal.LogicalVarTypes[parameterId.IdName] =
                        ClrTypeLowering.FromClrType(parameterTypes[i]);
                }
            }
        }

        return FuncReturnTypeInferenceHelper.GetItemType(funcValue.BlockStatement, inferenceLocal);
    }

    /// <summary>
    /// 为返回类型推断与特化方法体创建独立的局部管理器，
    /// 避免推断副作用写回调用点或外层管理器的状态。
    /// </summary>
    internal static LocalManager CreateInferenceLocal(LocalManager local, GenericTypeResolver resolver)
    {
        var inferenceLocal = new LocalManager
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            CurrentGenericTypeResolver = resolver,
            Globals = local.Globals,
            GenericSpecializations = local.GenericSpecializations,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule
        };

        foreach (var (key, value) in local.DelegateVar)
        {
            inferenceLocal.DelegateVar[key] = value;
        }

        foreach (var (key, value) in local.ClassVar)
        {
            inferenceLocal.ClassVar[key] = value;
        }

        foreach (var (key, value) in local.GlobalStaticClasses)
        {
            inferenceLocal.GlobalStaticClasses[key] = value;
        }

        foreach (var (key, value) in local.FuncParameters)
        {
            inferenceLocal.FuncParameters[key] = value;
        }

        foreach (var (key, value) in local.GenericFunctions)
        {
            inferenceLocal.GenericFunctions[key] = value;
        }

        foreach (var (key, value) in local.GenericClasses)
        {
            inferenceLocal.GenericClasses[key] = value;
        }

        return inferenceLocal;
    }

    /// <summary>为泛型函数创建特化版本。</summary>
    public static MethodInfo CreateSpecialization(
        FuncLangValue funcValue,
        Dictionary<string, Type> typeArguments,
        LocalManager local,
        IReadOnlyDictionary<string, string>? sourceTypeNames = null) =>
        GenericMethodSpecializationEmitter.CreateSpecialization(funcValue, typeArguments, local, sourceTypeNames);
}
