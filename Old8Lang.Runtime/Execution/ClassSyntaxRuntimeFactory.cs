using System.Reflection;
using System.Runtime.CompilerServices;
using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Interpreter;
using Old8Lang.AST.Visitor;

using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Statement;

/// <summary>
/// 类声明语法节点到运行时 TypeTemplate 的适配工厂（阶段 2 语法/运行时分界）。
/// </summary>
public static class ClassSyntaxRuntimeFactory
{
    /// <summary>从类语法模型创建 TypeTemplate，并收集成员与文档注释。</summary>
    public static TypeTemplate Create(ClassSyntax syntax)
    {
        var template = new TypeTemplate(
            syntax.ClassName,
            syntax.Body.ToAnyData(),
            syntax.Body.ToStaticData(),
            syntax.ParentClassName,
            syntax.IsMixin,
            syntax.MixinNames,
            syntax.ImplementsNames,
            syntax.IsInterface,
            syntax.IsAbstract,
            syntax.GenericParameters,
            syntax.ParentGenericTypeParameters,
            syntax.Position,
            isRecord: syntax.IsRecord,
            recordFields: syntax.RecordFields,
            unionTags: syntax.UnionTags,
            isUnion: syntax.IsUnion,
            invariants: syntax.Invariants);

        if (syntax.DocComment is not null) template.DocComment = syntax.DocComment;
        var classContract = Runtime.Contracts.ContractBinder.BindClass(syntax);
        template.Contract = classContract;
        Runtime.Contracts.ContractProgramValidator.ApplyClassContracts(syntax, classContract);
        return template;
    }

    /// <summary>
    /// 从类语法模型与当前上下文解析完成的继承分类结果创建新的 TypeTemplate（不写入共享静态缓存，保证多宿主上下文隔离）。
    /// </summary>
    public static TypeTemplate CreateResolved(
        ClassSyntax syntax,
        ClassifiedClassInheritance inheritance,
        Func<ClassInit, TypeTemplate>? nestedClassResolver = null)
    {
        var template = new TypeTemplate(
            syntax.ClassName,
            syntax.Body.ToAnyData(nestedClassResolver),
            syntax.Body.ToStaticData(nestedClassResolver),
            inheritance.ParentClassName,
            syntax.IsMixin,
            inheritance.MixinNames,
            inheritance.ImplementsNames,
            syntax.IsInterface,
            syntax.IsAbstract,
            syntax.GenericParameters,
            inheritance.ParentGenericTypeParameters,
            syntax.Position,
            isRecord: syntax.IsRecord,
            recordFields: syntax.RecordFields,
            unionTags: syntax.UnionTags,
            isUnion: syntax.IsUnion,
            invariants: syntax.Invariants);

        if (syntax.DocComment is not null) template.DocComment = syntax.DocComment;
        var classContract = Runtime.Contracts.ContractBinder.BindClass(syntax);
        template.Contract = classContract;
        Runtime.Contracts.ContractProgramValidator.ApplyClassContracts(syntax, classContract);
        return template;
    }

    /// <summary>
    /// 检查类语法（含其任意层级嵌套类）是否包含冒号继承列表。
    /// </summary>
    public static bool ContainsColonInheritance(ClassSyntax syntax)
    {
        if (syntax.UsesColonInheritance)
        {
            return true;
        }

        foreach (var stmt in syntax.Body.OtherStatements.Concat(syntax.Body.ImportStatements))
        {
            if (stmt is ClassInit nested && ContainsColonInheritance(nested.Syntax))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// <see cref="ClassInit"/> 的运行时 TypeTemplate 访问入口；按语法节点缓存以保持原对象身份。
/// </summary>
public static class ClassInitRuntimeExtensions
{
    private static readonly ConditionalWeakTable<ClassSyntax, TypeTemplate> Cache = new();
    private static readonly ConditionalWeakTable<ClassInit, TypeTemplate> TemplateOverrides = new();

    extension(ClassInit init)
    {
        /// <summary>获取该类声明的运行时 TypeTemplate（同一语法节点返回同一实例）。</summary>
        public TypeTemplate GetTypeTemplate() =>
            TemplateOverrides.TryGetValue(init, out var overridden)
                ? overridden
                : Cache.GetValue(init.Syntax, ClassSyntaxRuntimeFactory.Create);

        /// <summary>注册类类型到类型注解系统。</summary>
        public void RegisterTypeToTypeSystem() =>
            ClassInitRuntimeExtensions.RegisterTypeToTypeSystem(init.GetTypeTemplate());
    }

    extension(TypeTemplate template)
    {
        /// <summary>注册已绑定继承关系的 TypeTemplate 到类型注解系统。</summary>
        public void RegisterTypeToTypeSystem()
        {
            try
            {
                if (template.IsInterface)
                {
                    // 接口的父接口存储在 ImplementsNames 中（见 ClassParser.ParseInterfaceDeclaration）
                    List<string> parentInterfaceNames = template.ImplementsNames;
                    TypeChecker.RegisterInterfaceType(template.ClassName, parentInterfaceNames);
                }
                else
                {
                    TypeChecker.RegisterClassType(
                        template.ClassName,
                        template.ParentClassName,
                        template.ImplementsNames);
                }
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // 如果类型注册失败，不影响类定义的正常执行（向后兼容）
            }
        }
    }

    /// <summary>
    /// 为内部重算的 TypeTemplate（如嵌套类的完整限定名）创建 ClassInit，并绑定指定模板。
    /// </summary>
    public static ClassInit CreateForTemplate(TypeTemplate template)
    {
        var syntax = new ClassSyntax(
            template.ClassName,
            new BlockStatement([]),
            template.ParentClassName,
            template.IsMixin,
            template.MixinNames,
            template.ImplementsNames,
            template.IsInterface,
            template.IsAbstract,
            template.GenericParameters,
            template.ParentGenericTypeParameters,
            template.DocComment,
            template.Position,
            isRecord: template.IsRecord,
            recordFields: template.RecordFields,
            unionTags: template.UnionTags,
            isUnion: template.IsUnion,
            invariants: template.Invariants);
        var init = new ClassInit(syntax, template.Position);
        TemplateOverrides.Add(init, template);
        return init;
    }

    extension(ClassInit node)
    {
        /// <summary>
        /// 递归注册嵌套类
        /// </summary>
        /// <param name="manager">变量管理器</param>
        internal void RegisterNestedClasses(VariateManager manager)
        {
            // 查找Variates中的嵌套类
            foreach (var (_, memberExpr) in node.GetTypeTemplate().Variates)
            {
                if (memberExpr is TypeTemplate nestedTypeTemplate)
                {
                    // 递归注册嵌套类的嵌套类
                    var nestedClassInit = CreateForTemplate(nestedTypeTemplate);
                    nestedClassInit.RegisterNestedClasses(manager);

                    // 注册嵌套类到管理器
                    manager.AddClassAndFunc(nestedTypeTemplate);
                }
            }

            // 查找StaticVariates中的嵌套类
            foreach (var (_, memberExpr) in node.GetTypeTemplate().StaticVariates)
            {
                if (memberExpr is TypeTemplate nestedTypeTemplate)
                {
                    // 递归注册嵌套类的嵌套类
                    var nestedClassInit = CreateForTemplate(nestedTypeTemplate);
                    nestedClassInit.RegisterNestedClasses(manager);

                    // 注册嵌套类到管理器
                    manager.AddClassAndFunc(nestedTypeTemplate);
                }
            }
        }

        /// <summary>
        /// 定义类的字段
        /// </summary>
        internal List<(FieldInfo, LangExpression)> DefineFields(TypeBuilder typeBuilder, LocalManager local)
        {
            var fields = new List<(ClassMemberId, LangExpression)>();
            // 元素类型放宽到 FieldInfo：子类重声明同名字段时复用父类（已完成类型的）字段槽位。
            var fieldBuilders = new List<(FieldInfo, LangExpression)>();

            // 首先，如果有父类，将父类（含整条祖先链）的字段信息复制到当前类的FieldVar中。
            // 优先按 TypeBuilder 已确定的基类取字段：非泛型子类继承裸泛型父类时，
            // 基类是父类模板的 object 特化（Box<T> -> Box_Object），它不在 ClassVar 里，
            // 只查 ClassVar 会让子类方法看不到继承字段（批次 45）。
            // 继承字段（含 protected、静态字段）需要在子类方法中参与类型推断与直接访问；
            // 静态字段只在声明类存一份，代码生成按 ldsfld/stsfld 发射，不压入 this。
            var parentClassName = node.GetTypeTemplate().ParentClassName;
            var declaredBaseType = typeBuilder.BaseType;
            Type? inheritedStart = null;
            if (declaredBaseType is not null &&
                declaredBaseType is not TypeBuilder &&
                declaredBaseType != typeof(object) &&
                declaredBaseType != typeof(Runtime.LangObject) &&
                !declaredBaseType.IsInterface)
            {
                inheritedStart = declaredBaseType;
            }
            else if (parentClassName is not null &&
                     local.ClassVar.TryGetValue(parentClassName, out var parentType))
            {
                inheritedStart = parentType;
            }

            if (inheritedStart is not null)
            {
                var visitedAncestors = new HashSet<Type>();
                for (var ancestorType = inheritedStart;
                     ancestorType is not null &&
                     ancestorType != typeof(object) &&
                     ancestorType != typeof(Runtime.LangObject) &&
                     visitedAncestors.Add(ancestorType);
                     ancestorType = ancestorType.BaseType)
                {
                    // 只取该层自己声明的字段（DeclaredOnly）：反射的 GetFields 不保证
                    // 返回祖先的静态字段，逐级上溯后才能看到爷爷类的成员。
                    foreach (var ancestorField in ancestorType.GetFields(
                                 BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                 BindingFlags.Static | BindingFlags.DeclaredOnly))
                    {
                        // private 字段不参与继承（子类方法不能按裸名访问父类私有字段）。
                        if (!ancestorField.IsPublic && !ancestorField.IsFamily && !ancestorField.IsFamilyOrAssembly)
                        {
                            continue;
                        }

                        // TryAdd：更近的父类/子类同名声明已登记时保留近者。
                        local.FieldVar.TryAdd(ancestorField.Name, ancestorField);
                    }
                }
            }

            CollectFieldDeclarations(node.GetTypeTemplate().Variates, fields);
            CollectFieldDeclarations(node.GetTypeTemplate().StaticVariates, fields);

            static void CollectFieldDeclarations(
                Dictionary<ClassMemberId, LangExpression> variates,
                List<(ClassMemberId, LangExpression)> target)
            {
                foreach (var variate in variates)
                {
                    // 嵌套类在类模板里也是 TypeTemplate 成员，但不是字段：生成器会在外层类之前
                    // 递归把它编译成独立类型（见 CompilerVisitor.CompileNestedClasses），
                    // 这里跳过，避免被当成字段初值再由构造函数求值。
                    if (variate.Value is not FuncLangValue and
                        not MethodOverloadList and
                        not TypeTemplate)
                    {
                        target.Add((variate.Key, variate.Value));
                    }
                }
            }

            // 定义实例字段
            foreach (var (memberId, expr) in fields)
            {
                // 获取字段类型
                Type fieldType;
                try
                {
                    fieldType = !string.IsNullOrEmpty(memberId.AssumptionType)
                        ? memberId.Accept(new TypeInferenceVisitor(local)) ?? typeof(object)
                        : expr is ListLiteralExpression { Elements.Count: 0 } or ListLangValue { Value.Count: 0, Values.Count: 0 }
                            ? typeof(object)
                            : expr.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                }
                catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    // 如果无法确定字段类型，使用object
                    fieldType = typeof(object);
                }

                // 根据修饰符设置字段属性
                var fieldAttributes = FieldAttributes.Public; // 默认是公共字段
            
                if (memberId.HasModifier(AccessModifierType.Private))
                {
                    fieldAttributes = FieldAttributes.Private;
                }
                else if (memberId.HasModifier(AccessModifierType.Protected))
                {
                    fieldAttributes = FieldAttributes.Family;
                }
                else if (!memberId.HasModifier(AccessModifierType.Public))
                {
                    // 如果没有明确指定访问修饰符，使用默认的公共访问
                    fieldAttributes = FieldAttributes.Public;
                }
            
                if (memberId.HasModifier(AccessModifierType.Static))
                {
                    fieldAttributes |= FieldAttributes.Static;
                }

                // 子类重声明同名实例字段时采用「共享槽位」语义：解释器与虚拟机的实例数据按字段名
                // 存一份，子类初值覆盖父类初值，父类方法读到的也是子类重声明后的值（Todo 1566）。
                // IL 此前为子类另发一个同名字段，父类方法 `ldfld` 绑定到父类槽位，读到旧值。
                // 这里在父类槽位类型相同且子类可访问时复用父类槽位，把子类初值写进同一槽位。
                if (!memberId.HasModifier(AccessModifierType.Static) &&
                    local.FieldVar.TryGetValue(memberId.IdName, out var inheritedField) &&
                    !inheritedField.IsStatic &&
                    inheritedField.FieldType == fieldType &&
                    (inheritedField.IsPublic || inheritedField.IsFamily || inheritedField.IsFamilyOrAssembly))
                {
                    // 不再声明新字段，也不覆盖 FieldVar：类内读写都落到父类槽位
                    fieldBuilders.Add((inheritedField, expr));
                    continue;
                }

                // 定义字段
                var fieldBuilder = typeBuilder.DefineField(
                    memberId.IdName,
                    fieldType,
                    fieldAttributes);

                // 保存字段信息到 LocalManager，以便在方法中访问
                // 如果父类已经有同名字段，子类的字段会覆盖它
                local.FieldVar[memberId.IdName] = fieldBuilder;

                // 保存字段信息用于构造函数初始化
                if (!memberId.HasModifier(AccessModifierType.Static))
                {
                    fieldBuilders.Add((fieldBuilder, expr));
                }
            }

            return fieldBuilders;
        }

        /// <summary>
        /// 生成静态字段初始化器（<c>.cctor</c>）。
        /// </summary>
        /// <remarks>
        /// 实例字段的初值在构造函数里写入，静态字段此前没有任何写入口，
        /// 因此 <c>class M { public static PI &lt;- 3.14159 }</c> 在 IL 模式下读到的是
        /// CLR 默认值（0 / null），与解释器和虚拟机不一致。
        /// 泛型类的特化路径已有对应的生成逻辑（<c>GenericClassSpecializer</c>），
        /// 这里给非泛型类补齐同一套处理。
        /// </remarks>
        internal void DefineStaticFieldInitializer(TypeBuilder typeBuilder, LocalManager local)
        {
            var initializers = new List<(ClassMemberId, LangExpression)>();
            foreach (var pair in node.GetTypeTemplate().StaticVariates)
            {
                if (pair.Value is FuncLangValue or MethodOverloadList or TypeTemplate)
                {
                    continue;
                }

                if (local.FieldVar.TryGetValue(pair.Key.IdName, out var field) && field.IsStatic)
                {
                    initializers.Add((pair.Key, pair.Value));
                }
            }
            if (initializers.Count == 0)
            {
                return;
            }

            var initializer = typeBuilder.DefineTypeInitializer();
            var ilGenerator = initializer.GetILGenerator(64 * 1024);

            // 静态字段初始化表达式的求值环境不带类实例，但仍需能解析已声明的类与静态成员。
            var initializerLocal = new LocalManager
            {
                FilePath = local.FilePath,
                Interpreter = local.Interpreter,
                InClassEnv = typeBuilder,
                Globals = local.Globals,
                CompilationSession = local.CompilationSession,
                SessionModuleProvider = local.SessionModuleProvider,
                DynamicAssembly = local.DynamicAssembly,
                DynamicModule = local.DynamicModule
            };
            foreach (var kvp in local.ClassVar)
                initializerLocal.ClassVar[kvp.Key] = kvp.Value;
            foreach (var kvp in local.FieldVar)
                initializerLocal.FieldVar[kvp.Key] = kvp.Value;

            foreach (var (memberId, expression) in initializers)
            {
                var field = local.FieldVar[memberId.IdName];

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
        /// 定义类的方法（两遍：先声明所有方法签名与 MethodBuilder 并预登记到 LocalManager，再生成各方法体，
        /// 使类内 <c>this.method()</c> 无论声明顺序如何均可直接发射 <c>callvirt</c> / <c>call</c>）。
        /// </summary>
        internal void DefineMethods(TypeBuilder typeBuilder, LocalManager local)
        {
            var methodEntries = new List<(ClassMemberId MemberId, FuncLangValue FuncValue, MethodAttributes Attributes)>();

            foreach (var variate in node.GetTypeTemplate().Variates)
            {
                if (variate.Value is FuncLangValue funcValue)
                {
                    methodEntries.Add((variate.Key, funcValue,
                        ClassConstructorAndInterfaceEmitter.GetMethodAttributes(variate.Key, staticMethod: false)));
                }
                else if (variate.Value is MethodOverloadList overloadList)
                {
                    foreach (var overload in overloadList.Overloads)
                    {
                        methodEntries.Add((variate.Key, overload,
                            ClassConstructorAndInterfaceEmitter.GetMethodAttributes(variate.Key, staticMethod: false)));
                    }
                }
            }

            // 静态成员存放在独立的 StaticVariates 表中，不能遗漏，否则 IL 类型只会
            // 声明实例成员，诸如 Base.count / Derived.increment() 会被当作普通变量处理。
            foreach (var (memberId, memberValue) in node.GetTypeTemplate().StaticVariates)
            {
                if (memberValue is FuncLangValue funcValue)
                {
                    methodEntries.Add((memberId, funcValue,
                        ClassConstructorAndInterfaceEmitter.GetMethodAttributes(memberId, staticMethod: true)));
                }
            }

            // Pass 1：先声明有显式返回注解的方法，再声明无显式注解的方法，保证相互调用的方法都能拿到精确返回类型。
            var declared = new List<ClassMethodBodyIlEmitter.DeclaredClassMethod>(methodEntries.Count);
            // 等价于按「有无显式返回注解」稳定排序：先带注解的，再不带注解的，
            // 保持源码顺序并避免编译路径上首次 LINQ OrderBy 泛型实例化的 JIT。
            var orderedEntries = new List<(ClassMemberId, FuncLangValue, MethodAttributes)>(methodEntries.Count);
            foreach (var entry in methodEntries)
            {
                if (!string.IsNullOrWhiteSpace(entry.FuncValue.Id?.AssumptionType))
                {
                    orderedEntries.Add(entry);
                }
            }

            foreach (var entry in methodEntries)
            {
                if (string.IsNullOrWhiteSpace(entry.FuncValue.Id?.AssumptionType))
                {
                    orderedEntries.Add(entry);
                }
            }

            foreach (var (memberId, funcValue, attributes) in orderedEntries)
            {
                declared.Add(ClassMethodBodyIlEmitter.DeclareMethodInternal(typeBuilder, memberId, funcValue, local, attributes));
            }

            // Pass 2：全部方法签名已预登记，再依次生成方法体。
            foreach (var item in declared)
            {
                ClassMethodBodyIlEmitter.EmitDeclaredMethodBody(typeBuilder, item, local);
            }
        }

        /// <summary>
        /// 定义接口的成员（只能有方法，不能有字段）
        /// </summary>
        /// <param name="typeBuilder">类型构建器</param>
        /// <param name="local">局部变量管理器</param>
        internal void DefineInterfaceMembers(TypeBuilder typeBuilder, LocalManager local)
        {
            // 接口只能有方法，不能有字段
            foreach (var variate in node.GetTypeTemplate().Variates)
            {
                if (variate.Value is FuncLangValue funcValue)
                {
                    // 接口方法必须是抽象的，不能有实现
                    ClassConstructorAndInterfaceEmitter.DefineInterfaceMethod(typeBuilder, variate.Key, funcValue, local);
                }
            }
        }
    }
}

/// <summary>
/// <see cref="ClassFuncInitStatement"/> 的运行时函数值访问入口；按语法节点缓存。
/// </summary>
public static class ClassFuncInitRuntimeExtensions
{
    extension(ClassFuncInitStatement init)
    {
        /// <summary>获取该方法的运行时函数值（同一语法节点返回同一实例）。</summary>
        public FuncLangValue GetFuncValue() =>
            FunctionSyntaxRuntimeFactory.GetOrCreateFunc(init.Function);
    }
}
