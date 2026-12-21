using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using System.Reflection.Emit;
using Old8Lang.Compiler.Helpers;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AsyncGeneration;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Execution;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using System.Reflection;

namespace Old8Lang.AST.Visitor;

partial class CompilerVisitor
{
    /// <summary>父类名是否解析为未被本地绑定遮蔽的可构造内置错误类型。</summary>
    private static bool IsUnshadowedConstructibleErrorParent(string name, LocalManager target)
    {
        if (!LangErrorTypes.IsSubclassable(name))
            return false;
        if (target.PendingClassDeclarations.ContainsKey(name) ||
            target.GenericClasses.ContainsKey(name) ||
            target.ClassVar.ContainsKey(name))
            return false;
        if (target.DelegateVar.ContainsKey(name) || target.LocalVar.ContainsKey(name))
            return false;
        if (target.Interpreter is not null &&
            (target.Interpreter.Manager.GetAny(new LangId(name)) is TypeTemplate ||
             target.Interpreter.Manager.GetValue(new LangId(name)) is not null))
            return false;
        return true;
    }

    /// <summary>
    /// 访问 ClassInit 节点的实际生成逻辑（父链解析、字段与方法定义）。
    /// </summary>
    private object? VisitClassInitCore(ClassInit node)
    {
        if (ClassSyntaxRuntimeFactory.ContainsColonInheritance(node.Syntax))
        {
            var resolvedTemplate = ResolveClassTemplateForCompiler(node, local);
            node = ClassInitRuntimeExtensions.CreateForTemplate(resolvedTemplate);
        }

        // 0. 如果是泛型类，注册到泛型类缓存中，不立即生成类型。
        // 后导入模块的同名泛型类必须覆盖先前的模板，否则模块自己的特化/标签身份会串用；
        // 同一模块重复发射时覆盖为等价的同源模板，不影响已生成的静态外壳。
        if (node.GetTypeTemplate().IsGeneric)
        {
            MergeMixinMembers(node, local);
            var genericTemplate = node.GetTypeTemplate();
            local.GenericClasses[genericTemplate.ClassName] = genericTemplate;
            TryDefineGenericStaticShell(node, local);
            return null;
        }

        // Mixin：解释器/VM 在构建方法表时会合并 mixin 的字段与方法，
        // IL 直接按类模板生成类型，需要先把 mixin 成员并入类模板（类自身成员优先）。
        // 静态数据字段不并入模板，而是返回归属信息，稍后重定向到声明 mixin 的静态字段。
        var mixinStaticFields = MergeMixinMembers(node, local);

        // 1. 检查类或接口是否已经存在
        var className = node.GetTypeTemplate().ClassName;
        var declaredTypeName = className;
        var sourcePath = CurrentClassSourcePath();
        var classDeclarations = local.ClassDeclarations;
        if (local.ClassVar.TryGetValue(className, out var existingClass))
        {
            // 同一模块重复发射（缓存命中）不再生成；不同模块的同名类必须各自生成独立类型，
            // 否则两个模块的业务异常会共用先加载者的 Type，跨模块 catch 互相命中。
            if (IsClassAlreadyDeclaredInModule(sourcePath, className) ||
                !classDeclarations.TypeOrigins.TryGetValue(existingClass, out var existingOrigin) ||
                string.Equals(existingOrigin, sourcePath, StringComparison.Ordinal))
            {
                return null;
            }

            declaredTypeName = CreateUniqueClassName(className);
        }
        else if (classDeclarations.UsedTypeNames.Contains(className))
        {
            // 前一个同名类已被选择性别名导入撤销裸名绑定，但程序集里仍占用该类型名。
            declaredTypeName = CreateUniqueClassName(className);
        }
        else
        {
            classDeclarations.UsedTypeNames.Add(className);
        }

        // 1.5 先递归编译类体内声明的嵌套类（完整名 Outer.Inner 登记到 ClassVar），
        // 外层类的字段初始化、方法体与返回类型注解才能按类体内可见的短名解析。
        var nestedTypes = CompileNestedClasses(node, local);

        // 1.6 父类声明写在本类之后时按登记表补生成父类：否则父链只到 LangObject，
        // 父类字段/方法在子类里全部不可见（`val` 未声明 / ATTRIBUTE_ERROR）。
        MaterializeForwardParentClass(node, local);

        // 2. 获取或创建所属编译会话的动态程序集和模块
        var moduleBuilder = local.EnsureDynamicModule();

        // 3. 定义基类或接口的基础类型
        Type? baseType = null;
        TypeAttributes typeAttributes;
        var declaredParentName = node.GetTypeTemplate().ParentClassName;
        
        if (node.GetTypeTemplate().IsInterface)
        {
            // 接口的处理
            typeAttributes = TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract;
        }
        else
        {
            // 类的处理
            typeAttributes = TypeAttributes.Public | TypeAttributes.BeforeFieldInit;

            // 定义基类
            // 父类名同时命中泛型模板与 ClassVar 时（泛型类带静态成员会额外生成只含静态成员的
            // 「静态外壳」并登记 ClassVar），必须优先按泛型模板的 object 特化取基类，
            // 否则子类会继承只有静态成员的外壳，丢掉父类的实例字段（批次 45）。
            var parentClassName = node.GetTypeTemplate().ParentClassName;
            if (parentClassName is not null &&
                local.GenericClasses.TryGetValue(parentClassName, out var bareGenericParent) &&
                bareGenericParent.IsGeneric &&
                bareGenericParent.GenericParameters is { Count: > 0 } bareGenericParameters)
            {
                // 非泛型子类继承裸泛型父类（class IntBox extends Box）：子类没有类型参数可绑定，
                // 父类的每个类型参数按动态类型处理 —— 用 object 特化父类模板作为基类，
                // 与「extends Box<T> 按位置绑定」和裸类名静态调用的 object 特化同一条规则。
                // 父类字段注解里的 T 随特化变成 object，父类 init 与子类共用同一套字段槽位。
                var parentTypeArguments = bareGenericParameters.ToDictionary(
                    parameter => parameter.Name,
                    _ => typeof(object));
                try
                {
                    baseType = GenericClassSpecializer.CreateSpecialization(
                        bareGenericParent, parentTypeArguments, local);
                }
                catch (Exception exception) when (exception is TypeError or ArgumentException)
                {
                    // 约束不接受 object 的父类（如 where T: struct）无法动态特化：
                    // 与解释器/VM 同口径拒绝，提示让子类声明类型参数。
                    throw new TypeError(node.Position,
                        $"泛型父类 '{bareGenericParent.ClassName}' 的类型参数约束不接受默认动态（object）特化；" +
                        $"请让子类声明类型参数（例如 class {node.GetTypeTemplate().ClassName}<T> " +
                        $"extends {bareGenericParent.ClassName}<T>）或改为继承非泛型父类（{exception.Message}）");
                }
            }
            else if (parentClassName is not null &&
                     local.ClassVar.TryGetValue(parentClassName, out var parentType))
            {
                baseType = parentType;
            }
            else
            {
                // 如果没有指定父类，使用 LangObject 作为基类
                // 这样所有 Old8Lang 自定义类都有统一的基类，方便运算符重载
                baseType = typeof(LangObject);
            }
        }

        // 3.5 业务异常类：父类是可构造内置错误或业务异常类时为异常对象。
        // 内置错误根没有 CLR 基类，统一挂到 BusinessErrorObject 标记基类上。
        var isBusinessClass = false;
        if (!node.GetTypeTemplate().IsInterface && !node.GetTypeTemplate().IsMixin &&
            declaredParentName is not null)
        {
            if (local.ClassVar.TryGetValue(declaredParentName, out var businessParentType) &&
                BusinessErrorRuntime.TryGetInfo(businessParentType, out _))
            {
                isBusinessClass = true;
            }
            else if (IsUnshadowedConstructibleErrorParent(declaredParentName, local))
            {
                isBusinessClass = true;
                if (baseType == typeof(LangObject))
                    baseType = typeof(BusinessErrorObject);
            }
        }

        if (isBusinessClass)
        {
            var businessTemplate = node.GetTypeTemplate();
            var memberPositions = new List<(string Name, SourcePosition Position)>();
            foreach (var (memberId, _) in businessTemplate.Variates)
                memberPositions.Add((memberId.IdName,
                    memberId.Position.Line > 0 ? memberId.Position : businessTemplate.Position));
            foreach (var (memberId, _) in businessTemplate.StaticVariates)
                memberPositions.Add((memberId.IdName,
                    memberId.Position.Line > 0 ? memberId.Position : businessTemplate.Position));
            BusinessErrorRuntime.ValidateReservedMembers(businessTemplate.ClassName, memberPositions);
        }

        // 4. 定义类型（类或接口）
        var typeBuilder = moduleBuilder.DefineType(
            declaredTypeName,
            typeAttributes,
            baseType);

        if (node.GetTypeTemplate().Contract is { HasInvariants: true } invariantContract)
        {
            Old8Lang.Runtime.Contracts.ContractTypeRegistry.Register(typeBuilder, invariantContract);
        }

        if (isBusinessClass)
        {
            var businessTemplate = node.GetTypeTemplate();
            var hasExplicitInit = false;
            var initPosition = businessTemplate.Position;
            foreach (var (memberId, _) in businessTemplate.Variates)
            {
                if (memberId.IdName != "init")
                    continue;
                hasExplicitInit = true;
                initPosition = memberId.Position.Line > 0 ? memberId.Position : businessTemplate.Position;
                break;
            }

            BusinessErrorRuntime.Register(
                businessTemplate.ClassName,
                typeBuilder,
                businessTemplate.ParentClassName,
                hasExplicitInit,
                initPosition,
                name => local.ClassVar.TryGetValue(name, out var parentType) &&
                        BusinessErrorRuntime.TryGetInfo(parentType, out var info)
                    ? info
                    : null,
                name => !IsUnshadowedConstructibleErrorParent(name, local));
        }

        // 5. 创建一个新的LocalManager实例，用于生成当前类或接口的IL代码
        // 这样可以避免不同类之间的方法混淆
        var classLocal = new LocalManager
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            InClassEnv = typeBuilder,
            Globals = local.Globals,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule,
            ClassMethodDefaults = local.ClassMethodDefaults
        };

        // 类体中的方法、字段初始化器同样需要可见此前已创建的类（例如
        // Derived 的静态方法引用 Base.count）。同时登记正在创建的类型，
        // 使类自身的静态成员可在声明体内解析。
        foreach (var (name, knownType) in local.ClassVar)
        {
            classLocal.ClassVar[name] = knownType;
        }

        // 类方法体在声明模块的上下文中编译：封存声明时可见的模块函数与泛型函数，
        // 让父方法调用自有辅助函数时不被导入方同名函数干扰（T10）。
        // 但同名类/父类方法优先于模块顶层函数，不能被拷贝的函数绑定截走隐式 this 调用。
        var classMethodNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var member in node.GetTypeTemplate().Variates.Keys)
            classMethodNames.Add(member.IdName);
        for (var baseClassCursor = typeBuilder.BaseType;
             baseClassCursor is not null && baseClassCursor != typeof(object) && baseClassCursor != typeof(LangObject);
             baseClassCursor = baseClassCursor.BaseType)
        {
            const BindingFlags baseFlags = BindingFlags.Public | BindingFlags.NonPublic |
                                           BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var method in baseClassCursor.GetMethods(baseFlags))
            {
                if (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly)
                    classMethodNames.Add(method.Name);
            }
        }

        bool ShadowsClassMethod(string key)
        {
            var separator = key.IndexOf('$');
            var name = separator >= 0 ? key[..separator] : key;
            return classMethodNames.Contains(name);
        }

        foreach (var (key, method) in local.DelegateVar)
        {
            if (!ShadowsClassMethod(key))
                classLocal.DelegateVar[key] = method;
        }

        foreach (var (key, parameters) in local.FuncParameters)
        {
            if (!ShadowsClassMethod(key))
                classLocal.FuncParameters[key] = parameters;
        }

        foreach (var (key, function) in local.GenericFunctions)
        {
            if (!ShadowsClassMethod(key))
                classLocal.GenericFunctions[key] = function;
        }

        foreach (var (key, genericTemplate) in local.GenericClasses)
        {
            classLocal.GenericClasses[key] = genericTemplate;
        }

        foreach (var (key, value) in local.GlobalStaticClasses)
        {
            classLocal.GlobalStaticClasses[key] = value;
        }

        foreach (var alias in local.ModuleAliases)
        {
            classLocal.ModuleAliases.Add(alias);
        }

        foreach (var (alias, exports) in local.ModuleAliasExports)
        {
            classLocal.ModuleAliasExports[alias] = exports;
        }

        classLocal.ClassVar[node.GetTypeTemplate().ClassName] = typeBuilder;

        // 嵌套类已编译完成：把类体内可见的短名绑定到完成类型，
        // 供本类的字段类型推断、方法签名（含返回类型注解）与方法体解析。
        foreach (var (nestedName, nestedType) in nestedTypes)
        {
            classLocal.ClassVar[nestedName] = nestedType;
        }

        // 5.5 mixin 静态字段：裸名读写重定向到声明它的 mixin 类型的静态字段，
        // 与限定名 `MixinName.field` 共享同一份类级存储（多实例、多类累加）。
        // 声明 mixin 的类型若尚未生成（前向引用），退回旧的「本类单独一份存储」行为。
        foreach (var (fieldName, binding) in mixinStaticFields)
        {
            if (classLocal.ClassVar.TryGetValue(binding.OwnerName, out var ownerType) &&
                ownerType.GetField(fieldName,
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy) is { IsStatic: true } mixinStaticField)
            {
                classLocal.FieldVar[fieldName] = mixinStaticField;
                continue;
            }

            node.GetTypeTemplate().StaticVariates[binding.MemberId] = binding.Value;
        }

        // 6. 定义类或接口的成员
        if (node.GetTypeTemplate().IsInterface)
        {
            // 接口只能有方法，不能有字段
            node.DefineInterfaceMembers(typeBuilder, classLocal);
        }
        else
        {
            // 类可以有字段和方法
            // 6.1 定义字段
            var fieldBuilders = node.DefineFields(typeBuilder, classLocal);

            // 6.2 定义类的构造函数 (先于方法定义，以便方法中可以创建类的实例)
            var classTemplate = node.GetTypeTemplate();
            var hasExplicitInit = classTemplate.Variates.Keys.Any(k => k.IdName == "init");
            ClassInitRuntimeExtensions.DefineConstructor(typeBuilder, baseType!, fieldBuilders, classLocal,
                hasExplicitInit ? null : classTemplate.Contract);

            // 6.3 定义方法
            node.DefineMethods(typeBuilder, classLocal);

            // 6.4 静态字段初值：实例字段的初值由构造函数写入，静态字段必须在
            // .cctor 里初始化，否则 IL 模式下读到的是 CLR 默认值。
            node.DefineStaticFieldInitializer(typeBuilder, classLocal);
        }

        // 8. 创建类型
        var recordTemplate = node.GetTypeTemplate();
        if (recordTemplate.IsUnion)
            Old8Lang.Execution.UnionRuntime.ApplyIlUnionMetadata(
                typeBuilder,
                recordTemplate.ClassName,
                recordTemplate.UnionTags,
                recordTemplate.DeclarationIdentity);
        var createdType = typeBuilder.CreateType();

        if (recordTemplate.Contract is { HasInvariants: true } createdContract)
        {
            Old8Lang.Runtime.Contracts.ContractTypeRegistry.Register(createdType, createdContract);
        }

        if (isBusinessClass)
        {
            BusinessErrorRuntime.RebindTypeIdentity(typeBuilder, createdType);
        }

        // GetClassInfo 只能看到 CLR 基类，而「没写父类」与「显式 extends LangObject」
        // 都生成成 LangObject 基类；把源码声明的父类名登记下来供反射还原。
        ReflectionHelper.RegisterDeclaredBaseClass(createdType, node.GetTypeTemplate().ParentClassName);

        // 方法默认值登记随类型完成转移键，供类外调用点按默认值补全实参。
        classLocal.CommitClassMethodDefaults(typeBuilder, createdType);

        var recordTemplate2 = node.GetTypeTemplate();
        if (recordTemplate2.IsRecord)
            RecordRuntime.RegisterIlRecord(createdType, recordTemplate2.RecordFields);
        if (recordTemplate.IsUnion)
            Old8Lang.Execution.UnionRuntime.RegisterIlUnion(
                createdType,
                recordTemplate.ClassName,
                recordTemplate.UnionTags,
                recordTemplate.DeclarationIdentity);

        // 接口不进入 CLR 继承关系，is/as 对接口目标按类元数据判定（见 IlInterfaceRegistry）。
        var template = node.GetTypeTemplate();
        if (!template.IsInterface)
        {
            var assignableNames = new List<string>(template.ImplementsNames.Count + template.MixinNames.Count + 1)
            {
                template.ClassName
            };
            assignableNames.AddRange(template.ImplementsNames);
            assignableNames.AddRange(template.MixinNames);
            IlInterfaceRegistry.Register(createdType, assignableNames.ToArray());
        }

        // 9. 将类型添加到原始LocalManager中，以便其他类可以访问
        local.ClassVar[template.ClassName] = createdType;
        local.ClassDeclarations.TypeOrigins[createdType] = sourcePath;
        RecordClassDeclaration(sourcePath, className);

        return null;
    }

    /// <summary>类声明归属的模块路径；入口程序与模块都用绝对路径比较。</summary>
    private string CurrentClassSourcePath()
    {
        var path = local.FilePath;
        return string.IsNullOrEmpty(path) ? string.Empty : Path.GetFullPath(path);
    }

    private bool IsClassAlreadyDeclaredInModule(string sourcePath, string className) =>
        local.ClassDeclarations.DeclarationsByModule.TryGetValue(sourcePath, out var declared) &&
        declared.Contains(className);

    private string CreateUniqueClassName(string className)
    {
        var scope = local.ClassDeclarations;
        string candidate;
        do
        {
            candidate = $"{className}$module{++scope.DuplicateTypeSerial}";
        } while (!scope.UsedTypeNames.Add(candidate));

        return candidate;
    }

    private void RecordClassDeclaration(string sourcePath, string className)
    {
        if (!local.ClassDeclarations.DeclarationsByModule.TryGetValue(sourcePath, out var declared))
        {
            declared = new HashSet<string>(StringComparer.Ordinal);
            local.ClassDeclarations.DeclarationsByModule[sourcePath] = declared;
        }

        declared.Add(className);
    }

    private void RestoreDelegateTable(IReadOnlyDictionary<string, MethodInfo> snapshot)
    {
        local.DelegateVar.Clear();
        foreach (var (name, method) in snapshot)
            local.DelegateVar[name] = method;
    }

    private void RestoreFuncParameters(IReadOnlyDictionary<string, List<LangId>> snapshot)
    {
        local.FuncParameters.Clear();
        foreach (var (name, parameters) in snapshot)
            local.FuncParameters[name] = parameters;
    }

    private void RestoreGenericFunctionTable(IReadOnlyDictionary<string, FuncLangValue> snapshot)
    {
        local.GenericFunctions.Clear();
        foreach (var (name, function) in snapshot)
            local.GenericFunctions[name] = function;
    }

    /// <summary>把类表恢复到内联模块前的快照，撤销别名/选择性导入不该暴露的模块类。</summary>
    private void RestoreClassTable(IReadOnlyDictionary<string, Type> snapshot)
    {
        local.ClassVar.Clear();
        foreach (var (name, type) in snapshot)
        {
            local.ClassVar[name] = type;
        }
    }

    private void RestoreGenericClassTable(IReadOnlyDictionary<string, TypeTemplate> snapshot)
    {
        local.GenericClasses.Clear();
        foreach (var (name, template) in snapshot)
        {
            local.GenericClasses[name] = template;
        }
    }

    /// <summary>
    /// 递归编译类体内声明的嵌套类，并按完整名（<c>Outer.Inner</c>）登记为 CLR 类型。
    /// </summary>
    /// <returns>嵌套类短名 → 已完成的 CLR 类型，供外层类按类体内可见短名解析。</returns>
    /// <remarks>
    /// 嵌套类在类模板里以 <see cref="TypeTemplate"/> 成员出现（实例与静态成员槽都可能）。
    /// IL 之前既不生成嵌套类型，又把它当成占位字段交给构造函数求初值，导致
    /// <c>Outer.Make() -&gt; Inner</c> 在编译期就以 InvalidCastException 失败。
    /// 这里沿用虚拟机 <c>ProcessNestedClasses</c> 的完整命名方式，先于外层类型生成，
    /// 两层及以上嵌套由递归自然覆盖。
    /// </remarks>
    private static IEnumerable<LangExpression> EnumerateTemplateMembers(TypeTemplate template)
    {
        foreach (var member in template.Variates)
        {
            yield return member.Value;
        }

        foreach (var member in template.StaticVariates)
        {
            yield return member.Value;
        }
    }

} 
