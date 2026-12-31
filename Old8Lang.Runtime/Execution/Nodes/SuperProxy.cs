using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Interpreter;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression;

/// <summary>
/// SuperProxy 运行时实现（阶段 1 从 AST 迁出）。
/// </summary>
/// <summary>
/// Super代理类，用于延迟解析父类成员访问
/// </summary>
public partial class SuperProxy(AnyLangValue currentInstance, VariateManager variateManager, SourcePosition position = default)
    : LangValueType(position)
{
    /// <summary>
    /// 处理 super.ParentClassName(args) 形式的父类构造函数调用
    /// 或 super.method(args) 形式的父类方法调用
    /// </summary>
    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is Instance instance)
        {
            // 只有 super.init(...) / super.父类名(...) 才是父类构造函数调用。
            // 其它方法名必须按普通父类方法调用处理，否则 super.speak() 会被误当成构造函数
            // （表现为去调用父类的 init，参数个数不符就报「缺少实参」，或者静默返回 null）。
            var methodName = instance.Id.IdName;
            var parentMetadata = GetDirectParentMetadata();
            var isBusinessConstructor = BusinessErrorRuntime.TryGetState(currentInstance, out var businessState) &&
                                        methodName == "init" &&
                                        (businessState.Info.Parent is not null || businessState.Info.Parent is null);

            if ((parentMetadata is not null &&
                 (methodName == "init" || methodName == parentMetadata.ClassName)) ||
                isBusinessConstructor)
            {
                return CallParentConstructor(instance, manager);
            }

            return CallParentMethod(instance, manager);
        }

        // super.methodName - 父类方法/字段访问
        if (dotExpression is LangId id)
        {
            return AccessParentMember(id);
        }

        throw new InvalidOperationError(this, $"不支持的super表达式: {dotExpression.GetType().Name}");
    }

    /// <summary>
    /// 调用父类的普通方法：super.method(args)。
    /// </summary>
    internal LangValueType CallParentMethod(Instance instance, VariateManager manager)
    {
        var parentMetadata = GetDirectParentMetadata()
                             ?? throw CreateNoParentClassError();

        var methods = parentMetadata.MethodTable.LookupMethod(instance.Id.IdName);
        if (methods is null || methods.Count == 0)
        {
            // 父类链（父类元数据的方法表已合并祖类方法）里都没有该方法：
            // 与虚拟机一致报可被语言 catch 的 METHOD_NOT_FOUND_ERROR，
            // 不再静默跳过，也不回退到全局同名函数。
            throw new MethodNotFoundError(this, instance.Id.IdName, parentMetadata.ClassName);
        }

        var method = SelectMethod(methods, instance.Ids, instance.NamedArgs);
        return ExecuteParentMethod(method, parentMetadata, instance.Ids, instance.NamedArgs, manager, instance.Position);
    }

    /// <summary>
    /// 调用父类构造函数
    /// </summary>
    internal LangValueType CallParentConstructor(Instance instance, VariateManager manager)
    {
        if (BusinessErrorRuntime.TryGetState(currentInstance, out var businessState))
        {
            BusinessErrorInfo? directParentInfo;
            var executingName = ResolveCurrentClassName();
            if (variateManager.ResolveTypeTemplate(executingName) is { } executingTemplate &&
                BusinessErrorRuntime.TryGetInfo(executingTemplate, out var executingInfo))
            {
                directParentInfo = executingInfo.Parent;
            }
            else if (string.Equals(executingName, businessState.Info.ClassName, StringComparison.Ordinal))
            {
                directParentInfo = businessState.Info.Parent;
            }
            else
            {
                directParentInfo = businessState.Info.Parent;
            }

            if (directParentInfo is not { HasExplicitInit: true })
            {
                var evaluated = instance.Ids
                    .Select(arg => (object?)arg.Accept(RuntimeVisitors.CreateInterpreter(manager)))
                    .ToList();
                var evaluatedNamed = instance.NamedArgs
                    .Select(arg => new KeyValuePair<string, object?>(arg.Name,
                        arg.Value.Accept(RuntimeVisitors.CreateInterpreter(manager))))
                    .ToList();
                BusinessErrorRuntime.InitializeBase(currentInstance, evaluated, evaluatedNamed, instance.Position);
                return new VoidLangValue(instance.Position);
            }
        }

        // 获取父类元数据（使用当前执行类的直接父类）
        var parentMetadata = GetDirectParentMetadata();
        if (parentMetadata is null)
        {
            throw CreateNoParentClassError();
        }

        // 查找父类的构造函数（init 或与类名相同的方法）
        var initMethods = parentMetadata.MethodTable.LookupMethod("init");
        if (initMethods is null || initMethods.Count == 0)
        {
            initMethods = parentMetadata.MethodTable.LookupMethod(parentMetadata.ClassName);
        }

        if (initMethods is null || initMethods.Count == 0)
        {
            // 父类及其祖先都没有构造函数：与虚拟机一致报可被语言 catch 的
            // METHOD_NOT_FOUND_ERROR，不再静默返回 null。
            throw new MethodNotFoundError(this, instance.Id.IdName, parentMetadata.ClassName);
        }

        // 选择匹配的构造函数
        var initMethod = SelectMethod(initMethods, instance.Ids, instance.NamedArgs);

        // 在当前实例的上下文中执行父类构造函数
        return ExecuteParentMethod(initMethod, parentMetadata, instance.Ids, instance.NamedArgs, manager,
            instance.Position);
    }

    /// <summary>
    /// 访问父类成员
    /// </summary>
    internal LangValueType AccessParentMember(LangId id)
    {
        var memberName = id.IdName;
        var parentMetadata = GetDirectParentMetadata();

        if (parentMetadata is null)
        {
            throw CreateNoParentClassError();
        }

        // 查找父类方法
        var methods = parentMetadata.MethodTable.LookupMethod(memberName);
        if (methods is { Count: > 0 })
        {
            // 返回第一个方法（如果有重载,在调用时解析）
            return methods[0].Implementation;
        }

        // 查找父类字段
        if (currentInstance.InstanceData.TryGetValue(memberName, out var fieldValue))
        {
            var fieldDef = parentMetadata.FieldTable.LookupField(memberName);
            if (fieldDef is not null && fieldDef.OriginClassName == parentMetadata.ClassName)
            {
                return fieldValue;
            }
        }

        throw new AttributeError(this, memberName, parentMetadata.ClassName);
    }

    /// <summary>
    /// 写入父类字段：<c>super.field &lt;- value</c>。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="AccessParentMember"/> 同口径：先判父类存在，没有父类报
    /// INVALID_OPERATION_ERROR；字段必须声明在直接父类上，否则报 ATTRIBUTE_ERROR。
    /// </remarks>
    internal LangValueType SetParentMember(string memberName, LangValueType value, VariateManager manager)
    {
        var parentMetadata = GetDirectParentMetadata()
                             ?? throw CreateNoParentClassError();

        var fieldDef = parentMetadata.FieldTable.LookupField(memberName);
        if (fieldDef is null || fieldDef.OriginClassName != parentMetadata.ClassName)
        {
            throw new AttributeError(this, memberName, parentMetadata.ClassName);
        }

        currentInstance.SetField(memberName, value, manager, Position);
        return value;
    }

    /// <summary>
    /// super 用在没有父类的类里：与 IL/虚拟机统一为 INVALID_OPERATION_ERROR，
    /// 消息带当前类语言名（与 METHOD_NOT_FOUND_ERROR 的单引号风格一致）。
    /// </summary>
    internal InvalidOperationError CreateNoParentClassError()
        => new(this, $"类 '{ResolveCurrentClassName()}' 没有父类");

    /// <summary>
    /// 当前类语言名：优先取正在执行的方法所属类（super 的解析起点），
    /// 拿不到时退回实例的最派生类。
    /// </summary>
    internal string ResolveCurrentClassName()
        => variateManager.CurrentExecutingClassName is { Length: > 0 } executingClassName
            ? executingClassName
            : currentInstance.Metadata.ClassName;

    /// <summary>
    /// 获取指定名称的父类元数据
    /// </summary>
    internal ClassMetadata? GetParentMetadata(string parentClassName, VariateManager manager)
    {
        // 从管理器中获取父类类型模板
        var parentType = manager.ResolveTypeTemplate(parentClassName);
        if (parentType is { } typeTemplate)
        {
            return typeTemplate.BuildMetadata(manager);
        }
        return null;
    }

    /// <summary>
    /// 获取直接父类的元数据（沿当前正在执行方法所属类向上解析，避免三层及以上继承无限递归）
    /// </summary>
    internal ClassMetadata? GetDirectParentMetadata()
    {
        var executingClassName = variateManager.CurrentExecutingClassName;
        var startClassName = !string.IsNullOrEmpty(executingClassName)
            ? executingClassName
            : currentInstance.Metadata.ClassName;

        // 优先沿当前执行类模板捕获的直接父类解析，隔离模块内定义的父类
        // 不必泄漏到宿主作用域也能参与 super 与继承链解析。
        var executingTemplate = variateManager.ResolveTypeTemplate(startClassName);
        if (executingTemplate is null &&
            currentInstance.Metadata.SourceTemplate is { } sourceTemplate &&
            string.Equals(sourceTemplate.ClassName, startClassName, StringComparison.Ordinal))
        {
            // 模块类通过选择性别名导入后，方法仍在模块自身类名（Child）上执行，
            // 调用方作用域里只有别名；此时改用实例元数据保留的声明处模板解析被捕获的父类。
            executingTemplate = sourceTemplate;
        }

        if (executingTemplate is not null)
        {
            return executingTemplate.ResolveParentTemplate(variateManager)?.BuildMetadata(variateManager);
        }

        string? parentClassName;
        if (!string.IsNullOrEmpty(executingClassName) &&
            !string.Equals(executingClassName, currentInstance.Metadata.ClassName, StringComparison.Ordinal))
        {
            var executingMetadata = GetParentMetadata(executingClassName, variateManager);
            parentClassName = executingMetadata?.ParentClassName;
        }
        else
        {
            parentClassName = currentInstance.Metadata.ParentClassName;
        }

        if (string.IsNullOrEmpty(parentClassName))
        {
            return null;
        }

        return GetParentMetadata(parentClassName, variateManager);
    }

    /// <summary>
    /// 选择匹配的方法（处理重载）
    /// </summary>
    internal LangMethodInfo SelectMethod(List<LangMethodInfo> methods, List<LangExpression> arguments,
        List<NamedArgument>? namedArguments = null)
    {
        if (methods.Count == 1)
        {
            return methods[0];
        }

        var providedCount = arguments.Count + (namedArguments?.Count ?? 0);

        // 命名实参存在时优先选择形参名能覆盖全部命名实参的重载，
        // 与普通方法调用的「按名绑定」口径一致。
        if (namedArguments is { Count: > 0 })
        {
            var named = methods.FirstOrDefault(candidate =>
                candidate.ParameterCount >= providedCount &&
                namedArguments.All(namedArg => candidate.Implementation.Ids?.Any(
                    parameter => parameter.IdName == namedArg.Name) == true));
            if (named is not null)
            {
                return named;
            }
        }

        // 简单的重载解析：根据参数数量选择
        var exactMatch = methods.FirstOrDefault(m => m.ParameterCount == providedCount);

        return exactMatch ?? methods[0];
    }

    /// <summary>
    /// 执行父类方法
    /// </summary>
    internal LangValueType ExecuteParentMethod(
        LangMethodInfo methodInfo,
        ClassMetadata parentMetadata,
        List<LangExpression> arguments,
        List<NamedArgument>? namedArguments,
        VariateManager manager,
        SourcePosition callPosition)
    {
        // 计算参数值（在调用者作用域中）
        var parameterValues = arguments.Select(arg => arg.Accept(RuntimeVisitors.CreateInterpreter(manager))).ToList();
        var parameterValueExpressions = parameterValues.Select<LangValueType, LangExpression>(val => val).ToList();

        // 命名实参按目标方法形参名重排；缺失/重复/未知的校验与普通方法调用同一套实现，
        // 错误码与措辞保持一致（批次 47）。
        if (namedArguments is { Count: > 0 })
        {
            var evaluatedNamedArguments = namedArguments
                .Select(namedArg => new NamedArgument(namedArg.Name,
                    namedArg.Value.Accept(RuntimeVisitors.CreateInterpreter(manager)), namedArg.Position))
                .ToList();
            parameterValueExpressions = methodInfo.Implementation
                .ReorderArgumentsWithNamedParameters(parameterValueExpressions, evaluatedNamedArguments, callPosition);
        }

        // 创建方法执行作用域：父类方法来自模块时按声明模块词法环境执行，
        // 否则沿用调用者作用域（能访问外部变量和类型定义）。
        var executionManager = (methodInfo.DefiningManager ?? manager).NewManger();
        // 将当前执行类推进到被调用方法所属的父类，使父类内部再调 super 时继续向上解析祖类
        executionManager.CurrentExecutingClassName = methodInfo.OriginClassName ?? parentMetadata.ClassName;
        if (executionManager.CurrentFunctionTypeArgumentMapping is null)
        {
            executionManager.CurrentFunctionTypeArgumentMapping =
                manager.CurrentFunctionTypeArgumentMapping ?? currentInstance.TypeArgumentMapping;
        }

        // 1. 创建基础作用域用于字段与 this（先进入子帧，避免 this 写入共享全局帧）
        executionManager.AddChildren();

        // 2. 设置 this 指针为当前实例
        executionManager.SetLocal(new LangId("this"), currentInstance);

        // 3. 将所有实例字段添加到基础作用域
        var fieldScopeIndex = executionManager.Scopes.Count - 1;
        foreach (var (fieldName, fieldValue) in currentInstance.InstanceData)
        {
            // 直接在字段作用域中设置字段
            executionManager.Scopes[fieldScopeIndex][fieldName] = fieldValue;
        }

        // 4. 将类的所有方法添加到基础作用域
        foreach (var method in currentInstance.Metadata.MethodTable.GetAllMethods())
        {
            if (!method.IsStatic)
            {
                executionManager.Scopes[fieldScopeIndex][method.MethodName] = method.Implementation;
            }
        }

        // 5. 添加类型信息
        executionManager.AddImportInfoRange(currentInstance.InstanceScope.ImportInfos);

        // 字段镜像（this.x <- v）必须回写本帧，不能让克隆里的外层字段帧抢先
        executionManager.MarkFieldBindingScope();

        // 6. 设置函数上下文
        executionManager.IsFunc = true;

        // 7. 执行方法
        var funcValue = methodInfo.Implementation;
        var result = funcValue.Run(executionManager, parameterValueExpressions);

        // 8. 恢复函数上下文
        executionManager.IsFunc = false;

        // 9. 同步字段修改回实例数据(使用与CallInit相同的逻辑)
        foreach (var fieldName in currentInstance.InstanceData.Keys.ToList())
        {
            // 跳过已经通过SetField修改过的字段
            if ((executionManager.FieldsModifiedBySetFieldOverride ?? currentInstance.FieldsModifiedBySetField)
                .Contains(fieldName))
            {
                continue;
            }

            try
            {
                var updatedValue = executionManager.GetValue(new LangId(fieldName));
                if (updatedValue is not null)
                {
                    currentInstance.InstanceData[fieldName] = updatedValue;
                }
            }
            catch (Exception caughtException) when (caughtException is Old8Exception or System.Reflection.TargetInvocationException or System.Reflection.AmbiguousMatchException or System.Reflection.ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
                // 如果字段在执行作用域中不存在，跳过
            }
        }

        return result;
    }

    public override TResult Accept<TResult>(IVisitor<TResult> visitor)
    {
        return ((IRuntimeVisitor<TResult>)visitor).VisitSuperProxy(this);
    }

    public override string ToString()
    {
        return "super";
    }
}
