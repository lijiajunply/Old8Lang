using Old8Lang.Syntax;
using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.Error.Enhanced;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>
/// ClassInit 的执行/编译辅助实现（阶段 2 从语法节点迁出）。
/// </summary>
public static partial class ClassInitRuntimeExtensions
{
    /// <summary>运算符方法名集合。</summary>
    internal static readonly HashSet<string> OperatorNames =
    [
        "_add", "_sub", "_mul", "_div", "_mod", "_pow",
        "_neg", "_not",
        "_eq", "_lt", "_gt", "_le", "_ge",
        "_getitem", "_setitem"
    ];

    /// <summary>
    /// 递归注册嵌套类
    /// </summary>
    /// <param name="manager">变量管理器</param>
    internal static void RegisterNestedClasses(this ClassInit node, VariateManager manager)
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
    internal static List<(FieldInfo, LangExpression)> DefineFields(this ClassInit node, TypeBuilder typeBuilder, LocalManager local)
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
            declaredBaseType != typeof(Old8Lang.Runtime.LangObject) &&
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
                 ancestorType != typeof(Old8Lang.Runtime.LangObject) &&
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
                if (variate.Value is not FuncLangValue &&
                    variate.Value is not MethodOverloadList &&
                    variate.Value is not TypeTemplate)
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
            catch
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
    internal static void DefineStaticFieldInitializer(this ClassInit node, TypeBuilder typeBuilder, LocalManager local)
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
    internal static void DefineMethods(this ClassInit node, TypeBuilder typeBuilder, LocalManager local)
    {
        var methodEntries = new List<(ClassMemberId MemberId, FuncLangValue FuncValue, MethodAttributes Attributes)>();

        foreach (var variate in node.GetTypeTemplate().Variates)
        {
            if (variate.Value is FuncLangValue funcValue)
            {
                methodEntries.Add((variate.Key, funcValue,
                    GetMethodAttributes(variate.Key, staticMethod: false)));
            }
            else if (variate.Value is MethodOverloadList overloadList)
            {
                foreach (var overload in overloadList.Overloads)
                {
                    methodEntries.Add((variate.Key, overload,
                        GetMethodAttributes(variate.Key, staticMethod: false)));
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
                    GetMethodAttributes(memberId, staticMethod: true)));
            }
        }

        // Pass 1：先声明有显式返回注解的方法，再声明无显式注解的方法，保证相互调用的方法都能拿到精确返回类型。
        var declared = new List<DeclaredClassMethod>(methodEntries.Count);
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
            declared.Add(DeclareMethodInternal(typeBuilder, memberId, funcValue, local, attributes));
        }

        // Pass 2：全部方法签名已预登记，再依次生成方法体。
        foreach (var item in declared)
        {
            EmitDeclaredMethodBody(typeBuilder, item, local);
        }
    }

    private static MethodAttributes GetMethodAttributes(ClassMemberId memberId, bool staticMethod)
    {
        var visibility = MethodAttributes.Public;
        if (memberId.HasModifier(AccessModifierType.Private))
            visibility = MethodAttributes.Private;
        else if (memberId.HasModifier(AccessModifierType.Protected))
            visibility = MethodAttributes.Family;
        return visibility | (staticMethod
            ? MethodAttributes.Static
            : MethodAttributes.Virtual) | MethodAttributes.HideBySig;
    }

    private sealed record DeclaredClassMethod(
        ClassMemberId MemberId,
        FuncLangValue FuncValue,
        MethodAttributes Attributes,
        MethodBuilder MethodBuilder,
        LocalManager MethodLocal,
        List<Type> ParameterTypes,
        Type ReturnType);
    /// <summary>
    /// 定义接口的成员（只能有方法，不能有字段）
    /// </summary>
    /// <param name="typeBuilder">类型构建器</param>
    /// <param name="local">局部变量管理器</param>
    internal static void DefineInterfaceMembers(this ClassInit node, TypeBuilder typeBuilder, LocalManager local)
    {
        // 接口只能有方法，不能有字段
        foreach (var variate in node.GetTypeTemplate().Variates)
        {
            if (variate.Value is FuncLangValue funcValue)
            {
                // 接口方法必须是抽象的，不能有实现
                DefineInterfaceMethod(typeBuilder, variate.Key, funcValue, local);
            }
        }
    }
    /// <summary>
    /// 定义类的构造函数
    /// </summary>
    /// <param name="typeBuilder">类型构建器</param>
    /// <param name="baseType">基类类型</param>
    /// <param name="fieldBuilders">字段列表</param>
    /// <param name="local">局部变量管理器</param>
    internal static void DefineConstructor(TypeBuilder typeBuilder, Type baseType,
        List<(FieldInfo, LangExpression)> fieldBuilders, LocalManager local,
        Old8Lang.Runtime.Contracts.BoundClassContract? classContract = null)
    {
        // 定义无参数构造函数
        var constructorBuilder = typeBuilder.DefineConstructor(
            MethodAttributes.Public | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName | MethodAttributes.HideBySig,
            CallingConventions.Standard | CallingConventions.HasThis,
            Type.EmptyTypes);

        // 保存到LocalManager，以便在方法中创建实例
        local.CurrentConstructorBuilder = constructorBuilder;
        
        var ctorIl = constructorBuilder.GetILGenerator(64 * 1024);

        // 1. 调用基类的无参数构造函数
        ctorIl.Emit(OpCodes.Ldarg_0);
        var baseCtor = baseType.GetConstructor(Type.EmptyTypes) ??
                       baseType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                           .FirstOrDefault(ctor => ctor.GetParameters().Length == 0);

        if (baseCtor is not null)
        {
            ctorIl.Emit(OpCodes.Call, baseCtor);
        }

        // 2. 初始化实例字段
        foreach (var (fieldBuilder, initExpr) in fieldBuilders)
        {
            // 未初始化的值类型字段由 CLR 赋予默认值，不能向其写入 null。
            if (initExpr is ILiteralSyntax { Kind: LiteralKind.Null } && fieldBuilder.FieldType.IsValueType)
            {
                continue;
            }
            // 加载 this
            ctorIl.Emit(OpCodes.Ldarg_0);

            // 创建临时 LocalManager 用于字段初始化
            var tempLocal = new LocalManager
            {
                FilePath = "",
                Interpreter = null,
                Globals = local.Globals,
                CompilationSession = local.CompilationSession,
                SessionModuleProvider = local.SessionModuleProvider,
                DynamicAssembly = local.DynamicAssembly,
                DynamicModule = local.DynamicModule
            };

            // 加载字段的初始值
            initExpr.Accept(RuntimeVisitors.CreateCompiler(ctorIl, tempLocal));

            var initializerType = initExpr.Accept(new TypeInferenceVisitor(tempLocal)) ?? typeof(object);
            if (fieldBuilder.FieldType == typeof(object) && initializerType.IsValueType)
            {
                ctorIl.Emit(OpCodes.Box, initializerType);
            }
            else if (fieldBuilder.FieldType.IsValueType && initializerType == typeof(object))
            {
                ctorIl.Emit(OpCodes.Unbox_Any, fieldBuilder.FieldType);
            }

            // 存储到字段
            ctorIl.Emit(OpCodes.Stfld, fieldBuilder);
        }

        // 3. 构造完成后执行一次类型不变量检查（无显式 init 的默认构造路径）
        if (classContract is { HasInvariants: true })
        {
            Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitExitChecks(
                ctorIl, null, classContract, null, null,
                il => il.Emit(OpCodes.Ldarg_0),
                name => local.FieldVar.TryGetValue(name, out var field) ? field : null);
        }

        // 4. 返回
        ctorIl.Emit(OpCodes.Ret);
    }
    /// <summary>
    /// 定义接口的方法
    /// </summary>
    /// <param name="typeBuilder">类型构建器</param>
    /// <param name="memberId">成员ID</param>
    /// <param name="funcValue">函数值</param>
    /// <param name="local">局部变量管理器</param>
    internal static void DefineInterfaceMethod(TypeBuilder typeBuilder, ClassMemberId memberId, FuncLangValue funcValue,
        LocalManager local)
    {
        // 获取方法名称
        string methodName = memberId.IdName;

        // 创建一个新的LocalManager实例，继承外部的函数和类定义
        var methodLocal = new LocalManager
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            InClassEnv = typeBuilder,
            CurrentConstructorBuilder = local.CurrentConstructorBuilder,
            CurrentInitMethodBuilder = local.CurrentInitMethodBuilder,
            Globals = local.Globals,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule
        };

        // 继承外部的函数定义（包括内置函数如 PrintLine）
        foreach (var kvp in local.DelegateVar)
        {
            methodLocal.DelegateVar[kvp.Key] = kvp.Value;
        }

        foreach (var kvp in local.GlobalStaticClasses)
            methodLocal.GlobalStaticClasses[kvp.Key] = kvp.Value;

        // 继承外部的类定义
        foreach (var kvp in local.ClassVar)
        {
            methodLocal.ClassVar[kvp.Key] = kvp.Value;
        }

        // 获取参数类型（不包含 this，this 是隐式的）
        var parameterTypes = new List<Type>();

        // 添加方法参数，并将它们添加到LocalVarTypes中，以便OutputType能正确推断类型
        if (funcValue.Ids is not null)
        {
            foreach (var paramId in funcValue.Ids)
            {
                Type paramType;
                try
                {
                    paramType = paramId.Accept(new TypeInferenceVisitor(methodLocal))!;
                }
                catch
                {
                    paramType = typeof(object);
                }

                parameterTypes.Add(paramType!);
                // 将参数类型添加到LocalVarTypes中，以便在获取返回类型时能正确推断
                methodLocal.LocalVarTypes[paramId.IdName] = paramType;
            }
        }

        // 获取返回类型（现在methodLocal中已经有参数信息了）
        Type returnType;
        try
        {
            returnType = funcValue.Accept(new TypeInferenceVisitor(methodLocal))!;
        }
        catch
        {
            returnType = typeof(void);
        }

        // 定义接口方法（必须是抽象的）
        typeBuilder.DefineMethod(
            methodName,
            MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual,
            returnType,
            parameterTypes.ToArray());
    }
    /// <summary>
    /// 定义类的方法
    /// </summary>
    /// <param name="typeBuilder">类型构建器</param>
    /// <param name="memberId">成员ID</param>
    /// <param name="funcValue">函数值</param>
    /// <param name="local">局部变量管理器</param>
    /// <returns>方法构建器</returns>
    internal static MethodBuilder DefineMethod(TypeBuilder typeBuilder, ClassMemberId memberId, FuncLangValue funcValue,
        LocalManager local)
    {
        return DefineMethodInternal(typeBuilder, memberId, funcValue, local, 
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig);
    }
    /// <summary>
    /// 内部方法，用于定义方法
    /// </summary>
    /// <param name="typeBuilder">类型构建器</param>
    /// <param name="memberId">成员ID</param>
    /// <param name="funcValue">函数值</param>
    /// <param name="local">局部变量管理器</param>
    /// <param name="attributes">方法属性</param>
    /// <returns>方法构建器</returns>
    internal static MethodBuilder DefineMethodInternal(TypeBuilder typeBuilder, ClassMemberId memberId, FuncLangValue funcValue,
        LocalManager local, MethodAttributes attributes)
    {
        var declared = DeclareMethodInternal(typeBuilder, memberId, funcValue, local, attributes);
        EmitDeclaredMethodBody(typeBuilder, declared, local);
        return declared.MethodBuilder;
    }

    private static DeclaredClassMethod DeclareMethodInternal(
        TypeBuilder typeBuilder,
        ClassMemberId memberId,
        FuncLangValue funcValue,
        LocalManager local,
        MethodAttributes attributes)
    {
        string methodName = memberId.IdName;

        // 创建一个新的LocalManager实例，继承外部的函数、类、字段与预登记方法表
        var methodLocal = new LocalManager
        {
            FilePath = local.FilePath,
            Interpreter = local.Interpreter,
            InClassEnv = typeBuilder,
            CurrentConstructorBuilder = local.CurrentConstructorBuilder,
            Globals = local.Globals,
            BuildingClassMethods = local.BuildingClassMethods,
            ClassMethodDefaults = local.ClassMethodDefaults,
            CompilationSession = local.CompilationSession,
            SessionModuleProvider = local.SessionModuleProvider,
            DynamicAssembly = local.DynamicAssembly,
            DynamicModule = local.DynamicModule,
            // 方法体是嵌套具名函数捕获分析的「本函数赋值集合」来源：缺少它时，
            // 声明被提升到同块赋值语句之前编译，闭包预扫描看不到稍后会赋值的局部变量。
            OwnBody = funcValue.BlockStatement
        };

        foreach (var kvp in local.DelegateVar)
        {
            methodLocal.DelegateVar[kvp.Key] = kvp.Value;
        }

        foreach (var kvp in local.GlobalStaticClasses)
        {
            methodLocal.GlobalStaticClasses[kvp.Key] = kvp.Value;
        }

        foreach (var kvp in local.ClassVar)
        {
            methodLocal.ClassVar[kvp.Key] = kvp.Value;
        }

        foreach (var kvp in local.FieldVar)
        {
            methodLocal.FieldVar[kvp.Key] = kvp.Value;
        }

        foreach (var alias in local.ModuleAliases)
        {
            methodLocal.ModuleAliases.Add(alias);
        }

        foreach (var (alias, exports) in local.ModuleAliasExports)
        {
            methodLocal.ModuleAliasExports[alias] = exports;
        }

        // 获取参数类型与参数名（不包含 this，this 是隐式的）
        var parameterTypes = new List<Type>();
        var parameterNames = new List<string>();

        if (funcValue.Ids is not null)
        {
            foreach (var paramId in funcValue.Ids)
            {
                Type paramType;
                try
                {
                    paramType = paramId.Accept(new TypeInferenceVisitor(methodLocal))!;
                }
                catch
                {
                    paramType = typeof(object);
                }

                parameterTypes.Add(paramType!);
                parameterNames.Add(paramId.IdName);
                methodLocal.LocalVarTypes[paramId.IdName] = paramType;
            }
        }

        Type returnType;
        try
        {
            returnType = funcValue.Accept(new TypeInferenceVisitor(methodLocal))!;
        }
        catch
        {
            returnType = typeof(void);
        }

        // int? / bool? 等可空值类型返回没有 CLR 载体，改用 object 承载 null。
        returnType = IlReturnTypeHelper.Resolve(funcValue.Id, returnType);

        var methodBuilder = typeBuilder.DefineMethod(
            methodName,
            attributes,
            returnType,
            parameterTypes.ToArray());

        // 把形参名写入 CLR 元数据，使类方法调用的命名实参能按参数名重排。
        // 带默认值的形参同时标记 Optional，使运行期反射（如 CreateInstance）能区分
        // 必需参数与可省略参数。
        if (funcValue.Ids is not null)
        {
            for (var i = 0; i < funcValue.Ids.Count; i++)
            {
                var parameterAttributes = funcValue.Ids[i].DefaultValue is not null
                    ? ParameterAttributes.Optional
                    : ParameterAttributes.None;
                methodBuilder.DefineParameter(i + 1, parameterAttributes, funcValue.Ids[i].IdName);
            }
        }

        var isStatic = (attributes & MethodAttributes.Static) != 0;

        // 登记默认值表达式，供 IL 调用点省略带默认值的实参时补全。
        var defaults = new LangExpression?[funcValue.Ids?.Count ?? 0];
        if (funcValue.Ids is not null)
        {
            for (var i = 0; i < funcValue.Ids.Count; i++)
            {
                defaults[i] = funcValue.Ids[i].DefaultValue;
            }
        }

        local.RegisterClassMethodDefaults(typeBuilder, new ClassMethodDefaults(
            methodName,
            defaults,
            isStatic));

        local.RegisterBuildingClassMethod(typeBuilder, new PendingClassMethod(
            methodBuilder,
            methodName,
            parameterTypes.ToArray(),
            parameterNames.ToArray(),
            returnType,
            isStatic));

        if (methodName == "init")
        {
            local.CurrentInitMethodBuilder = methodBuilder;
        }

        return new DeclaredClassMethod(memberId, funcValue, attributes, methodBuilder, methodLocal, parameterTypes, returnType);
    }

    private static void EmitDeclaredMethodBody(
        TypeBuilder typeBuilder,
        DeclaredClassMethod declared,
        LocalManager local)
    {
        var methodName = declared.MemberId.IdName;
        var funcValue = declared.FuncValue;
        var attributes = declared.Attributes;
        var methodBuilder = declared.MethodBuilder;
        var methodLocal = declared.MethodLocal;
        var parameterTypes = declared.ParameterTypes;
        var returnType = declared.ReturnType;

        methodLocal.CurrentInitMethodBuilder = local.CurrentInitMethodBuilder;

        // 创建方法的IL生成器
        var methodIl = methodBuilder.GetILGenerator(64 * 1024);

        // ReturnStatement 使用此类型校验并转换返回值，包括 object 到值类型的拆箱。
        methodLocal.ReturnTypeAnnotation = funcValue.Id?.AssumptionType?.Trim();
        if (returnType != typeof(void))
        {
            methodLocal.ReturnValueLocal = methodIl.DeclareLocal(returnType!);
        }

        // 处理方法参数
        // 对于实例方法，参数索引从 1 开始（0 是 this）
        // 对于静态方法，参数索引从 0 开始
        var isStaticMethod = (attributes & MethodAttributes.Static) != 0;
        int paramIndex = isStaticMethod ? 0 : 1;
        var parameterLocals = new List<LocalBuilder>();
        if (funcValue.Ids is not null)
        {
            int paramTypeIndex = 0;
            foreach (var paramId in funcValue.Ids)
            {
                var paramType = parameterTypes[paramTypeIndex];
                var localVar = methodIl.DeclareLocal(paramType);
                parameterLocals.Add(localVar);

                methodIl.Emit(OpCodes.Ldarg, paramIndex);
                methodIl.Emit(OpCodes.Stloc, localVar);

                methodLocal.AddLocalVar(paramId.IdName, localVar);

                paramIndex++;
                paramTypeIndex++;
            }
        }

        // 规约入口检查：先入口不变量再 requires，位于函数体处理区之外。
        funcValue.EnsureContractsBound();
        var methodContract = funcValue.Contract;
        var ownerContract = funcValue.OwnerContract;
        Dictionary<int, LocalBuilder>? contractSnapshots = null;
        Action<ILGenerator>? contractLoadThis = null;
        Func<string, FieldInfo?>? contractResolveField = null;
        if (methodContract is not null || ownerContract is not null)
        {
            if (!isStaticMethod)
            {
                contractLoadThis = il => il.Emit(OpCodes.Ldarg_0);
                contractResolveField = name =>
                    methodLocal.FieldVar.TryGetValue(name, out var field) ? field : null;
            }

            if (methodContract is not null)
            {
                contractSnapshots = Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitParameterSnapshots(
                    methodIl, methodContract,
                    index => il =>
                    {
                        var local = index < parameterLocals.Count ? parameterLocals[index] : null;
                        if (local is not null)
                            il.Emit(OpCodes.Ldloc, local);
                        else
                            il.Emit(OpCodes.Ldarg, index + (isStaticMethod ? 0 : 1));
                    });
            }

            Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitEntryChecks(
                methodIl, methodContract, ownerContract, contractSnapshots,
                contractLoadThis, contractResolveField,
                isConstructor: methodName == "init" && !isStaticMethod);
        }

        // catch 块里被赋值的变量需要 object 槽位承载异常值。
        methodLocal.CatchAssignedVariables.UnionWith(CatchAssignmentScanner.Collect(funcValue.BlockStatement));

        // 方法体统一包一层 try/finally：各模式函数入口都必须隔离调用者的异常处理器上下文，
        // 并保证正常返回与异常展开都执行 defer 延迟动作栈（LIFO）。return 改用 Leave 跳到出口。
        var hasDefer = DeferStatementScanner.ContainsDefer(funcValue.BlockStatement);
        methodLocal.ReturnLabel = methodIl.DefineLabel();
        methodIl.BeginExceptionBlock();
        // 纯计算方法（无 try/throw）保持无分配入口：不登记调用帧，避免每次调用分配。
        var functionScopeLocal = ErrorSyntaxScanner.ContainsTryOrThrow(funcValue.BlockStatement)
            ? LangErrorBridge.EmitBeginFunctionScope(methodIl,
                funcValue.Id?.IdName ?? methodName, funcValue.Position)
            : LangErrorBridge.EmitBeginFunctionScope(methodIl);

        var isInstanceInit = methodName == "init" && (attributes & MethodAttributes.Static) == 0;
        if (isInstanceInit)
            methodIl.BeginExceptionBlock();

        // 生成方法体的IL代码
        funcValue.BlockStatement.Accept(RuntimeVisitors.CreateCompiler(methodIl, methodLocal));

        var lastStatement = funcValue.BlockStatement.Count > 0
            ? funcValue.BlockStatement[^1]
            : null;

        if (lastStatement is not ReturnStatement)
        {
            if (methodLocal.ReturnValueLocal is not null)
            {
                EmitDefaultIlValue(methodIl, methodLocal.ReturnValueLocal.LocalType);
                methodIl.Emit(OpCodes.Stloc, methodLocal.ReturnValueLocal);
            }

            methodIl.Emit(OpCodes.Leave, methodLocal.ReturnLabel.Value);
        }

        if (isInstanceInit)
        {
            methodIl.BeginCatchBlock(typeof(Exception));
            methodIl.Emit(OpCodes.Ldarg_0);
            methodIl.Emit(OpCodes.Call,
                typeof(Old8Lang.Execution.PropertyInitGuard).GetMethod(
                    nameof(Old8Lang.Execution.PropertyInitGuard.End))!);
            methodIl.Emit(OpCodes.Rethrow);
            methodIl.EndExceptionBlock();
        }

        methodIl.BeginFinallyBlock();
        if (hasDefer)
        {
            methodLocal.IsInFinallyBlock = true;
            methodLocal.GenerateDeferIL(methodIl);
            methodLocal.IsInFinallyBlock = false;
        }

        LangErrorBridge.EmitDisposeFunctionScope(methodIl, functionScopeLocal);
        methodIl.EndExceptionBlock();

        methodIl.MarkLabel(methodLocal.ReturnLabel!.Value);

        // 规约出口检查：正常返回且 finally 收束后先 ensures 再出口不变量。
        if (methodContract is not null || ownerContract is not null)
        {
            Action<ILGenerator>? loadResult =
                methodContract is { HasResultValue: true } && methodLocal.ReturnValueLocal is not null
                    ? il => Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitLoadLocalScalar(
                        il, methodLocal.ReturnValueLocal, methodContract.ReturnKind)
                    : null;
            Old8Lang.Runtime.Contracts.ContractIlEmitter.EmitExitChecks(
                methodIl, methodContract, ownerContract, contractSnapshots,
                loadResult, contractLoadThis, contractResolveField);
        }

        if (methodLocal.ReturnValueLocal is not null)
        {
            methodIl.Emit(OpCodes.Ldloc, methodLocal.ReturnValueLocal);
        }

        methodIl.Emit(OpCodes.Ret);

        if (OperatorNames.Contains(methodName))
        {
            GenerateOperatorBridge(typeBuilder, methodName, methodBuilder, parameterTypes.ToArray(), returnType);
        }

        if (methodName == "init")
        {
            local.CurrentInitMethodBuilder = methodBuilder;
            DefineInitializerOverloads(typeBuilder, methodBuilder, parameterTypes, returnType,
                attributes, funcValue, methodLocal);
        }
    }

    /// <summary>为「方法体走到末尾且声明了返回值」的情形压入默认值。</summary>
    private static void EmitDefaultIlValue(ILGenerator il, Type type)
    {
        if (type == typeof(int) || type == typeof(bool) || type == typeof(char))
        {
            il.Emit(OpCodes.Ldc_I4_0);
        }
        else if (type == typeof(long))
        {
            il.Emit(OpCodes.Ldc_I8, 0L);
        }
        else if (type == typeof(double))
        {
            il.Emit(OpCodes.Ldc_R8, 0.0);
        }
        else if (type.IsValueType)
        {
            var tmp = il.DeclareLocal(type);
            il.Emit(OpCodes.Ldloca, tmp);
            il.Emit(OpCodes.Initobj, type);
            il.Emit(OpCodes.Ldloc, tmp);
        }
        else
        {
            il.Emit(OpCodes.Ldnull);
        }
    }

    /// <summary>
    /// 为带默认参数的 <c>init</c> 生成「前缀重载」。
    /// </summary>
    /// <remarks>
    /// 例如 <c>init(name:string, age: 18, email: "")</c> 会额外生成
    /// <c>init(name)</c> 与 <c>init(name, age)</c>，内部补上默认值后调用完整实现。
    /// 这样类实例化路径按实参个数就能找到匹配的构造，不必在调用点补默认值。
    /// </remarks>
    private static void DefineInitializerOverloads(
        TypeBuilder typeBuilder,
        MethodBuilder fullMethod,
        List<Type> parameterTypes,
        Type returnType,
        MethodAttributes attributes,
        FuncLangValue funcValue,
        LocalManager local)
    {
        if (funcValue.Ids is null || funcValue.Ids.Count == 0)
        {
            return;
        }

        var hasDefault = false;
        var requiredCount = 0;
        foreach (var id in funcValue.Ids)
        {
            if (id.DefaultValue is null)
            {
                requiredCount++;
            }
            else
            {
                hasDefault = true;
            }
        }

        if (!hasDefault)
        {
            return;
        }

        for (var supplied = requiredCount; supplied < funcValue.Ids.Count; supplied++)
        {
            var suppliedParameterTypes = new Type[supplied];
            for (var i = 0; i < supplied; i++)
            {
                suppliedParameterTypes[i] = parameterTypes[i];
            }

            var overload = typeBuilder.DefineMethod(
                fullMethod.Name,
                attributes & ~MethodAttributes.NewSlot | MethodAttributes.HideBySig,
                returnType,
                suppliedParameterTypes);

            var il = overload.GetILGenerator(64 * 1024);
            il.Emit(OpCodes.Ldarg_0);
            for (var i = 0; i < supplied; i++)
            {
                il.Emit(OpCodes.Ldarg, i + 1);
            }

            var defaultLocal = new LocalManager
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
                defaultLocal.ClassVar[kvp.Key] = kvp.Value;
            foreach (var kvp in local.FieldVar)
                defaultLocal.FieldVar[kvp.Key] = kvp.Value;

            for (var i = supplied; i < funcValue.Ids.Count; i++)
            {
                var defaultExpression = funcValue.Ids[i].DefaultValue!;
                defaultExpression.Accept(RuntimeVisitors.CreateCompiler(il, defaultLocal));

                var defaultValueType = defaultExpression.Accept(new TypeInferenceVisitor(defaultLocal)) ?? typeof(object);
                var targetType = parameterTypes[i];
                if (targetType == typeof(object) && defaultValueType.IsValueType)
                {
                    il.Emit(OpCodes.Box, defaultValueType);
                }
                else if (targetType.IsValueType && defaultValueType == typeof(object))
                {
                    il.Emit(OpCodes.Unbox_Any, targetType);
                }
            }

            il.Emit(OpCodes.Call, fullMethod);
            if (returnType != typeof(void))
            {
                il.Emit(OpCodes.Pop);
            }

            il.Emit(OpCodes.Ret);
        }
    }
    /// <summary>
    /// 生成运算符重载的桥接方法（供普通类与泛型特化类复用）
    /// </summary>
    internal static void GenerateOperatorBridge(TypeBuilder typeBuilder, string methodName, MethodBuilder userMethod, Type[] paramTypes, Type returnType)
    {
        // 1. 确定期望的基类方法签名
        Type expectedReturnType = typeof(object);
        Type[] expectedParamTypes = [typeof(object)];

        if (methodName == "_setitem")
        {
            expectedReturnType = typeof(void);
            expectedParamTypes = [typeof(object), typeof(object)];
        }
        else if (methodName == "_neg")
        {
            expectedReturnType = typeof(object);
            expectedParamTypes = Type.EmptyTypes;
        }
        else if (methodName == "_not")
        {
            expectedReturnType = typeof(bool);
            expectedParamTypes = Type.EmptyTypes;
        }
        else if (methodName is "_eq" or "_lt" or "_gt" or "_le" or "_ge")
        {
            expectedReturnType = typeof(bool);
            expectedParamTypes = [typeof(object)];
        }

        // 参数个数不匹配时不生成桥接（保留用户普通方法，避免生成非法 IL）
        if (paramTypes.Length != expectedParamTypes.Length)
        {
            return;
        }

        // 2. 检查用户方法是否已经完全匹配 LangObject 基类虚方法签名
        bool signatureMatches = returnType == expectedReturnType &&
                                paramTypes.SequenceEqual(expectedParamTypes);

        if (signatureMatches)
        {
            // 签名完全匹配且用户方法已带 Public | Virtual | HideBySig，会自动重写基类虚方法
            return;
        }

        var baseMethod = typeof(Runtime.LangObject).GetMethod(methodName, expectedParamTypes);
        if (baseMethod is null)
        {
            return;
        }

        // 3. 定义显式重写桥接方法，避免同名同参不同返回类型引发反射 AmbiguousMatchException
        var bridgeMethod = typeBuilder.DefineMethod(
            $"__op_bridge_{methodName}",
            MethodAttributes.Private | MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.HideBySig | MethodAttributes.NewSlot,
            expectedReturnType,
            expectedParamTypes);

        typeBuilder.DefineMethodOverride(bridgeMethod, baseMethod);

        var il = bridgeMethod.GetILGenerator(64 * 1024);

        // 4. 加载 this
        il.Emit(OpCodes.Ldarg_0);

        // 5. 加载参数并进行类型转换
        for (int i = 0; i < expectedParamTypes.Length; i++)
        {
            il.Emit(OpCodes.Ldarg, i + 1);
            var targetType = paramTypes[i];
            if (targetType == typeof(double))
            {
                il.Emit(OpCodes.Call, typeof(Convert).GetMethod(nameof(Convert.ToDouble), [typeof(object)])!);
            }
            else if (targetType != typeof(object))
            {
                il.Emit(targetType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, targetType);
            }
        }

        // 6. 调用用户方法（非虚调用自身实现，避免递归）
        il.Emit(OpCodes.Call, userMethod);

        // 7. 处理返回值
        if (expectedReturnType == typeof(void))
        {
            if (returnType != typeof(void))
            {
                il.Emit(OpCodes.Pop);
            }
        }
        else if (expectedReturnType == typeof(object))
        {
            if (returnType == typeof(void))
            {
                il.Emit(OpCodes.Ldnull);
            }
            else if (returnType.IsValueType)
            {
                il.Emit(OpCodes.Box, returnType);
            }
        }
        else if (expectedReturnType == typeof(bool) && returnType != typeof(bool))
        {
            if (returnType == typeof(void))
            {
                il.Emit(OpCodes.Ldnull);
            }
            else if (returnType.IsValueType)
            {
                il.Emit(OpCodes.Box, returnType);
            }

            il.Emit(OpCodes.Ldstr, methodName);
            il.Emit(OpCodes.Call,
                typeof(Runtime.LangObject).GetMethod(nameof(Runtime.LangObject.EnsureBoolResult))!);
        }

        il.Emit(OpCodes.Ret);
    }
}
