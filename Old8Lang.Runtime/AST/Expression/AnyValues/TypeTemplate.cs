using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;
using Old8Lang.Runtime;
using Old8Lang.Syntax;
using Old8Lang.AST.Statement;

namespace Old8Lang.AST.Expression.AnyValues;

/// <summary>
/// 类型模板类，用于存储类的定义信息
/// </summary>
public partial class TypeTemplate(
    string className,
    Dictionary<ClassMemberId, LangExpression> variates,
    Dictionary<ClassMemberId, LangExpression> staticVariates,
    string? parentClassName = null,
    bool isMixin = false,
    List<string>? mixinNames = null,
    List<string>? implementsNames = null,
    bool isInterface = false,
    bool isAbstract = false,
    List<GenericParameter>? genericParameters = null,
    List<string>? parentGenericTypeParameters = null,
    SourcePosition position = default,
    Dictionary<string, LangValueType>? staticVariableValues = null,
    bool isRecord = false,
    List<RecordFieldSyntax>? recordFields = null,
    RecordTypeInfo? recordTypeInfo = null,
    List<UnionTagSyntax>? unionTags = null,
    bool isUnion = false,
    object? declarationIdentity = null,
    IReadOnlyList<ContractClauseSyntax>? invariants = null)
    : ImportInfo(position)
{

    public readonly string ClassName = className;
    public readonly Dictionary<ClassMemberId, LangExpression> Variates = variates;
    public readonly Dictionary<ClassMemberId, LangExpression> StaticVariates = staticVariates;
    public readonly string? ParentClassName = parentClassName;
    public readonly List<string>? ParentGenericTypeParameters = parentGenericTypeParameters;
    public readonly bool IsMixin = isMixin;
    public readonly List<string> MixinNames = mixinNames ?? [];
    public readonly List<string> ImplementsNames = implementsNames ?? [];
    public readonly bool IsInterface = isInterface;
    public readonly bool IsAbstract = isAbstract;

    /// <summary>是否为 record 声明。</summary>
    public readonly bool IsRecord = isRecord;

    /// <summary>record 主字段（按声明顺序）。</summary>
    public readonly List<RecordFieldSyntax> RecordFields = recordFields ?? [];

    /// <summary>共享的记录声明身份与字段描述（泛型特化共享同一身份）。</summary>
    public readonly RecordTypeInfo? RecordType = isRecord
        ? recordTypeInfo ?? RecordRuntime.CreateTypeInfo(recordFields ?? [])
        : null;

    /// <summary>是否为闭合可辨识联合声明。</summary>
    public readonly bool IsUnion = isUnion;

    /// <summary>类型声明身份；泛型特化共享同一身份，不同模块的同名声明的身份不同。</summary>
    public readonly object DeclarationIdentity = declarationIdentity ??
        (isUnion
            ? Execution.UnionRuntime.CreateDeclarationIdentity(position, className)
            : new object());

    /// <summary>
    /// 声明处解析到的直接父类模板。隔离模块导入后宿主作用域可能看不到模块内部父类，
    /// 保留解析结果使继承链与 super 仍按声明模块解析。
    /// </summary>
    internal TypeTemplate? DirectParentTemplate { get; set; }

    /// <summary>类型声明所在模块的词法作用域（模块类方法解析模块内自由名）。</summary>
    internal VariateManager? DefiningManager { get; set; }

    /// <summary>联合标签集合（泛型特化共享同一份声明）。</summary>
    public readonly List<UnionTagSyntax> UnionTags = unionTags ?? [];

    /// <summary>按源码顺序保存的类型不变量子句。</summary>
    public readonly IReadOnlyList<ContractClauseSyntax> Invariants = invariants ?? [];

    /// <summary>已绑定的类型不变量契约（仅带 invariant 的普通类）。</summary>
    public Runtime.Contracts.BoundClassContract? Contract { get; internal set; }

    /// <summary>
    /// 泛型参数列表
    /// 例如: class Box&lt;T, U> 中的 [T, U]
    /// </summary>
    public readonly List<GenericParameter>? GenericParameters = genericParameters;

    /// <summary>
    /// 是否为泛型类
    /// </summary>
    public bool IsGeneric => GenericParameters is { Count: > 0 };

    /// <summary>
    /// 当前实例的类型参数映射（用于泛型实例化）
    /// 例如: Box&lt;int, string> 时为 {"T": int, "U": string}
    /// </summary>
    public Dictionary<string, ITypeInfo>? TypeArgumentMapping { get; private set; }

    /// <summary>
    /// 文档注释内容
    /// 存储通过 /// 语法编写的类/接口文档注释（结构化）
    /// </summary>
    public DocCommentInfo? DocComment { get; set; }

    /// <summary>
    /// 存储运行时的静态变量值，支持在静态方法调用之间保持状态。
    /// 泛型特化与原始模板共享同一存储，保证静态成员在特化间一致。
    /// </summary>
    internal readonly Dictionary<string, LangValueType> _staticVariableValues = staticVariableValues ?? [];
    private readonly HashSet<string> _initializingStaticFields = new(StringComparer.Ordinal);

    /// <summary>
    /// 构造时登记静态方法（含重载）的声明类，供静态方法帧按声明类注入静态成员。
    /// </summary>
    /// <remarks>
    /// <c>StaticVariates</c> 被泛型特化模板共享，登记到同一批 <c>FuncLangValue</c> 上是幂等的；
    /// 方法体执行时以该名字解析「方法声明类」而不是调用者/接收者类。
    /// </remarks>
    private readonly bool _staticDeclaringClassTagged =
        TagStaticMemberDeclaringClass(staticVariates, className);

    private static bool TagStaticMemberDeclaringClass(
        Dictionary<ClassMemberId, LangExpression> statics, string className)
    {
        foreach (var memberExpr in statics.Values)
        {
            switch (memberExpr)
            {
                case FuncLangValue func:
                    func.StaticDeclaringClassName = className;
                    break;
                case MethodOverloadList overloads:
                    foreach (var overload in overloads.Overloads)
                    {
                        overload.StaticDeclaringClassName = className;
                    }

                    break;
            }
        }

        return true;
    }

    /// <summary>
    /// 获取静态变量的当前值，如果已修改则返回存储的值，否则返回初始值
    /// </summary>
    /// <param name="variableName">变量名</param>
    /// <param name="manager">变量管理器</param>
    /// <returns>静态变量的值</returns>
    internal LangValueType GetStaticVariableValue(string variableName, VariateManager manager)
    {
        if (_staticVariableValues.TryGetValue(variableName, out var storedValue))
        {
            return storedValue;
        }

        // 如果没有存储的值，查找初始值
        foreach (var (key, value) in StaticVariates)
        {
            if (key.IdName == variableName && value is AsyncFuncLangValue asyncValue)
            {
                return asyncValue.Accept(RuntimeVisitors.CreateInterpreter(manager));
            }

            if (key.IdName == variableName && value is not FuncLangValue)
            {
                if (!_initializingStaticFields.Add(variableName))
                {
                    throw new InvalidOperationError(this,
                        $"静态字段 '{ClassName}.{variableName}' 初始化期间发生循环求值");
                }

                try
                {
                    // 创建一个临时管理器来初始化静态变量
                    var tempManager = manager.NewManger();
                    var initialValue = value.Accept(RuntimeVisitors.CreateInterpreter(tempManager));
                    _staticVariableValues[variableName] = initialValue;
                    return initialValue;
                }
                finally
                {
                    _initializingStaticFields.Remove(variableName);
                }
            }
        }

        throw new NameError(this, variableName);
    }

    /// <summary>
    /// 沿父类链枚举类方法体内可见的静态成员（字段与方法），子类同名声明优先。
    /// </summary>
    /// <remarks>
    /// 方法体执行时把这些成员注入当前帧，裸名读写才能解析到类级存储；
    /// <c>IsField</c> 为 true 的条目在方法返回时需要把修改同步回 <c>Owner</c> 的静态存储。
    /// </remarks>
    internal IEnumerable<(TypeTemplate Owner, string Name, LangValueType Value, bool IsField)>
        EnumerateStaticMembersAlongChain(VariateManager manager)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<TypeTemplate>();
        TypeTemplate? current = this;
        // visited 由展开方法维护（每层先登记自身再展开 mixin），外层据此防父链成环。
        while (current is not null && !visited.Contains(current))
        {
            foreach (var member in EnumerateStaticMembersWithMixins(current, manager, seen, visited))
            {
                yield return member;
            }

            current = current.ResolveParentTemplate(manager);
        }
    }

    /// <summary>
    /// 枚举一个类层级上的静态成员：自身优先，其次按声明顺序展开 mixin（含父 mixin）。
    /// </summary>
    private static IEnumerable<(TypeTemplate Owner, string Name, LangValueType Value, bool IsField)>
        EnumerateStaticMembersWithMixins(TypeTemplate template, VariateManager manager,
            HashSet<string> seen, HashSet<TypeTemplate> visited)
    {
        if (!visited.Add(template))
        {
            yield break;
        }

        foreach (var (memberId, memberExpr) in template.StaticVariates)
        {
            var name = memberId.IdName;
            if (!seen.Add(name))
            {
                continue;
            }

            if (memberExpr is FuncLangValue or AsyncFuncLangValue or MethodOverloadList)
            {
                yield return (template, name, memberExpr.Accept(RuntimeVisitors.CreateInterpreter(manager)), false);
                continue;
            }

            // 初始化某个静态字段期间触发同类静态方法时，不把正在求值的字段注入方法帧，
            // 避免为了调用无关静态方法而递归求值同一字段。
            if (template._initializingStaticFields.Contains(name))
                continue;

            yield return (template, name, template.GetStaticVariableValue(name, manager), true);
        }

        foreach (var mixinName in template.MixinNames)
        {
            if (manager.ResolveTypeTemplate(mixinName) is not{ } mixin)
            {
                continue;
            }

            foreach (var member in EnumerateStaticMembersWithMixins(mixin, manager, seen, visited))
            {
                yield return member;
            }
        }

        // 父 mixin（mixin Q extends P）的静态成员在子 mixin 与混入类方法体内同样可见。
        if (template.IsMixin && template.ResolveParentTemplate(manager) is { } parentMixin)
        {
            foreach (var member in EnumerateStaticMembersWithMixins(parentMixin, manager, seen, visited))
            {
                yield return member;
            }
        }
    }

    /// <summary>
    /// 设置静态成员的值
    /// </summary>
    /// <param name="memberName">成员名称</param>
    /// <param name="value">新值</param>
    /// <param name="manager">变量管理器</param>
    public void SetStaticMember(string memberName, LangValueType value, VariateManager manager)
    {
        // 检查静态成员是否存在
        bool memberExists = false;
        foreach (var (memberId, memberExpr) in StaticVariates)
        {
            if (memberId.IdName == memberName && memberExpr is not (FuncLangValue or AsyncFuncLangValue))
            {
                memberExists = true;
                break;
            }
        }

        // 检查父类的静态成员
        if (!memberExists && ParentClassName is not null)
        {
            if (ResolveParentTemplate(manager) is { } parentType)
            {
                parentType.SetStaticMember(memberName, value, manager);
                return;
            }
        }

        if (!memberExists)
        {
            throw new NameError(this, memberName);
        }

        var constraint = StaticVariates.FirstOrDefault(entry => entry.Key.IdName == memberName).Key?.AssumptionType;
        if (!string.IsNullOrWhiteSpace(constraint))
        {
            value = TypeChecker.ValidateAssignmentValue(constraint, value, value.Position,
                $"静态字段 '{memberName}'", $"静态字段 '{memberName}' 赋值类型不匹配");
        }

        // 设置静态字段值到运行时缓存
        _staticVariableValues[memberName] = value;

        // 同时更新到元数据缓存中，确保其他访问能获取到最新值（如果元数据已构建）
        if (MetadataCache is not null)
        {
            MetadataCache.StaticMembers[memberName] = value;
        }

        // 同时更新到当前管理器中的局部变量（如果在静态方法执行上下文中）
        // 这样可以确保静态方法执行完成后，CallStaticMethod 能够获取到正确的更新值
        var existingValue = manager.GetValue(new LangId(memberName));
        if (existingValue is not null)
        {
            manager.Set(new LangId(memberName), value);
        }
    }

    public override string ToString()
    {
        var baseStr = IsInterface ? $"InterfaceTemplate({ClassName})" :
            IsMixin ? $"MixinTemplate({ClassName})" :
            IsAbstract ? $"AbstractTypeTemplate({ClassName})" : $"TypeTemplate({ClassName})";

        if (ParentClassName is not null)
        {
            baseStr += $" extends {ParentClassName}";
        }

        if (ImplementsNames.Count > 0)
        {
            baseStr += $" implements {string.Join(", ", ImplementsNames)}";
        }

        if (MixinNames.Count > 0)
        {
            baseStr += $" with {string.Join(", ", MixinNames)}";
        }

        return baseStr;
    }

    /// <summary>
    /// 接受 Visitor 访问
    /// </summary>
    public override TResult Accept<TResult>(IVisitor<TResult> visitor)
    {
        // TypeTemplate 是类型定义的元数据，直接返回自身
        return (TResult)(object)this;
    }

    /// <summary>
    /// 处理静态成员访问和静态方法调用
    /// </summary>
    /// <param name="right">要访问的成员或方法</param>
    /// <param name="manager">变量管理器</param>
    /// <returns>访问结果</returns>
    public override LangValueType Dot(LangExpression right, VariateManager manager)
    {
        return right switch
        {
            LangId id => GetStaticMember(id, manager),
            Instance instance => TryCreateInstanceOrCallStaticMethod(instance, manager),
            _ => throw new InvalidOperationException($"不支持的静态成员访问: {right.GetType().Name}")
        };
    }

    /// <summary>
    /// 获取静态成员
    /// </summary>
    /// <param name="id">成员名称</param>
    /// <param name="manager">变量管理器</param>
    /// <returns>成员值</returns>
    internal LangValueType GetStaticMember(LangId id, VariateManager manager)
    {
        // union 无负载标签作为值直接访问；有负载标签必须写为构造调用。
        if (IsUnion)
        {
            var tag = UnionTags.FirstOrDefault(t => string.Equals(t.Name, id.IdName, StringComparison.Ordinal));
            if (tag is not null)
            {
                if (tag.HasPayload)
                    throw new NameError(this, id.IdName);
                return CreateNullaryUnionValue(tag.Name, manager);
            }
        }

        // 查找实际的 ClassMemberId（包含修饰符信息）
        ClassMemberId? actualMemberId = null;
        LangExpression? expr = null;

        // 1. 先查找当前类的静态成员
        foreach (var (memberId, memberExpr) in StaticVariates)
        {
            if (memberId.IdName == id.IdName)
            {
                actualMemberId = memberId;
                expr = memberExpr;
                break;
            }
        }

        // 2. 如果没找到，查找父类的静态成员
        if (actualMemberId is null && ParentClassName is not null)
        {
            if (ResolveParentTemplate(manager) is { } parentType)
            {
                return parentType.GetStaticMember(id, manager);
            }
        }

        // 3. 如果没找到，查找嵌套类
        if (actualMemberId is null)
        {
            foreach (var (memberId, memberExpr) in Variates)
            {
                if (memberId.IdName == id.IdName && memberExpr is TypeTemplate)
                {
                    // 找到嵌套类，执行并返回类型模板
                    return memberExpr.Accept(RuntimeVisitors.CreateInterpreter(manager));
                }
            }
        }

        // 4. 如果没找到，查找当前类的实例成员
        if (actualMemberId is null)
        {
            foreach (var (memberId, memberExpr) in Variates)
            {
                if (memberId.IdName == id.IdName)
                {
                    actualMemberId = memberId;
                    expr = memberExpr;
                    break;
                }
            }
        }

        // 4. 检查是否找到成员
        if (actualMemberId is null || expr is null)
        {
            throw new NameError(this, id.IdName);
        }

        // 5. 检查访问权限
        bool isPrivate = actualMemberId.HasModifier(AccessModifierType.Private);

        // 直接检查成员是否是私有的，如果是，外部无法访问
        // 静态成员的私有访问控制：只有类内部可以访问
        if (isPrivate)
        {
            // 检查是否在类内部访问（通过检查当前作用域是否有类上下文）
            bool isInClassContext = manager.IsClass;
            if (!isInClassContext)
            {
                throw new NameError(this, id.IdName);
            }
        }

        if (expr is AsyncFuncLangValue asyncMethod)
            return asyncMethod.Accept(RuntimeVisitors.CreateInterpreter(manager));

        // 6. 优先返回运行时存储的值，如果没有则执行初始化表达式
        return GetStaticVariableValue(id.IdName, manager);
    }

    private LangValueType CreateNullaryUnionValue(string tagName, VariateManager manager)
    {
        var instance = CreateInstance(manager);
        instance.InstanceData[PropertyRuntime.BackingFieldName(UnionRuntimeSyntax.TagFieldName)] =
            new StringLangValue(tagName, Position);
        for (var i = 0; i < UnionTags.Max(t => t.Fields.Count); i++)
        {
            instance.InstanceData[PropertyRuntime.BackingFieldName(UnionRuntimeSyntax.ArgFieldName(i))] =
                NullLangValue.Instance;
        }
        return instance;
    }

    /// <summary>
    /// 调用静态方法
    /// </summary>
    /// <param name="instance">方法调用实例</param>
    /// <param name="manager">变量管理器</param>
    /// <returns>方法调用结果</returns>
    internal LangValueType CallStaticMethod(Instance instance, VariateManager manager)
    {
        // 查找静态方法
        foreach (var (key, value) in StaticVariates)
        {
            if (key.IdName == instance.Id.IdName && value is AsyncFuncLangValue asyncFunc)
            {
                return InvokeStaticAsyncMethod(instance, manager, asyncFunc);
            }

            if (key.IdName == instance.Id.IdName && value is FuncLangValue func)
            {
                // 创建一个临时的变量管理器来执行静态方法
                // 关键修复：使用全局 manager 而不是调用者的 manager，这样可以确保访问到全局注册的类型
                // 并且能够正确处理静态变量的赋值操作
                var tempManager = (DefiningManager ?? manager.Interpreter?.Manager)?.NewManger() ?? manager.NewManger();
                // 静态方法属于当前类内部，允许访问本类的 private static 成员
                tempManager.IsClass = true;

                // 将当前类添加到临时管理器中，这样静态方法内部就能访问到类（用于 ClassName.staticField 形式的赋值）
                tempManager.AddClassAndFunc(this);

                // 同类静态方法按名注入独立帧：静态方法体内的裸名调用要按词法上下文
                // 解析到本类静态方法（与 IL/VM 一致）。先压独立帧再 SetLocal，
                // 避免写进 NewManger 克隆出来的调用方帧。
                tempManager.AddChildren();

                // 记录注入快照：方法体若没有改动某个静态变量的局部绑定，
                // 提取时不能把这份旧快照回写，否则会覆盖嵌套静态调用里
                // SetStaticMember 已经写入 _staticVariableValues 的新值。
                var injectedStaticFields = new List<(TypeTemplate Owner, string Name, LangValueType Injected)>();

                try
                {
                    // 静态变量与静态方法都作为本帧的局部绑定注入。
                    // 父类静态成员按词法链一并注入：子类静态方法体内的裸名读写
                    // 落到声明该成员的父类模板存储上（Todo「静态字段裸名不沿父类链继承」）。
                    foreach (var (owner, memberName, memberValue, isField) in EnumerateStaticMembersAlongChain(manager))
                    {
                        tempManager.SetLocal(new LangId(memberName), memberValue);
                        if (isField)
                        {
                            injectedStaticFields.Add((owner, memberName, memberValue));
                        }
                    }

                    // 泛型类的静态方法：显式类型实参来自 InstantiateGeneric，
                    // 裸类名调用则与 IL 模式一致，按「全部类型参数 → object」做默认特化，
                    // 不做实参类型推断。约束不接受 object 时报可读错误，要求写显式类型实参。
                    var effectiveMapping = TypeArgumentMapping;
                    if (effectiveMapping is null && IsGeneric)
                    {
                        var objectType = new PrimitiveTypeInfo("object");
                        var defaultMapping = new Dictionary<string, ITypeInfo>(GenericParameters!.Count);
                        foreach (var parameter in GenericParameters)
                        {
                            defaultMapping[parameter.Name] = objectType;
                        }

                        foreach (var parameter in GenericParameters)
                        {
                            var validationResult = GenericConstraintValidator.Validate(
                                parameter, objectType, defaultMapping, manager);
                            if (!validationResult.IsValid)
                            {
                                throw new TypeError(
                                    instance.Position,
                                    $"泛型类 '{ClassName}' 的泛型约束不接受默认 object 特化；" +
                                    $"请显式写出类型实参，例如 {ClassName}<int>.{instance.Id.IdName}(...)（{validationResult.ErrorMessage}）");
                            }
                        }

                        effectiveMapping = defaultMapping;
                    }

                    if (effectiveMapping is not null)
                    {
                        tempManager.CurrentFunctionTypeArgumentMapping = effectiveMapping;
                    }

                    // 实参要在调用者作用域求值：静态方法体在隔离的管理器里执行，
                    // 看不到调用者的局部变量（如静态方法体内 Calculator.multiply(x, x)）。
                    // 先求值再以临时绑定注入，方法体仍按独立帧执行。
                    List<LangExpression>? callArgs = null;
                    List<NamedArgument>? callNamedArgs = null;
                    if (instance.Ids.Count > 0 || instance.NamedArgs.Count > 0)
                    {
                        callArgs = new List<LangExpression>(instance.Ids.Count);
                        for (var i = 0; i < instance.Ids.Count; i++)
                        {
                            var syntheticName = $"__o8_static_arg_{i}";
                            tempManager.SetLocal(new LangId(syntheticName),
                                instance.Ids[i].Accept(RuntimeVisitors.CreateInterpreter(manager)));
                            callArgs.Add(new LangId(syntheticName));
                        }

                        if (instance.NamedArgs.Count > 0)
                        {
                            callNamedArgs = new List<NamedArgument>(instance.NamedArgs.Count);
                            for (var i = 0; i < instance.NamedArgs.Count; i++)
                            {
                                var namedArg = instance.NamedArgs[i];
                                var syntheticName = $"__o8_static_named_{i}";
                                tempManager.SetLocal(new LangId(syntheticName),
                                    namedArg.Value.Accept(RuntimeVisitors.CreateInterpreter(manager)));
                                callNamedArgs.Add(new NamedArgument(namedArg.Name, new LangId(syntheticName),
                                    namedArg.Position));
                            }
                        }
                    }

                // 在临时管理器中执行静态方法
                var result = func.Run(tempManager, callArgs ?? instance.Ids, callNamedArgs ?? instance.NamedArgs,
                    instance.Position);

                // 从临时管理器中提取更新后的静态变量值，写回声明该字段的类模板。
                // 静态方法内部通过 ClassName.staticField <- value 赋值时已经直接写入存储，
                // 这里只同步那些作为局部绑定被改动过的静态字段。
                foreach (var (owner, variableName, injectedValue) in injectedStaticFields)
                {
                    var tempValue = tempManager.GetValue(new LangId(variableName));
                    if (tempValue is null)
                    {
                        continue;
                    }

                    // 局部绑定仍是注入时的快照，说明方法体没有改动它（改动可能发生在
                    // 嵌套静态调用里，已由 SetStaticMember 写入类级存储）。
                    if (ReferenceEquals(tempValue, injectedValue))
                    {
                        continue;
                    }

                    // 只有当临时绑定与类级存储不同时才更新，避免覆盖嵌套静态调用刚写入的值。
                    var currentStoredValue = owner._staticVariableValues.GetValueOrDefault(variableName);
                    if (currentStoredValue is null || !ReferenceEquals(tempValue, currentStoredValue))
                    {
                        owner.SetStaticMember(variableName, tempValue, tempManager);
                    }
                }

                return result;
                }
                finally
                {
                    tempManager.RemoveChildren();
                }
            }
        }

        // 查找父类的静态方法
        if (ParentClassName is not null)
        {
            if (ResolveParentTemplate(manager) is { } parentType)
            {
                return parentType.CallStaticMethod(instance, manager);
            }
        }

        // 查找实例方法（如果存在的话）
        foreach (var (key, value) in Variates)
        {
            if (key.IdName == instance.Id.IdName && value is FuncLangValue func)
            {
                // 静态调用实例方法，传入null作为this
                return func.Run(manager, instance.Ids, instance.NamedArgs, instance.Position);
            }
        }

        throw new NameError(this, instance.Id.IdName);
    }

    /// <summary>
    /// 尝试创建嵌套类实例或调用静态方法
    /// </summary>
    /// <param name="instance">实例表达式</param>
    /// <param name="manager">变量管理器</param>
    /// <returns>创建的实例或方法调用结果</returns>
    internal LangValueType TryCreateInstanceOrCallStaticMethod(Instance instance, VariateManager manager)
    {
        // 首先检查是否是嵌套类的实例化
        if (instance.Ids.Count == 0) // 没有参数，可能是类实例化
        {
            // 查找嵌套类
            foreach (var (memberId, memberExpr) in Variates)
            {
                if (memberId.IdName == instance.Id.IdName && memberExpr is TypeTemplate)
                {
                    // 找到嵌套类，创建实例（使用 V2）
                    var nestedTypeTemplate = (TypeTemplate)memberExpr.Accept(RuntimeVisitors.CreateInterpreter(manager));
                    var nestedInstance = nestedTypeTemplate.CreateInstance(manager);
                    nestedInstance.Init(manager.Interpreter);
                    return nestedInstance;
                }
            }

            // 也检查静态成员中的嵌套类
            foreach (var (memberId, memberExpr) in StaticVariates)
            {
                if (memberId.IdName == instance.Id.IdName && memberExpr is TypeTemplate)
                {
                    // 找到嵌套类，创建实例（使用 V2）
                    var nestedTypeTemplate = (TypeTemplate)memberExpr.Accept(RuntimeVisitors.CreateInterpreter(manager));
                    var nestedInstance = nestedTypeTemplate.CreateInstance(manager);
                    nestedInstance.Init(manager.Interpreter);
                    return nestedInstance;
                }
            }
        }

        // 如果不是嵌套类实例化，尝试调用静态方法
        return CallStaticMethod(instance, manager);
    }

    // ==================== V2 架构支持 ====================

    /// <summary>
    /// 类型元数据缓存（V2 架构）
    /// 只构建一次，所有实例共享
    /// </summary>
    internal ClassMetadata? MetadataCache;

    /// <summary>
    /// 元数据属性（V2 架构）
    /// </summary>
    public ClassMetadata? Metadata => MetadataCache;

    private IReadOnlyList<string> BuildOwnGenericArgumentNames()
    {
        if (!IsGeneric || TypeArgumentMapping is not { Count: > 0 } || GenericParameters is not { Count: > 0 })
            return [];
        var names = new List<string>(GenericParameters.Count);
        foreach (var parameter in GenericParameters)
        {
            if (TypeArgumentMapping.TryGetValue(parameter.Name, out var argument))
                names.Add(argument.Name);
        }
        return names;
    }

    /// <summary>
    /// 构建类型元数据（V2 架构）
    /// 只在第一次调用时构建，之后直接返回缓存
    /// </summary>
    public ClassMetadata BuildMetadata(VariateManager manager)
    {
        if (MetadataCache is not null)
            return MetadataCache;

        // 创建 ClassMetadata
        MetadataCache = new ClassMetadata(
            className: ClassName,
            parentClassName: ParentClassName,
            interfaceNames: ImplementsNames,
            mixinNames: MixinNames,
            isInterface: IsInterface,
            isAbstract: IsAbstract,
            isMixin: IsMixin,
            isRecord: IsRecord,
            recordType: RecordType,
            isUnion: IsUnion,
            unionTags: UnionTags,
            unionIdentity: DeclarationIdentity,
            unionTypeArguments: BuildOwnGenericArgumentNames()
        )
        {
            SourceTemplate = this,
            Contract = Contract
        };

        try
        {
            // 构建方法表和字段表（继承路径上的重复祖先即为循环继承，直接报错）
            // 泛型实例化后，本类字段注解里引用的类型参数需要先按实参替换；
            // 父类（extends Base<T>）的字段注解还要再按父类参数名替换一次，
            // 否则子类实例会拿未替换的 E 去校验父类字段的初值/写入（批次 44）。
            BuildMethodTableAndFieldTable(manager, this, MetadataCache.MethodTable, MetadataCache.FieldTable,
                BuildOwnTypeParameterSubstitution(), new HashSet<string>(StringComparer.Ordinal));

            // 记录静态成员名（静态成员不进实例表，反射判断成员存在性时使用）
            CollectStaticMemberNames(manager, this, MetadataCache.StaticMemberNames);

            // 初始化静态成员
            foreach (var (memberId, expr) in StaticVariates)
            {
                if (expr is not (FuncLangValue or AsyncFuncLangValue))
                {
                    var value = expr.Accept(RuntimeVisitors.CreateInterpreter(manager));
                    MetadataCache.StaticMembers[memberId.IdName] = value;
                }
            }
        }
        catch
        {
            // 半成品元数据不能留在缓存里：循环继承修正后重新实例化必须重新构建
            MetadataCache = null;
            throw;
        }

        return MetadataCache;
    }

    /// <summary>
    /// 递归构建方法表和字段表（包括继承的成员）
    /// </summary>
    /// <param name="fieldTable">参数。</param>
    /// <param name="manager">参数。</param>
    /// <param name="methodTable">参数。</param>
    /// <param name="type">参数。</param>
    /// <param name="typeParameterSubstitution">
    /// 当前类型（含父类）的类型参数到实际类型注解字符串的映射。泛型实例化后，
    /// 继承来的字段声明写的是父类自己的类型参数名（如 <c>Base&lt;E&gt;</c> 的 <c>E</c>），
    /// 必须按 <c>extends Base&lt;T&gt;</c> 的实参替换成 <c>int</c> 等具体类型后再进入字段表，
    /// 否则子类实例的字段校验会拿未替换的 <c>E</c> 报 TYPE_ERROR（批次 44）。
    /// </param>
    /// <param name="inheritancePath">当前递归路径上的类名，用于识别循环继承。</param>
    internal void BuildMethodTableAndFieldTable(
        VariateManager manager,
        TypeTemplate type,
        MethodTable methodTable,
        FieldDefinitionTable fieldTable,
        IReadOnlyDictionary<string, string>? typeParameterSubstitution = null,
        HashSet<string>? inheritancePath = null)
    {
        inheritancePath ??= new HashSet<string>(StringComparer.Ordinal);

        // 父类/接口/Mixin 解析回路径上已出现的类，说明继承链成环（A -> B -> A），
        // 继续递归只会栈溢出，必须在语言层报可捕获的 TYPE_ERROR。
        if (!inheritancePath.Add(type.ClassName))
        {
            throw new TypeError(type, $"检测到循环继承：类 '{type.ClassName}' 直接或间接继承了自身");
        }

        try
        {
            // 1. 先递归处理父类
            if (type.ParentClassName is not null)
            {
                if (type.ResolveParentTemplate(manager) is { } parentType)
                {
                    // 递归处理父类（会添加父类及其祖先的所有成员）
                    BuildMethodTableAndFieldTable(manager, parentType, methodTable, fieldTable,
                        BuildParentTypeParameterSubstitution(type, parentType, typeParameterSubstitution),
                        inheritancePath);
                }
            }

            // 2. 处理接口
            foreach (var interfaceName in type.ImplementsNames)
            {
                if (ResolveTypeTemplate(manager, interfaceName) is { } interfaceType)
                {
                    BuildMethodTableAndFieldTable(manager, interfaceType, methodTable, fieldTable,
                        inheritancePath: inheritancePath);
                }
            }

            // 3. 处理 Mixin
            foreach (var mixinName in type.MixinNames)
            {
                if (ResolveTypeTemplate(manager, mixinName) is { } mixinType)
                {
                    BuildMethodTableAndFieldTable(manager, mixinType, methodTable, fieldTable,
                        inheritancePath: inheritancePath);
                }
            }

            // 4. 最后添加当前类的成员（子类成员可以覆盖父类）
            AddMembersToTables(type, methodTable, fieldTable, typeParameterSubstitution);
        }
        finally
        {
            // 只拦截当前路径上的环：同一接口经不同分支重复出现（菱形继承）仍然合法。
            inheritancePath.Remove(type.ClassName);
        }
    }

    /// <summary>
    /// 当前泛型实例化模板自身的「类型参数名 → 实际类型名」映射；未实例化时为 null。
    /// </summary>
    private Dictionary<string, string>? BuildOwnTypeParameterSubstitution()
    {
        if (TypeArgumentMapping is not { Count: > 0 } mapping)
        {
            return null;
        }

        var substitution = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (parameter, argument) in mapping)
        {
            substitution[parameter] = argument.Name;
        }

        return substitution;
    }

    /// <summary>
    /// 计算父类成员的类型参数替换：把 <c>extends Base&lt;T&gt;</c> 中写的实参
    /// 按子类当前实参替换后，再对应到父类自己的参数名上（<c>E → int</c>）。
    /// </summary>
    /// <remarks>
    /// 实参个数少于父类声明（含 <c>extends Base</c> 未写实参）时，缺少实参的类型参数
    /// 按动态类型处理（替换为 <c>object</c>），与 IL/VM 的 object 特化同一条契约。
    /// </remarks>
    private static Dictionary<string, string>? BuildParentTypeParameterSubstitution(
        TypeTemplate child,
        TypeTemplate parent,
        IReadOnlyDictionary<string, string>? childSubstitution)
    {
        if (parent.GenericParameters is not { Count: > 0 } parentParameters)
        {
            return null;
        }

        var declaredArguments = child.ParentGenericTypeParameters;
        var substitution = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < parentParameters.Count; i++)
        {
            // 未写出的实参（含整个 extends Base 裸父类名）按动态类型处理。
            var argument = declaredArguments is not null && i < declaredArguments.Count
                ? declaredArguments[i]
                : "object";
            if (childSubstitution is { Count: > 0 })
            {
                argument = SubstituteTypeAnnotation(argument, childSubstitution);
            }

            substitution[parentParameters[i].Name] = argument;
        }

        return substitution;
    }

    /// <summary>
    /// 按「类型参数名 → 实际类型注解」映射替换注解里的类型参数（含嵌套泛型、可空、联合/交叉）。
    /// </summary>
    private static string SubstituteTypeAnnotation(string annotation, IReadOnlyDictionary<string, string> substitution)
    {
        if (string.IsNullOrEmpty(annotation) || substitution.Count == 0)
        {
            return annotation;
        }

        var replaced = annotation;
        foreach (var (parameter, argument) in substitution)
        {
            replaced = System.Text.RegularExpressions.Regex.Replace(
                replaced,
                $@"\b{System.Text.RegularExpressions.Regex.Escape(parameter)}\b",
                _ => argument);
        }

        return replaced;
    }

    /// <summary>
    /// 递归收集静态成员名（含父类静态成员）
    /// </summary>
    /// <remarks>
    /// 静态字段与静态方法都存放在 <see cref="StaticVariates"/> 中，不进入实例的字段/方法表；
    /// 这里按与实例成员表相同的继承顺序单独收集一份名字，供反射判断成员是否存在。
    /// </remarks>
    private static void CollectStaticMemberNames(
        VariateManager manager,
        TypeTemplate type,
        HashSet<string> staticMemberNames)
    {
        if (type.ParentClassName is not null &&
            type.ResolveParentTemplate(manager) is { } parentType)
        {
            CollectStaticMemberNames(manager, parentType, staticMemberNames);
        }

        foreach (var (memberId, _) in type.StaticVariates)
        {
            staticMemberNames.Add(memberId.IdName);
        }
    }

    /// <summary>
    /// 解析父类/接口/Mixin 的类型模板。
    /// IL 模式通过 <c>ReflectionHelper.GetTypeInfo</c> 构建元数据时只有一个临时
    /// <see cref="VariateManager"/>，作用域里没有父类绑定，此时退回全局类型注册表，
    /// 保证继承字段/方法与其他模式一致。
    /// </summary>
    private static TypeTemplate? ResolveTypeTemplate(VariateManager manager, string typeName)
    {
        if (manager.ResolveTypeTemplate(typeName) is { } scopedType)
        {
            return scopedType;
        }

        return FindType(typeName);
    }

    /// <summary>
    /// 解析直接父类模板：优先使用声明处捕获的模板，其次按当前作用域解析。
    /// </summary>
    internal TypeTemplate? ResolveParentTemplate(VariateManager manager)
    {
        if (DirectParentTemplate is not null)
        {
            return DirectParentTemplate;
        }

        return ParentClassName is null ? null : ResolveTypeTemplate(manager, ParentClassName);
    }

    /// <summary>
    /// 将类型的成员添加到方法表和字段表
    /// </summary>
    internal void AddMembersToTables(
        TypeTemplate type,
        MethodTable methodTable,
        FieldDefinitionTable fieldTable,
        IReadOnlyDictionary<string, string>? typeParameterSubstitution = null)
    {
        foreach (var (memberId, expr) in type.Variates)
        {
            // 接口中只有签名的方法声明没有实现体，继承到实现类后不可调用；
            // 不写入方法表，让调用方走「方法未找到」错误路径。
            if (expr is FuncLangValue { IsDeclarationOnly: true }) continue;

            if (expr is FuncLangValue funcValue)
            {
                // 方法
                var methodInfo = new LangMethodInfo(
                    methodName: memberId.IdName,
                    implementation: funcValue,
                    modifiers: memberId.Modifiers,
                    isStatic: memberId.HasModifier(AccessModifierType.Static),
                    isVirtual: true, // Old8Lang 中所有方法都可以被重写
                    isAbstract: memberId.HasModifier(AccessModifierType.Abstract),
                    originClassName: type.ClassName,
                    definingManager: type.DefiningManager
                );

                methodTable.AddMethod(methodInfo);
            }
            else if (expr is AsyncFuncLangValue { IsDeclarationOnly: true })
            {
                // 接口中只有签名、没有实现体的异步方法声明：不写入方法表，未实现时调用走缺失方法路径。
                continue;
            }
            else if (expr is AsyncFuncLangValue asyncValue)
            {
                var methodInfo = new LangMethodInfo(
                    methodName: memberId.IdName,
                    implementation: null!,
                    modifiers: memberId.Modifiers,
                    isStatic: memberId.HasModifier(AccessModifierType.Static),
                    isVirtual: true,
                    isAbstract: false,
                    originClassName: type.ClassName,
                    asyncImplementation: asyncValue,
                    definingManager: type.DefiningManager
                );

                methodTable.AddMethod(methodInfo);
            }
            else if (expr is MethodOverloadList overloadList)
            {
                // 重载方法列表
                foreach (var overload in overloadList.Overloads)
                {
                    if (overload is { IsDeclarationOnly: true }) continue;

                    var methodInfo = new LangMethodInfo(
                        methodName: memberId.IdName,
                        implementation: overload,
                        modifiers: memberId.Modifiers,
                        isStatic: memberId.HasModifier(AccessModifierType.Static),
                        isVirtual: true,
                        isAbstract: memberId.HasModifier(AccessModifierType.Abstract),
                        originClassName: type.ClassName,
                        definingManager: type.DefiningManager
                    );

                    methodTable.AddMethod(methodInfo);
                }
            }
            else
            {
                // 字段
                var fieldAnnotation = memberId.AssumptionType;
                var genericField = !string.IsNullOrEmpty(fieldAnnotation) &&
                                   typeParameterSubstitution?.ContainsKey(fieldAnnotation.Trim()) == true;
                if (!string.IsNullOrEmpty(fieldAnnotation) && typeParameterSubstitution is { Count: > 0 })
                {
                    fieldAnnotation = SubstituteTypeAnnotation(fieldAnnotation, typeParameterSubstitution);
                }

                var fieldDef = new FieldDefinition(
                    fieldName: memberId.IdName,
                    initialValueExpression: expr,
                    modifiers: memberId.Modifiers,
                    isStatic: memberId.HasModifier(AccessModifierType.Static),
                    originClassName: type.ClassName,
                    typeAnnotation: fieldAnnotation,
                    isGenericTypeParameter: genericField
                );

                fieldTable.AddField(fieldDef);
            }
        }
    }

    /// <summary>
    /// 实例化泛型类
    /// </summary>
    public TypeTemplate InstantiateGeneric(
        Dictionary<string, ITypeInfo> typeArguments,
        TypeAnnotationManager typeAnnotationManager,
        VariateManager? manager = null)
    {
        if (!IsGeneric)
        {
            throw new InvalidOperationException($"类型 {ClassName} 不是泛型类");
        }

        // 验证类型参数数量
        if (typeArguments.Count != GenericParameters!.Count)
        {
            throw new ArgumentException(
                $"类型参数数量不匹配：期望 {GenericParameters.Count} 个，实际 {typeArguments.Count} 个");
        }

        // 使用新的约束验证器验证约束
        foreach (var genericParam in GenericParameters)
        {
            if (typeArguments.TryGetValue(genericParam.Name, out var actualType))
            {
                var validationResult = GenericConstraintValidator.Validate(
                    genericParam,
                    actualType,
                    typeArguments,
                    manager);

                if (!validationResult.IsValid)
                {
                    throw new TypeError(Position, validationResult.ErrorMessage ?? "类型参数不满足泛型约束");
                }
            }
        }

        // 创建实例化的TypeTemplate（复制所有字段）
        var instantiated = new TypeTemplate(
            className: ClassName,
            variates: Variates,
            staticVariates: StaticVariates,
            parentClassName: ParentClassName,
            isMixin: IsMixin,
            mixinNames: MixinNames,
            implementsNames: ImplementsNames,
            isInterface: IsInterface,
            isAbstract: IsAbstract,
            genericParameters: GenericParameters,
            parentGenericTypeParameters: ParentGenericTypeParameters,
            position: Position,
            staticVariableValues: _staticVariableValues,
            isRecord: IsRecord,
            recordFields: RecordFields,
            recordTypeInfo: RecordType,
            unionTags: UnionTags,
            isUnion: IsUnion,
            declarationIdentity: DeclarationIdentity
        )
        {
            // 设置类型参数映射
            TypeArgumentMapping = typeArguments,
            DirectParentTemplate = DirectParentTemplate,
            DefiningManager = DefiningManager
        };

        return instantiated;
    }

    /// <summary>接口与 mixin 不可实例化；类必须实现其接口声明的全部非默认方法。</summary>
    internal void EnsureInstantiable(VariateManager manager)
    {
        if (IsInterface || IsMixin)
        {
            throw new NameError(Position, ClassName);
        }

        var interfaceNames = new List<string>();
        var seenInterfaces = new HashSet<string>(StringComparer.Ordinal);
        var seenClasses = new HashSet<string>(StringComparer.Ordinal);
        for (var current = this; current is not null && seenClasses.Add(current.ClassName);)
        {
            foreach (var interfaceName in current.ImplementsNames)
            {
                if (seenInterfaces.Add(interfaceName)) interfaceNames.Add(interfaceName);
            }

            current = current.ParentClassName is not null
                ? ResolveTypeTemplate(manager, current.ParentClassName)
                : null;
        }

        if (interfaceNames.Count == 0)
        {
            return;
        }

        var implemented = new HashSet<string>(StringComparer.Ordinal);
        CollectImplementedMethodNames(this, manager, implemented, new HashSet<string>(StringComparer.Ordinal));
        foreach (var interfaceName in interfaceNames)
        {
            ValidateInterfaceImplementation(ClassName, Position, interfaceName, manager, implemented,
                new HashSet<string>(StringComparer.Ordinal));
        }
    }

    private static void CollectImplementedMethodNames(TypeTemplate template, VariateManager manager,
        HashSet<string> implemented, HashSet<string> visited)
    {
        if (!visited.Add(template.ClassName)) return;
        foreach (var (memberId, expr) in template.Variates)
        {
            if (expr is FuncLangValue { IsDeclarationOnly: false } ||
                expr is AsyncFuncLangValue { IsDeclarationOnly: false } ||
                expr is MethodOverloadList overloads && overloads.Overloads.Any(static o => !o.IsDeclarationOnly))
            {
                implemented.Add(memberId.IdName);
            }
        }

        if (template.ParentClassName is not null &&
            ResolveTypeTemplate(manager, template.ParentClassName) is { } parent)
        {
            CollectImplementedMethodNames(parent, manager, implemented, visited);
        }

        foreach (var mixinName in template.MixinNames)
        {
            if (ResolveTypeTemplate(manager, mixinName) is { } mixin)
            {
                CollectImplementedMethodNames(mixin, manager, implemented, visited);
            }
        }

        foreach (var interfaceName in template.ImplementsNames)
        {
            if (ResolveTypeTemplate(manager, interfaceName) is { } iface)
            {
                CollectImplementedMethodNames(iface, manager, implemented, visited);
            }
        }
    }

    private static void ValidateInterfaceImplementation(string className, SourcePosition classPosition,
        string interfaceName, VariateManager manager, HashSet<string> implemented, HashSet<string> visited)
    {
        if (!visited.Add(interfaceName)) return;
        var interfaceTemplate = ResolveTypeTemplate(manager, interfaceName);
        if (interfaceTemplate is not { IsInterface: true }) return;

        foreach (var (memberId, expr) in interfaceTemplate.Variates)
        {
            var required = expr switch
            {
                FuncLangValue { IsDeclarationOnly: true } => true,
                AsyncFuncLangValue { IsDeclarationOnly: true } => true,
                MethodOverloadList overloads => overloads.Overloads.Any(static o => o.IsDeclarationOnly),
                _ => false
            };
            if (required && !implemented.Contains(memberId.IdName))
            {
                throw new TypeError(classPosition,
                    $"类 '{className}' 未实现接口 '{interfaceName}' 的方法 '{memberId.IdName}'");
            }
        }

        foreach (var parentName in interfaceTemplate.ImplementsNames)
        {
            ValidateInterfaceImplementation(className, classPosition, parentName, manager, implemented, visited);
        }
    }

    /// <summary>
    /// 创建类的实例（V2 架构）
    /// </summary>
    public AnyLangValue CreateInstance(VariateManager manager)
    {
        // 接口与 mixin 不能直接实例化；实现类必须补齐接口声明的全部方法。
        EnsureInstantiable(manager);

        // 构建或获取缓存的元数据
        var metadata = BuildMetadata(manager);

        // 创建实例
        var instance = new AnyLangValue(
            classId: new LangId(ClassName),
            metadata: metadata,
            position: Position
        );

        // 如果是泛型实例，传递类型参数映射
        // 继承来的父类方法体里写的是父类自己的类型参数名（Base<E> 的 E），
        // 只带子类实参（T -> int）会让这些形参/返回注解解析不到而误报类型不匹配。
        // 这里把父类链的类型参数一并并入实例映射，与字段表的注解替换保持同源（批次 44）。
        var effectiveMapping = BuildEffectiveTypeArgumentMapping(manager);
        if (effectiveMapping is not null)
        {
            instance.TypeArgumentMapping = effectiveMapping;
        }

        // 初始化字段
        using var activation = Old8Lang.Execution.ActivationGuard.Enter(Position);
        instance.InitializeFields(manager);

        return instance;
    }

    /// <summary>
    /// 实例执行时使用的类型参数映射：本类实参 + 沿父类链按
    /// <c>extends Base&lt;T&gt;</c> 的实参解析出的父类参数（含祖类）。
    /// </summary>
    private Dictionary<string, ITypeInfo>? BuildEffectiveTypeArgumentMapping(VariateManager manager)
    {
        var ownMapping = TypeArgumentMapping is { Count: > 0 } ? TypeArgumentMapping : null;
        if (ownMapping is null && ParentClassName is null)
        {
            return null;
        }

        var mapping = ownMapping is null
            ? new Dictionary<string, ITypeInfo>(StringComparer.Ordinal)
            : new Dictionary<string, ITypeInfo>(ownMapping, StringComparer.Ordinal);
        if (mapping.Count == 0 && ParentClassName is null)
        {
            return null;
        }

        var annotationManager = manager.Interpreter?.TypeAnnotationManager;
        CollectInheritedTypeArgumentMapping(this, mapping, manager, annotationManager);

        return mapping.Count == 0 ? null : mapping;
    }

    /// <summary>
    /// 递归收集父类链上类型参数到实际类型的映射。
    /// 父类参数名与子类不同（<c>Base&lt;E&gt;</c> / <c>extends Base&lt;T&gt;</c>）时补一条 <c>E -> int</c>；
    /// 未写出的实参（<c>class IntBox extends Box</c>）按动态类型处理（<c>E -> object</c>）。
    /// </summary>
    private static void CollectInheritedTypeArgumentMapping(
        TypeTemplate type,
        Dictionary<string, ITypeInfo> mapping,
        VariateManager manager,
        TypeAnnotationManager? annotationManager)
    {
        if (type.ParentClassName is null ||
            type.ResolveParentTemplate(manager) is not { IsGeneric: true } parent ||
            parent.GenericParameters is not { Count: > 0 } parentParameters)
        {
            return;
        }

        var declaredArguments = type.ParentGenericTypeParameters;
        for (var i = 0; i < parentParameters.Count; i++)
        {
            // 实参可能仍是子类的类型参数（extends Base<T>）：先按已收集的映射替换。
            // 未写出的实参（裸父类名或个数不足）按动态类型处理，与 IL/VM 的 object 特化一致。
            var isBound = declaredArguments is not null && i < declaredArguments.Count;
            var resolvedName = isBound ? declaredArguments![i] : "object";
            if (mapping.Count > 0)
            {
                resolvedName = FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(resolvedName, mapping);
            }

            var typeInfo = annotationManager?.GetTypeFamily().GetType(resolvedName)
                           ?? new PrimitiveTypeInfo(resolvedName);

            // 未写出实参时父类按 object 特化：约束不接受 object 的父类（如 where T: struct）
            // 必须与 IL/VM 一样拒绝，而不是静默按动态类型跑通（批次 45）。
            if (!isBound)
            {
                var validation = GenericConstraintValidator.Validate(
                    parentParameters[i], typeInfo, mapping, manager);
                if (!validation.IsValid)
                {
                    throw new TypeError(type.Position,
                        $"泛型父类 '{parent.ClassName}' 的类型参数 '{parentParameters[i].Name}' " +
                        $"不接受默认动态（object）特化；请让子类声明类型参数" +
                        $"（例如 class {type.ClassName}<T> extends {parent.ClassName}<T>）" +
                        $"或改为继承非泛型父类（{validation.ErrorMessage}）");
                }
            }

            mapping[parentParameters[i].Name] = typeInfo;
        }

        CollectInheritedTypeArgumentMapping(parent, mapping, manager, annotationManager);
    }

    /// <summary>
    /// 创建实例；泛型类在未显式给出类型参数时，从构造函数实参推断。
    /// </summary>
    /// <remarks>
    /// 不支持推断时（例如实参全是 null）：
    /// 无约束的泛型参数按 <c>any</c> 处理，让动态语义继续；
    /// 有约束则保持未实例化，由参数类型检查给出明确错误。
    /// </remarks>
    public AnyLangValue CreateInstanceWithInference(List<LangExpression>? arguments, VariateManager manager)
    {
        if (!IsGeneric || TypeArgumentMapping is not null)
        {
            return CreateInstance(manager);
        }

        var annotationManager = manager.Interpreter?.TypeAnnotationManager;
        if (annotationManager is null)
        {
            return CreateInstance(manager);
        }

        if ((arguments is null || arguments.Count == 0) &&
            GenericParameters is { Count: > 0 } defaultParameters &&
            defaultParameters.All(static parameter => parameter.DefaultType is not null))
        {
            var defaultTypeNames = GenericDefaultResolver.Fill(defaultParameters, [], Position);
            var defaultMapping = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal);
            for (var index = 0; index < defaultParameters.Count; index++)
            {
                defaultMapping[defaultParameters[index].Name] =
                    annotationManager.GetTypeFamily().GetType(defaultTypeNames[index]) ??
                    new PrimitiveTypeInfo(defaultTypeNames[index]);
            }

            return InstantiateGeneric(defaultMapping, annotationManager, manager).CreateInstance(manager);
        }

        var inference = new GenericTypeInference(annotationManager);
        var inferredArguments = inference.InferClassTypeArguments(this, arguments ?? [], manager, Position);

        if (inferredArguments is null)
        {
            if (GenericParameters!.Any(p => p.HasConstraints))
            {
                return CreateInstance(manager);
            }

            var anyType = annotationManager.GetTypeFamily().GetType("any");
            if (anyType is null)
            {
                return CreateInstance(manager);
            }

            inferredArguments = new Dictionary<string, ITypeInfo>();
            foreach (var parameter in GenericParameters!)
            {
                inferredArguments[parameter.Name] = anyType;
            }
        }

        var instantiated = InstantiateGeneric(inferredArguments, annotationManager, manager);
        return instantiated.CreateInstance(manager);
    }

    // ==================== 反射支持：类型注册表 ====================

    /// <summary>
    /// 全局类型注册表（线程隔离，避免并行测试互相污染）
    /// 用于反射功能中通过类名查找类型
    /// </summary>
    [ThreadStatic]
    internal static Dictionary<string, TypeTemplate>? _typeRegistry;
    internal static Dictionary<string, TypeTemplate> TypeRegistry => _typeRegistry ??= new();

    /// <summary>
    /// 类型注册表锁（线程隔离后不再需要跨线程锁，保留为空操作兼容）
    /// </summary>
    internal static readonly Lock RegistryLock = new();

    /// <summary>
    /// 注册类型到全局注册表
    /// </summary>
    /// <param name="className">类名</param>
    /// <param name="template">类型模板</param>
    public static void RegisterType(string className, TypeTemplate template)
    {
        lock (RegistryLock)
        {
            TypeRegistry[className] = template;
        }
    }

    /// <summary>
    /// 从全局注册表查找类型
    /// </summary>
    /// <param name="className">类名</param>
    /// <returns>类型模板，如果不存在则返回 null</returns>
    public static TypeTemplate? FindType(string className)
    {
        lock (RegistryLock)
        {
            return TypeRegistry.TryGetValue(className, out var template) ? template : null;
        }
    }

    /// <summary>
    /// 检查类型是否已注册
    /// </summary>
    /// <param name="className">类名</param>
    /// <returns>如果类型已注册则返回 true，否则返回 false</returns>
    public static bool IsTypeRegistered(string className)
    {
        lock (RegistryLock)
        {
            return TypeRegistry.ContainsKey(className);
        }
    }

    /// <summary>
    /// 获取所有已注册类型名列表
    /// </summary>
    /// <returns>类型名列表</returns>
    public static List<string> GetAllRegisteredTypes()
    {
        lock (RegistryLock)
        {
            return [.. TypeRegistry.Keys];
        }
    }

    /// <summary>
    /// 获取所有 TypeTemplate 对象
    /// </summary>
    /// <returns>TypeTemplate 列表</returns>
    public static List<TypeTemplate> GetAllTypeTemplates()
    {
        lock (RegistryLock)
        {
            return [.. TypeRegistry.Values];
        }
    }

    /// <summary>
    /// 获取已注册类型数量
    /// </summary>
    /// <returns>类型数量</returns>
    public static int GetTypeCount()
    {
        lock (RegistryLock)
        {
            return TypeRegistry.Count;
        }
    }

    /// <summary>
    /// 清除注册表（用于测试）
    /// </summary>
    public static void ClearRegistry()
    {
        lock (RegistryLock)
        {
            TypeRegistry.Clear();
        }
    }
}
