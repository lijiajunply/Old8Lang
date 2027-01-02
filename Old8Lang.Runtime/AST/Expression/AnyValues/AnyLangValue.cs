using System.Text;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;
using Old8Lang.Runtime;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Error.Enhanced;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.AnyValues;

/// <summary>
/// 类实例（重新设计版本）
/// 职责明确：只存储实例数据和指向类型元数据的引用
/// </summary>
public partial class AnyLangValue : LangValueType
{
    /// <summary>
    /// 类型元数据引用（指向 ClassMetadata）
    /// 所有实例共享同一份元数据，节省内存
    /// </summary>
    public ClassMetadata Metadata { get; }

    /// <summary>
    /// 实例数据存储（仅存储字段值）
    /// key: 字段名
    /// value: 字段值
    /// </summary>
    public Dictionary<string, LangValueType> InstanceData { get; }

    /// <summary>
    /// 类名标识（用于显示和错误报告）
    /// </summary>
    public LangId ClassId { get; }

    /// <summary>
    /// 实例作用域（仅用于方法执行期间的临时存储）
    /// 职责：提供方法执行时的 this 上下文和参数空间
    /// 不与 InstanceData 同步（避免复杂的同步逻辑）
    /// </summary>
    public VariateManager InstanceScope { get; }

    /// <summary>
    /// 记录在当前方法执行期间通过SetField修改过的字段
    /// 用于避免SyncFieldsFromExecutionScope覆盖这些字段
    /// </summary>
    public readonly HashSet<string> FieldsModifiedBySetField = [];

    private int _constructionDepth;

    /// <summary>
    /// 泛型类型参数映射（用于泛型类实例）
    /// 例如：Box&lt;int&gt; 时为 {"T": IntTypeInfo}
    /// </summary>
    public Dictionary<string, ITypeInfo>? TypeArgumentMapping { get; set; }

    /// <summary>
    /// 标记对象是否已被 dispose
    /// 用于防止重复调用 dispose 方法
    /// </summary>
    internal bool _isDisposed;

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="classId">类名标识</param>
    /// <param name="metadata">类型元数据</param>
    /// <param name="position">源码位置</param>
    public AnyLangValue(
        LangId classId,
        ClassMetadata metadata,
        SourcePosition position = default)
        : base(position)
    {
        ClassId = classId;
        Metadata = metadata;
        InstanceData = new Dictionary<string, LangValueType>();
        InstanceScope = new VariateManager { IsClass = true };
    }

    /// <summary>
    /// 初始化实例字段
    /// 根据 ClassMetadata 中的字段定义表初始化所有字段
    /// </summary>
    /// <param name="manager">变量管理器（用于执行字段初始化表达式）</param>
    public void InitializeFields(VariateManager manager)
    {
        // 遍历所有字段定义，执行初始化表达式
        foreach (var fieldDef in Metadata.FieldTable.GetAllFields())
        {
            // 跳过静态字段（静态字段存储在 ClassMetadata.StaticMembers 中）
            if (fieldDef.IsStatic)
                continue;

            // 执行初始化表达式，获取初始值
            var initialValue = fieldDef.InitialValueExpression.Accept(RuntimeVisitors.CreateInterpreter(manager));

            var genericNullPlaceholder = initialValue is NullLangValue && fieldDef.IsGenericTypeParameter;
            if (fieldDef.InitialValueExpression is not ScalarLiteralExpression { IsImplicitFieldDefault: true } &&
                !string.IsNullOrWhiteSpace(fieldDef.TypeAnnotation) && !genericNullPlaceholder)
                initialValue = TypeChecker.ValidateAssignmentValue(fieldDef.TypeAnnotation, initialValue,
                    fieldDef.InitialValueExpression.Position, $"字段 '{fieldDef.FieldName}'",
                    $"字段 '{fieldDef.FieldName}' 类型不匹配");
            InstanceData[fieldDef.FieldName] = initialValue;
        }

        // 设置解释器
        InstanceScope.Interpreter = manager.Interpreter;
        InstanceScope.StandardLibraries = manager.StandardLibraries;

        // 将全局类型定义添加到实例作用域
        InstanceScope.AddImportInfoRange(manager.ImportInfos);
    }

    /// <summary>
    /// 成员访问（Dot 操作符）
    /// 支持：
    /// 1. 字段访问：obj.field
    /// 2. 方法调用：obj.method()
    /// 3. 索引访问：obj.list[0]
    /// </summary>
    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (BusinessErrorRuntime.TryGetState(this, out var businessState) && businessState.Body is not null)
        {
            var memberName = dotExpression switch
            {
                LangId lid => lid.IdName,
                Instance inst => inst.Id.IdName,
                _ => null
            };
            if (memberName is not null && BusinessErrorRuntime.IsReservedMember(memberName))
                return new ErrorLangValue(businessState.Body, businessState.LastRecord).Dot(dotExpression, manager);
        }

        return dotExpression switch
        {
            // 1. 字段或方法访问：obj.name
            LangId id => AccessMemberById(id, manager),

            // 2. 方法调用：obj.method(args)
            Instance instance => CallMethod(instance, manager),

            // 3. 索引访问：obj.list[index]
            IndexExpression syntax => AccessCollectionItem(LiteralCollectionRuntimeFactory.CreateIndex(syntax), manager),
            LangListItem listItem => AccessCollectionItem(listItem, manager),

            // 4. 其他表达式（不常见）
            _ => throw new InvalidOperationError(this, $"不支持的成员访问表达式: {dotExpression.GetType().Name}")
        };
    }

    /// <summary>不可访问字段的修饰符名（private 优先，其余按 protected 报告）。</summary>
    private static string DescribeAccessModifier(FieldDefinition field) =>
        field.HasModifier(AccessModifierType.Private) ? "private" : "protected";

    /// <summary>不可访问方法的修饰符名（private 优先，其余按 protected 报告）。</summary>
    private static string DescribeAccessModifier(LangMethodInfo method) =>
        method.HasModifier(AccessModifierType.Private) ? "private" : "protected";

    /// <summary>
    /// 通过标识符访问成员（字段或方法）
    /// </summary>
    internal LangValueType AccessMemberById(LangId id, VariateManager manager)    {
        var memberName = id.IdName;
        bool isInternalAccess = CheckInternalAccess(manager);

        // 0. 属性 getter（隐藏存储 + 生成的访问器方法）
        var getterName = PropertyRuntime.GetterName(memberName);
        var getterMethods = Metadata.MethodTable.LookupMethod(getterName);
        if (getterMethods is { Count: > 0 })
        {
            if (!getterMethods[0].IsAccessibleFrom(isInternalAccess))
            {
                throw new AccessViolationError(this, memberName, ClassId.IdName,
                    DescribeAccessModifier(getterMethods[0]));
            }

            return CallMethod(new Instance(new LangId(getterName, position: id.Position), [], id.Position), manager);
        }

        // 1. 优先查找字段
        if (InstanceData.TryGetValue(memberName, out var fieldValue))
        {
            // 检查字段访问权限
            var fieldDef = Metadata.FieldTable.LookupField(memberName);
            if (fieldDef is not null && !fieldDef.IsAccessibleFrom(isInternalAccess))
            {
                // 存在但不可访问（private/protected）与「不存在」区分开，与虚拟机同一错误码。
                throw new AccessViolationError(this, memberName, ClassId.IdName,
                    DescribeAccessModifier(fieldDef));
            }

            return fieldValue;
        }

        // 2. 查找方法（从 MethodTable）
        var methods = Metadata.MethodTable.LookupMethod(memberName);
        if (methods is { Count: > 0 })
        {
            var method = methods[0]; // 取第一个（如果有重载，在调用时再解析）

            // 检查方法访问权限
            if (!method.IsAccessibleFrom(isInternalAccess))
            {
                throw new AccessViolationError(this, memberName, ClassId.IdName,
                    DescribeAccessModifier(method));
            }

            // 返回方法（不执行，等待调用）
            return method.IsAsync ? method.AsyncImplementation! : method.Implementation;
        }

        // 3. 回退查找类的静态成员（支持 this.staticField 读取，与 IL / VM 一致）
        if (manager.GetAny(ClassId) is TypeTemplate classTemplate)
        {
            var hasStatic = classTemplate.StaticVariates.Any(kv => kv.Key.IdName == memberName);
            if (hasStatic)
            {
                return classTemplate.GetStaticMember(id, manager);
            }
        }

        // 4. 找不到成员，抛出异常
        throw new AttributeError(this, memberName, ClassId.IdName);
    }

    /// <summary>
    /// 调用方法
    /// </summary>
    internal LangValueType CallMethod(Instance instance, VariateManager manager)
    {
        var methodName = instance.Id.IdName;
        bool isInternalAccess = CheckInternalAccess(manager);

        // 从 MethodTable 查找方法
        var methods = Metadata.MethodTable.LookupMethod(methodName);
        if (methods is null || methods.Count == 0)
        {
            // 若无同名方法，检查是否为存储函数值的字段（如 `this.validator(x)` / `obj.callback(x)`）
            var callableField = Metadata.FieldTable.LookupField(methodName);
            if (callableField is not null)
            {
                if (!callableField.IsAccessibleFrom(isInternalAccess))
                {
                    throw new AccessViolationError(this, methodName, ClassId.IdName,
                        DescribeAccessModifier(callableField));
                }

                var fieldValue = InstanceScope?.GetValue(new LangId(methodName));
                if (fieldValue is FuncLangValue funcField)
                {
                    return funcField.Run(manager, instance.Ids, instance.NamedArgs, instance.Position);
                }

                if (fieldValue is AsyncFuncLangValue asyncFuncField)
                {
                    return asyncFuncField.RunAsync(manager, instance.Ids);
                }
            }

            // 如果找不到方法，检查是否是嵌套类的实例化
            // 这支持 Level1().Level2() 这样的语法
            var nestedClassInstance = TryInstantiateNestedClass(instance, manager);
            if (nestedClassInstance is not null)
            {
                return nestedClassInstance;
            }

            // 接口声明但实现类未提供实现：与虚拟机一致报 METHOD_NOT_FOUND_ERROR。
            if (manager.GetAny(ClassId) is TypeTemplate classTemplate &&
                HasDeclarationOnlyMethod(classTemplate, manager, methodName, []))
            {
                throw new MethodNotFoundError(instance, methodName, ClassId.IdName);
            }

            // 类自身没有同名方法时回退到用户类扩展方法（优先级低于类定义方法）。
            var classExtension = manager.Extensions.ResolveClassMethod(
                ClassId.IdName, methodName, instance.Ids);
            if (classExtension is not null)
            {
                var orderedParameters = instance.ReorderInstanceMethodArguments(
                    classExtension, instance.Ids, instance.NamedArgs);
                return classExtension.Execute(this, orderedParameters, manager, instance.Position);
            }

            // 语言层 GetType() 返回类型值（等价 TypeOf(this)）：类实例没有 CLR 同名方法，
            // 解释器若继续回退反射会报 METHOD_NOT_FOUND。用户类自己声明的方法优先，
            // 已在上方方法表命中，不受这里影响。
            if (methodName == "GetType" && instance.Ids.Count == 0 && instance.NamedArgs.Count == 0)
            {
                return new TypeLangValue(ClassId.IdName);
            }

            // 用户类没有同名方法时与 IL / 虚拟机一致回退到语言内置值方法（ToStr/ToHash 等），
            // 由 record/union 的打印、哈希实现提供统一结果。
            InstanceMethodInitializer.EnsureInitialized();
            var builtinMethod = ScopedInstanceMethodResolver.ResolveMethod(
                manager.Extensions, GetType(), methodName, instance.Ids);
            if (builtinMethod is not null)
            {
                return builtinMethod.Execute(this, instance.Ids, manager, instance.Position);
            }

            // 调用形态下的缺失成员与 IL / 虚拟机一致报 METHOD_NOT_FOUND_ERROR；
            // 普通属性访问（obj.missing）仍由 AccessMemberById 报 ATTRIBUTE_ERROR。
            throw new MethodNotFoundError(instance, methodName, ClassId.IdName);
        }

        // 检查访问权限
        var selectedMethod = methods[0];
        if (!selectedMethod.IsAccessibleFrom(isInternalAccess))
        {
            throw new AccessViolationError(instance.Position, methodName, ClassId.IdName,
                DescribeAccessModifier(selectedMethod));
        }

        // 如果有多个重载，进行重载解析
        if (methods.Count > 1)
        {
            selectedMethod = ResolveMethodOverload(methods, instance.Ids, instance.NamedArgs, manager);
        }

        if (selectedMethod.IsAsync)
        {
            return ExecuteAsyncMethod(selectedMethod, instance.Ids, instance.NamedArgs, manager,
                instance.Position);
        }

        // 显式 this.m(...)：接收者就是调用方的 this 时与裸调用同一语义，
        // 直接在调用方作用域运行方法体；否则嵌套 ExecuteMethod 返回后，
        // 调用方同步字段时会用旧局部值覆盖被调方法已写回的字段。
        if (!selectedMethod.IsStatic &&
            selectedMethod.Implementation is { IsGeneric: false, IsGenerator: false, CapturedScope: null }
                implementation &&
            manager.GetValue(new LangId("this")) is AnyLangValue callerThis &&
            ReferenceEquals(callerThis, this))
        {
            return implementation.Run(manager, instance.Ids, instance.NamedArgs, instance.Position);
        }

        // 执行方法，传递命名参数（确保不传递 null）
        return ExecuteMethod(selectedMethod, instance.Ids, instance.NamedArgs, manager, instance.Position);
    }

    /// <summary>
    /// 判断类型（含父类与接口链）是否把该方法声明为「只有签名、没有实现体」。
    /// 用于把「接口方法未实现」统一成 <see cref="MethodNotFoundError"/>。
    /// </summary>
    private static bool HasDeclarationOnlyMethod(
        TypeTemplate template,
        VariateManager manager,
        string methodName,
        HashSet<string> visited)
    {
        if (!visited.Add(template.ClassName))
        {
            return false;
        }

        if (template.Variates.Any(kv =>
                kv.Key.IdName == methodName &&
                kv.Value is FuncLangValue { IsDeclarationOnly: true } or AsyncFuncLangValue { IsDeclarationOnly: true }))
        {
            return true;
        }

        if (template.ParentClassName is not null &&
            manager.ResolveTypeTemplate(template.ParentClassName) is { } parent &&
            HasDeclarationOnlyMethod(parent, manager, methodName, visited))
        {
            return true;
        }

        foreach (var interfaceName in template.ImplementsNames)
        {
            if (manager.ResolveTypeTemplate(interfaceName) is { } interfaceTemplate &&
                HasDeclarationOnlyMethod(interfaceTemplate, manager, methodName, visited))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 尝试实例化嵌套类
    /// 支持 Level1().Level2() 这样的语法
    /// </summary>
    /// <param name="instance">实例调用表达式</param>
    /// <param name="manager">变量管理器</param>
    /// <returns>如果找到嵌套类则返回新实例，否则返回 null</returns>
    internal LangValueType? TryInstantiateNestedClass(Instance instance, VariateManager manager)
    {
        var className = instance.Id.IdName;

        // 检查是否只是实例化调用（没有参数）
        if (instance.Ids.Count > 0)
        {
            return null; // 嵌套类实例化不支持参数
        }

        // 尝试从全局管理器中查找嵌套类
        // 因为嵌套类在注册时会被添加到全局作用域
        var nestedClassTemplate = manager.GetAny(new LangId(className));
        if (nestedClassTemplate is TypeTemplate typeTemplate)
        {
            // 创建嵌套类实例
            var nestedInstance = typeTemplate.CreateInstance(manager);
            nestedInstance.Init(manager.Interpreter);
            return nestedInstance;
        }

        return null;
    }

    /// <summary>
    /// 执行类中的异步方法（async func）：把 this/字段/类型实参注入执行作用域后返回 Task 值。
    /// 实参在调用方作用域求值后再交给异步函数体，避免异步帧读取错误的变量绑定。
    /// </summary>
    private LangValueType ExecuteAsyncMethod(LangMethodInfo methodInfo, List<LangExpression> arguments,
        List<NamedArgument>? namedArgs, VariateManager manager, SourcePosition? callPosition = null)
    {
        var asyncImpl = methodInfo.AsyncImplementation!;
        var executionManager = (methodInfo.DefiningManager ?? manager).NewManger();
        executionManager.CurrentExecutingClassName = methodInfo.OriginClassName ?? Metadata.ClassName;
        executionManager.FieldsModifiedBySetFieldOverride = new HashSet<string>(StringComparer.Ordinal);
        if (executionManager.CurrentFunctionTypeArgumentMapping is null)
            executionManager.CurrentFunctionTypeArgumentMapping =
                manager.CurrentFunctionTypeArgumentMapping ?? TypeArgumentMapping;
        executionManager.AddChildren();
        try
        {
            executionManager.SetLocal(new LangId("this"), this);
            foreach (var (fieldName, fieldValue) in InstanceData)
            {
                executionManager.SetLocal(new LangId(fieldName), fieldValue);
            }

            executionManager.MarkFieldBindingScope();
            foreach (var method in Metadata.MethodTable.GetAllMethods())
            {
                if (!method.IsStatic)
                {
                    executionManager.SetLocal(new LangId(method.MethodName),
                        method.IsAsync ? method.AsyncImplementation! : method.Implementation);
                }
            }

            executionManager.AddImportInfoRange(InstanceScope.ImportInfos);
            executionManager.IsFunc = true;
            if (TypeArgumentMapping is not null)
            {
                executionManager.CurrentFunctionTypeArgumentMapping = TypeArgumentMapping;
            }

            if (InstanceData.Count > 0 && asyncImpl.Ids is { Count: > 0 })
            {
                HashSet<string>? shadowedFields = null;
                foreach (var parameter in asyncImpl.Ids)
                {
                    if (!string.IsNullOrEmpty(parameter.IdName) && InstanceData.ContainsKey(parameter.IdName))
                    {
                        (shadowedFields ??= new HashSet<string>(StringComparer.Ordinal)).Add(parameter.IdName);
                    }
                }

                executionManager.ParameterShadowedFields = shadowedFields;
            }

            var evaluatedPositional = arguments
                .Select(arg => arg is LangValueType value ? value : arg.Accept(RuntimeVisitors.CreateInterpreter(manager)))
                .Cast<LangExpression>()
                .ToList();
            var evaluatedNamed = (namedArgs ?? [])
                .Select(arg =>
                {
                    var evaluated = arg.Value is LangValueType value
                        ? value
                        : arg.Value.Accept(RuntimeVisitors.CreateInterpreter(manager));
                    return new NamedArgument(arg.Name, evaluated, arg.Position);
                })
                .ToList();
            var orderedArgs = asyncImpl.ReorderArgumentsWithNamedParameters(
                evaluatedPositional, evaluatedNamed, callPosition ?? Position);
            if (asyncImpl.IsAsyncGenerator)
            {
                var visitor = RuntimeVisitors.CreateInterpreter(executionManager);
                var generator = (AsyncGeneratorLangValue)asyncImpl.Accept(visitor);
                if (asyncImpl.Ids is { } parameters)
                {
                    for (var i = 0; i < parameters.Count; i++)
                    {
                        var argument = i < orderedArgs.Count ? orderedArgs[i] : parameters[i].DefaultValue;
                        if (argument is not null)
                            generator.SetParameter(parameters[i].IdName, argument.Accept(visitor));
                    }
                }

                return generator;
            }

            return asyncImpl.RunAsync(executionManager, orderedArgs, default,
                syncManager => SyncFieldsFromExecutionScope(syncManager));
        }
        finally
        {
            executionManager.RemoveChildren();
        }
    }

    /// <summary>
    /// 执行方法
    /// </summary>
    protected internal LangValueType ExecuteMethod(LangMethodInfo methodInfo, List<LangExpression> arguments,
        List<NamedArgument>? namedArgs, VariateManager manager, SourcePosition? callPosition = null)
    {
        if (methodInfo.IsAsync)
        {
            return ExecuteAsyncMethod(methodInfo, arguments, namedArgs, manager, callPosition);
        }

        var outerFieldsModifiedBySetField = new HashSet<string>(FieldsModifiedBySetField);
        FieldsModifiedBySetField.Clear();

        // 为方法执行创建一个混合作用域（与 CallInit 保持一致）：
        // 1. 基于外部 manager（可以访问外部变量，用于访问类型定义）
        // 2. 添加实例字段和 this（可以在方法中访问实例成员）
        var executionManager = (methodInfo.DefiningManager ?? manager).NewManger();
        executionManager.CurrentExecutingClassName = methodInfo.OriginClassName ?? Metadata.ClassName;
        executionManager.FieldsModifiedBySetFieldOverride = null;
        if (executionManager.CurrentFunctionTypeArgumentMapping is null)
            executionManager.CurrentFunctionTypeArgumentMapping =
                manager.CurrentFunctionTypeArgumentMapping ?? TypeArgumentMapping;
        executionManager.AddChildren();

        try
        {
            // 1. 设置 this 指针（必须是局部变量，避免污染外层作用域）
            executionManager.SetLocal(new LangId("this"), this);

            // 2. 将所有实例字段添加到执行作用域
            //    （方法内部可以直接访问字段，不需要 this.field）
            //    使用 SetLocal，避免覆盖外层同名变量
            foreach (var (fieldName, fieldValue) in InstanceData)
            {
                executionManager.SetLocal(new LangId(fieldName), fieldValue);
            }

            // 记录字段克隆所在帧：内层 lambda/嵌套函数形参遮蔽同名时，
            // 最近绑定不在该帧，字段即时校验要跳过。
            executionManager.MarkFieldBindingScope();

            // 3. 将类的所有方法添加到执行作用域
            //    （方法内部可以直接调用其他方法，不需要 this.method()）
            //    使用 SetLocal，避免覆盖外层同名变量（例如外部定义了 count 变量）
            foreach (var method in Metadata.MethodTable.GetAllMethods())
            {
                // 只添加非静态方法到实例方法作用域
                if (!method.IsStatic)
                {
                    executionManager.SetLocal(new LangId(method.MethodName),
                        method.IsAsync ? method.AsyncImplementation! : method.Implementation);
                }
            }

            // 4. 将类型信息添加到作用域（从 InstanceScope 继承）
            executionManager.AddImportInfoRange(InstanceScope.ImportInfos);

            // 5. 设置函数上下文标志
            executionManager.IsFunc = true;

            // 5.1 如果这是泛型类的方法，将类型参数映射设置到执行管理器中
            //     这样函数在验证参数类型和返回值类型时可以正确解析泛型类型参数
            if (TypeArgumentMapping is not null)
            {
                executionManager.CurrentFunctionTypeArgumentMapping = TypeArgumentMapping;
            }

            // 6. 执行方法，传入参数表达式和命名参数（确保不传递 null）
            var funcValue = methodInfo.Implementation;

            // 形参与实例字段同名时，方法体内的该名字绑定到形参；字段的即时校验与结束回写都要跳过。
            if (InstanceData.Count > 0 && funcValue.Ids is { Count: > 0 })
            {
                HashSet<string>? shadowedFields = null;
                foreach (var parameter in funcValue.Ids)
                {
                    if (!string.IsNullOrEmpty(parameter.IdName) && InstanceData.ContainsKey(parameter.IdName))
                    {
                        (shadowedFields ??= new HashSet<string>(StringComparer.Ordinal)).Add(parameter.IdName);
                    }
                }

                executionManager.ParameterShadowedFields = shadowedFields;
            }

            // 参数表达式必须在调用方作用域中先求值，避免 this 绑定到被调对象后导致作用域错位。
            var evaluatedArguments = arguments
                .Select(arg => arg is LangValueType value ? value : arg.Accept(RuntimeVisitors.CreateInterpreter(manager)))
                .Cast<LangExpression>()
                .ToList();
            var evaluatedNamedArgs = (namedArgs ?? [])
                .Select(arg =>
                {
                    var evaluated = arg.Value is LangValueType value ? value : arg.Value.Accept(RuntimeVisitors.CreateInterpreter(manager));
                    return new NamedArgument(arg.Name, evaluated, arg.Position);
                })
                .ToList();

            var effectiveCallPosition = callPosition is { Line: > 0 } ? callPosition.Value : Position;
            var result = funcValue.Run(executionManager, evaluatedArguments, evaluatedNamedArgs,
                effectiveCallPosition);

            // 7. 恢复函数上下文标志
            executionManager.IsFunc = false;

            // 8. 同步字段修改
            //    方法执行完成后，将执行作用域中修改的字段值同步回实例数据
            SyncFieldsFromExecutionScope(executionManager);

            var currentFieldsModifiedBySetField = new HashSet<string>(FieldsModifiedBySetField);
            FieldsModifiedBySetField.Clear();
            FieldsModifiedBySetField.UnionWith(outerFieldsModifiedBySetField);
            FieldsModifiedBySetField.UnionWith(currentFieldsModifiedBySetField);

            return result;
        }
        finally
        {
            // 清理注入的局部作用域，避免 this/字段/方法名污染外层作用域
            executionManager.RemoveChildren();
        }
    }

    /// <summary>
    /// 从执行作用域同步字段修改
    /// 只同步那些通过直接赋值（field &lt;- value）而非 SetField（this.field &lt;- value）修改的字段
    /// </summary>
    internal void SyncFieldsFromExecutionScope(VariateManager executionManager)
    {
        var modifiedFields = executionManager.FieldsModifiedBySetFieldOverride ?? FieldsModifiedBySetField;
        // 遍历所有实例字段，检查是否被修改
        foreach (var fieldName in InstanceData.Keys.ToList())
        {
            // 跳过已经通过SetField修改过的字段，以及被方法形参遮蔽的同名“字段”
            if (modifiedFields.Contains(fieldName) ||
                executionManager.ParameterShadowedFields?.Contains(fieldName) == true)
            {
                continue;
            }

            try
            {
                var updatedValue = executionManager.GetValue(new LangId(fieldName));
                if (updatedValue is not null)
                {
                    // 方法体内按名直写字段同样遵守字段声明注解（G1）
                    // 直接同步值，不需要比较
                    InstanceData[fieldName] = ValidateFieldValue(fieldName, updatedValue, Position);
                }
            }
            catch (TypeError)
            {
                throw;
            }
            catch (Exception caughtException) when (caughtException is Old8Exception or System.Reflection.TargetInvocationException or System.Reflection.AmbiguousMatchException or System.Reflection.ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
                // 如果字段在执行作用域中不存在，跳过
            }
        }
    }

    /// <summary>
    /// 方法体内按名直写字段的即时校验：写入执行作用域前按字段声明注解检查（G1）。
    /// 若延迟到方法结束才校验，包住该赋值的 try/catch 将捕获不到错误。
    /// </summary>
    public LangValueType ValidateDirectFieldWrite(string fieldName, LangValueType value, SourcePosition position)
    {
        if (!InstanceData.ContainsKey(fieldName))
        {
            return value;
        }

        return ValidateFieldValue(fieldName, value, position);
    }

    /// <summary>
    /// 字段写入按声明注解校验：值类型字段拒绝 null，引用/无注解按既有契约。
    /// </summary>
    private LangValueType ValidateFieldValue(string fieldName, LangValueType value, SourcePosition position)
    {
        var annotation = Metadata.FieldTable.LookupField(fieldName)?.TypeAnnotation;
        if (string.IsNullOrEmpty(annotation))
        {
            return value;
        }

        // 泛型类字段注解引用类型参数（如 T、T?、list<T>），按实例的类型实参替换后再校验。
        if (TypeArgumentMapping is { Count: > 0 })
        {
            annotation = ResolveGenericAnnotation(annotation);
        }

        return TypeChecker.ValidateAssignmentValue(annotation, value, position, $"字段 '{fieldName}'",
            $"字段 '{ClassId.IdName}.{fieldName}' 类型不匹配");
    }

    private string ResolveGenericAnnotation(string annotation)
    {
        if (TypeArgumentMapping is null || TypeArgumentMapping.Count == 0) return annotation;
        if (TypeArgumentMapping.TryGetValue(annotation, out var direct)) return direct.Name;

        var resolved = annotation;
        foreach (var (parameter, argument) in TypeArgumentMapping)
        {
            if (!resolved.Contains(parameter, StringComparison.Ordinal)) continue;
            resolved = System.Text.RegularExpressions.Regex.Replace(
                resolved,
                $@"\b{System.Text.RegularExpressions.Regex.Escape(parameter)}\b",
                _ => argument.Name);
        }

        return resolved;
    }

    internal LangValueType AccessCollectionItem(LangListItem listItem, VariateManager manager)
    {
        var collectionName = listItem.ListId.IdName;
        bool isInternalAccess = CheckInternalAccess(manager);

        // 查找集合字段
        if (!InstanceData.TryGetValue(collectionName, out var collectionValue))
        {
            // 如果字段不存在，检查是否定义了 _getitem 方法（索引重载）
            var getitemMethod = Metadata.MethodTable.LookupMethod("_getitem");
            if (getitemMethod is not null && getitemMethod.Count > 0)
            {
                // 计算索引值
                var indexValue = listItem.Key.Accept(RuntimeVisitors.CreateInterpreter(manager));

                // 调用 _getitem 方法
                var result = CallOperatorOverloadMethod("_getitem", indexValue);
                if (result is not null)
                    return result;
            }

            throw new AttributeError(this, collectionName, ClassId.IdName);
        }

        // 检查访问权限
        var fieldDef = Metadata.FieldTable.LookupField(collectionName);
        if (fieldDef is not null && !fieldDef.IsAccessibleFrom(isInternalAccess))
        {
            throw new AttributeError(this, collectionName, ClassId.IdName);
        }

        // 计算索引值
        var keyValue = listItem.Key.Accept(RuntimeVisitors.CreateInterpreter(manager));

        // 根据集合类型进行索引访问
        return collectionValue switch
        {
            ListLangValue list when keyValue is IntLangValue intIndex => list.Get(intIndex),
            ArrayLangValue array when keyValue is IntLangValue intIndex => array.Get(intIndex),
            DictionaryLangValue dict => dict.Get(keyValue),
            StringLangValue str when keyValue is IntLangValue intIndex => str.Get(intIndex),
            _ => throw new InvalidOperationError(listItem, $"不支持的集合类型: {collectionValue.GetType().Name}")
        };
    }

    /// <summary>
    /// 方法重载解析
    /// 根据参数数量和类型选择最匹配的方法
    /// </summary>
    internal LangMethodInfo ResolveMethodOverload(List<LangMethodInfo> overloads, List<LangExpression> positionalArgs,
        List<NamedArgument>? namedArgs, VariateManager manager)
    {
        // 计算总参数数量（位置参数 + 命名参数）
        var totalArgCount = positionalArgs.Count + (namedArgs?.Count ?? 0);

        // 1. 参数数量精确匹配
        var exactMatches = overloads.Where(m => m.ParameterCount == totalArgCount).ToList();
        if (exactMatches.Count == 1)
        {
            return exactMatches[0];
        }

        // 2. 类型匹配（如果有类型注解）
        if (exactMatches.Count > 1)
        {
            return ResolveByTypeMatching(exactMatches, positionalArgs, manager);
        }

        // 3. 兼容性匹配（允许参数数量不完全匹配，如默认参数）
        var compatibleMatches = overloads.Where(m => CanHandleArguments(m, positionalArgs, namedArgs)).ToList();
        if (compatibleMatches.Count > 0)
        {
            // 在兼容的方法中，选择参数数量最接近的
            return compatibleMatches
                .OrderBy(m => Math.Abs(m.ParameterCount - totalArgCount))
                .ThenBy(m => m.ParameterCount)
                .First();
        }

        // 4. 找不到匹配的重载
        throw new ArgumentError(Position, $"函数 '{overloads[0].MethodName}' 没有找到匹配 {totalArgCount} 个参数的重载版本");
    }

    /// <summary>
    /// 通过类型匹配选择最佳重载
    /// </summary>
    internal LangMethodInfo ResolveByTypeMatching(List<LangMethodInfo> candidates, List<LangExpression> positionalArgs,
        VariateManager manager)
    {
        // 计算每个候选的匹配得分
        var scoredCandidates = new List<(LangMethodInfo method, int score)>();

        foreach (var candidate in candidates)
        {
            int score = 0;
            var parameterIds = candidate.ParameterIds;

            if (parameterIds is not null)
            {
                // 只对位置参数进行类型匹配评分（命名参数会被重新排序，所以暂时不评分）
                for (int i = 0; i < positionalArgs.Count && i < parameterIds.Count; i++)
                {
                    var paramType = parameterIds[i].AssumptionType;
                    if (string.IsNullOrEmpty(paramType))
                    {
                        score += 1; // 无类型注解，得分较低
                    }
                    else
                    {
                        // 运行参数表达式获取实际类型
                        var argValue = positionalArgs[i].Accept(RuntimeVisitors.CreateInterpreter(manager));
                        string actualTypeName = argValue.GetType().Name;
                        if (actualTypeName.Equals(paramType, StringComparison.OrdinalIgnoreCase))
                        {
                            score += 3; // 精确匹配
                        }
                        else if (IsCompatibleType(actualTypeName, paramType))
                        {
                            score += 2; // 兼容匹配
                        }
                        else
                        {
                            score += 1; // 可转换
                        }
                    }
                }
            }

            scoredCandidates.Add((candidate, score));
        }

        // 返回得分最高的候选
        var bestMatch = scoredCandidates.OrderByDescending(x => x.score).FirstOrDefault();
        return bestMatch.method ?? candidates[0];
    }

    /// <summary>
    /// 检查方法是否能处理给定的参数
    /// </summary>
    internal bool CanHandleArguments(LangMethodInfo method, List<LangExpression> positionalArgs,
        List<NamedArgument>? namedArgs)
    {
        var expectedParams = method.ParameterCount;
        var actualParams = positionalArgs.Count + (namedArgs?.Count ?? 0);

        if (actualParams > expectedParams)
        {
            return false;
        }

        // 如果实际参数数量小于期望参数数量，检查缺失的参数是否都有默认值
        if (actualParams < expectedParams)
        {
            var parameterIds = method.ParameterIds;
            if (parameterIds is null) return true;

            // 检查哪些参数已经通过位置参数或命名参数提供
            var providedParams = new HashSet<string>();

            // 位置参数覆盖前N个参数
            for (int i = 0; i < positionalArgs.Count && i < parameterIds.Count; i++)
            {
                providedParams.Add(parameterIds[i].IdName);
            }

            // 命名参数覆盖指定的参数
            if (namedArgs is not null)
            {
                foreach (var namedArg in namedArgs)
                {
                    providedParams.Add(namedArg.Name);
                }
            }

            // 检查未提供的参数是否都有默认值
            return parameterIds.All(t => providedParams.Contains(t.IdName) || t.DefaultValue is not null);
        }

        return true;
    }

    /// <summary>
    /// 检查类型是否兼容
    /// </summary>
    internal bool IsCompatibleType(string actualType, string expectedType)
    {
        return actualType.Contains(expectedType, StringComparison.InvariantCultureIgnoreCase) ||
               expectedType.Contains(actualType, StringComparison.InvariantCultureIgnoreCase);
    }

    /// <summary>
    /// 检查调用上下文是否在类内部
    /// </summary>
    internal bool CheckInternalAccess(VariateManager manager)
    {
        // 检查 this 指针是否指向当前实例
        try
        {
            var thisValue = manager.GetValue(new LangId("this"));
            if (ReferenceEquals(thisValue, this))
            {
                return true;
            }
        }
        catch (Exception caughtException) when (caughtException is Old8Exception or System.Reflection.TargetInvocationException or System.Reflection.AmbiguousMatchException or System.Reflection.ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
            // manager 中没有 this
        }

        // 检查 InstanceScope 中的 this
        try
        {
            var thisValue = InstanceScope.GetValue(new LangId("this"));
            if (ReferenceEquals(thisValue, this))
            {
                return true;
            }
        }
        catch (Exception caughtException) when (caughtException is Old8Exception or System.Reflection.TargetInvocationException or System.Reflection.AmbiguousMatchException or System.Reflection.ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
            // InstanceScope 中没有 this
        }

        return false;
    }

    /// <summary>
    /// 初始化实例（设置解释器）
    /// 兼容 V1 接口
    /// </summary>
    /// <param name="interpreter">解释器实例</param>
    public void Init(ILangInterpreter interpreter)
    {
        InstanceScope.Interpreter = interpreter;
    }

    /// <summary>
    /// 获取 init 构造函数方法（支持重载）
    /// </summary>
    /// <param name="arguments">构造函数参数</param>
    /// <param name="manager">变量管理器</param>
    /// <returns>匹配的 init 方法，如果不存在则返回 null</returns>
    internal LangMethodInfo? GetInitMethodInfo(List<LangExpression> arguments, VariateManager manager) =>
        GetInitMethodInfo(arguments, null, manager);

    internal LangMethodInfo? GetInitMethodInfo(List<LangExpression> arguments,
        List<NamedArgument>? namedArguments, VariateManager manager)
    {
        var methods = Metadata.MethodTable.LookupMethod("init");

        if (methods is null || methods.Count == 0)
            return null;

        if (methods.Count == 1)
            return methods[0];

        return ResolveMethodOverload(methods, arguments, namedArguments, manager);
    }

    internal FuncLangValue? GetInitMethod(List<LangExpression> arguments, VariateManager manager)
    {
        return GetInitMethodInfo(arguments, manager)?.Implementation;
    }

    /// <summary>
    /// 调用 init 构造函数
    /// </summary>
    /// <param name="arguments">构造函数参数</param>
    /// <param name="manager">变量管理器（外部作用域，用于计算参数）</param>
    public void CallInit(List<LangExpression> arguments, VariateManager manager) =>
        CallInit(arguments, null, manager);

    public void CallInit(List<LangExpression> arguments, List<NamedArgument>? namedArguments, VariateManager manager)
    {
        // 清空SetField修改标记（开始新的方法执行）
        FieldsModifiedBySetField.Clear();

        var business = BusinessErrorRuntime.TryGetState(this, out var businessState)
            ? businessState
            : null;
        var initMethodInfo = GetInitMethodInfo(arguments, namedArguments, manager);
        var initMethod = initMethodInfo?.Implementation;
        if (initMethod is null)
        {
            if (business is not null)
            {
                var evaluated = arguments
                    .Select(arg => (object?)arg.Accept(RuntimeVisitors.CreateInterpreter(manager)))
                    .ToList();
                var evaluatedNamed = (namedArguments ?? [])
                    .Select(arg => new KeyValuePair<string, object?>(arg.Name,
                        arg.Value.Accept(RuntimeVisitors.CreateInterpreter(manager))))
                    .ToList();
                BusinessErrorRuntime.InitializeBase(this, evaluated, evaluatedNamed, Position);
                BusinessErrorRuntime.EnsureInitialized(this, Position);
            }

            CheckTypeInvariants();
            return;
        }

        var parameterValues = arguments.Select(arg => arg.Accept(RuntimeVisitors.CreateInterpreter(manager))).ToList();
        var parameterValueExpressions = parameterValues.Select<LangValueType, LangExpression>(val => val).ToList();
        if (namedArguments is { Count: > 0 })
        {
            var evaluatedNamedArguments = namedArguments
                .Select(arg => new NamedArgument(arg.Name,
                    arg.Value.Accept(RuntimeVisitors.CreateInterpreter(manager)), arg.Position))
                .ToList();
            parameterValueExpressions = initMethod.ReorderArgumentsWithNamedParameters(
                parameterValueExpressions, evaluatedNamedArguments, Position);
        }

        // 为 init 方法执行创建一个混合作用域：
        // 1. 基于外部 manager（可以访问外部变量，用于访问类型定义）
        // 2. 添加实例字段和 this（可以在 init 中访问实例成员）
        var initManager = (initMethodInfo!.DefiningManager ?? manager).NewManger();
        initManager.CurrentExecutingClassName = initMethodInfo.OriginClassName ?? Metadata.ClassName;
        if (initManager.CurrentFunctionTypeArgumentMapping is null)
            initManager.CurrentFunctionTypeArgumentMapping =
                manager.CurrentFunctionTypeArgumentMapping ?? TypeArgumentMapping;

        // 1. 创建基础作用域用于字段
        initManager.AddChildren();

        _constructionDepth++;
        try
        {
            // 2. 设置 this 指针（必须是局部变量，避免污染外层作用域）
            initManager.SetLocal(new LangId("this"), this);

            // 3. 将所有实例字段添加到基础作用域
            //    这样参数可以在更高优先级的作用域中覆盖字段
            var fieldScopeIndex = initManager.Scopes.Count - 1;
            foreach (var (fieldName, fieldValue) in InstanceData)
            {
                // 直接在字段作用域中设置字段
                initManager.Scopes[fieldScopeIndex][fieldName] = fieldValue;
            }

            // 3.5 将类的所有方法添加到基础作用域
            //     这样 init 方法内部可以直接调用其他方法，包括从 mixin 继承的方法
            foreach (var method in Metadata.MethodTable.GetAllMethods())
            {
                // 只添加非静态方法到实例方法作用域
                if (!method.IsStatic)
                {
                    initManager.Scopes[fieldScopeIndex][method.MethodName] =
                        method.IsAsync ? method.AsyncImplementation! : method.Implementation;
                }
            }

            // init 形参与字段同名时同样按形参处理：字段帧深度用于即时校验的遮蔽判断。
            initManager.MarkFieldBindingScope();
            if (InstanceData.Count > 0 && initMethod.Ids is { Count: > 0 })
            {
                HashSet<string>? shadowedFields = null;
                foreach (var parameter in initMethod.Ids)
                {
                    if (!string.IsNullOrEmpty(parameter.IdName) && InstanceData.ContainsKey(parameter.IdName))
                    {
                        (shadowedFields ??= new HashSet<string>(StringComparer.Ordinal)).Add(parameter.IdName);
                    }
                }

                initManager.ParameterShadowedFields = shadowedFields;
            }

            // 4. 将类型信息添加到字段作用域（从 InstanceScope 继承）
            initManager.AddImportInfoRange(InstanceScope.ImportInfos);

            // 5. 设置函数上下文标志
            initManager.IsFunc = true;

            // 5.5 设置泛型类型参数映射（如果是泛型类实例）
            //     这样 init 方法在验证参数类型时可以正确解析泛型类型参数
            if (TypeArgumentMapping is not null)
            {
                initManager.CurrentFunctionTypeArgumentMapping = TypeArgumentMapping;
            }

            // 6. 执行 init 方法，传入已经求值的参数表达式
            //    由于参数已经是值对象，FuncLangValue.Run 只需要直接使用它们
            initMethod.Run(initManager, parameterValueExpressions);

            // 7. 恢复函数上下文标志
            initManager.IsFunc = false;

            // 8. 同步字段修改
            //    init 方法执行完成后，将执行作用域中修改的字段值同步回实例数据
            SyncFieldsFromExecutionScope(initManager);
            if (business is not null)
                BusinessErrorRuntime.EnsureInitialized(this, Position);
        }
        finally
        {
            _constructionDepth = Math.Max(0, _constructionDepth - 1);
            initManager.RemoveChildren();
        }

        // 9. 清空SetField修改标记（方法执行结束）
        FieldsModifiedBySetField.Clear();
    }

    private void CheckTypeInvariants()
    {
        if (Metadata.Contract is not { HasInvariants: true } contract)
        {
            return;
        }

        Runtime.Contracts.ContractRuntime.CheckInterpreterInvariants(
            contract,
            fieldName => InstanceData.TryGetValue(fieldName, out var value)
                ? Runtime.Contracts.ContractRuntime.TryReadField(value)
                : null,
            Position);
    }

    public void BeginObjectInitialization() => _constructionDepth++;

    public void EndObjectInitialization() => _constructionDepth = Math.Max(0, _constructionDepth - 1);

    public void ValidateRequiredProperties()
    {
        foreach (var (name, value) in InstanceData)
        {
            if (!name.StartsWith(PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal)) continue;
            if (value is BoolLangValue { Value: true })
                throw new InvalidOperationError(this, $"缺少必填属性 '{name[PropertyRuntime.RequiredMarkerPrefix.Length..]}'");
        }
    }

    private HashSet<string> GetFieldsModifiedTracker(VariateManager? manager) =>
        manager?.FieldsModifiedBySetFieldOverride ?? FieldsModifiedBySetField;

    /// <summary>
    /// 设置字段值（用于赋值语句）
    /// </summary>
    public void SetField(string fieldName, LangValueType value, VariateManager manager,
        SourcePosition? writePosition = null)
    {
        bool isInternalAccess = CheckInternalAccess(manager);

        // 属性 setter/init 访问器
        var setterMethods = Metadata.MethodTable.LookupMethod(PropertyRuntime.SetterName(fieldName));
        var initMethods = Metadata.MethodTable.LookupMethod(PropertyRuntime.InitSetterName(fieldName));
        if (setterMethods is { Count: > 0 } || initMethods is { Count: > 0 })
        {
            var isInitOnly = setterMethods is not { Count: > 0 };
            if (isInitOnly && _constructionDepth <= 0)
            {
                throw new InvalidOperationError(this, $"属性 '{fieldName}' 只能在构造阶段写入");
            }

            var accessorName = isInitOnly
                ? PropertyRuntime.InitSetterName(fieldName)
                : PropertyRuntime.SetterName(fieldName);
            var accessorMethods = isInitOnly ? initMethods : setterMethods;
            if (!accessorMethods![0].IsAccessibleFrom(isInternalAccess))
            {
                throw new AccessViolationError(this, fieldName, ClassId.IdName,
                    DescribeAccessModifier(accessorMethods[0]));
            }

            CallMethod(new Instance(new LangId(accessorName, position: Position), [value], Position), manager);
            var requiredMarker = PropertyRuntime.RequiredMarkerName(fieldName);
            if (InstanceData.ContainsKey(requiredMarker))
            {
                InstanceData[requiredMarker] = BoolLangValue.Create(false, Position);
                GetFieldsModifiedTracker(manager).Add(requiredMarker);
            }
            return;
        }

        // 检查字段是否存在：字段只能由类体声明，init 里的 this.x <- 不会创建字段，
        // 这里给出「字段未声明」的明确诊断，而不是笼统的“没有属性”。
        var fieldDef = Metadata.FieldTable.LookupField(fieldName);
        if (fieldDef is null)
        {
            // 若为静态字段（如 this.staticField <- value），转发到类的静态成员写入
            if (manager.GetAny(ClassId) is TypeTemplate classTemplate &&
                classTemplate.StaticVariates.Any(kv => kv.Key.IdName == fieldName && kv.Value is not FuncLangValue))
            {
                classTemplate.SetStaticMember(fieldName, value, manager);
                return;
            }

            throw new FieldNotDeclaredError(this, fieldName, ClassId.IdName);
        }

        // 检查访问权限
        if (!fieldDef.IsAccessibleFrom(isInternalAccess))
        {
            throw new InvalidOperationError(this, $"属性 '{fieldName}' 只能在构造阶段写入");
        }

        // 字段声明带类型注解时，写入持续遵守该注解（含 null 拒绝，G1）。
        // 赋值语句的目标位置优先于值字面量位置（复合赋值的结果值常常没有源码位置）。
        var errorPosition = writePosition is { Line: > 0 }
            ? writePosition.Value
            : value.Position.Line > 0 ? value.Position : Position;
        value = ValidateFieldValue(fieldName, value, errorPosition);

        // 更新字段值
        InstanceData[fieldName] = value;
        var fieldRequiredMarker = PropertyRuntime.RequiredMarkerName(fieldName);
        if (InstanceData.ContainsKey(fieldRequiredMarker))
        {
            InstanceData[fieldRequiredMarker] = BoolLangValue.Create(false, Position);
            GetFieldsModifiedTracker(manager).Add(fieldRequiredMarker);
        }

        // 记录这个字段已经通过SetField修改过
        GetFieldsModifiedTracker(manager).Add(fieldName);

        // 只有「在实例自己的方法体里写字段」才镜像回执行作用域：方法体后续按名读同名字段
        // 依赖这份镜像。外部写字段（obj.f <- v、字典 as 类转换）绝不能再写穿调用方作用域：
        // manager.Set 会向上找到最近的同名绑定（可能正是外层局部变量或全局变量），
        // 于是 `b <- 123` 会在 `{"a":7,"b":8} as Pair` 之后变成 8。
        if (isInternalAccess)
        {
            manager.SetFieldBinding(new LangId(fieldName), value);
        }

        // 也更新 InstanceScope（如果方法执行期间修改字段）
        InstanceScope.Set(new LangId(fieldName), value);
    }

    /// <summary>
    /// 获取字段值
    /// </summary>
    public LangValueType GetField(string fieldName, VariateManager manager)
    {
        bool isInternalAccess = CheckInternalAccess(manager);

        // 查找字段
        if (!InstanceData.TryGetValue(fieldName, out var fieldValue))
        {
            throw new InvalidOperationError(this, $"属性 '{fieldName}' 只能在构造阶段写入");
        }

        // 检查访问权限
        var fieldDef = Metadata.FieldTable.LookupField(fieldName);
        if (fieldDef is not null && !fieldDef.IsAccessibleFrom(isInternalAccess))
        {
            throw new InvalidOperationError(this, $"属性 '{fieldName}' 只能在构造阶段写入");
        }

        return fieldValue;
    }
    /// <summary>
    /// 类型转换
    /// </summary>
    protected override LangValueType ConverseCore(LangValueType otherLangValueType, Runtime.Contracts.IRuntimeContext context)
    {
        var manager = context.ToLegacyManager();
        if (otherLangValueType is not TypeLangValue type)
            throw new TypeError(this, "Type", otherLangValueType.GetType().Name);

        var targetTypeTemplate = manager.ResolveTypeTemplate(type.Value ?? "");
        if (targetTypeTemplate is null)
        {
            throw new TypeError(this, "Type", otherLangValueType.GetType().Name);
        }

        // 检查类型是否兼容
        if (targetTypeTemplate.Metadata is not null &&
            !Metadata.IsAssignableTo(targetTypeTemplate.Metadata, manager))
        {
            throw new TypeError(this, type.Value ?? "", ClassId.IdName,
                $"类型 '{ClassId.IdName}' 不能转换为 '{type.Value}'");
        }


        // 对于接口类型转换，返回当前实例但更新类型标识
        // 保持原始的方法实现和字段数据不变
        if (targetTypeTemplate.Metadata is null)
        {
            // 如果元数据为空，很可能是接口类型
            // 创建一个临时的接口元数据进行兼容性检查
            var tempInterfaceMetadata = new ClassMetadata(
                className: type.Value ?? "",
                isInterface: true
            );

            // 检查类型是否兼容
            if (!Metadata.IsAssignableTo(tempInterfaceMetadata, manager))
            {
                // 不兼容，转换失败，抛出TypeError（会被Operation.cs捕获并返回null）
                throw new TypeError(this, type.Value ?? "", ClassId.IdName,
                    $"类型 '{ClassId.IdName}' 不能转换为 '{type.Value}'");
            }


            return this;
        }

        if (targetTypeTemplate.Metadata.IsInterface)
        {
            // 不创建新实例，而是修改当前实例的类型信息
            // 这样可以完全保持原始的方法实现和数据

            return this;
        }
        else
        {
            // 普通类类型转换，创建目标类型的实例并复制字段
            var targetInstance = targetTypeTemplate.CreateInstance(manager);
            foreach (var (fieldName, fieldValue) in InstanceData)
            {
                try
                {
                    targetInstance.SetField(fieldName, fieldValue, manager);
                }
                catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    // 如果目标类型没有这个字段，跳过
                }
            }

            return targetInstance;
        }
    }

    /// <summary>
    /// 用于检测 ToString 中的循环引用，防止无限递归
    /// </summary>
    [ThreadStatic]
    internal static HashSet<AnyLangValue>? _toStringVisited;

    public override string ToString()
    {
        if (Metadata.IsRecord)
            return RecordRuntime.Print(this);
        if (BusinessErrorRuntime.GetMessage(this) is { } businessMessage)
            return businessMessage;
        _toStringVisited ??= new HashSet<AnyLangValue>(ReferenceEqualityComparer.Instance);

        if (!_toStringVisited.Add(this))
        {
            return $"<{ClassId.IdName} ...>";
        }

        try
        {
            var builder = new StringBuilder();
            builder.Append('{');
            var entries = new List<(string Name, LangValueType Value)>();
            foreach (var (fieldName, fieldValue) in InstanceData)
            {
                if (!PropertyRuntime.IsHiddenName(fieldName))
                    entries.Add((fieldName, fieldValue));
            }

            foreach (var method in Metadata.MethodTable.GetAllMethods())
            {
                if (method.IsStatic || !method.MethodName.StartsWith(PropertyRuntime.GetterPrefix, StringComparison.Ordinal))
                    continue;
                if (method.HasModifier(AccessModifierType.Private) || method.HasModifier(AccessModifierType.Protected))
                    continue;
                var propertyName = method.MethodName[PropertyRuntime.GetterPrefix.Length..];
                var backing = PropertyRuntime.BackingFieldName(propertyName);
                if (InstanceData.TryGetValue(backing, out var propertyValue))
                    entries.Add((propertyName, propertyValue));
            }

            for (var i = 0; i < entries.Count; i++)
            {
                var field = entries[i];
                builder.Append($"{(i == 0 ? "" : ",")}\"{field.Name}\":{field.Value}");
            }

            builder.Append('}');
            return builder.ToString();
        }
        finally
        {
            _toStringVisited.Remove(this);
        }
    }

    public override string ToDisplayString()
    {
        if (Metadata.IsRecord)
            return RecordRuntime.Print(this);
        if (BusinessErrorRuntime.GetMessage(this) is { } businessMessage)
            return businessMessage;
        return $"Class {ClassId}";
    }

    /// <summary>
    /// 尝试调用对象的 dispose 方法（如果存在）
    /// 实现重复调用保护，多次调用只执行一次
    /// </summary>
    public void TryDispose()
    {
        if (_isDisposed)
            return;
        TryDispose(InstanceScope);
    }

    // ===== 运算符重载支持 =====

    /// <summary>
    /// 调用运算符重载方法的辅助函数
    /// </summary>
    /// <param name="methodName">特殊方法名（如 _add, _sub 等）</param>
    /// <param name="operand">右操作数</param>
    /// <returns>运算结果，如果方法不存在则返回 null</returns>
    internal LangValueType? CallOperatorOverloadMethod(string methodName, LangValueType operand)
    {
        // 1. 查找方法
        var methods = Metadata.MethodTable.LookupMethod(methodName);
        if (methods is null || methods.Count == 0)
            return null;

        // 2. 选择合适的重载（参数数量为 1）
        var method = methods.FirstOrDefault(m => m.ParameterCount == 1);
        if (method is null)
            throw new ArgumentError(Position, $"运算符重载方法 '{methodName}' 必须接受 1 个参数");

        // 3. 创建执行作用域（与 ExecuteMethod 保持一致）
        var executionManager = InstanceScope.Interpreter.Manager.NewManger();

        // 4. 设置 this 指针
        executionManager.Set(new LangId("this"), this);

        // 5. 将所有实例字段添加到执行作用域
        foreach (var (fieldName, fieldValue) in InstanceData)
        {
            executionManager.Set(new LangId(fieldName), fieldValue);
        }

        // 6. 将类的所有方法添加到执行作用域
        foreach (var m in Metadata.MethodTable.GetAllMethods())
        {
            if (!m.IsStatic)
            {
                executionManager.Set(new LangId(m.MethodName),
                    m.IsAsync ? m.AsyncImplementation! : m.Implementation);
            }
        }

        // 7. 将类型信息添加到作用域
        executionManager.AddImportInfoRange(InstanceScope.ImportInfos);

        // 8. 设置函数上下文标志
        executionManager.IsFunc = true;

        // 9. 如果这是泛型类的方法，设置类型参数映射
        if (TypeArgumentMapping is not null)
        {
            executionManager.CurrentFunctionTypeArgumentMapping = TypeArgumentMapping;
        }

        // 10. 执行方法（将操作数作为参数传递）
        var parameterExpressions = new List<LangExpression> { operand };
        var result =
            method.Implementation.Run(executionManager, parameterExpressions, [], Position);

        // 11. 恢复函数上下文标志
        executionManager.IsFunc = false;

        // 12. 同步字段修改
        SyncFieldsFromExecutionScope(executionManager);

        return result;
    }

    /// <summary>
    /// 调用一元运算符重载方法的辅助函数（0 参数，如 _neg、_not）
    /// </summary>
    internal LangValueType? CallUnaryOperatorOverloadMethod(string methodName)
    {
        var methods = Metadata.MethodTable.LookupMethod(methodName);
        if (methods is null || methods.Count == 0)
            return null;

        var method = methods.FirstOrDefault(m => m.ParameterCount == 0);
        if (method is null)
            throw new ArgumentError(Position, $"一元运算符重载方法 '{methodName}' 不能接受参数");

        var executionManager = InstanceScope.Interpreter.Manager.NewManger();
        executionManager.Set(new LangId("this"), this);

        foreach (var (fieldName, fieldValue) in InstanceData)
        {
            executionManager.Set(new LangId(fieldName), fieldValue);
        }

        foreach (var m in Metadata.MethodTable.GetAllMethods())
        {
            if (!m.IsStatic)
            {
                executionManager.Set(new LangId(m.MethodName),
                    m.IsAsync ? m.AsyncImplementation! : m.Implementation);
            }
        }

        executionManager.AddImportInfoRange(InstanceScope.ImportInfos);
        executionManager.IsFunc = true;

        if (TypeArgumentMapping is not null)
        {
            executionManager.CurrentFunctionTypeArgumentMapping = TypeArgumentMapping;
        }

        var result = method.Implementation.Run(executionManager, [], [], Position);

        executionManager.IsFunc = false;
        SyncFieldsFromExecutionScope(executionManager);

        return result;
    }

    /// <summary>
    /// 一元负号运算符重载（_neg）
    /// </summary>
    public LangValueType Negate()
    {
        var result = CallUnaryOperatorOverloadMethod("_neg");
        if (result is not null)
            return result;

        throw new InvalidOperationError(this, $"类型 '{ClassId.IdName}' 不支持一元负号操作（未定义 _neg 方法）");
    }

    /// <summary>
    /// 逻辑非运算符重载（_not）
    /// </summary>
    public BoolLangValue LogicalNot()
    {
        var result = CallUnaryOperatorOverloadMethod("_not");
        if (result is not null)
        {
            if (result is BoolLangValue boolValue)
                return boolValue;

            throw new TypeError(this, "Bool", result.GetType().Name,
                $"运算符重载方法 '_not' 必须返回 bool 类型，但实际返回了 '{result.GetType().Name}'");
        }

        throw new InvalidOperationError(this, $"类型 '{ClassId.IdName}' 不支持逻辑非操作（未定义 _not 方法）");
    }

    #region 算术运算符重载

    /// <summary>
    /// 加法运算符重载
    /// 查找 _add 方法，如果不存在则回退到基类实现
    /// </summary>
    public override LangValueType Plus(LangValueType otherLangValueType)
    {
        var result = CallOperatorOverloadMethod("_add", otherLangValueType);
        if (result is not null)
            return result;

        // 如果没有重载方法，抛出错误（AnyLangValue 默认不支持算术运算）
        throw new InvalidOperationError(this, $"类型 '{ClassId.IdName}' 不支持加法操作（未定义 _add 方法）");
    }

    /// <summary>
    /// 减法运算符重载
    /// 查找 _sub 方法，如果不存在则回退到基类实现
    /// </summary>
    public override LangValueType Minus(LangValueType otherLangValueType)
    {
        var result = CallOperatorOverloadMethod("_sub", otherLangValueType);
        if (result is not null)
            return result;

        throw new InvalidOperationError(this, $"类型 '{ClassId.IdName}' 不支持减法操作（未定义 _sub 方法）");
    }

    /// <summary>
    /// 乘法运算符重载
    /// 查找 _mul 方法，如果不存在则回退到基类实现
    /// </summary>
    public override LangValueType Times(LangValueType otherLangValueType)
    {
        var result = CallOperatorOverloadMethod("_mul", otherLangValueType);
        if (result is not null)
            return result;

        throw new InvalidOperationError(this, $"类型 '{ClassId.IdName}' 不支持乘法操作（未定义 _mul 方法）");
    }

    /// <summary>
    /// 除法运算符重载
    /// 查找 _div 方法，如果不存在则回退到基类实现
    /// </summary>
    public override LangValueType Divide(LangValueType otherLangValueType)
    {
        var result = CallOperatorOverloadMethod("_div", otherLangValueType);
        if (result is not null)
            return result;

        throw new InvalidOperationError(this, $"类型 '{ClassId.IdName}' 不支持除法操作（未定义 _div 方法）");
    }

    /// <summary>
    /// 取模运算符重载
    /// 查找 _mod 方法，如果不存在则回退到基类实现
    /// </summary>
    public override LangValueType Mod(LangValueType otherLangValueType)
    {
        var result = CallOperatorOverloadMethod("_mod", otherLangValueType);
        if (result is not null)
            return result;

        throw new InvalidOperationError(this, $"类型 '{ClassId.IdName}' 不支持取模操作（未定义 _mod 方法）");
    }

    /// <summary>
    /// 幂运算符重载
    /// 查找 _pow 方法，如果不存在则回退到基类实现
    /// </summary>
    public override LangValueType Power(LangValueType otherLangValueType)
    {
        var result = CallOperatorOverloadMethod("_pow", otherLangValueType);
        if (result is not null)
            return result;

        throw new InvalidOperationError(this, $"类型 '{ClassId.IdName}' 不支持幂运算操作（未定义 _pow 方法）");
    }

    #endregion
}
