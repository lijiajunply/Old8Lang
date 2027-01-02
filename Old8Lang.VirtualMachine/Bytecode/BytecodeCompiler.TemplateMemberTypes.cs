using Old8Lang.AST.Expression;
using Old8Lang.AST;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode;

public partial class BytecodeCompiler
{
    private bool TryGetTemplateMemberType(string typeName, TypeTemplate template, string memberName,
        HashSet<string> visited, out string? memberType)
    {
        memberType = null;
        foreach (var pair in template.Variates)
        {
            if (pair.Key.IdName != memberName &&
                pair.Key.IdName != PropertyRuntime.GetterName(memberName))
                continue;
            memberType = ResolveTemplateMemberType(typeName, pair.Key, pair.Value);
            return true;
        }

        foreach (var pair in template.StaticVariates)
        {
            if (pair.Key.IdName != memberName &&
                pair.Key.IdName != PropertyRuntime.GetterName(memberName))
                continue;
            memberType = ResolveTemplateMemberType(typeName, pair.Key, pair.Value);
            return true;
        }

        if (template.ParentClassName is not null &&
            TryGetDeclaredMemberTypeCore(template.ParentClassName, memberName, visited, out memberType))
            return true;
        foreach (var mixin in template.MixinNames)
            if (TryGetDeclaredMemberTypeCore(mixin, memberName, visited, out memberType))
                return true;
        foreach (var iface in template.ImplementsNames)
            if (TryGetDeclaredMemberTypeCore(iface, memberName, visited, out memberType))
                return true;
        return false;
    }

    private static string? ResolveTemplateMemberType(string ownerTypeName, ClassMemberId memberId,
        LangExpression value)
    {
        switch (value)
        {
            case TypeTemplate nested:
                return nested.ClassName.Contains('.') || string.IsNullOrEmpty(ownerTypeName)
                    ? nested.ClassName
                    : ownerTypeName + "." + nested.ClassName;
            case FuncLangValue function:
                return NormalizeNameOfTypeName(function.Id?.AssumptionType);
            case MethodOverloadList overloads:
                return SingleNormalizedTypeName(overloads.Overloads.Select(o => o.Id?.AssumptionType));
        }

        return NormalizeNameOfTypeName(memberId.AssumptionType);
    }

    private static string? SingleNormalizedTypeName(IEnumerable<string?> annotations)
    {
        string? single = null;
        foreach (var annotation in annotations)
        {
            var normalized = NormalizeNameOfTypeName(annotation);
            if (normalized is null)
                return null;
            if (single is not null && single != normalized)
                return null;
            single = normalized;
        }

        return single;
    }

    private static string? NormalizeNameOfTypeName(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation))
            return null;
        var normalized = annotation.Trim();
        if (normalized.StartsWith("const", StringComparison.Ordinal) && normalized.Length > 5 &&
            char.IsWhiteSpace(normalized[5]))
            normalized = normalized[5..].Trim();
        if (normalized.EndsWith('?'))
            normalized = normalized[..^1].Trim();
        if (normalized.Length == 0)
            return null;
        foreach (var ch in normalized)
            if (!(char.IsLetterOrDigit(ch) || ch is '_' or '.' or '$'))
                return null;
        return normalized;
    }

    public void RecordNameOfTypeHint(string name, string? typeName)
    {
        var normalized = NormalizeNameOfTypeName(typeName);
        if (IsGlobalVariable(name) && !IsLocalVariable(name))
        {
            if (normalized is null)
                _globalNameOfTypeHints.Remove(name);
            else
                _globalNameOfTypeHints[name] = normalized;
            return;
        }

        _scopes.Peek().SetNameOfTypeHint(name, normalized);
    }

    public string GetNameOfTypeHint(string name)
    {
        var local = _scopes.Peek().GetNameOfTypeHint(name);
        if (!string.IsNullOrEmpty(local))
            return local;
        return _globalNameOfTypeHints.GetValueOrDefault(name, "");
    }

    public string GetLocalBindingNameOfTypeHint(string name)
    {
        return _scopes.Peek().GetBindingNameOfTypeHint(name);
    }

    private readonly Dictionary<string, string> _globalNameOfTypeHints = new(StringComparer.Ordinal);

    /// <summary>
    /// 检查变量是否在当前函数的捕获变量列表中
    /// </summary>
    public bool IsCapturedVariable(string name)
    {
        return _currentFunction?.CapturedVariables.Contains(name) ?? false;
    }

    /// <summary>
    /// 检查当前是否在主函数的顶层作用域中
    /// </summary>
    /// <returns>如果在主函数的顶层作用域中返回true</returns>
    public bool IsInMainFunctionTopLevel()
    {
        // 主函数名为 "<main>"，且作用域深度为 2（全局作用域 + 主函数作用域）
        return _currentFunction?.Name == "<main>" && _scopes.Count == 2;
    }

    // ===== 原生函数检查 =====

    public bool IsNativeFunction(string name)
    {
        return name switch
        {
            // 基础IO
            "PrintLine" or "Print" or "ReadLine" or
                // 类型转换
                "ToStr" or "ToInt" or "ToDouble" or "ToBool" or
                // 并发原语
                "Sleep" or "GetCurrentThreadId" or
                "MutexCreate" or "MutexLock" or "MutexUnlock" or "MutexDispose" or
                "ChannelCreate" or "ChannelSend" or "ChannelReceive" or "ChannelClose" or
                "SemaphoreCreate" or "SemaphoreAcquire" or "SemaphoreRelease" or
                // 线程相关
                "Spawn" or "spawn" => true,
            _ => false
        };
    }

    // ===== 类定义管理 =====

    public void DeclareClass(string className, List<string> fields)
    {
        DeclareClass(className, fields.Select(f => (f, "", (LangExpression?)null)).ToList(), [], [], null);
    }

    public void DeclareClass(string className, List<(string fieldName, LangExpression? initialValue)> fields,
        List<(string fieldName, LangExpression initialValue)> staticFields,
        List<(string methodName, FuncLangValue funcValue, bool isStatic, AccessModifier accessModifier)> methods,
        string? parentClassName,
        List<string>? implementsNames = null,
        List<string>? mixinNames = null)
    {
        // 转换为带类型的字段列表（类型为空字符串）
        var fieldsWithTypes = fields.Select(f => (f.fieldName, "", f.initialValue)).ToList();
        var staticFieldsWithTypes = staticFields.Select(f => (f.fieldName, "", f.initialValue)).ToList();
        DeclareClass(className, fieldsWithTypes, staticFieldsWithTypes, methods, parentClassName, implementsNames, mixinNames);
    }

    public void DeclareClass(string className, List<(string fieldName, string fieldType, LangExpression? initialValue)> fields,
        List<(string fieldName, string fieldType, LangExpression initialValue)> staticFields,
        List<(string methodName, FuncLangValue funcValue, bool isStatic, AccessModifier accessModifier)> methods,
        string? parentClassName,
        List<string>? implementsNames = null,
        List<string>? mixinNames = null)
    {
        var fieldsWithAccess = fields.Select(f => (f.fieldName, f.fieldType, f.initialValue, AccessModifier.Public)).ToList();
        var staticFieldsWithAccess = staticFields.Select(f => (f.fieldName, f.fieldType, f.initialValue, AccessModifier.Public)).ToList();
        DeclareClass(className, fieldsWithAccess, staticFieldsWithAccess, methods, parentClassName, implementsNames, mixinNames);
    }

    public void DeclareClass(
        string className,
        List<(string fieldName, string fieldType, LangExpression? initialValue, AccessModifier accessModifier)> fields,
        List<(string fieldName, string fieldType, LangExpression initialValue, AccessModifier accessModifier)> staticFields,
        List<(string methodName, FuncLangValue funcValue, bool isStatic, AccessModifier accessModifier)> methods,
        string? parentClassName,
        List<string>? implementsNames = null,
        List<string>? mixinNames = null,
        SourcePosition position = default,
        bool hasExplicitInit = false,
        SourcePosition initPosition = default,
        Dictionary<string, SourcePosition>? declaredMemberPositions = null,
        bool isRecord = false,
        List<RecordFieldMetadata>? recordFields = null,
        bool isUnion = false,
        List<UnionTagMetadata>? unionTags = null,
        string? unionDeclarationName = null,
        object? unionIdentity = null,
        List<string>? unionTypeArguments = null,
        Runtime.Contracts.BoundClassContract? classContract = null,
        List<(string methodName, AsyncFuncLangValue funcValue, bool isStatic, AccessModifier accessModifier)>? asyncMethods = null)
    {
        var classMetadata = new ClassMetadata
        {
            Name = className,
            BaseClassName = parentClassName,
            InterfaceNames = implementsNames ?? [],
            ImplementsInterfaces = implementsNames ?? [],
            // 与 MixinMetadata.Mixins 一样按「优先级从高到低」存储：`with A, B` 里 B 优先。
            // 分派与字段布局都按列表正序取第一个匹配项，避免两处再各写一次倒序逻辑。
            Mixins = ToMixinPriorityOrder(mixinNames),
            GenericTypeMapping = CurrentTypeParameterMapping.Count > 0
                ? new Dictionary<string, string>(CurrentTypeParameterMapping)
                : null,
            DeclarationPosition = position,
            HasExplicitInit = hasExplicitInit,
            InitPosition = initPosition,
            DeclaredMemberPositions = declaredMemberPositions != null
                ? new Dictionary<string, SourcePosition>(declaredMemberPositions, StringComparer.Ordinal)
                : new Dictionary<string, SourcePosition>(StringComparer.Ordinal),
            IsRecord = isRecord,
            RecordFields = recordFields ?? [],
            IsUnion = isUnion,
            UnionTags = unionTags ?? [],
            UnionDeclarationName = unionDeclarationName,
            UnionIdentity = unionIdentity ?? new object(),
            UnionTypeArguments = unionTypeArguments ?? [],
            Contract = classContract
        };

        // 处理实例字段
        foreach (var (fieldName, fieldType, initialValue, accessModifier) in fields)
        {
            var fieldMetadata = new FieldMetadata
            {
                Name = fieldName,
                AccessModifier = accessModifier,
                IsStatic = false,
                TypeName = string.IsNullOrEmpty(fieldType) ? null : fieldType
            };

            // 如果有初始值，只有可序列化标量才进常量池，其余编译成运行期初始化函数
            if (initialValue != null && TryEvaluateConstantExpression(initialValue, out var constantValue) &&
                IsStorableDefaultConstant(constantValue) &&
                (constantValue is not null || initialValue is ScalarLiteralExpression { IsImplicitFieldDefault: true } ||
                 !TypeSystem.TypeAliasRuntime.MayRequireValidation(fieldType)))
            {
                // 处理 null 默认值
                if (constantValue == null)
                {
                    fieldMetadata.IsDefaultNull = true;
                    fieldMetadata.DefaultValueIndex = -1;
                }
                else
                {
                    int constantIndex = ConstantPool.AddConstant(constantValue);
                    fieldMetadata.DefaultValueIndex = constantIndex;
                }
            }
            else if (initialValue != null)
            {
                // WHY: 非常量或非标量默认值不能在编译期求值，编译成 <field_default:类.字段> 函数，实例创建时按运行期作用域求值。
                CompileDeferredFieldInitializer(className, fieldName, initialValue);
                fieldMetadata.DefaultValueIndex = DeferredFieldInitializerMarker;
            }
            else
            {
                // 没有初始值，默认为 null
                fieldMetadata.IsDefaultNull = true;
                fieldMetadata.DefaultValueIndex = -1;
            }

            classMetadata.Fields.Add(fieldMetadata);
        }

        // 递归合并混入的 Mixin 字段（类自身字段优先，不覆盖已有同名字段）
        if (mixinNames is { Count: > 0 })
        {
            var visitedMixins = new HashSet<string>(StringComparer.Ordinal);
            MergeMixinFieldsIntoClass(classMetadata, mixinNames, visitedMixins);
        }

        // 处理静态字段
        foreach (var (fieldName, fieldType, initialValue, accessModifier) in staticFields)
        {
            var staticFieldMetadata = new FieldMetadata
            {
                Name = fieldName,
                AccessModifier = accessModifier,
                IsStatic = true,
                TypeName = string.IsNullOrEmpty(fieldType) ? null : fieldType
            };

            if (initialValue != null && TryEvaluateConstantExpression(initialValue, out var constantValue) &&
                IsStorableDefaultConstant(constantValue))
            {
                if (constantValue == null)
                {
                    staticFieldMetadata.IsDefaultNull = true;
                    staticFieldMetadata.DefaultValueIndex = -1;
                }
                else
                {
                    staticFieldMetadata.DefaultValueIndex = ConstantPool.AddConstant(constantValue);
                }
            }
            else if (initialValue != null)
            {
                // 运行期在首次访问该类的静态字段时求值，可引用此前赋值的顶层变量。
                CompileDeferredFieldInitializer(className, fieldName, initialValue);
                staticFieldMetadata.DefaultValueIndex = DeferredFieldInitializerMarker;
            }
            else
            {
                staticFieldMetadata.IsDefaultNull = true;
                staticFieldMetadata.DefaultValueIndex = -1;
            }

            classMetadata.StaticFields.Add(staticFieldMetadata);
        }

        // 先将类元数据添加到字节码文件中
        // 这样在编译方法体时，IsClassName 可以正确识别类名
        _bytecodeFile.Classes.Add(classMetadata);

        // 父类可能晚于子类声明，继承环只能在后声明的那个类登记时暴露（A -> B -> A）。
        // 不拦截的话，构造函数查找与字段布局会沿父链无限上溯。
        EnsureInheritanceChainIsAcyclic(classMetadata, position);

        // 先登记全部方法签名（占位元数据），再编译方法体：
        // 方法体里的隐式 this 调用、构造函数查找与父链判断都按方法表名匹配，
        // 签名先就位才能让「子类写在父类之前」的继承方法与 init 被发现。
        var methodBodies = new List<(MethodMetadata Method, FuncLangValue Body)>(methods.Count);
        foreach (var (methodName, funcValue, isStatic, accessModifier) in methods)
        {
            var methodMetadata = CreateClassMethodMetadata(methodName, isStatic, accessModifier,
                funcValue.Id?.AssumptionType ?? "");
            if (isStatic)
            {
                classMetadata.StaticMethods.Add(methodMetadata);
            }
            else
            {
                classMetadata.Methods.Add(methodMetadata);
            }

            methodBodies.Add((methodMetadata, funcValue));
        }

        var asyncMethodBodies = new List<(MethodMetadata Method, AsyncFuncLangValue Body)>();
        if (asyncMethods is { Count: > 0 })
        {
            foreach (var (methodName, asyncValue, isStatic, accessModifier) in asyncMethods)
            {
                var methodMetadata = CreateClassMethodMetadata(methodName, isStatic, accessModifier,
                    asyncValue.Id?.AssumptionType ?? "");
                if (isStatic)
                {
                    classMetadata.StaticMethods.Add(methodMetadata);
                }
                else
                {
                    classMetadata.Methods.Add(methodMetadata);
                }

                asyncMethodBodies.Add((methodMetadata, asyncValue));
            }
        }

        if (_deferClassMethodBodies)
        {
            // 批处理：方法体等全部类登记完再编译，泛型实参映射要随队列保存
            var mapping = new Dictionary<string, string>(CurrentTypeParameterMapping);
            foreach (var (methodMetadata, funcValue) in methodBodies)
            {
                _deferredClassMethodBodies.Add(
                    new DeferredClassMethodBody(classMetadata, methodMetadata, funcValue, mapping));
            }
            foreach (var (methodMetadata, asyncValue) in asyncMethodBodies)
            {
                _deferredClassMethodBodies.Add(
                    new DeferredClassMethodBody(classMetadata, methodMetadata, null, mapping, asyncValue));
            }

            return;
        }

        // 保存当前类上下文
        var oldClass = _currentClass;
        _currentClass = classMetadata;

        try
        {
            // 编译所有方法
            foreach (var (methodMetadata, funcValue) in methodBodies)
            {
                CompileClassMethodBody(classMetadata, methodMetadata, funcValue);
            }
            foreach (var (methodMetadata, asyncValue) in asyncMethodBodies)
            {
                CompileAsyncClassMethodBody(classMetadata, methodMetadata, asyncValue);
            }
        }
        finally
        {
            // 恢复之前的类上下文
            _currentClass = oldClass;
        }
    }

    /// <summary>
    /// 创建类方法元数据占位（只含签名，方法体编译后回填）。
    /// </summary>
    private static MethodMetadata CreateClassMethodMetadata(string methodName, bool isStatic,
        AccessModifier accessModifier, string returnType = "") => new()
    {
        Name = methodName,
        IsStatic = isStatic,
        AccessModifier = accessModifier,
        Function = new FunctionMetadata { Name = methodName, ReturnType = returnType }
    };

    /// <summary>
    /// 拒绝继承成环（<c>class A extends B</c> 与 <c>class B extends A</c>）。
    /// </summary>
    /// <remarks>
    /// 父链查找（构造函数选择、字段布局、方法分派）都会沿 <see cref="ClassMetadata.BaseClassName"/>
    /// 上溯，成环会让这些循环无法终止。解释器在该形态下是运行期栈溢出，VM 在编译期直接报可捕获的
    /// 语言错误，比挂死更容易定位。
    /// </remarks>
    private void EnsureInheritanceChainIsAcyclic(ClassMetadata classMetadata, SourcePosition position)
    {
        var visited = new HashSet<ClassMetadata>();
        var path = new List<string>();
        ClassMetadata? current = classMetadata;
        while (current is not null)
        {
            if (!visited.Add(current))
            {
                path.Add(current.Name);
                throw new TypeError(position,
                    $"类 '{classMetadata.Name}' 的继承链存在循环：{string.Join(" -> ", path)}");
            }

            path.Add(current.Name);
            current = string.IsNullOrEmpty(current.BaseClassName)
                ? null
                : GetClassMetadata(current.BaseClassName);
        }
    }

    /// <summary>
    /// 把接口默认方法并入已经声明过的类（用于「类写在接口之前」的源码顺序）。
    /// 类自身的同名方法优先，已有同名方法时跳过。
    /// </summary>
    /// <remarks>
    /// 默认方法按「类自身的方法」编译：<c>this</c> 的声明类型是类名，
    /// 方法体里直接写字段名与类方法一致地解析成 <c>this.字段</c>。
    /// </remarks>
    public void AppendInterfaceDefaultMethods(
        string className,
        List<(string methodName, FuncLangValue funcValue)> defaultMethods)
    {
        var classMetadata = GetClassMetadata(className);
        if (classMetadata == null || defaultMethods.Count == 0)
        {
            return;
        }

        // 先把默认方法的签名登记进类方法表（类自身同名方法优先，已存在则跳过），
        // 再编译方法体：类方法体里的隐式 this 调用与其他类的编译都要先看到方法存在。
        var pendingBodies = new List<(MethodMetadata Method, FuncLangValue Body)>();
        foreach (var (methodName, funcValue) in defaultMethods)
        {
            if (classMetadata.Methods.Any(m => m.Name == methodName))
            {
                continue;
            }

            var methodMetadata = CreateClassMethodMetadata(methodName, isStatic: false, AccessModifier.Public,
                funcValue.Id?.AssumptionType ?? "");
            classMetadata.Methods.Add(methodMetadata);
            pendingBodies.Add((methodMetadata, funcValue));
        }

        if (pendingBodies.Count == 0)
        {
            return;
        }

        if (_deferClassMethodBodies)
        {
            // 批处理：与类方法体一起延迟编译，泛型实参映射随队列保存
            var mapping = new Dictionary<string, string>(CurrentTypeParameterMapping);
            foreach (var (methodMetadata, funcValue) in pendingBodies)
            {
                _deferredClassMethodBodies.Add(
                    new DeferredClassMethodBody(classMetadata, methodMetadata, funcValue, mapping));
            }

            return;
        }

        var oldClass = _currentClass;
        _currentClass = classMetadata;

        try
        {
            foreach (var (methodMetadata, funcValue) in pendingBodies)
            {
                CompileClassMethodBody(classMetadata, methodMetadata, funcValue);
            }
        }
        finally
        {
            _currentClass = oldClass;
        }
    }

    /// <summary>
    /// 把接口异步默认方法并入已经声明过的类（类自身同名方法与 mixin 优先）。
    /// </summary>
    public void AppendInterfaceDefaultAsyncMethods(
        string className,
        List<(string methodName, AsyncFuncLangValue funcValue)> defaultMethods)
    {
        var classMetadata = GetClassMetadata(className);
        if (classMetadata == null || defaultMethods.Count == 0)
            return;

        var pendingBodies = new List<(MethodMetadata Method, AsyncFuncLangValue Body)>();
        foreach (var (methodName, funcValue) in defaultMethods)
        {
            if (classMetadata.Methods.Any(m => m.Name == methodName))
                continue;

            var methodMetadata = CreateClassMethodMetadata(methodName, isStatic: false, AccessModifier.Public,
                funcValue.Id?.AssumptionType ?? "");
            classMetadata.Methods.Add(methodMetadata);
            pendingBodies.Add((methodMetadata, funcValue));
        }

        if (pendingBodies.Count == 0)
            return;

        if (_deferClassMethodBodies)
        {
            var mapping = new Dictionary<string, string>(CurrentTypeParameterMapping);
            foreach (var (methodMetadata, asyncValue) in pendingBodies)
            {
                _deferredClassMethodBodies.Add(
                    new DeferredClassMethodBody(classMetadata, methodMetadata, null, mapping, asyncValue));
            }

            return;
        }

        var oldClass = _currentClass;
        _currentClass = classMetadata;
        try
        {
            foreach (var (methodMetadata, asyncValue) in pendingBodies)
                CompileAsyncClassMethodBody(classMetadata, methodMetadata, asyncValue);
        }
        finally
        {
            _currentClass = oldClass;
        }
    }

    /// <summary>
    /// 按类方法的调用约定编译一个方法（实例方法的第一个形参是 <c>this</c>），
    /// 并把结果回填到已登记的签名占位上。
    /// 调用方负责把 <see cref="_currentClass"/> 指向目标类，字段名才能解析成字段访问。
    /// </summary>
}
