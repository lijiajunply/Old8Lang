using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Runtime;
using System.Collections;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Compiler.Specialization;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.LangParser;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.OperationHelpers;

/// <summary>
/// 点操作符（.）IL 代码生成助手类
/// </summary>
/// <remarks>
/// 该类负责生成点操作符（.）的IL代码，处理成员访问、方法调用和索引访问等操作。
///
/// 支持的操作：
/// - this.member 访问（类环境内）
/// - 静态类方法调用（通过 StaticClassCompiler）
/// - Assert 静态方法调用
/// - Task 静态方法调用（Delay, FromResult, Run, WhenAll, WhenAny）
/// - 实例方法调用
/// - 枚举成员访问
/// - 字段和属性访问
/// - 索引访问（数组、列表、字典、字符串）
/// - 特殊方法映射（ToStr → ToString, Count → Count/Length属性）
/// </remarks>
public static class DotOperatorILHelper
{
    /// <summary>
    /// 生成点操作符的IL代码
    /// </summary>
    /// <param name="left">左操作数表达式</param>
    /// <param name="right">右操作数表达式</param>
    /// <param name="ilGenerator">IL指令生成器</param>
    /// <param name="local">局部变量管理器</param>
    /// <param name="leftType">左操作数的类型</param>
    /// <param name="rightType">右操作数的类型</param>
    /// <param name="operation">操作表达式（用于错误报告）</param>
    /// <returns>操作结果的类型</returns>
    public static Type GenerateDotOperator(
        LangExpression? left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Type? rightType,
        Operation operation)
    {
        if (left is LangId { IdName: "Thread" } && right is LangId { IdName: "CurrentThread" })
        {
            ilGenerator.Emit(OpCodes.Call, typeof(Thread).GetProperty(nameof(Thread.CurrentThread))!.GetMethod!);
            return typeof(Thread);
        }

        // TaskScheduler.Default：解释器/虚拟机都返回 TaskSchedulerLangValue（显示为 TaskScheduler）。
        // IL 里 TaskScheduler 是全局静态类对象，没有对应的 CLR 类型可反射，必须显式构造语言值；
        // 否则左操作数不发射任何指令，栈下溢会被 CLR 判为无效 IL（IL001）。
        if (left is LangId { IdName: "TaskScheduler" } && right is LangId { IdName: "Default" })
        {
            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(CreateDefaultTaskScheduler))!);
            return typeof(TaskSchedulerLangValue);
        }

        // Task.Factory：解释器/虚拟机都返回 TaskFactoryClassLangValue（显示为 TaskFactory）。
        // IL 里不能落到 CLR 的 Task.Factory 属性（那会把宿主 TaskFactory 直接交给语言层，
        // ToStr() 打印出 NativeObject(...)），必须显式构造同一语言值。
        // 直接链式调用 Task.Factory.StartNew(...) 在上面/下面的专用分支里发射，不经过这里。
        if (left is LangId { IdName: "Task" } && right is LangId { IdName: "Factory" })
        {
            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(CreateTaskFactory))!);
            return typeof(TaskFactoryClassLangValue);
        }

        // 惰性序列 OfType<T>()：右侧是泛型实参携带的类型名，不是运行时 Instance，
        // 在这里发射专用调用；其他运行时方法仍走下面的动态分派。
        if (right is GenericInstanceExpression
            {
                BaseExpression: LangId { IdName: "OfType" },
                IsFunctionCall: true
            } ofType)
        {
            if (ofType.TypeArguments.Count != 1 || ofType.CallArguments is not { Count: 0 })
            {
                throw new ArgumentError(operation, "OfType<T>() 必须且只能提供一个类型参数且不接受调用实参");
            }

            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            if (leftType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, leftType);
            }
            ilGenerator.Emit(OpCodes.Ldstr, ofType.TypeArguments[0]);
            ilGenerator.Emit(OpCodes.Call,
                typeof(LazySequenceInstanceRuntime).GetMethod(nameof(LazySequenceInstanceRuntime.OfType))!);
            return typeof(NativeLazySequenceValue);
        }

        // 接收者是无返回值调用（例如 TaskCompletionSource.SetResult(...)、PrintLine(...)）：
        // 解释器里 void 调用的结果是一个 VoidLangValue，可以继续 .ToStr()；
        // IL 里 void 调用不产生栈值，直接当接收者会栈下溢，整个程序被 CLR 判为无效 IL（IL001）。
        // 先求值原表达式保留副作用，再把接收者换成 VoidLangValue 单例按语言值分派。
        if (leftType == typeof(void))
        {
            left?.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            left = VoidLangValue.Instance;
            leftType = typeof(VoidLangValue);
        }

        // 1. 处理 this.member 访问（类环境内）
        // 支持 LangId { IdName: "this" } 和 ThisExpression 两种形式
        if (local.InClassEnv is not null && right is LangId &&
            (left is LangId { IdName: "this" } || left is ThisExpression))
        {
            return GenerateThisMemberAccess(right, ilGenerator, local);
        }

        // 2. 模块别名：import "m" as tm 后，tm.member 展开为模块内联后的同名符号
        if (left is LangId aliasId &&
            !IsShadowedByLocalBinding(local, aliasId.IdName) &&
            local.ModuleAliases.Contains(aliasId.IdName))
        {
            return GenerateModuleAliasMember(aliasId, right, ilGenerator, local);
        }

        // 3. 处理实例方法调用
        if (right is Instance instance)
        {
            return GenerateInstanceMethodCall(left, instance, ilGenerator, local, leftType, operation);
        }

        // 4. 处理字段和属性访问
        if (right is LangId id)
        {
            return GenerateFieldOrPropertyAccess(left, id, ilGenerator, local, leftType, operation);
        }

        // 5. 处理索引访问
        if (rightType is not null)
        {
            return GenerateIndexAccess(left, right, ilGenerator, local, leftType, rightType, operation);
        }

        return typeof(void);
    }

    /// <summary>
    /// 判断成员访问的接收者是否是 <c>Task.Factory</c>（语法上是 <c>Operation{ Dot, Task, Factory }</c>）。
    /// </summary>
    /// <remarks>
    /// 解释器把 <c>Task.Factory</c> 求值成 TaskFactoryClassLangValue，IL 里它只是
    /// 「Task 静态类的属性」这一语法形态；<c>Task.Factory.StartNew</c> 需要按
    /// Task.Run 的语义发射，而不能按静态类型 TaskFactory 反射 CLR 重载。
    /// </remarks>
    internal static bool IsTaskFactoryReceiver(LangExpression? left) =>
        left is Operation
        {
            Opera: LangTokenType.Dot,
            Left: LangId { IdName: "Task" },
            Right: LangId { IdName: "Factory" }
        };

    private static bool IsShadowedByLocalBinding(LocalManager local, string name) =>
        local.LocalVar.ContainsKey(name) ||
        local.ArgumentIndices.ContainsKey(name) ||
        local.CapturedLocals.ContainsKey(name) ||
        local.SharedCapturedLocals.ContainsKey(name) ||
        local.FieldVar.ContainsKey(name);

    /// <summary>
    /// 解析模块别名限定类型路径（<c>A.State</c> / <c>A.Box&lt;int&gt;</c>）到 CLR 类型。
    /// 模块体内联后同名类可能已被后导入模块覆盖，必须按该模块自己的导出快照解析。
    /// </summary>
    private static bool TryResolveModuleQualifiedClass(
        LangExpression? expression,
        LocalManager local,
        out Type? classType,
        out Old8Lang.AST.Expression.AnyValues.TypeTemplate? template)
    {
        classType = null;
        template = null;
        if (expression is not Operation { Opera: LangTokenType.Dot } dot ||
            dot.Left is not LangId aliasId ||
            IsShadowedByLocalBinding(local, aliasId.IdName) ||
            !local.ModuleAliasExports.TryGetValue(aliasId.IdName, out var exports))
        {
            return false;
        }

        if (dot.Right is LangId memberId)
        {
            if (exports.Classes.TryGetValue(memberId.IdName, out var exportedType))
            {
                classType = exportedType;
                return true;
            }

            if (exports.GenericClasses.TryGetValue(memberId.IdName, out var exportedTemplate))
            {
                template = exportedTemplate;
                if (!exportedTemplate.IsGeneric || exportedTemplate.GenericParameters is not { Count: > 0 } parameters)
                    return true;
                var mapping = parameters.ToDictionary(parameter => parameter.Name, _ => typeof(object));
                classType = GenericClassSpecializer.CreateSpecialization(exportedTemplate, mapping, local);
                return true;
            }

            return false;
        }

        if (dot.Right is GenericInstanceExpression
            {
                IsFunctionCall: false,
                BaseExpression: LangId typeId
            } generic &&
            exports.GenericClasses.TryGetValue(typeId.IdName, out var genericTemplate))
        {
            template = genericTemplate;
            var mapping = generic.CreateTypeMapping(genericTemplate.GenericParameters, local);
            classType = GenericClassSpecializer.CreateSpecialization(genericTemplate, mapping, local);
            return true;
        }

        return false;
    }

    /// <summary>
    /// <c>TaskScheduler.Default</c> 的语言值包装：IL 模式没有静态类值对象，按值构造。
    /// </summary>
    public static TaskSchedulerLangValue CreateDefaultTaskScheduler() =>
        new(System.Threading.Tasks.TaskScheduler.Default);

    /// <summary>
    /// <c>Task.Factory</c> 的语言值包装：IL 模式没有静态类值对象，按值构造。
    /// </summary>
    public static TaskFactoryClassLangValue CreateTaskFactory() => new();

    /// <summary>
    /// <c>Task.Factory.StartNew</c> 第二实参的 IL 运行期校验：必须是
    /// <see cref="TaskSchedulerLangValue"/>（与解释器/虚拟机的 TYPE_ERROR 一致）。
    /// </summary>
    public static void EnsureTaskSchedulerArgument(object? value)
    {
        if (value is TaskSchedulerLangValue)
        {
            return;
        }

        throw new TypeError(new SourcePosition(), "TaskScheduler",
            VMReflectionHelper.DescribeValueType(value));
    }

    /// <summary>
    /// 生成模块别名成员访问的 IL（IL 模式）：import "m" as tm 后，tm.member 等价于 member。
    /// 模块体已被 GenerateImportIl 内联到当前方法；同名符号可能已被后导入的模块覆盖，
    /// 因此优先按该别名自己的导出快照解析，快照缺失时才退回普通同名符号。
    /// </summary>
    internal static Type GenerateModuleAliasMember(
        LangId aliasId,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        if (local.ModuleAliasExports.TryGetValue(aliasId.IdName, out var exports) &&
            TryEmitModuleExportMember(exports, right, ilGenerator, local, out var exportType))
        {
            return exportType;
        }

        if (right is Instance instance)
        {
            var memberName = instance.Id.IdName;
            LangExpression call = instance.NamedArgs.Count > 0
                ? new FunctionCallExpression(new LangId(memberName), instance.Ids, instance.NamedArgs, aliasId.Position)
                : new FunctionCallExpression(new LangId(memberName), instance.Ids, aliasId.Position);
            call.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            return EmitModuleAliasValueType(ilGenerator, call.Accept(new TypeInferenceVisitor(local)));
        }

        if (right is LangId memberId)
        {
            var value = new LangId(memberId.IdName, position: memberId.Position);
            value.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            return EmitModuleAliasValueType(ilGenerator, value.Accept(new TypeInferenceVisitor(local)));
        }

        throw new InvalidOperationError(aliasId, $"不支持访问模块别名 '{aliasId.IdName}' 的成员");
    }

    /// <summary>
    /// 模块别名链的取值统一按 <c>object</c> 压栈：<see cref="TypeInferenceVisitor"/> 不认识别名，
    /// 对 <c>alias.member</c> 一律推断为 <c>object</c>；发射端若压入原生值类型（int 等），
    /// 「先推断后发射」的调用点（return / 赋值转换）会按 object 读取栈上的原生值，生成无效 IL
    /// （例如被内联模块函数体里的 <c>return c.inner()</c>）。值类型结果在这里装箱，
    /// 让发射类型与推断类型保持同一约定。
    /// </summary>
    private static Type EmitModuleAliasValueType(ILGenerator ilGenerator, Type? emittedType)
    {
        if (emittedType is null || emittedType == typeof(void))
        {
            return typeof(void);
        }

        if (emittedType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, emittedType);
        }

        return typeof(object);
    }

    /// <summary>
    /// 按模块自己的导出快照发射 <c>alias.member</c>：函数取该模块的委托，变量取私有槽位。
    /// </summary>
    private static bool TryEmitModuleExportMember(
        FileModuleExports exports,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local,
        out Type resultType)
    {
        resultType = typeof(object);
        switch (right)
        {
            case Instance { NamedArgs.Count: 0 } instance:
            {
                var memberName = instance.Id.IdName;
                var paramTypes = instance.Ids
                    .Select(arg => arg.Accept(new TypeInferenceVisitor(local)) ?? typeof(object))
                    .ToArray();

                // 按该模块自身导出的同名函数做重载选择：精确键未命中时不能直接落回
                // 全局同名符号，否则 a.f(1) 会串到后导入模块 b 的 f（批次 29 m4）。
                if (!TryResolveModuleExportFunction(exports, memberName, paramTypes, out var method))
                {
                    return false;
                }

                var compiler = RuntimeVisitors.CreateCompiler(ilGenerator, local);
                var parameters = method!.GetParameters();

                // 类方法体生成在动态程序集的 MethodBuilder 里，无法直接引用模块函数的
                // DynamicMethod 令牌（CLR 报 "Unable to import a global method or field
                // from a different module"）。与类方法内调用泛型特化一致，改为从本次
                // 编译会话取出同签名委托，实参照常加载后 Callvirt Invoke。
                LocalBuilder? moduleBridgeDelegate = null;
                MethodInfo? moduleBridgeInvoke = null;
                if (method is DynamicMethod &&
                    local.InClassEnv is not null &&
                    !local.IsInDynamicMethod &&
                    local.AsyncStateMachineGenerator is null)
                {
                    var bridgeSignature = parameters
                        .Select(parameter => parameter.ParameterType)
                        .Concat([method.ReturnType])
                        .ToArray();
                    if (bridgeSignature.Length <= 17 &&
                        !bridgeSignature.Any(static type => type.IsByRef || type.IsPointer))
                    {
                        var bridgeDelegateType = System.Linq.Expressions.Expression.GetDelegateType(bridgeSignature);
                        moduleBridgeDelegate = ilGenerator.DeclareLocal(bridgeDelegateType);
                        if (local.CompilationSession is Old8Lang.Compiler.CompilationSession session)
                        {
                            session.EmitLoadFunctionValue(ilGenerator, method);
                        }
                        else
                        {
                            var bridgeId = Old8Lang.Compiler.CompiledDelegateRegistry.RegisterFunctionValue(method);
                            ilGenerator.Emit(OpCodes.Ldc_I4, bridgeId);
                            ilGenerator.Emit(OpCodes.Call,
                                typeof(Old8Lang.Compiler.CompiledDelegateRegistry)
                                    .GetMethod(nameof(Old8Lang.Compiler.CompiledDelegateRegistry.Get))!);
                        }

                        ilGenerator.Emit(OpCodes.Castclass, bridgeDelegateType);
                        ilGenerator.Emit(OpCodes.Stloc, moduleBridgeDelegate);
                        ilGenerator.Emit(OpCodes.Ldloc, moduleBridgeDelegate);
                        moduleBridgeInvoke = bridgeDelegateType.GetMethod("Invoke");
                    }
                }

                for (var index = 0; index < instance.Ids.Count; index++)
                {
                    var argument = instance.Ids[index];
                    argument.Accept(compiler);

                    // 导出快照按实参类型选出的重载不一定与实参栈类型一致（例如形参 object、
                    // 实参 int）。与普通函数调用同口径补装箱/转换，否则会生成无效 IL。
                    if (index < parameters.Length)
                    {
                        var argumentType = argument.Accept(new TypeInferenceVisitor(local));
                        instance.LoadParameterWithConversion(
                            ilGenerator, local, argument, argumentType, parameters[index].ParameterType);
                    }
                }

                if (moduleBridgeInvoke is not null)
                {
                    ilGenerator.Emit(OpCodes.Callvirt, moduleBridgeInvoke);
                }
                else
                {
                    ilGenerator.Emit(OpCodes.Call, method);
                }

                CompilerVisitor.EmitVoidValueIfMethodReturnsVoid(ilGenerator, method);
                // 与别名链的 object 约定一致：值类型返回值装箱后再交给调用点（见 EmitModuleAliasValueType）。
                resultType = method.ReturnType == typeof(void)
                    ? typeof(VoidLangValue)
                    : EmitModuleAliasValueType(ilGenerator, method.ReturnType);
                return true;
            }

            case LangId memberId when exports.Variables.TryGetValue(memberId.IdName, out var slot):
            {
                // 函数体/方法体编译进独立 DynamicMethod，内联方法里的局部快照槽在那里不可见：
                // 改读提供方模块的隔离全局槽位，与模块自己的函数读写同一份存储。
                // 模块别名链的类型推断统一按 object 处理，这里也按 object 取值（值类型保持装箱），
                // 避免调用点按 object 生成拆箱时撞上原生栈类型。
                if (!local.IsTopLevelScope &&
                    local.Globals is { } globals &&
                    exports.VariableSlots.TryGetValue(memberId.IdName, out var moduleSlotName) &&
                    globals.IsSlot(moduleSlotName))
                {
                    resultType = typeof(object);
                    Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitLoadGlobal(
                        ilGenerator, local, moduleSlotName, resultType);
                    return true;
                }

                ilGenerator.Emit(OpCodes.Ldloc, slot);
                resultType = exports.VariableTypes.TryGetValue(memberId.IdName, out var slotType)
                    ? slotType
                    : slot.LocalType;
                return true;
            }

            default:
                return false;
        }
    }

    /// <summary>
    /// 在模块自身导出快照里解析同名函数调用（精确签名优先，其次按实参类型在同一模块的重载里打分）。
    /// </summary>
    /// <returns>
    /// 模块没有导出该名字的函数时返回 <c>false</c>（调用方按原有规则退回普通符号）；
    /// 导出了同名函数但没有兼容的签名时抛 <see cref="TypeError"/>，与解释器/VM 的实参类型检查同口径。
    /// </returns>
    private static bool TryResolveModuleExportFunction(
        FileModuleExports exports,
        string memberName,
        Type?[] argumentTypes,
        out MethodInfo? method)
    {
        method = null;
        var prefix = memberName + "$";
        var candidateKeys = exports.Delegates.Keys
            .Where(key => key == memberName || key.StartsWith(prefix, StringComparison.Ordinal))
            .ToList();
        if (candidateKeys.Count == 0)
        {
            return false;
        }

        var exactKey = $"{memberName}${string.Join("_", argumentTypes.Select(type => type?.Name ?? "object"))}";
        if (exports.Delegates.TryGetValue(exactKey, out var exact))
        {
            method = exact;
            return true;
        }

        var bestScore = -1;
        MethodInfo? best = null;
        foreach (var key in candidateKeys)
        {
            var candidate = exports.Delegates[key];
            var parameters = candidate.GetParameters();
            if (parameters.Length != argumentTypes.Length)
            {
                continue;
            }

            var score = CompilerVisitor.ScoreOverloadCandidate(candidate, argumentTypes);
            if (score > bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        if (best is not null)
        {
            method = best;
            return true;
        }

        // 模块确有名该函数，但没有任何签名接受这组实参：直接报 TYPE_ERROR，
        // 不再落回全局同名符号（那会把调用串到另一个模块的实现）。
        var expected = string.Join(" | ", candidateKeys.Select(key =>
        {
            var parameters = exports.Delegates[key].GetParameters();
            return $"({string.Join(", ", parameters.Select(parameter => parameter.ParameterType.Name))})";
        }));
        var actual = string.Join(", ", argumentTypes.Select(type => type?.Name ?? "object"));
        throw new TypeError(new SourcePosition(),
            $"模块函数 '{memberName}' 没有接受实参 ({actual}) 的重载；该模块导出的签名：{expected}");
    }

    /// <summary>
    /// 生成 this.member 访问的IL代码
    /// </summary>
    internal static MethodInfo? FindSyntheticPropertyAccessor(
        Type? type, string memberName, bool isWrite, LocalManager local, out bool isInitOnly)
    {
        isInitOnly = false;
        if (type is null) return null;
        var names = isWrite
            ? new[] { Old8Lang.AST.PropertyRuntime.SetterName(memberName), Old8Lang.AST.PropertyRuntime.InitSetterName(memberName) }
            : new[] { Old8Lang.AST.PropertyRuntime.GetterName(memberName) };
        foreach (var name in names)
        {
            MethodInfo? match = null;
            if (type is TypeBuilder pendingType && local.BuildingClassMethods.TryGetValue(pendingType, out var pending))
            {
                match = pending.FirstOrDefault(m => m.Name == name)?.Method;
            }
            else if (!(type is TypeBuilder tb && !tb.IsCreated()))
            {
                match = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic |
                                             BindingFlags.Instance | BindingFlags.Static);
            }
            if (match is null) continue;
            isInitOnly = name.StartsWith(Old8Lang.AST.PropertyRuntime.InitSetterPrefix, StringComparison.Ordinal);
            return match;
        }
        return null;
    }

    internal static Type GetSyntheticAccessorParameterType(MethodInfo method, Type? owner, LocalManager local)
    {
        if (owner is TypeBuilder tb && local.BuildingClassMethods.TryGetValue(tb, out var pending))
        {
            var entry = pending.FirstOrDefault(m => ReferenceEquals(m.Method, method));
            if (entry is not null && entry.ParameterTypes.Length > 0) return entry.ParameterTypes[0];
        }
        if (method is MethodBuilder) return typeof(object);
        return method.GetParameters().FirstOrDefault()?.ParameterType ?? typeof(object);
    }

    internal static Type GetSyntheticAccessorReturnType(MethodInfo method, Type? owner, LocalManager local)
    {
        if (owner is TypeBuilder tb && local.BuildingClassMethods.TryGetValue(tb, out var pending))
        {
            var entry = pending.FirstOrDefault(m => ReferenceEquals(m.Method, method));
            if (entry is not null) return entry.ReturnType;
        }
        if (method is MethodBuilder) return typeof(void);
        return method.ReturnType;
    }

    internal static void EnsureSyntheticAccessorAccessible(
        MethodInfo method, Type? receiverType, LocalManager local, string memberName, SourcePosition position)
    {
        var isPrivate = method.IsPrivate;
        var isFamily = method.IsFamily || method.IsFamilyOrAssembly;
        if (!isPrivate && !isFamily) return;
        var declaring = receiverType;
        if (local.InClassEnv is not null && declaring is not null && local.InClassEnv == declaring) return;
        if (isFamily && local.InClassEnv is not null && declaring is not null)
        {
            var current = local.InClassEnv.BaseType;
            while (current is not null)
            {
                if (current == declaring) return;
                current = current.BaseType;
            }
        }
        throw new AccessViolationError(position, memberName,
            declaring is null ? "?" : Old8Lang.Runtime.VMReflectionHelper.DescribeTypeName(declaring),
            isPrivate ? "private" : "protected");
    }

    internal static Type GenerateThisMemberAccess(
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        if (right is not LangId rightId)
        {
            new ThisExpression().Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            return local.InClassEnv!;
        }

        // 优先从 FieldVar 中查找字段（支持 TypeBuilder）
        if (local.FieldVar.TryGetValue(rightId.IdName, out var fieldInfo))
        {
            // 找到了字段
        }
        // 如果 FieldVar 中没有，尝试从当前类型或父类中获取
        else if (local.InClassEnv is TypeBuilder classTypeBuilder)
        {
            // 对于 TypeBuilder，尝试从基类中查找字段
            var baseType = classTypeBuilder.BaseType;
            while (baseType is not null && baseType != typeof(object))
            {
                fieldInfo = baseType.GetField(rightId.IdName,
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
                if (fieldInfo is not null) break;
                baseType = baseType.BaseType;
            }
        }
        else
        {
            // 对于已创建的类型，直接获取字段
            fieldInfo = local.InClassEnv!.GetField(rightId.IdName,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
        }

        if (fieldInfo is not null)
        {
            if (fieldInfo.IsStatic)
            {
                ilGenerator.Emit(OpCodes.Ldsfld, fieldInfo);
                return fieldInfo.FieldType;
            }

            new ThisExpression().Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // DynamicMethod 中不能直接引用尚未完成 TypeBuilder 的 FieldBuilder。
            // 捕获 this 的 lambda 在类创建后运行，改由运行期反射读取该字段。
            if (fieldInfo is FieldBuilder && local.TryGetCapturedLocal("this", out _))
            {
                ilGenerator.Emit(OpCodes.Ldstr, rightId.IdName);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(DotOperatorILHelper).GetMethod(nameof(GetDynamicObjectProperty))!);
                if (fieldInfo.FieldType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, fieldInfo.FieldType);
                }
                else if (fieldInfo.FieldType != typeof(object))
                {
                    ilGenerator.Emit(OpCodes.Castclass, fieldInfo.FieldType);
                }

                return fieldInfo.FieldType;
            }

            ilGenerator.Emit(OpCodes.Ldfld, fieldInfo);
            return fieldInfo.FieldType;
        }

        var thisPropGetter = FindSyntheticPropertyAccessor(local.InClassEnv, rightId.IdName, isWrite: false, local, out _);
        if (thisPropGetter is not null)
        {
            EnsureSyntheticAccessorAccessible(thisPropGetter, local.InClassEnv, local, rightId.IdName, rightId.Position);
            new ThisExpression().Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(thisPropGetter.IsStatic || thisPropGetter is System.Reflection.Emit.MethodBuilder ? OpCodes.Call : OpCodes.Callvirt, thisPropGetter);
            return GetSyntheticAccessorReturnType(thisPropGetter, local.InClassEnv, local);
        }

        new ThisExpression().Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 尝试查找属性（仅适用于已创建的类型）
        if (local.InClassEnv is not TypeBuilder)
        {
            var p = local.InClassEnv!.GetProperty(rightId.IdName);
            if (p is not null && p.GetGetMethod() is not null)
            {
                ilGenerator.Emit(OpCodes.Call, p.GetGetMethod()!);
                return p.PropertyType;
            }
        }

        // 如果没有找到字段或属性，返回typeof(object)
        return typeof(object);
    }

    /// <summary>
    /// 解析 <c>GenericClass&lt;T&gt;</c> 这类类型引用对应的「静态外壳」类型。
    /// </summary>
    /// <remarks>
    /// 泛型类的静态成员属于未特化的类本身：IL 在声明泛型类时会为它生成只含静态成员的
    /// 同名类型（见 <c>CompilerVisitor.TryDefineGenericStaticShell</c>），特化类型复用其中的静态字段。
    /// 因此 <c>Holder&lt;int&gt;.count</c> 这类访问要回到外壳类型上找字段。
    /// </remarks>
    internal static Type? TryResolveGenericStaticShell(GenericInstanceExpression node, LocalManager local)
    {
        if (node.BaseExpression is LangId baseId &&
            local.GenericClasses.ContainsKey(baseId.IdName) &&
            local.ClassVar.TryGetValue(baseId.IdName, out var shellType))
        {
            return shellType;
        }

        return null;
    }

    /// <summary>
    /// 生成实例方法调用的IL代码
    /// </summary>
    internal static Type GenerateInstanceMethodCall(
        LangExpression? left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Operation operation)
    {
        if (Old8Lang.Execution.CallSpreadRuntime.HasSpread(instance.Ids))
        {
            var spreadType = TryEmitSpreadInstanceMethodCall(left, instance, ilGenerator, local, leftType, operation);
            if (spreadType is not null)
                return spreadType;
        }

        if (TryResolveModuleQualifiedClass(left, local, out var moduleClassType, out _) &&
            moduleClassType is not null)
        {
            if (TryEmitUserStaticMethodCall(moduleClassType, instance, ilGenerator, local) is { } qualifiedResult)
                return EmitModuleAliasValueType(ilGenerator, qualifiedResult);
        }

        // 静态类命名参数：按统一形参名表（Runtime 的 StaticClassNamedArguments）把
        // 「位置实参 + 命名实参」重排成按形参顺序的位置实参，供下方各分支按序取值。
        if (left is LangId staticClassId && StaticClassNamedArguments.IsStaticClass(staticClassId.IdName))
        {
            instance = StaticClassNamedArguments.ReorderInstance(staticClassId.IdName, instance);
        }

        if (left is LangId { IdName: var timeClass } && TimeValueRuntime.IsStaticClass(timeClass))
        {
            var call = StaticClassNamedArguments.ReorderInstance(timeClass, instance);
            ilGenerator.Emit(OpCodes.Ldstr, timeClass);
            ilGenerator.Emit(OpCodes.Ldstr, call.Id.IdName);
            ilGenerator.Emit(OpCodes.Ldc_I4, call.Ids.Count);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            for (var index = 0; index < call.Ids.Count; index++)
            {
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4, index);
                call.Ids[index].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                var argumentType = call.Ids[index].Accept(new TypeInferenceVisitor(local));
                if (argumentType is { IsValueType: true })
                    ilGenerator.Emit(OpCodes.Box, argumentType);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }
            ilGenerator.Emit(OpCodes.Ldc_I4, call.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, call.Position.Column);
            ilGenerator.Emit(OpCodes.Ldstr, call.Position.FileName ?? string.Empty);
            ilGenerator.Emit(OpCodes.Call,
                typeof(TimeValueRuntime).GetMethod(nameof(TimeValueRuntime.InvokeStaticForIl))!);
            return typeof(object);
        }

        // Task.Factory.StartNew(...)：解释器/虚拟机里 Task.Factory 是 TaskFactory 对象，
        // StartNew 的语义与 Task.Run 一致（在线程池上执行语言函数值）。
        // IL 没有 TaskFactory 值对象：若按 CLR 反射分派会落到 StartNew(Action) 得到无结果的 Task，
        // 后续 .Result 取不到语言值。这里直接按 Task.Run 发射，并按共享形参表重排命名实参。
        if (IsTaskFactoryReceiver(left) && instance.Id.IdName == "StartNew")
        {
            var call = StaticClassNamedArguments.ReorderInstance("Task.Factory", instance);
            if (call.Ids.Count is < 1 or > 2)
            {
                throw new ArgumentError(call.Position,
                    $"StartNew 期望 1-2 个参数,但提供了 {call.Ids.Count} 个");
            }

            // 第二个实参（TaskScheduler）与解释器/虚拟机一致：求值后按类型校验，通过则忽略，
            // 非 TaskScheduler 在运行期抛 TYPE_ERROR（此前 IL 直接丢弃任意类型）。
            for (var i = 1; i < call.Ids.Count; i++)
            {
                EmitTaskSchedulerArgumentCheck(call.Ids[i], ilGenerator, local);
            }

            return GenerateTaskStartNew(new Instance(call.Id, [call.Ids[0]], call.Position),
                ilGenerator, local);
        }

        // TaskFactory 值对象上的 StartNew（f <- Task.Factory; f.StartNew(...)）：
        // 解释器由 TaskFactoryClassLangValue.Dot 承接；IL 没有对应的实例方法表项，
        // 这里与上面的静态链式调用同语义发射（求值接收者保留副作用后丢弃）。
        if (leftType == typeof(TaskFactoryClassLangValue) && instance.Id.IdName == "StartNew")
        {
            var call = StaticClassNamedArguments.ReorderInstance("Task.Factory", instance);
            if (call.Ids.Count is < 1 or > 2)
            {
                throw new ArgumentError(call.Position,
                    $"StartNew 期望 1-2 个参数,但提供了 {call.Ids.Count} 个");
            }

            left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(OpCodes.Pop);

            for (var i = 1; i < call.Ids.Count; i++)
            {
                EmitTaskSchedulerArgumentCheck(call.Ids[i], ilGenerator, local);
            }

            return GenerateTaskStartNew(new Instance(call.Id, [call.Ids[0]], call.Position),
                ilGenerator, local);
        }

        // 特殊处理Assert静态方法调用
        if (left is LangId { IdName: "Assert" })
        {
            return GenerateAssertMethodCall(instance, ilGenerator, local, operation);
        }

        // 特殊处理Task静态方法调用
        if (left is LangId { IdName: "Task" })
        {
            return GenerateTaskStaticMethodCall(instance, ilGenerator, local);
        }

        // TestRunner 的静态方法按语言值分派（接收者是 TestRunnerClassLangValue 单例），
        // 不能走「把类名当 CLR 类型反射」的通用路径，否则运行期报 RuntimeType 找不到方法。
        if (left is LangId { IdName: "TestRunner" })
        {
            return GenerateTestRunnerStaticMethodCall(instance, ilGenerator, local, operation);
        }

        // 尝试使用StaticClassCompiler处理全局静态类方法调用
        if (left is LangId leftId && StaticClassCompiler.IsSupportedStaticClass(leftId.IdName))
        {
            var methodName = instance.Id.IdName;
            if (StaticClassCompiler.TryCompileStaticMethodCall(
                    leftId.IdName, methodName, instance, ilGenerator, local, out var returnType))
            {
                return returnType!;
            }

            // 如果StaticClassCompiler无法处理这个方法，抛出更有用的错误
            throw new InvalidOperationError(operation, $"方法 '{methodName}' 不支持",
                $"静态类 '{leftId.IdName}' 不支持方法 '{methodName}'。请检查方法名是否正确。");
        }

        // super.method(...) 必须以非虚调用直接绑定到父类实现。若按普通实例方法
        // 进行运行期分派，接收者仍是子类实例，重写的 init/method 会再次进入自身，
        // 例如 Child.init() 中的 super.init() 会无限递归。
        if (left is SuperExpression)
        {
            return GenerateSuperInstanceMethodCall(instance, ilGenerator, local, operation);
        }

        // Lock(value) 在 IL 中保留为 CLR 锁对象；其读取和写入必须经由
        // 原子桥接方法，不能走解释器实例方法注册表。
        if (leftType == typeof(LockedVariableLangValue))
        {
            return GenerateLockedVariableMethodCall(left!, instance, ilGenerator, local, operation);
        }

        // 语言层 GetType() 统一返回语言类型值（等价 TypeOf），不能落到 CLR 的
        // object.GetType()：那会在 IL 模式泄漏 Int32 / List`1 这类宿主类型名。
        if (left is not null && TryEmitLanguageGetTypeCall(left, instance, ilGenerator, local, leftType))
        {
            return typeof(TypeLangValue);
        }

        // 在类定义尚未 CreateType 时，TypeBuilder 无法可靠地枚举当前类正在
        // 构造的方法。对 this 的调用先按签名从父类解析；使用 Callvirt 保留
        // 同签名重写的动态分派，也支持 this.init(...) 和受保护父类方法。
        if (left is ThisExpression or LangId { IdName: "this" } &&
            local.InClassEnv is TypeBuilder buildingType &&
            buildingType.BaseType is { } baseType && baseType != typeof(object))
        {
            var argumentTypes = instance.Ids
                .Select(argument => argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object))
                .ToArray();
            var baseMethod = baseType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(candidate => candidate.Name == instance.Id.IdName)
                .FirstOrDefault(candidate => ParametersMatch(candidate.GetParameters(), argumentTypes));
            if (baseMethod is not null)
            {
                new ThisExpression().Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                foreach (var argument in instance.Ids)
                {
                    argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                }

                ilGenerator.Emit(OpCodes.Callvirt, baseMethod);
                return baseMethod.ReturnType;
            }
        }

        // 用户定义类的静态方法需要直接从类型调用，不能把类名当作局部变量加载。
        // 只对用户类（LangObject 子类）与裸泛型类名尝试：内置值类型的接收者（int/string 等）
        // 若也走这里，会把 object.Equals(object, object) 这类 CLR 静态方法当成
        // 用户静态方法命中，导致 `i.Equals(x, y)` 的多余实参被静默接受。
        // 裸泛型类名的接收者静态类型是 object（默认特化在下方解析），需按类模板名放行。
        if ((left is LangId || left is GenericInstanceExpression { IsFunctionCall: false }) &&
            (IsUserClassReceiver(leftType) || IsBareGenericClassName(left, local)))
        {
            // 泛型类原名作静态接收者（Counter.bump()）：外壳类型只承载静态字段，
            // 其静态方法体在未特化上下文中引用 Counter<T> 会生成无效 IL；可执行的
            // 静态方法只存在于具体特化上。裁决为「默认 object 特化」：全部类型参数
            // 取 object，与解释器（类原名模板）和 VM（默认特化）一样落到共享的静态
            // 存储；不做任何实参类型推断。显式形式 Counter<int>.bump() 不经过这里
            // （左操作数是 GenericInstanceExpression，leftType 已是特化类型）。
            var defaultGenericOwner = left is LangId genericOwner
                ? TryResolveDefaultGenericSpecialization(genericOwner, local, leftType)
                : null;

            if (defaultGenericOwner is not null &&
                TryEmitUserStaticMethodCall(defaultGenericOwner, instance, ilGenerator, local) is { } defaultValueResult)
            {
                return defaultValueResult;
            }

            // 非泛型类的静态方法，或泛型类名解析不到默认特化时，按已解析类型处理。
            if (leftType is not null && leftType != defaultGenericOwner &&
                TryEmitUserStaticMethodCall(leftType, instance, ilGenerator, local) is { } staticResult)
            {
                return staticResult;
            }
        }

        // 普通实例方法调用
        return GenerateRegularInstanceMethodCall(left, instance, ilGenerator, local, leftType, operation);
    }

    /// <summary>
    /// 判断接收者静态类型是否可能承载用户类静态方法（LangObject 子类或类体内的 TypeBuilder）。
    /// </summary>
    private static bool IsUserClassReceiver(Type? receiverType) =>
        receiverType is TypeBuilder || (receiverType is not null && typeof(LangObject).IsAssignableFrom(receiverType));

    /// <summary>
    /// 裸泛型类名（<c>Counter.bump()</c>）的接收者静态类型是 object，
    /// 需按编译器登记的类模板名识别，与内置值类型的同名方法区分开。
    /// </summary>
    private static bool IsBareGenericClassName(LangExpression left, LocalManager local) =>
        left is LangId classId && local.GenericClasses.ContainsKey(classId.IdName);

    /// <summary>
    /// 发射语言层 <c>GetType()</c>：把接收者包装后调用 <see cref="ReflectionHelper.TypeOf"/>，
    /// 返回与全局 <c>TypeOf</c> 相同的语言类型值。
    /// </summary>
    /// <remarks>
    /// 覆盖所有静态类型（基本类型、集合、<c>object</c>、用户类实例），避免落入
    /// CLR <see cref="object.GetType"/> 而泄漏 <c>Int32</c> / <c>List`1</c> 等宿主类型名。
    /// 用户类自己声明了 <c>GetType()</c> 时保留用户方法。
    /// </remarks>
    private static bool TryEmitLanguageGetTypeCall(
        LangExpression left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType)
    {
        if (instance.Id.IdName != "GetType" || instance.Ids.Count != 0 || instance.NamedArgs.Count > 0 ||
            !ShouldEmitLanguageGetType(leftType, local))
        {
            return false;
        }

        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        if (leftType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, leftType);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(ReflectionHelper).GetMethod(nameof(ReflectionHelper.TypeOf))!);
        return true;
    }

    /// <summary>
    /// 判断无参 <c>GetType()</c> 是否按语言语义发射（用户类显式声明同名方法时不拦截）。
    /// </summary>
    private static bool ShouldEmitLanguageGetType(Type? leftType, LocalManager local)
    {
        // 类定义尚未 CreateType：只能查预登记的方法/父类方法。
        // 注意：基类链最终是 LangObject，其 GetMethods() 会带上继承自 System.Object 的
        // GetType；那个 CLR 方法不构成用户声明，不能挡住这里的语言语义。
        if (leftType is TypeBuilder buildingType)
        {
            if (!local.TryResolveBuildingMethod(buildingType, "GetType", 0, null, null,
                    out var pendingMethod, out var completedBaseMethod))
            {
                return true;
            }

            return pendingMethod is null &&
                   (completedBaseMethod is null || completedBaseMethod.DeclaringType == typeof(object));
        }

        if (leftType is not null && typeof(LangObject).IsAssignableFrom(leftType))
        {
            // 排除 System.Object 继承来的 GetType，只保留用户类自身或语言父类的声明。
            return !leftType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Any(method => method.Name == "GetType" &&
                               method.GetParameters().Length == 0 &&
                               method.DeclaringType != typeof(object));
        }

        return true;
    }

    /// <summary>
    /// 在给定类型上按「命名实参重排 → 精确签名匹配 → 默认值补全」的顺序解析并发射静态方法调用。
    /// </summary>
    /// <returns>已发射调用时返回返回类型；该类型上不存在匹配的静态方法时返回 null，交由后续分支处理。</returns>
    private static Type? TryEmitUserStaticMethodCall(
        Type ownerType,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        // 类体尚未 CreateType 时无法反射枚举方法（TypeBuilder.GetMethods 抛 NotSupportedException）。
        // 交回 GenerateRegularInstanceMethodCall 的 TypeBuilder 分支，按预登记的 MethodBuilder 发射调用。
        if (ownerType is TypeBuilder tb && !tb.IsCreated())
        {
            return null;
        }

        var staticMethods = ownerType
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(candidate => candidate.Name == instance.Id.IdName)
            .ToArray();

        // 命名实参必须先按形参名重排；普通实参走精确匹配，匹配不到再看默认值登记。
        if (instance.NamedArgs is { Count: > 0 })
        {
            var namedResolution = ResolveCallWithDefaults(ownerType, instance, local, isStatic: true);
            if (namedResolution is not null)
            {
                var (namedMethod, namedArguments, namedTypes) = namedResolution.Value;
                return EmitCheckedStaticMethodCall(
                    namedMethod, namedArguments, namedTypes, ilGenerator, local, instance.Position);
            }
        }

        var argumentTypes = instance.Ids
            .Select(argument => argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object))
            .ToArray();
        var staticMethod = staticMethods
            .FirstOrDefault(candidate => ParametersMatch(candidate.GetParameters(), argumentTypes));

        // 省略了带默认值的尾部实参：按类定义时的默认值表达式补全。
        if (staticMethod is null && instance.NamedArgs.Count == 0)
        {
            var defaultResolution = ResolveCallWithDefaults(ownerType, instance, local, isStatic: true);
            if (defaultResolution is not null)
            {
                var (defaultMethod, defaultArguments, defaultTypes) = defaultResolution.Value;
                return EmitCheckedStaticMethodCall(
                    defaultMethod, defaultArguments, defaultTypes, ilGenerator, local, instance.Position);
            }
        }

        if (staticMethod is null)
        {
            // 同名同元数的静态方法存在但实参静态类型不匹配：不能回落成实例调用
            // （那会把新构造的接收者留在栈上，生成无效 IL）。改为发射带运行期校验的调用，
            // 让语言层 try/catch 能捕获与其他模式一致的 TYPE_ERROR。
            if (instance.NamedArgs.Count == 0)
            {
                staticMethod = staticMethods
                    .FirstOrDefault(candidate => candidate.GetParameters().Length == instance.Ids.Count);
                if (staticMethod is not null)
                {
                    return EmitCheckedStaticMethodCall(
                        staticMethod, instance.Ids.ToArray(), argumentTypes.ToList(),
                        ilGenerator, local, instance.Position);
                }
            }

            return null;
        }

        return EmitCheckedStaticMethodCall(
            staticMethod, instance.Ids.ToArray(), argumentTypes.ToList(), ilGenerator, local, instance.Position);
    }

    private static Type EmitCheckedStaticMethodCall(
        MethodInfo method,
        LangExpression[] arguments,
        List<Type> argumentTypes,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        var parameters = method.GetParameters();
        var locals = new LocalBuilder[arguments.Length];
        var stackTypes = new Type[arguments.Length];
        for (var i = 0; i < arguments.Length; i++)
        {
            var argumentType = i < argumentTypes.Count ? argumentTypes[i] ?? typeof(object) : typeof(object);
            stackTypes[i] = argumentType;
            arguments[i].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            locals[i] = ilGenerator.DeclareLocal(argumentType);
            ilGenerator.Emit(OpCodes.Stloc, locals[i]);
        }

        for (var i = 0; i < arguments.Length && i < parameters.Length; i++)
        {
            EmitStaticMethodArgument(
                locals[i], stackTypes[i], parameters[i].ParameterType,
                parameters[i].Name ?? $"参数{i}", position, ilGenerator);
        }

        ilGenerator.Emit(OpCodes.Call, method);
        return method.ReturnType;
    }

    private static void EmitStaticMethodArgument(
        LocalBuilder local,
        Type argumentType,
        Type parameterType,
        string parameterName,
        SourcePosition position,
        ILGenerator ilGenerator)
    {
        var isCompatibleWithoutCheck =
            parameterType == typeof(object) ||
            parameterType == argumentType ||
            (argumentType != typeof(object) && parameterType.IsAssignableFrom(argumentType));

        if (isCompatibleWithoutCheck)
        {
            ilGenerator.Emit(OpCodes.Ldloc, local);
            if (argumentType.IsValueType && !parameterType.IsValueType)
                ilGenerator.Emit(OpCodes.Box, argumentType);
            else if (parameterType == typeof(object) && argumentType.IsValueType)
                ilGenerator.Emit(OpCodes.Box, argumentType);
            return;
        }

        ilGenerator.Emit(OpCodes.Ldloc, local);
        if (argumentType.IsValueType)
            ilGenerator.Emit(OpCodes.Box, argumentType);
        ilGenerator.Emit(OpCodes.Ldtoken, parameterType);
        ilGenerator.Emit(OpCodes.Call,
            typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle), [typeof(RuntimeTypeHandle)])!);
        ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(parameterType));
        ilGenerator.Emit(OpCodes.Ldstr, parameterName);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ValidateStaticMethodArgument))!);
        if (parameterType.IsValueType)
            ilGenerator.Emit(OpCodes.Unbox_Any, parameterType);
        else if (parameterType != typeof(object))
            ilGenerator.Emit(OpCodes.Castclass, parameterType);
    }

    /// <summary>
    /// 把「泛型类原名」解析为默认 object 特化，供 <c>Counter.bump()</c> 这类裸类名静态调用使用。
    /// </summary>
    /// <param name="classId">裸类名节点</param>
    /// <param name="local">局部管理器</param>
    /// <param name="currentType">调用方已解析出的类型（外壳类型）；与默认特化相同则不重复解析</param>
    /// <returns>默认特化类型；名字不是泛型类或与 <paramref name="currentType"/> 相同时返回 null</returns>
    internal static Type? TryResolveDefaultGenericSpecialization(LangId classId, LocalManager local, Type? currentType)
    {
        if (!local.GenericClasses.TryGetValue(classId.IdName, out var template) ||
            template.GenericParameters is not { Count: > 0 } parameters)
        {
            return null;
        }

        var mapping = new Dictionary<string, Type>(parameters.Count);
        foreach (var parameter in parameters)
        {
            mapping[parameter.Name] = typeof(object);
        }

        Type specialization;
        try
        {
            specialization = GenericClassSpecializer.CreateSpecialization(template, mapping, local);
        }
        catch (Exception exception) when (exception is ArgumentException or TypeError)
        {
            // 例如 T : struct 的约束不接受 object 默认特化：给出可读错误并要求显式类型实参，
            // 而不是生成无效 IL 后在运行期报 RUNTIME_ERROR。约束验证器抛的是 TypeError。
            throw new CompilerException(
                $"泛型类 '{classId.IdName}' 的泛型约束不接受默认 object 特化；" +
                $"请显式写出类型实参，例如 {classId.IdName}<int>.方法(...)（{exception.Message}）",
                classId.Position);
        }

        return specialization == currentType ? null : specialization;
    }

    /// <summary>
    /// 生成直接调用父类实例方法的 IL，绕开 CLR 虚分派以实现语言层 <c>super</c> 语义。
    /// </summary>
    internal static Type GenerateSuperInstanceMethodCall(
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Operation operation)
    {
        var currentType = local.InClassEnv;
        if (currentType is null)
        {
            // 类外使用 super 属于结构性错误（拿不到当前类名），仍在编译期拒绝。
            throw new InvalidOperationError(operation, "super 只能在具有父类的实例方法中使用");
        }

        var parentType = currentType.BaseType;
        if (parentType is null || parentType == typeof(object) || parentType == typeof(LangObject))
        {
            // 类没有父类：与解释器/VM 一致，在调用点抛运行期 INVALID_OPERATION_ERROR
            // （消息带当前类语言名），而不是让编译期异常绕过语言层 try/catch。
            ilGenerator.Emit(OpCodes.Ldstr, ResolveLanguageClassName(currentType, local));
            ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Column);
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowNoParentClass))!);
            return typeof(object);
        }

        var argumentTypes = instance.Ids
            .Select(argument => argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object))
            .ToArray();

        // super.父类名(...) 与 super.init(...) 在解释器里都映射到父类构造：
        // 先查 init，只有该名字完全缺席时才退回「与父类同名」的旧式构造方法。
        var callName = instance.Id.IdName;
        var parentLanguageName = ResolveLanguageClassName(parentType, local);

        if ((callName == "init" || callName == parentLanguageName) &&
            BusinessErrorRuntime.TryGetInfo(currentType, out var currentBusinessInfo) &&
            currentBusinessInfo.Parent is not { HasExplicitInit: true })
        {
            EmitBusinessBaseInitSuperCall(instance, ilGenerator, local);
            return typeof(void);
        }

        var lookupNames = callName == "init" || callName == parentLanguageName
            ? new[] { "init", parentLanguageName }
            : [callName];

        foreach (var lookupName in lookupNames)
        {
            var named = parentType
                .GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(candidate => candidate.Name == lookupName)
                .ToArray();
            if (named.Length == 0)
            {
                continue;
            }

            if (instance.NamedArgs is { Count: > 0 } namedArgs)
            {
                // 命名实参：与解释器的 super 调用一致，按父类形参名重排并做
                // 重复/未知/位置冲突/缺失校验，错误在调用点以 ARGUMENT_ERROR 抛出。
                if (!TryResolveSuperNamedArguments(named, namedArgs, instance, local, parentType,
                        out var namedMethod, out var orderedArguments, out var namedFailure))
                {
                    EmitSuperArgumentFailure(ilGenerator, namedFailure!.Value.Message,
                        namedFailure.Value.Position);
                    return typeof(object);
                }

                var reorderedTypes = orderedArguments
                    .Select(argument => argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object))
                    .ToArray();
                if (TryFindParameterTypeMismatch(namedMethod!, reorderedTypes,
                        out var expectedType, out var actualType, out var parameterName))
                {
                    ilGenerator.Emit(OpCodes.Ldstr, expectedType);
                    ilGenerator.Emit(OpCodes.Ldstr, actualType);
                    ilGenerator.Emit(OpCodes.Ldstr, parameterName);
                    ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Line);
                    ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Column);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowParameterMismatchAt))!);
                    return typeof(object);
                }

                ilGenerator.Emit(OpCodes.Ldarg_0);
                foreach (var argument in orderedArguments)
                {
                    argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                }

                ilGenerator.Emit(OpCodes.Call, namedMethod!);
                return namedMethod!.ReturnType;
            }

            var method = named.FirstOrDefault(candidate =>
                ParametersMatch(candidate.GetParameters(), argumentTypes));
            if (method is null)
            {
                // 方法名存在但没有匹配签名：与解释器一致按实参问题抛运行期错误，
                // 不再误报 METHOD_NOT_FOUND_ERROR。
                EmitSuperArgumentError(ilGenerator, named, argumentTypes, instance);
                return typeof(object);
            }

            ilGenerator.Emit(OpCodes.Ldarg_0);
            foreach (var argument in instance.Ids)
            {
                argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            }

            ilGenerator.Emit(OpCodes.Call, method);
            return method.ReturnType;
        }

        // 父类（含 CLR 继承链上的祖先）没有目标方法名：与解释器/VM 一样在调用点
        // 抛可被语言 try/catch 捕获的 METHOD_NOT_FOUND_ERROR。若继续在编译期
        // 中断，异常会绕过语言层的 catch，三模式契约不可对齐。
        ilGenerator.Emit(OpCodes.Ldstr, parentLanguageName);
        ilGenerator.Emit(OpCodes.Ldstr, callName);
        ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Column);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowMethodNotFound))!);
        return typeof(object);
    }

    private static void EmitBusinessBaseInitSuperCall(Instance instance, ILGenerator ilGenerator,
        LocalManager local)
    {
        ilGenerator.Emit(OpCodes.Ldarg_0);

        ilGenerator.Emit(OpCodes.Ldc_I4, instance.Ids.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < instance.Ids.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            var argument = instance.Ids[index];
            argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = argument.Accept(new TypeInferenceVisitor(local));
            if (argumentType is { IsValueType: true })
                ilGenerator.Emit(OpCodes.Box, argumentType);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var namedArguments = instance.NamedArgs ?? [];
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArguments.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        for (var index = 0; index < namedArguments.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            ilGenerator.Emit(OpCodes.Ldstr, namedArguments[index].Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Ldc_I4, namedArguments.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < namedArguments.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            var argument = namedArguments[index].Value;
            argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = argument.Accept(new TypeInferenceVisitor(local));
            if (argumentType is { IsValueType: true })
                ilGenerator.Emit(OpCodes.Box, argumentType);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Column);
        ilGenerator.Emit(OpCodes.Ldstr, instance.Position.FileName ?? string.Empty);
        ilGenerator.Emit(OpCodes.Call,
            typeof(BusinessErrorRuntime).GetMethod(
                nameof(BusinessErrorRuntime.InitializeBusinessBaseFromArgs))!);
    }

    /// <summary>
    /// 按父类形参名重排 <c>super.method(...)</c> 的位置实参与命名实参。
    /// </summary>
    /// <remarks>
    /// 校验顺序与措辞对齐解释器的 <c>ReorderArgumentsWithNamedParameters</c>：
    /// 先查重复命名，再查位置实参溢出，再逐个命名参数查未知/与位置实参冲突，
    /// 最后用类方法默认值登记补全缺位；补不出来就是必需参数缺失。
    /// </remarks>
    private static bool TryResolveSuperNamedArguments(
        MethodInfo[] candidates,
        List<NamedArgument> namedArgs,
        Instance instance,
        LocalManager local,
        Type parentType,
        out MethodInfo? method,
        out List<LangExpression> orderedArguments,
        out (string Message, SourcePosition Position)? failure)
    {
        method = null;
        orderedArguments = [];
        failure = null;

        var positional = instance.Ids;
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var namedArg in namedArgs)
        {
            if (!seenNames.Add(namedArg.Name))
            {
                failure = ($"命名参数 '{namedArg.Name}' 重复指定", namedArg.Position);
                return false;
            }
        }

        // 选重载口径同解释器：优先所有命名参数名都能落到的重载，
        // 其次是「位置+命名」总数正好相等的重载，最后退回第一个同名方法。
        var candidate = candidates.FirstOrDefault(candidateMethod =>
                            {
                                var parameters = candidateMethod.GetParameters();
                                return namedArgs.All(namedArg =>
                                    parameters.Any(parameter => parameter.Name == namedArg.Name));
                            })
                        ?? candidates.FirstOrDefault(candidateMethod =>
                            candidateMethod.GetParameters().Length == positional.Count + namedArgs.Count)
                        ?? candidates[0];

        var parameterInfos = candidate.GetParameters();
        if (positional.Count > parameterInfos.Length)
        {
            failure = (
                $"函数 '{candidate.Name}' 期望最多 {parameterInfos.Length} 个参数，但位置参数提供了 {positional.Count} 个",
                instance.Position);
            return false;
        }

        var slots = new LangExpression?[parameterInfos.Length];
        for (var i = 0; i < positional.Count; i++)
        {
            slots[i] = positional[i];
        }

        foreach (var namedArg in namedArgs)
        {
            var index = Array.FindIndex(parameterInfos, parameter => parameter.Name == namedArg.Name);
            if (index < 0)
            {
                failure = ($"函数 '{candidate.Name}' 没有名为 '{namedArg.Name}' 的参数",
                    namedArg.Position);
                return false;
            }

            if (slots[index] is not null)
            {
                failure = ($"参数 '{namedArg.Name}' 已经通过位置参数提供，不能重复指定",
                    namedArg.Position);
                return false;
            }

            slots[index] = namedArg.Value;
        }

        local.TryGetClassMethodDefaults(parentType, candidate.Name, parameterInfos.Length, out var defaults);
        for (var i = 0; i < parameterInfos.Length; i++)
        {
            slots[i] ??= defaults is not null && i < defaults.Length ? defaults[i] : null;
            if (slots[i] is null)
            {
                failure = (
                    $"函数 '{candidate.Name}' 的必需参数 '{parameterInfos[i].Name ?? $"参数{i}"}' (第{i + 1}个参数) 未提供值",
                    instance.Position);
                return false;
            }
        }

        method = candidate;
        orderedArguments = slots.Select(slot => slot!).ToList();
        return true;
    }

    /// <summary>在调用点发射可被语言 try/catch 捕获的 ARGUMENT_ERROR。</summary>
    private static void EmitSuperArgumentFailure(
        ILGenerator ilGenerator,
        string message,
        SourcePosition position)
    {
        ilGenerator.Emit(OpCodes.Ldstr, message);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowArgument))!);
    }

    /// <summary>
    /// 父类中存在目标方法名但没有匹配签名时，在调用点发射运行期错误桩。
    /// </summary>
    /// <remarks>
    /// 元数不匹配按解释器的 ARGUMENT_ERROR 措辞（多一个/少几个实参）；
    /// 元数相同但类型不符时解释器只按实参个数选重载、再在形参校验抛 TYPE_ERROR，
    /// 因此这里同样发射 TYPE_ERROR，保持三模式错误码一致。
    /// </remarks>
    private static void EmitSuperArgumentError(
        ILGenerator ilGenerator,
        MethodInfo[] candidates,
        Type[] argumentTypes,
        Instance instance)
    {
        var provided = argumentTypes.Length;

        var sameArity = candidates.FirstOrDefault(candidate => candidate.GetParameters().Length == provided);
        if (sameArity is not null &&
            TryFindParameterTypeMismatch(sameArity, argumentTypes, out var expected, out var actual, out var parameterName))
        {
            ilGenerator.Emit(OpCodes.Ldstr, expected);
            ilGenerator.Emit(OpCodes.Ldstr, actual);
            ilGenerator.Emit(OpCodes.Ldstr, parameterName);
            ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Column);
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowParameterMismatchAt))!);
            return;
        }

        var methodName = candidates[0].Name;
        var acceptsMore = candidates
            .Where(candidate => candidate.GetParameters().Length > provided)
            .OrderBy(candidate => candidate.GetParameters().Length)
            .FirstOrDefault();
        var message = acceptsMore is not null
            ? $"函数 '{methodName}' 的参数 '{acceptsMore.GetParameters()[provided].Name}' 缺少实参且没有默认值"
            : $"函数 '{methodName}' 期望最多 {candidates.Max(candidate => candidate.GetParameters().Length)} 个参数，但实际提供了 {provided} 个参数";

        ilGenerator.Emit(OpCodes.Ldstr, message);
        ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Column);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowArgument))!);
    }

    /// <summary>按 CLR 签名找出第一个类型不符的形参，用于构造 TYPE_ERROR 桩。</summary>
    private static bool TryFindParameterTypeMismatch(
        MethodInfo method,
        Type[] argumentTypes,
        out string expected,
        out string actual,
        out string parameterName)
    {
        var parameters = method.GetParameters();
        for (var i = 0; i < parameters.Length && i < argumentTypes.Length; i++)
        {
            var parameterType = parameters[i].ParameterType;
            var argumentType = argumentTypes[i];
            if (parameterType == argumentType ||
                argumentType == typeof(object) ||
                parameterType.IsAssignableFrom(argumentType))
            {
                continue;
            }

            expected = IlTypeErrors.TypeName(parameterType);
            actual = IlTypeErrors.TypeName(argumentType);
            parameterName = parameters[i].Name ?? $"参数{i}";
            return true;
        }

        expected = string.Empty;
        actual = string.Empty;
        parameterName = string.Empty;
        return false;
    }

    /// <summary>
    /// 把已创建的 CLR 类型反查成语言类名，用于运行期错误消息与解释器/VM 对齐；
    /// 反查不到（如内部生成的类型）时退回 CLR 名称。
    /// </summary>
    private static string ResolveLanguageClassName(Type type, LocalManager local)
    {
        foreach (var (name, classType) in local.ClassVar)
        {
            if (ReferenceEquals(classType, type))
            {
                return name;
            }
        }

        return type.Name;
    }

    internal static bool ParametersMatch(ParameterInfo[] parameters, Type[] argumentTypes)
    {
        if (parameters.Length != argumentTypes.Length)
        {
            return false;
        }

        return parameters.Zip(argumentTypes).All(pair =>
            pair.First.ParameterType == pair.Second ||
            pair.First.ParameterType.IsAssignableFrom(pair.Second) ||
            pair.Second == typeof(object));
    }

    /// <summary>
    /// 按类定义时登记的默认值表达式解析可省略尾部实参或带命名实参的类方法调用。
    /// 返回按形参顺序排好的完整实参列表；找不到可用重载时返回 null。
    /// </summary>
    private static (MethodInfo Method, LangExpression[] Arguments, List<Type> ArgumentTypes)?
        ResolveCallWithDefaults(Type targetType, Instance instance, LocalManager local, bool isStatic)
    {
        // CreateType 之前无法可靠枚举方法；类体内调用仍走预登记方法表。
        if (targetType is TypeBuilder)
        {
            return null;
        }

        var positional = instance.Ids;
        var named = instance.NamedArgs;
        var providedCount = positional.Count + named.Count;
        var flags = BindingFlags.Public | (isStatic ? BindingFlags.Static | BindingFlags.FlattenHierarchy : BindingFlags.Instance);

        foreach (var candidate in targetType.GetMethods(flags))
        {
            if (candidate.Name != instance.Id.IdName)
            {
                continue;
            }

            var parameters = candidate.GetParameters();
            if (parameters.Length < providedCount)
            {
                continue;
            }

            if (!local.TryGetClassMethodDefaults(targetType, instance.Id.IdName, parameters.Length,
                    out var defaults))
            {
                continue;
            }

            var slots = new LangExpression?[parameters.Length];
            for (var i = 0; i < positional.Count; i++)
            {
                slots[i] = positional[i];
            }

            var orderValid = true;
            foreach (var namedArg in named)
            {
                var index = Array.FindIndex(parameters, parameter => parameter.Name == namedArg.Name);
                if (index < 0 || slots[index] is not null)
                {
                    orderValid = false;
                    break;
                }

                slots[index] = namedArg.Value;
            }

            if (!orderValid)
            {
                continue;
            }

            var complete = true;
            for (var i = 0; i < parameters.Length; i++)
            {
                slots[i] ??= defaults[i];
                if (slots[i] is null)
                {
                    complete = false;
                    break;
                }
            }

            if (!complete)
            {
                continue;
            }

            var arguments = slots.Select(slot => slot!).ToArray();
            var argumentTypes = new List<Type>(arguments.Length);
            for (var i = 0; i < arguments.Length; i++)
            {
                var argumentType = arguments[i].Accept(new TypeInferenceVisitor(local)) ?? typeof(object);

                // 显式提供的实参必须能落到对应形参；尾部默认值在调用点求值，不做静态过滤。
                if (i < positional.Count &&
                    parameters[i].ParameterType != typeof(object) &&
                    argumentType != typeof(object) &&
                    !parameters[i].ParameterType.IsAssignableFrom(argumentType))
                {
                    complete = false;
                    break;
                }

                argumentTypes.Add(argumentType);
            }

            if (!complete)
            {
                continue;
            }

            return (candidate, arguments, argumentTypes);
        }

        return null;
    }

    /// <summary>
    /// 生成 Assert 静态方法调用的IL代码
    /// </summary>
    internal static Type GenerateAssertMethodCall(
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Operation operation)
    {
        // Assert静态方法调用，如Assert.True(condition)
        var methodName = instance.Id.IdName;

        // 映射方法名：支持 "True" 和 "AssertTrue" 两种形式
        var actualMethodName = methodName switch
        {
            "True" => "AssertTrue",
            "False" => "AssertFalse",
            "Equal" => "AssertEqual",
            "NotEqual" => "AssertNotEqual",
            "Null" => "AssertNull",
            "NotNull" => "AssertNotNull",
            "Greater" => "AssertGreater",
            "GreaterOrEqual" => "AssertGreaterOrEqual",
            "Less" => "AssertLess",
            "LessOrEqual" => "AssertLessOrEqual",
            "Contains" => "AssertContains",
            "NotContains" => "AssertNotContains",
            "StartsWith" => "AssertStartsWith",
            "EndsWith" => "AssertEndsWith",
            "Matches" => "AssertMatches",
            "ContainsItem" => "AssertContainsItem",
            "NotContainsItem" => "AssertNotContainsItem",
            "Empty" => "AssertEmpty",
            "NotEmpty" => "AssertNotEmpty",
            "Length" => "AssertLength",
            "Throws" => "AssertThrows",
            "NotThrows" => "AssertNotThrows",
            "InstanceOf" => "AssertInstanceOf",
            "NotInstanceOf" => "AssertNotInstanceOf",
            _ => methodName // 如果已经是 AssertXxx 形式，直接使用
        };

        // 收集参数类型
        var paramTypes = instance.Ids.Select(id => id.Accept(new TypeInferenceVisitor(local)) ?? typeof(object)).ToList();

        // 从 AssertHelper 类中查找匹配的方法
        var assertMethod = typeof(AssertHelper).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Where(m => m.Name == actualMethodName)
            .FirstOrDefault(m =>
            {
                var parameters = m.GetParameters();
                // 跳过可选参数
                var requiredParamCount = parameters.Count(p => !p.IsOptional);
                if (paramTypes.Count < requiredParamCount || paramTypes.Count > parameters.Length)
                    return false;

                // 检查参数类型是否兼容
                for (int i = 0; i < paramTypes.Count; i++)
                {
                    var expectedType = parameters[i].ParameterType;
                    var actualType = paramTypes[i];

                    // 如果期望的是 object 类型,任何类型都可以
                    if (expectedType == typeof(object))
                        continue;

                    // 如果类型完全匹配或者可以赋值
                    if (expectedType.IsAssignableFrom(actualType))
                        continue;

                    // 如果实际类型是 object，且期望是值类型，允许（我们将尝试拆箱）
                    if (actualType == typeof(object) && expectedType.IsValueType)
                        continue;

                    // string 形参接受任意实参：运行期按语言的显示规则转换，
                    // 例如 Assert.Contains("Error:", 捕获到的异常)。
                    if (expectedType == typeof(string))
                        continue;

                    return false;
                }

                return true;
            });

        if (assertMethod is not null)
        {
            // 加载参数,根据方法签名决定是否装箱
            var parameters = assertMethod.GetParameters();
            for (int i = 0; i < instance.Ids.Count; i++)
            {
                instance.Ids[i].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                var idType = instance.Ids[i].Accept(new TypeInferenceVisitor(local));
                var paramType = parameters[i].ParameterType;

                // 如果参数类型是 object,且值是值类型,需要装箱
                if (paramType == typeof(object) && idType is not null && idType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Box, idType);
                }

                // 静态类型为 object 的实参可能是运行期语言值（如 Thread.Join 的结果）：
                // 先取出底层原生值，Assert.Equal("x", joinResult) 才能按字符串/数值比较。
                if (paramType == typeof(object) &&
                    (idType == typeof(object) || idType == typeof(LangValueType)))
                {
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.UnwrapDynamic))!);
                }

                // 如果参数类型是值类型,且栈上是 object,需要拆箱
                if (paramType.IsValueType && idType == typeof(object))
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, paramType);
                }

                // string 形参但实参不是 string：先装箱再按语言的显示规则转成字符串
                if (paramType == typeof(string) && idType != typeof(string))
                {
                    if (idType is { IsValueType: true })
                    {
                        ilGenerator.Emit(OpCodes.Box, idType);
                    }

                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Runtime.VMValueFormatter).GetMethod(
                            nameof(Runtime.VMValueFormatter.ToDisplayString))!);
                }
            }

            // 未显式传入的可选参数必须补上默认值：
            // C# 的可选参数在 IL 层面仍是完整形参（如 AssertHelper.AssertEqual 的 message），
            // 只压入实际实参会让 call 的栈深度不足，生成无效 IL。
            for (var i = instance.Ids.Count; i < parameters.Length; i++)
            {
                var optionalParamType = parameters[i].ParameterType;
                if (optionalParamType.IsValueType)
                {
                    var defaultLocal = ilGenerator.DeclareLocal(optionalParamType);
                    ilGenerator.Emit(OpCodes.Ldloca, defaultLocal);
                    ilGenerator.Emit(OpCodes.Initobj, optionalParamType);
                    ilGenerator.Emit(OpCodes.Ldloc, defaultLocal);
                }
                else
                {
                    ilGenerator.Emit(OpCodes.Ldnull);
                }
            }

            ilGenerator.Emit(OpCodes.Call, assertMethod);

            // 处理 void 返回类型
            // void 方法不会在栈上留下任何值，直接返回 void 类型
            // IL 验证器会正确处理这种情况
            return assertMethod.ReturnType;
        }

        throw new InvalidOperationError(operation, $"Assert方法 '{methodName}' 未找到",
            $"无法在 AssertHelper 类中找到方法 '{actualMethodName}'，参数类型: {string.Join(", ", paramTypes.Select(t => t.Name))}");
    }

    /// <summary>
    /// 生成 Task 静态方法调用的IL代码
    /// </summary>
    /// <remarks>
    /// 实参由各分支自己求值：不同静态方法的形参个数与类型不同，
    /// 在分派前统一压栈会让「不需要实参的分支」留下未消费的栈值
    /// （<c>Task.Run</c>/<c>Task.StartNew</c> 会多压一个值，
    /// <c>WhenAll</c>/<c>WhenAny</c> 则会把同一个实参压两遍），生成无效 IL。
    /// </remarks>
    internal static Type GenerateTaskStaticMethodCall(
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        // Task静态方法调用，如Task.Delay(100)
        var methodName = instance.Id.IdName;

        return methodName switch
        {
            "Delay" => GenerateTaskDelay(instance, ilGenerator, local),
            "FromResult" => GenerateTaskFromResult(instance, ilGenerator, local),
            "FromException" => GenerateTaskFromException(instance, ilGenerator, local),
            "Run" => GenerateTaskRun(instance, ilGenerator, local),
            "StartNew" => GenerateTaskStartNew(instance, ilGenerator, local),
            "Retry" => GenerateTaskRetry(instance, ilGenerator, local),
            "WhenAll" => GenerateTaskWhenAll(instance, ilGenerator, local),
            "WhenAny" => GenerateTaskWhenAny(instance, ilGenerator, local),
            "WaitAll" => GenerateTaskWaitAll(instance, ilGenerator, local),
            "WaitAny" => GenerateTaskWaitAny(instance, ilGenerator, local),
            "Completed" => GenerateTaskCompleted(instance, ilGenerator),
            // 未知的 Task 静态方法不能「什么都不发射却声明返回 Task<object>」：
            // 那样调用方会按有一个返回值来用栈，生成无效 IL。
            _ => throw new InvalidOperationError(instance,
                $"Task 静态方法 '{methodName}' 未在 IL 模式实现",
                "可用方法：Delay、FromResult、FromException、Run、StartNew、WhenAll、WhenAny、WaitAll、WaitAny、Completed")
        };
    }

    /// <summary>
    /// 按顺序求值实参，返回每个实参的静态类型。
    /// </summary>
    private static List<Type> EmitTaskArguments(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        var paramTypes = new List<Type>();
        foreach (var instanceId in instance.Ids)
        {
            instanceId.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            paramTypes.Add(instanceId.Accept(new TypeInferenceVisitor(local)) ?? typeof(object));
        }

        return paramTypes;
    }

    /// <summary>
    /// 编译 TestRunner 静态方法调用：把实参按序求值并包装成语言值列表，
    /// 再直接调用 <see cref="TestRunnerClassLangValue"/> 上对应的静态实现。
    /// </summary>
    /// <remarks>
    /// 解释器/VM 都按语言值分派；IL 里若把 <c>TestRunner</c> 当作 CLR 类型反射，
    /// 运行期会报 <c>System.RuntimeType.&lt;方法&gt; not found</c>。
    /// 命名实参在解释器里被忽略（按位置参数个数校验），这里保持一致，仅使用位置实参。
    /// </remarks>
    internal static Type GenerateTestRunnerStaticMethodCall(
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Operation operation)
    {
        var methodName = instance.Id.IdName;
        if (!TestRunnerMethodNames.Contains(methodName))
        {
            throw new InvalidOperationError(operation,
                $"TestRunner 静态方法 '{methodName}' 未在 IL 模式实现");
        }

        var invokeMethod = typeof(TestRunnerClassLangValue).GetMethod(
            nameof(TestRunnerClassLangValue.InvokeFromIl),
            [typeof(string), typeof(List<LangValueType>), typeof(SourcePosition)])!;

        var listType = typeof(List<LangValueType>);
        var listAddMethod = listType.GetMethod(nameof(List<LangValueType>.Add), [typeof(LangValueType)])!;
        var wrapMethod = typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.Wrap), [typeof(object)])!;

        ilGenerator.Emit(OpCodes.Newobj, listType.GetConstructor(Type.EmptyTypes)!);
        var listLocal = ilGenerator.DeclareLocal(listType);
        ilGenerator.Emit(OpCodes.Stloc, listLocal);

        foreach (var argument in instance.Ids)
        {
            ilGenerator.Emit(OpCodes.Ldloc, listLocal);
            argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = argument.Accept(new TypeInferenceVisitor(local));
            if (argumentType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, argumentType);
            }

            ilGenerator.Emit(OpCodes.Call, wrapMethod);
            ilGenerator.Emit(OpCodes.Callvirt, listAddMethod);
        }

        ilGenerator.Emit(OpCodes.Ldstr, methodName);
        ilGenerator.Emit(OpCodes.Ldloc, listLocal);

        var positionLocal = ilGenerator.DeclareLocal(typeof(SourcePosition));
        ilGenerator.Emit(OpCodes.Ldloca, positionLocal);
        ilGenerator.Emit(OpCodes.Initobj, typeof(SourcePosition));
        ilGenerator.Emit(OpCodes.Ldloc, positionLocal);

        ilGenerator.Emit(OpCodes.Call, invokeMethod);
        return typeof(LangValueType);
    }

    private static readonly HashSet<string> TestRunnerMethodNames =
    [
        "Describe", "It", "Test", "RunAll", "RunSuite", "RunTest", "Clear",
        "GetSuiteCount", "GetTestCount", "PrintSummary", "PrintDetailed",
        "RunAllWithReport", "GetStatistics"
    ];

    /// <summary>
    /// 把栈顶实参转换成形参期望的类型；无法静态确定时保持原样。
    /// </summary>
    private static void EmitTaskArgumentConversion(ILGenerator ilGenerator, Type actualType, Type expectedType)
    {
        if (actualType == expectedType) return;

        if (expectedType == typeof(object))
        {
            if (actualType.IsValueType) ilGenerator.Emit(OpCodes.Box, actualType);
            return;
        }

        if (expectedType == typeof(CancellationToken) &&
            (actualType == typeof(CancellationTokenLangValue) || actualType == typeof(object)))
        {
            ilGenerator.Emit(OpCodes.Call,
                typeof(Old8Lang.Compiler.Helpers.IlCompletionSourceHelper)
                    .GetMethod(nameof(Old8Lang.Compiler.Helpers.IlCompletionSourceHelper.ToCancellationToken))!);
            return;
        }

        if (actualType == typeof(object))
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, expectedType);
            return;
        }

        if (expectedType == typeof(int) &&
            actualType is { IsValueType: true } &&
            actualType != typeof(bool) && actualType != typeof(char))
        {
            ilGenerator.Emit(OpCodes.Conv_I4);
            return;
        }

        if (expectedType == typeof(double) && actualType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Conv_R8);
        }
    }

    /// <summary>
    /// 生成 Task.Delay 的IL代码
    /// </summary>
    internal static Type GenerateTaskDelay(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        var paramTypes = EmitTaskArguments(instance, ilGenerator, local);

        if (paramTypes.Count == 1)
        {
            // 调用 Task.Delay(int)
            EmitTaskArgumentConversion(ilGenerator, paramTypes[0], typeof(int));
            ilGenerator.Emit(OpCodes.Call, typeof(Task).GetMethod("Delay", [typeof(int)])!);
            return typeof(Task);
        }

        if (paramTypes.Count == 2)
        {
            // 调用 Task.Delay(int, CancellationToken)
            EmitTaskArgumentConversion(ilGenerator, paramTypes[1], typeof(CancellationToken));
            EmitTaskArgumentConversion(ilGenerator, paramTypes[0], typeof(int));
            ilGenerator.Emit(OpCodes.Call, typeof(Task).GetMethod("Delay",
                [typeof(int), typeof(CancellationToken)])!);
            return typeof(Task);
        }

        // 参数个数不匹配：实参已经求值，先平衡栈再退化成已完成的 Task。
        for (var i = 0; i < paramTypes.Count; i++) ilGenerator.Emit(OpCodes.Pop);
        EmitCompletedTaskFromNull(ilGenerator);
        return typeof(Task<object>);
    }

    /// <summary>
    /// 生成 Task.FromResult 的IL代码
    /// </summary>
    internal static Type GenerateTaskFromResult(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        var paramTypes = EmitTaskArguments(instance, ilGenerator, local);

        if (paramTypes.Count == 1)
        {
            // 统一实例化为 Task.FromResult<object>(object)：
            // 形参是 object，值类型实参必须先装箱。漏掉 box 会让栈上的 int
            // 直接当 object 传入，生成无效 IL。
            EmitTaskArgumentConversion(ilGenerator, paramTypes[0], typeof(object));

            var fromResultMethod = typeof(Task)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .First(m => m is { Name: "FromResult", IsGenericMethodDefinition: true });
            fromResultMethod = fromResultMethod.MakeGenericMethod(typeof(object));
            ilGenerator.Emit(OpCodes.Call, fromResultMethod);
        }
        else
        {
            for (var i = 0; i < paramTypes.Count; i++) ilGenerator.Emit(OpCodes.Pop);
            EmitCompletedTaskFromNull(ilGenerator);
        }

        return typeof(Task<object>);
    }

    /// <summary>
    /// 生成 Task.FromException 的IL代码
    /// </summary>
    internal static Type GenerateTaskFromException(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        var paramTypes = EmitTaskArguments(instance, ilGenerator, local);

        if (paramTypes.Count == 1)
        {
            // 先按解释器语义转成 Exception（允许传字符串），再调用 FromException<object>
            EmitTaskArgumentConversion(ilGenerator, paramTypes[0], typeof(object));

            ilGenerator.Emit(OpCodes.Call, typeof(TaskHelper).GetMethod(nameof(TaskHelper.ToException))!);

            var fromExceptionMethod = typeof(Task)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .First(m => m is { Name: "FromException", IsGenericMethodDefinition: true });
            fromExceptionMethod = fromExceptionMethod.MakeGenericMethod(typeof(object));
            ilGenerator.Emit(OpCodes.Call, fromExceptionMethod);
        }
        else
        {
            for (var i = 0; i < paramTypes.Count; i++) ilGenerator.Emit(OpCodes.Pop);
            EmitCompletedTaskFromNull(ilGenerator);
        }

        return typeof(Task<object>);
    }

    /// <summary>
    /// 生成 <c>Task.FromResult&lt;object&gt;(null)</c> 作为已完成任务。
    /// </summary>
    private static void EmitCompletedTaskFromNull(ILGenerator ilGenerator)
    {
        var fromResultMethod = typeof(Task)
            .GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m is { Name: "FromResult", IsGenericMethodDefinition: true });
        fromResultMethod = fromResultMethod.MakeGenericMethod(typeof(object));
        ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Call, fromResultMethod);
    }

    /// <summary>
    /// 发射 <c>Task.Factory.StartNew</c> 可选第二实参的求值与类型校验：
    /// 值求出后交给 <see cref="EnsureTaskSchedulerArgument"/> 判定，非 TaskScheduler 抛 TYPE_ERROR。
    /// </summary>
    private static void EmitTaskSchedulerArgumentCheck(LangExpression expression, ILGenerator ilGenerator,
        LocalManager local)
    {
        expression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argumentType = expression.Accept(new TypeInferenceVisitor(local));
        if (argumentType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argumentType);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(DotOperatorILHelper).GetMethod(nameof(EnsureTaskSchedulerArgument))!);
    }

    /// <summary>
    /// 生成 Task.Run 的IL代码
    /// </summary>
    internal static Type GenerateTaskRun(Instance instance, ILGenerator ilGenerator, LocalManager local)
        => EmitTaskStartFunction(instance, ilGenerator, local);

    /// <summary>
    /// 生成 Task.Retry(factory, attempts, delay, shouldRetry, token) 的 IL 代码。
    /// </summary>
    internal static Type GenerateTaskRetry(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        var listType = typeof(List<LangValueType>);
        var listAddMethod = listType.GetMethod(nameof(List<LangValueType>.Add), [typeof(LangValueType)])!;
        var wrapMethod = typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.Wrap), [typeof(object)])!;

        ilGenerator.Emit(OpCodes.Newobj, listType.GetConstructor(Type.EmptyTypes)!);
        var listLocal = ilGenerator.DeclareLocal(listType);
        ilGenerator.Emit(OpCodes.Stloc, listLocal);

        foreach (var argument in instance.Ids)
        {
            ilGenerator.Emit(OpCodes.Ldloc, listLocal);
            argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (argumentType.IsValueType) ilGenerator.Emit(OpCodes.Box, argumentType);
            ilGenerator.Emit(OpCodes.Call, wrapMethod);
            ilGenerator.Emit(OpCodes.Callvirt, listAddMethod);
        }

        ilGenerator.Emit(OpCodes.Ldloc, listLocal);
        var positionLocal = ilGenerator.DeclareLocal(typeof(SourcePosition));
        ilGenerator.Emit(OpCodes.Ldloca, positionLocal);
        ilGenerator.Emit(OpCodes.Initobj, typeof(SourcePosition));
        ilGenerator.Emit(OpCodes.Ldloc, positionLocal);
        ilGenerator.Emit(OpCodes.Call, typeof(DotOperatorILHelper).GetMethod(nameof(RetryIlHelper))!);
        return typeof(Task<object?>);
    }

    public static async Task<object?> RetryIlHelper(List<LangValueType> args, SourcePosition position)
    {
        var retryTask = TaskAdvancedRuntime.RetryFromLangCallables(args, position);
        var value = await retryTask.AwaitAsync();
        return IlValueBridge.Unwrap(value);
    }

    /// <summary>
    /// 生成 Task.StartNew 的IL代码
    /// </summary>
    internal static Type GenerateTaskStartNew(Instance instance, ILGenerator ilGenerator, LocalManager local)
        => EmitTaskStartFunction(instance, ilGenerator, local);

    /// <summary>
    /// Task.Run / Task.StartNew：在线程池上调用语言函数值，等待其返回的 Task 并取回结果。
    /// </summary>
    private static Type EmitTaskStartFunction(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        if (instance.Ids.Count == 0)
        {
            EmitCompletedTaskFromNull(ilGenerator);
            return typeof(Task<object>);
        }

        // 第一个实参是函数值，其余实参收集成 object[] 交给运行期调用。
        instance.Ids[0].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        ilGenerator.Emit(OpCodes.Ldc_I4, instance.Ids.Count - 1);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));

        for (var i = 1; i < instance.Ids.Count; i++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, i - 1);
            instance.Ids[i].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = instance.Ids[i].Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (argumentType.IsValueType) ilGenerator.Emit(OpCodes.Box, argumentType);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Call, typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.RunAsync))!);
        return typeof(Task<object>);
    }

    /// <summary>
    /// 运行时辅助方法：Task.WhenAll
    /// </summary>
    public static Task<object[]> RuntimeWhenAll(object tasks)
    {
        if (tasks is not IEnumerable enumerable)
            throw new InvalidOperationError(new SourcePosition(),
                $"Task.WhenAll 期望任务集合，实际类型: {tasks?.GetType().Name ?? "null"}");

        var slots = TaskWhenAllCollector.MaterializeSlots(enumerable, "Task.WhenAll");
        return TaskWhenAllCollector.Collect<object[]>(slots, values => values!, new SourcePosition());
    }

    /// <summary>
    /// 运行时辅助方法：Task.WhenAny
    /// </summary>
    /// <remarks>
    /// 与解释器/虚拟机保持一致：<c>await Task.WhenAny(...)</c> 与 <c>.Result</c> 都得到首个完成任务的
    /// **结果值**，而不是内层 Task。集合允许混合有结果的 <c>Task&lt;object&gt;</c>（FromResult、异步函数）
    /// 与无结果的 <c>Task</c>（Delay），后者保留 <see cref="VoidLangValue"/>（解包成原生 null 会让后续
    /// <c>ToStr()</c> 得到 "null"，与解释器/虚拟机的空串不一致）；首个任务失败时重新抛出其异常。
    /// </remarks>
    public static Task<object?> RuntimeWhenAny(object tasks)
    {
        if (tasks is not IEnumerable enumerable)
        {
            throw new InvalidOperationError(new SourcePosition(),
                $"Task.WhenAny 期望任务集合，实际类型: {tasks?.GetType().Name ?? "null"}");
        }

        var pending = new List<Task>();
        foreach (var item in enumerable)
        {
            switch (item)
            {
                case Task clrTask:
                    pending.Add(clrTask);
                    break;
                case TaskLangValue langTask:
                    pending.Add(langTask.Task);
                    break;
                default:
                    throw new InvalidOperationError(new SourcePosition(),
                        $"Task.WhenAny 集合元素必须是 Task，实际类型: {item?.GetType().Name ?? "null"}");
            }
        }

        // 空集合与非法参数同步报语言错误，避免交给宿主 Task.WhenAny 抛出 ArgumentException。
        var composed = TaskLangValue.ComposeWhenAny(pending, new SourcePosition());
        return RuntimeWhenAnyCore(composed);
    }

    private static async Task<object?> RuntimeWhenAnyCore(Task<LangValueType> composed)
    {
        var result = await composed.ConfigureAwait(false);
        return result is VoidLangValue ? VoidLangValue.Instance : IlValueBridge.UnwrapDynamic(result);
    }

    private static Task[] ExtractRuntimeTasks(object tasks)
    {
        if (tasks is not IEnumerable enumerable)
        {
            throw new InvalidOperationError(new SourcePosition(), $"Task.WaitAll/WaitAny 期望任务集合，实际类型: {tasks?.GetType().Name ?? "null"}");
        }

        var taskList = new List<Task>();
        foreach (var item in enumerable)
        {
            switch (item)
            {
                case Task clrTask:
                    taskList.Add(clrTask);
                    break;
                case TaskLangValue langTask:
                    taskList.Add(langTask.Task);
                    break;
                default:
                    throw new InvalidOperationError(new SourcePosition(), $"Task.WaitAll/WaitAny 集合元素必须是 Task，实际类型: {item?.GetType().Name ?? "null"}");
            }
        }

        return taskList.ToArray();
    }

    /// <summary>
    /// 运行时辅助方法：Task.WaitAll
    /// </summary>
    public static void RuntimeWaitAll(object tasks)
    {
        var taskArray = ExtractRuntimeTasks(tasks);
        if (taskArray.Length == 0) return;

        try
        {
            Task.WaitAll(taskArray);
        }
        catch (AggregateException ex)
        {
            // 内层异常是宿主 Exception，语言层 try/catch 只认 Old8Exception；
            // 统一折叠成语言级运行时错误，与解释器/VM 保持同一错误码。
            throw TaskFaultError.FromAggregate("Task.WaitAll", ex, new SourcePosition());
        }
    }

    /// <summary>
    /// 运行时辅助方法：Task.WaitAny
    /// </summary>
    public static int RuntimeWaitAny(object tasks)
    {
        var taskArray = ExtractRuntimeTasks(tasks);
        if (taskArray.Length == 0) return -1;
        return Task.WaitAny(taskArray);
    }

    /// <summary>
    /// 生成 Task.Completed 的 IL 代码
    /// </summary>
    internal static Type GenerateTaskCompleted(Instance instance, ILGenerator ilGenerator)
    {
        if (instance.Ids.Count != 0)
        {
            throw new ArgumentError(instance.Position, $"Completed 期望 0 个参数,但提供了 {instance.Ids.Count} 个");
        }

        var completedTaskGetter = typeof(Task).GetProperty(nameof(Task.CompletedTask))!.GetGetMethod()!;
        ilGenerator.Emit(OpCodes.Call, completedTaskGetter);
        return typeof(Task);
    }

    /// <summary>
    /// 生成 Task.WaitAll 的 IL 代码
    /// </summary>
    internal static Type GenerateTaskWaitAll(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        if (instance.Ids.Count != 1)
        {
            throw new ArgumentError(instance.Position, $"WaitAll 期望 1 个参数(任务数组),但提供了 {instance.Ids.Count} 个");
        }

        var listExpr = instance.Ids[0];
        listExpr.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var listType = listExpr.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (listType.IsValueType) ilGenerator.Emit(OpCodes.Box, listType);

        var runtimeMethod = typeof(DotOperatorILHelper).GetMethod(nameof(RuntimeWaitAll))!;
        ilGenerator.Emit(OpCodes.Call, runtimeMethod);
        // CLR 的 void 调用不在栈上留下值；语言层 void 统一用 VoidLangValue 承载，
        // 让赋值能存槽、语句丢弃能出栈，同时保持同步等待与异常传播不变。
        CompilerVisitor.EmitVoidValueInstance(ilGenerator);
        return typeof(VoidLangValue);
    }

    /// <summary>
    /// 生成 Task.WaitAny 的 IL 代码
    /// </summary>
    internal static Type GenerateTaskWaitAny(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        if (instance.Ids.Count != 1)
        {
            throw new ArgumentError(instance.Position, $"WaitAny 期望 1 个参数(任务数组),但提供了 {instance.Ids.Count} 个");
        }

        var listExpr = instance.Ids[0];
        listExpr.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var listType = listExpr.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (listType.IsValueType) ilGenerator.Emit(OpCodes.Box, listType);

        var runtimeMethod = typeof(DotOperatorILHelper).GetMethod(nameof(RuntimeWaitAny))!;
        ilGenerator.Emit(OpCodes.Call, runtimeMethod);
        return typeof(int);
    }

    /// <summary>
    /// 生成 Task.WhenAll 的IL代码
    /// </summary>
    internal static Type GenerateTaskWhenAll(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        if (instance.Ids.Count == 1)
        {
            // 加载列表/数组参数
            var listExpr = instance.Ids[0];
            listExpr.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 获取列表/数组类型
            var listType = listExpr.Accept(new TypeInferenceVisitor(local));

            if (listType != null && (listType == typeof(object) || typeof(IEnumerable).IsAssignableFrom(listType)))
            {
                // 调用 RuntimeWhenAll（运行期按实际对象转成 IEnumerable）
                var runtimeMethod = typeof(DotOperatorILHelper).GetMethod(nameof(RuntimeWhenAll))!;
                ilGenerator.Emit(OpCodes.Call, runtimeMethod);
                return typeof(Task<object[]>);
            }

            // 其他类型，简化处理：先弹掉已求值的实参，再返回已完成任务
            ilGenerator.Emit(OpCodes.Pop);
            EmitCompletedTaskFromNull(ilGenerator);
        }

        return typeof(Task<object>);
    }

    /// <summary>
    /// 生成 Task.WhenAny 的IL代码
    /// </summary>
    internal static Type GenerateTaskWhenAny(Instance instance, ILGenerator ilGenerator, LocalManager local)
    {
        if (instance.Ids.Count == 1)
        {
            // 加载列表/数组参数
            var listExpr = instance.Ids[0];
            listExpr.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 获取列表/数组类型
            var listType = listExpr.Accept(new TypeInferenceVisitor(local));

            if (listType != null && (listType == typeof(object) || typeof(IEnumerable).IsAssignableFrom(listType)))
            {
                // 调用 RuntimeWhenAny（运行期按实际对象转成 IEnumerable）；
                // 返回 Task<object>，await 后得到首个完成任务的取值（与解释器/虚拟机一致）。
                var runtimeMethod = typeof(DotOperatorILHelper).GetMethod(nameof(RuntimeWhenAny))!;
                ilGenerator.Emit(OpCodes.Call, runtimeMethod);
                return typeof(Task<object>);
            }

            // 其他类型，简化处理：先弹掉已求值的实参，再返回已完成任务
            ilGenerator.Emit(OpCodes.Pop);
            EmitCompletedTaskFromNull(ilGenerator);
        }

        return typeof(Task<object>);
    }

    /// <summary>
    /// 生成普通实例方法调用的IL代码
    /// </summary>
    /// <summary>
    /// 调用实参展开的点方法调用：接收者先求值一次，原始实参逐项求值后由运行期绑定器
    /// 按目标方法的形参完成展开、命名重排、默认值和类型转换，再通过反射调用。
    /// 返回 null 表示没有可绑定的方法，交回原路径处理。
    /// </summary>
    private static Type? TryEmitSpreadInstanceMethodCall(
        LangExpression? left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Operation operation)
    {
        if (left is null || left is SuperExpression)
            return null;

        var methodName = instance.Id.IdName;
        var isStaticCall = left is LangId classId &&
                           !IsShadowedByLocalBinding(local, classId.IdName) &&
                           (local.ClassVar.ContainsKey(classId.IdName) ||
                            local.GenericClasses.ContainsKey(classId.IdName));

        var candidates = CollectSpreadMethodCandidates(methodName, leftType, local, isStaticCall);
        if (candidates.Count == 0)
            return null;

        var position = instance.Position;

        LocalBuilder? receiverLocal = null;
        if (!isStaticCall)
        {
            left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            if (leftType is { IsValueType: true })
                ilGenerator.Emit(OpCodes.Box, leftType);
            receiverLocal = ilGenerator.DeclareLocal(typeof(object));
            ilGenerator.Emit(OpCodes.Stloc, receiverLocal);
        }

        var positionalLocal = ilGenerator.DeclareLocal(typeof(List<object?>));
        ilGenerator.Emit(OpCodes.Newobj, typeof(List<object?>).GetConstructor(Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Stloc, positionalLocal);

        var addArgument = typeof(Old8Lang.Execution.CallSpreadRuntime)
            .GetMethod(nameof(Old8Lang.Execution.CallSpreadRuntime.AddArgument))!;
        foreach (var argument in instance.Ids)
        {
            ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
            if (argument is SpreadElementExpression spread)
            {
                CompilerVisitor.EmitBoxedArgument(spread.Expression, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
            }
            else
            {
                CompilerVisitor.EmitBoxedArgument(argument, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
            }
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
            if (position.FileName is null)
                ilGenerator.Emit(OpCodes.Ldnull);
            else
                ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
            ilGenerator.Emit(OpCodes.Call, addArgument);
        }

        var namedArgs = instance.NamedArgs ?? [];
        var namedNamesLocal = ilGenerator.DeclareLocal(typeof(string[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        ilGenerator.Emit(OpCodes.Stloc, namedNamesLocal);
        var namedValuesLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, namedValuesLocal);

        for (var i = 0; i < namedArgs.Count; i++)
        {
            var named = namedArgs[i];
            ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldstr, named.Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);

            ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            CompilerVisitor.EmitBoxedArgument(named.Value, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var setId = IlSpreadCallRuntime.RegisterSet(candidates.ToArray());
        ilGenerator.Emit(OpCodes.Ldc_I4, setId);
        if (receiverLocal is not null)
            ilGenerator.Emit(OpCodes.Ldloc, receiverLocal);
        else
            ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        if (position.FileName is null)
            ilGenerator.Emit(OpCodes.Ldnull);
        else
            ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlSpreadCallRuntime).GetMethod(nameof(IlSpreadCallRuntime.InvokeMethod))!);

        var returnTypes = candidates.Select(candidate => candidate.ReturnType).Distinct().ToArray();
        var returnType = returnTypes.Length == 1 ? returnTypes[0] : typeof(object);
        if (returnType == typeof(void))
        {
            ilGenerator.Emit(OpCodes.Pop);
            CompilerVisitor.EmitVoidValueInstance(ilGenerator);
            return typeof(VoidLangValue);
        }
        if (returnType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
            return returnType;
        }
        if (returnType != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Castclass, returnType);
        }
        return returnType;
    }

    internal static bool TryEmitSpreadConstructorCall(Type classType, Instance node,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        var candidates = CollectSpreadMethodCandidates("init", classType, local, false);
        if (candidates.Count == 0)
            return false;

        var ctor = classType.GetConstructor(Type.EmptyTypes);
        if (ctor is null)
            return false;

        ilGenerator.Emit(OpCodes.Newobj, ctor);
        var receiverLocal = ilGenerator.DeclareLocal(classType);
        ilGenerator.Emit(OpCodes.Stloc, receiverLocal);

        var positionalLocal = ilGenerator.DeclareLocal(typeof(List<object?>));
        ilGenerator.Emit(OpCodes.Newobj, typeof(List<object?>).GetConstructor(Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Stloc, positionalLocal);

        var addArgument = typeof(Old8Lang.Execution.CallSpreadRuntime)
            .GetMethod(nameof(Old8Lang.Execution.CallSpreadRuntime.AddArgument))!;
        foreach (var argument in node.Ids)
        {
            ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
            if (argument is SpreadElementExpression spread)
            {
                CompilerVisitor.EmitBoxedArgument(spread.Expression, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
            }
            else
            {
                CompilerVisitor.EmitBoxedArgument(argument, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
            }
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
            if (position.FileName is null)
                ilGenerator.Emit(OpCodes.Ldnull);
            else
                ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
            ilGenerator.Emit(OpCodes.Call, addArgument);
        }

        var namedArgs = node.NamedArgs ?? [];
        var namedNamesLocal = ilGenerator.DeclareLocal(typeof(string[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        ilGenerator.Emit(OpCodes.Stloc, namedNamesLocal);
        var namedValuesLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, namedValuesLocal);
        for (var i = 0; i < namedArgs.Count; i++)
        {
            ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldstr, namedArgs[i].Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
            ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            CompilerVisitor.EmitBoxedArgument(namedArgs[i].Value, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var setId = IlSpreadCallRuntime.RegisterSet(candidates.ToArray());
        ilGenerator.Emit(OpCodes.Ldc_I4, setId);
        ilGenerator.Emit(OpCodes.Ldloc, receiverLocal);
        if (classType.IsValueType)
            ilGenerator.Emit(OpCodes.Box, classType);
        ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        if (position.FileName is null)
            ilGenerator.Emit(OpCodes.Ldnull);
        else
            ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlSpreadCallRuntime).GetMethod(nameof(IlSpreadCallRuntime.InvokeInitGuarded))!);
        ilGenerator.Emit(OpCodes.Pop);
        ilGenerator.Emit(OpCodes.Ldloc, receiverLocal);
        ilGenerator.Emit(OpCodes.Call,
            typeof(Old8Lang.Execution.ObjectInitializerRuntime).GetMethod(
                nameof(Old8Lang.Execution.ObjectInitializerRuntime.ValidateRequired))!);
        ilGenerator.Emit(OpCodes.Pop);
        ilGenerator.Emit(OpCodes.Ldloc, receiverLocal);
        return true;
    }

    private static List<IlSpreadCallRuntime.Candidate> CollectSpreadMethodCandidates(
        string methodName, Type? leftType, LocalManager local, bool isStaticCall)
    {
        var candidates = new List<IlSpreadCallRuntime.Candidate>();

        if (leftType is TypeBuilder buildingType)
        {
            Type? current = buildingType;
            while (current is TypeBuilder currentBuilder)
            {
                if (local.BuildingClassMethods.TryGetValue(currentBuilder, out var pendingMethods))
                {
                    foreach (var pending in pendingMethods)
                    {
                        if (pending.Name != methodName || pending.IsStatic != isStaticCall)
                            continue;
                        AddPendingCandidate(candidates, pending, currentBuilder, local);
                    }
                }
                current = currentBuilder.BaseType;
            }

            if (current is not null && current != typeof(object))
                AddCompletedMethodCandidates(candidates, current, methodName, local, isStaticCall);
            return candidates;
        }

        if (leftType is not null && leftType != typeof(object))
            AddCompletedMethodCandidates(candidates, leftType, methodName, local, isStaticCall);
        return candidates;
    }

    private static void AddPendingCandidate(List<IlSpreadCallRuntime.Candidate> candidates, PendingClassMethod pending,
        TypeBuilder declaringType, LocalManager local)
    {
        var paramCount = pending.ParameterTypes.Length;
        var hasDefault = new bool[paramCount];
        var defaults = new object?[paramCount];
        if (local.TryGetClassMethodDefaults(declaringType, pending.Name, paramCount, out var defaultExpressions))
        {
            for (var i = 0; i < paramCount; i++)
            {
                var expression = defaultExpressions[i];
                if (expression is null)
                    continue;
                if (!CompilerVisitor.TryEvaluateSpreadDefault(expression, out var value))
                    throw new InvalidOperationError(
                        new SourcePosition(), $"IL 模式实参展开暂不支持非常量默认参数 '{pending.ParameterNames[i]}'");
                hasDefault[i] = true;
                defaults[i] = value;
            }
        }

        candidates.Add(new IlSpreadCallRuntime.Candidate(
            pending.Name, pending.ParameterTypes, pending.ParameterNames, hasDefault, defaults,
            FindParamsIndex(pending.ParameterTypes), pending.IsStatic, null, declaringType, pending.ReturnType));
    }

    private static void AddCompletedMethodCandidates(List<IlSpreadCallRuntime.Candidate> candidates, Type type,
        string methodName, LocalManager local, bool isStaticCall)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        foreach (var method in type.GetMethods(flags))
        {
            if (method.Name != methodName || method.IsStatic != isStaticCall)
                continue;
            var parameters = method.GetParameters();
            if (parameters.Any(parameter => parameter.ParameterType.IsByRef))
                continue;

            var parameterTypes = parameters.Select(parameter => parameter.ParameterType).ToArray();
            var parameterNames = parameters.Select((parameter, index) =>
                string.IsNullOrEmpty(parameter.Name) ? $"arg{index}" : parameter.Name!).ToArray();
            var hasDefault = new bool[parameters.Length];
            var defaults = new object?[parameters.Length];
            if (local.TryGetClassMethodDefaults(type, methodName, parameters.Length, out var defaultExpressions))
            {
                for (var i = 0; i < parameters.Length; i++)
                {
                    var expression = defaultExpressions[i];
                    if (expression is null)
                        continue;
                    if (!CompilerVisitor.TryEvaluateSpreadDefault(expression, out var value))
                        throw new InvalidOperationError(
                            new SourcePosition(), $"IL 模式实参展开暂不支持非常量默认参数 '{parameterNames[i]}'");
                    hasDefault[i] = true;
                    defaults[i] = value;
                }
            }

            candidates.Add(new IlSpreadCallRuntime.Candidate(
                methodName, parameterTypes, parameterNames, hasDefault, defaults,
                FindParamsIndex(parameterTypes), method.IsStatic, method, type, method.ReturnType));
        }
    }

    private static int FindParamsIndex(Type[] parameterTypes)
    {
        for (var i = 0; i < parameterTypes.Length; i++)
        {
            if (parameterTypes[i].GetCustomAttribute<ParamArrayAttribute>() is not null)
                return i;
        }
        return -1;
    }

    internal static Type GenerateRegularInstanceMethodCall(
        LangExpression? left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Operation operation)
    {
        // 历史语言用法允许 number.Sqrt()；CLR 只提供 Math.Sqrt(double)。
        if (instance.Id.IdName == "Sqrt" && instance.Ids.Count == 0 &&
            leftType is not null && IsNumericType(leftType))
        {
            left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            if (leftType != typeof(double))
            {
                ilGenerator.Emit(OpCodes.Conv_R8);
            }

            // 与 Math.Sqrt(...) 同一语义：负数抛「平方根函数的参数必须是非负数」，
            // 不能直接 Math.Sqrt 返回 NaN。
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlNumericHelper).GetMethod(nameof(IlNumericHelper.Sqrt))!);
            return typeof(double);
        }

        // 集合索引和未标注的类字段在 IL 中可能只能得到 object。
        // 这时不能在编译期用 object 查找成员；保留接收者和实参，在运行期按实际 CLR 类型分派。
        if (leftType == typeof(object))
        {
            return GenerateDynamicObjectMethodCall(left!, instance, ilGenerator, local);
        }

        // 异步生成器/异步序列静态类型（IAsyncEnumerable 等）直接调用异步链方法时，
        // 与解释器/VM 一样按真实接收者走共享原生分派。
        if (leftType is not null &&
            Runtime.AsyncSequenceInstanceRuntime.IsAsyncMethodName(instance.Id.IdName) &&
            IsAsyncSequenceStaticReceiver(leftType))
        {
            return GenerateDynamicObjectMethodCall(left!, instance, ilGenerator, local);
        }

        if (leftType is not null && IsBusinessClassType(leftType) &&
            BusinessErrorRuntime.IsReservedMember(instance.Id.IdName))
        {
            return EmitBusinessErrorMethodCall(left!, instance, ilGenerator, local, operation);
        }

        // 查询绑定变量（join ... into g / select ... into h）统一声明为语言值基类，
        // 分组结果在运行期是 ListLangValue。基类上查不到集合实例方法，
        // 这里按运行期实际值回退到语言层集合的计数语义（与解释器 Count() 一致）。
        if (leftType == typeof(LangValueType) && instance.NamedArgs.Count == 0 &&
            instance.Ids.Count == 0 && instance.Id.IdName == "Count")
        {
            left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(RuntimeLangValueCount))!);
            return typeof(int);
        }

        // 类体内部对自身方法的调用（this.method()）：
        // 优先从 LocalManager 预登记的 MethodBuilder（及已完成的父类方法）直接发射 callvirt/call，
        // 避免反射分派开销；若位于 DynamicMethod 闭包/异步状态机或目标为函数值字段，则安全回退动态分派。
        if (leftType is TypeBuilder buildingType && !buildingType.IsCreated())
        {
            if (TryEmitBuildingClassMethodCall(left!, instance, ilGenerator, local, buildingType, operation,
                    out var directReturnType))
            {
                return directReturnType;
            }

            return GenerateDynamicObjectMethodCall(left!, instance, ilGenerator, local);
        }

        // 原生 List<object> 高频操作（Add / Count / Length / IsEmpty）优先走 IlFastCollectionHelper，
        // 避免 ListAddMethod.EmitNativeListAdd 二次求值并调用 IlValueBridge.Wrap 包装成 LangValueType。
        if (leftType == typeof(List<object>) &&
            instance.NamedArgs.Count == 0 &&
            instance.Id.IdName is "Add" or "add" or "Count" or "Length" or "IsEmpty" &&
            TryEmitFastNativeCollectionHelper(left!, instance, ilGenerator, local, leftType, out var directFastReturnType, skipExpectedReturnCheck: true))
        {
            return directFastReturnType;
        }

        // 首先尝试从实例方法注册表中查找
        // 注意：IL 代码生成不经过解释器的实例方法分派，某些程序（例如只用到 Thread 的
        // 原生 Dot 分派、从没触发过解释器实例方法查找的程序）不会初始化注册表，
        // 这里必须显式确保初始化，否则会查不到任何实例方法。
        var instanceMethod = InstanceMethodTypeResolver.ResolveInstanceMethod(
            leftType!, instance, local, out var mappedType, out var orderedInstanceArgs);

        if (instanceMethod != null)
        {
            // 使用实例方法系统生成 IL；命名参数由声明支持的实现保持源码求值顺序
            if (instance.NamedArgs.Count > 0 &&
                instanceMethod is IIlNamedArgumentSourceOrderInstanceMethod sourceOrderMethod)
            {
                sourceOrderMethod.GenerateIlWithNamedArguments(left!, instance, ilGenerator, local);
            }
            else
            {
                instanceMethod.GenerateIl(left!, orderedInstanceArgs, ilGenerator, local, operation.Position);
            }

            var returnReceiverType = instanceMethod is ExtensionMethodWrapper ? leftType! : mappedType;
            return instanceMethod.GetReturnType(returnReceiverType, orderedInstanceArgs, local);
        }

        // TaskFactory 值对象没有对应的 CLR 类型可反射：除 StartNew 与 LangValueType 通用实例方法
        // 之外的成员名，在解释器/VM 都属于「方法未找到」。这里发射运行期桩，让语言 try/catch
        // 能捕获 METHOD_NOT_FOUND_ERROR，而不是落到 CLR 反射并在编译期中断。
        if (leftType == typeof(TaskFactoryClassLangValue))
        {
            left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(OpCodes.Pop);
            ilGenerator.Emit(OpCodes.Ldstr, "TaskFactoryClass");
            ilGenerator.Emit(OpCodes.Ldstr, instance.Id.IdName);
            ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Column);
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowMethodNotFound))!);
            return typeof(object);
        }

        // 注册表里有对应语言方法、但该方法只有解释器实现（未实现 IIlNativeValueInstanceMethod）时，
        // 在运行期桥接回解释器实现，避免原生 List<T> / T[] / Dictionary<K,V> 接收者报「方法未找到」。
        if (leftType is not null &&
            TryEmitIlBridgeInstanceMethodCall(left!, instance, ilGenerator, local, leftType, out var bridgeReturnType))
        {
            return bridgeReturnType;
        }

        // 注册表声明了同名语言实例方法、但实参个数超出声明的形参：编译期按语言口径
        // 报参数错误，不能回落 CLR 同名重载（如 int.ToString(string) 的格式化重载），
        // 否则多余实参会静默生效。错误码与解释器/VM 统一为 ARGUMENT_ERROR。
        var providedArgumentCount = instance.Ids.Count + instance.NamedArgs.Count;
        if (ScopedInstanceMethodResolver.TryGetDeclaredMaxArgumentCount(
                local.Interpreter?.Manager.Extensions, [mappedType], instance.Id.IdName,
                out var declaredMaxArgumentCount) &&
            providedArgumentCount > declaredMaxArgumentCount)
        {
            throw new ArgumentError(operation.Position,
                $"方法 '{instance.Id.IdName}' 期望最多 {declaredMaxArgumentCount} 个参数，实际提供了 {providedArgumentCount} 个");
        }

        // 带命名实参的实例方法调用：按 CLR 方法形参名重排实参后再发射调用。
        if (leftType is not null && instance.NamedArgs is { Count: > 0 })
        {
            return GenerateNamedArgumentInstanceMethodCall(left!, instance, ilGenerator, local, leftType, operation);
        }

        // 如果实例方法注册表中没有找到，继续使用原有的逻辑
        left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var types = new List<Type>();
        foreach (var instanceId in instance.Ids)
        {
            instanceId.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var idType = instanceId.Accept(new TypeInferenceVisitor(local));
            // 不装箱，保持原始类型
            types.Add(idType!);
        }

        // 特殊处理Old8Lang的ToStr()方法
        // ToStr()是Old8Lang的扩展方法，在 IL 模式下将其映射到.NET的ToString()
        if (instance.Id.IdName == "ToStr" && instance.Ids.Count == 0)
        {
            // 调用ToString()方法
            var toStringMethod = typeof(object).GetMethod("ToString", Type.EmptyTypes)!;

            // 如果左侧是值类型，需要先装箱
            if (leftType!.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, leftType);
            }

            // 空引用的 ToStr() 与解释器一致返回 "null"，不再抛 NRE。
            var nonNullLabel = ilGenerator.DefineLabel();
            var doneLabel = ilGenerator.DefineLabel();
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Brtrue, nonNullLabel);
            ilGenerator.Emit(OpCodes.Pop);
            ilGenerator.Emit(OpCodes.Ldstr, "null");
            ilGenerator.Emit(OpCodes.Br, doneLabel);
            ilGenerator.MarkLabel(nonNullLabel);
            ilGenerator.Emit(OpCodes.Callvirt, toStringMethod);
            ilGenerator.MarkLabel(doneLabel);
            return typeof(string);
        }

        // 特殊处理Old8Lang的Count()方法
        // Count()在Old8Lang中是方法，但在.NET的List<T>和T[]中是属性
        if (instance.Id.IdName == "Count" && instance.Ids.Count == 0)
        {
            // 如果是泛型集合类型，使用Count属性
            if (leftType!.IsGenericType && leftType.GetGenericTypeDefinition() == typeof(List<>))
            {
                // 获取Count属性
                var countProperty = leftType.GetProperty("Count")!;
                ilGenerator.Emit(OpCodes.Callvirt, countProperty.GetGetMethod()!);
                return typeof(int);
            }

            // 如果是数组类型，使用Length属性
            if (leftType.IsArray)
            {
                // 获取Length属性
                var lengthProperty = leftType.GetProperty("Length")!;
                ilGenerator.Emit(OpCodes.Callvirt, lengthProperty.GetGetMethod()!);
                return typeof(int);
            }

            // 其它实现 ICollection 的集合（字典等）同样用 Count 属性
            if (typeof(ICollection).IsAssignableFrom(leftType) && !leftType.IsValueType)
            {
                var collectionCount = typeof(ICollection).GetProperty(nameof(ICollection.Count))!.GetGetMethod()!;
                ilGenerator.Emit(OpCodes.Callvirt, collectionCount);
                return typeof(int);
            }
        }

        // 特殊处理Old8Lang的Length()方法
        // Length()在Old8Lang中是方法，但在.NET的数组中是属性
        if (instance.Id.IdName == "Length" && instance.Ids.Count == 0)
        {
            // 如果是数组类型，使用Length属性
            if (leftType!.IsArray)
            {
                // 获取Length属性
                var lengthProperty = leftType.GetProperty("Length")!;
                ilGenerator.Emit(OpCodes.Callvirt, lengthProperty.GetGetMethod()!);
                return typeof(int);
            }

            // 如果是泛型集合类型，使用Count属性
            if (leftType.IsGenericType && leftType.GetGenericTypeDefinition() == typeof(List<>))
            {
                // 获取Count属性
                var countProperty = leftType.GetProperty("Count")!;
                ilGenerator.Emit(OpCodes.Callvirt, countProperty.GetGetMethod()!);
                return typeof(int);
            }
        }

        // 尝试查找精确匹配的方法
        // 如果没有找到精确匹配，尝试查找参数数量匹配的方法
        var m = leftType!.GetMethod(instance.Id.IdName, [.. types]) ?? leftType.GetMethods()
            .FirstOrDefault(method =>
                method.Name == instance.Id.IdName &&
                method.GetParameters().Length == instance.Ids.Count);

        // 如果找到了方法，检查参数类型是否需要拆箱
        if (m != null)
        {
            var parameters = m.GetParameters();
            // 如果参数类型不匹配（例如栈上是 object，但方法期望 int），需要进行类型转换
            for (int i = 0; i < parameters.Length && i < types.Count; i++)
            {
                var paramType = parameters[i].ParameterType;
                var stackType = types[i];

                // 如果栈上是 object，但方法期望值类型，需要拆箱
                if (stackType == typeof(object) && paramType.IsValueType)
                {
                    // 需要重新生成参数加载代码，这次不装箱
                    // 但这很复杂，因为参数已经在栈上了
                    // 暂时跳过这个优化
                }
            }
        }

        if (m is null)
        {
            // 同名 CLR 实例方法存在、但没有形参个数匹配的重载：按语言口径报参数错误。
            // 否则多余实参要么被首个重载静默截断，要么被当作「方法未找到」的宿主异常。
            // 用户类（LangObject 子类）保持原有「方法未找到」口径，不受内置值的影响。
            if (instance.NamedArgs.Count == 0 && !typeof(LangObject).IsAssignableFrom(leftType!))
            {
                var sameNameMethods = leftType!.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(candidate => candidate.Name == instance.Id.IdName)
                    .ToArray();
                if (sameNameMethods.Length > 0 &&
                    !sameNameMethods.Any(candidate => candidate.GetParameters() is [.., var last] &&
                                                      last.GetCustomAttribute<ParamArrayAttribute>() is not null) &&
                    instance.Ids.Count > sameNameMethods.Max(candidate => candidate.GetParameters().Length))
                {
                    var maxDeclared = sameNameMethods.Max(candidate => candidate.GetParameters().Length);
                    throw new ArgumentError(operation.Position,
                        $"方法 '{instance.Id.IdName}' 期望最多 {maxDeclared} 个参数，实际提供了 {instance.Ids.Count} 个");
                }
            }

            // 省略了带默认值的尾部实参：按登记表补全（接收者与已提供实参已在栈上）。
            if (instance.NamedArgs.Count == 0)
            {
                var defaultResolution = ResolveCallWithDefaults(leftType!, instance, local, isStatic: false);
                if (defaultResolution is not null)
                {
                    var (defaultMethod, defaultArguments, _) = defaultResolution.Value;
                    for (var i = instance.Ids.Count; i < defaultArguments.Length; i++)
                    {
                        defaultArguments[i].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                        types.Add(defaultArguments[i].Accept(new TypeInferenceVisitor(local)) ?? typeof(object));
                    }

                    m = defaultMethod;
                }
            }

            // 尝试查找扩展方法
            Type? extensionType = null;

            if (extensionType != null)
            {
                // 扩展方法的第一个参数是 this 参数（实例本身）
                // 对于泛型类型，需要使用扩展方法期望的类型
                Type firstParamType = leftType;

                // 如果是 List<T>，转换为 List<object?>
                if (leftType.IsGenericType && leftType.GetGenericTypeDefinition() == typeof(List<>))
                {
                    firstParamType = typeof(List<object?>);
                }
                // 如果是 Dictionary<TKey, TValue>，转换为 Dictionary<object, object?>
                else if (leftType.IsGenericType && leftType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
                {
                    firstParamType = typeof(Dictionary<object, object?>);
                }
                // 如果是 ValueTuple，使用 ITuple
                else if (leftType.FullName?.StartsWith("System.ValueTuple") == true)
                {
                    firstParamType = typeof(System.Runtime.CompilerServices.ITuple);
                }

                var extensionTypes = new Type[types.Count + 1];
                extensionTypes[0] = firstParamType;
                types.CopyTo(extensionTypes, 1);

                // 查找精确匹配的扩展方法
                // 如果没有找到精确匹配，尝试查找参数数量匹配的扩展方法
                m = extensionType.GetMethod(instance.Id.IdName, extensionTypes) ?? extensionType.GetMethods()
                    .FirstOrDefault(method =>
                        method.Name == instance.Id.IdName &&
                        method.GetParameters().Length == instance.Ids.Count + 1); // +1 因为扩展方法有 this 参数

                // 如果找到了扩展方法，且左操作数是值类型但扩展方法期望引用类型（如接口），需要装箱
                if (m != null && leftType.IsValueType && !m.GetParameters()[0].ParameterType.IsValueType)
                {
                    // 我们需要装箱 'left'，它在栈的深处，参数之下。
                    // 保存参数
                    var argLocals = new LocalBuilder[types.Count];
                    for (int i = types.Count - 1; i >= 0; i--)
                    {
                        argLocals[i] = ilGenerator.DeclareLocal(types[i]);
                        ilGenerator.Emit(OpCodes.Stloc, argLocals[i]);
                    }

                    // 装箱 left
                    ilGenerator.Emit(OpCodes.Box, leftType);

                    // 恢复参数
                    for (int i = 0; i < types.Count; i++)
                    {
                        ilGenerator.Emit(OpCodes.Ldloc, argLocals[i]);
                    }
                }
            }

            if (m is null)
            {
                // 函数值字段当方法调用（如 `this.validator(x)` 或 `obj.callback(x)`，常见于泛型类特化或 object/function 字段）
                var callableField = leftType.GetField(
                    instance.Id.IdName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (callableField is not null &&
                    (callableField.FieldType == typeof(object) ||
                     typeof(Delegate).IsAssignableFrom(callableField.FieldType) ||
                     typeof(FuncLangValue).IsAssignableFrom(callableField.FieldType) ||
                     typeof(AsyncFuncLangValue).IsAssignableFrom(callableField.FieldType)))
                {
                    // 当前栈：[left, arg0, arg1, ..., argN-1]
                    var argLocals = new LocalBuilder[types.Count];
                    for (int i = types.Count - 1; i >= 0; i--)
                    {
                        argLocals[i] = ilGenerator.DeclareLocal(types[i]);
                        ilGenerator.Emit(OpCodes.Stloc, argLocals[i]);
                    }

                    ilGenerator.Emit(OpCodes.Ldfld, callableField);
                    if (callableField.FieldType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, callableField.FieldType);
                    }

                    ilGenerator.Emit(OpCodes.Ldc_I4, types.Count);
                    ilGenerator.Emit(OpCodes.Newarr, typeof(object));
                    for (int i = 0; i < types.Count; i++)
                    {
                        ilGenerator.Emit(OpCodes.Dup);
                        ilGenerator.Emit(OpCodes.Ldc_I4, i);
                        ilGenerator.Emit(OpCodes.Ldloc, argLocals[i]);
                        if (types[i].IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Box, types[i]);
                        }
                        ilGenerator.Emit(OpCodes.Stelem_Ref);
                    }

                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.InvokeFunctionValue))!);
                    return typeof(object);
                }

                // 语言类实例缺少方法：报 METHOD_NOT_FOUND_ERROR，与解释器/虚拟机同一错误码。
                if (typeof(LangObject).IsAssignableFrom(leftType))
                {
                    throw new MethodNotFoundError(operation, instance.Id.IdName, leftType.Name);
                }

                // 方法未找到，抛出异常
                throw new InvalidOperationError(operation, $"方法 '{instance.Id.IdName}' 未找到",
                    $"无法在类型 '{leftType.Name}' 中找到方法 '{instance.Id.IdName}'，参数类型为: {string.Join(", ", types.Select(t => t.Name))}");
            }
        }

        // 实参在查找方法前已按「原始类型」压栈，但形参可能是 object（未标注类型的参数）
        // 或更窄的数值类型。直接 callvirt 会生成无效 IL（把未装箱的 int 当 object 传），
        // 因此需要时把实参落到局部变量，再按形参类型重新加载。
        EmitInstanceArgumentConversions(ilGenerator, m, types);

        // 对于实例方法使用 Callvirt，对于静态方法（包括扩展方法）使用 Call
        ilGenerator.Emit(m.IsStatic ? OpCodes.Call : OpCodes.Callvirt, m);

        return m.ReturnType;
    }

    /// <summary>
    /// 在当前正在构建的类（<see cref="TypeBuilder"/>）内尝试直接发射 <c>callvirt</c> / <c>call</c>
    /// 调用预登记的 <see cref="MethodBuilder"/> 或已完成基类的 <see cref="MethodInfo"/>。
    /// </summary>
    private static bool TryEmitBuildingClassMethodCall(
        LangExpression left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        TypeBuilder buildingType,
        Operation operation,
        out Type returnType)
    {
        returnType = typeof(object);

        // DynamicMethod（闭包）与异步状态机（独立动态程序集）无法直接引用未完成的 MethodBuilder。
        if (local.IsInDynamicMethod || local.AsyncStateMachineGenerator is not null || local.InClassEnv is not TypeBuilder)
        {
            return false;
        }

        var namedArgs = instance.NamedArgs;
        var hasNamed = namedArgs is { Count: > 0 };
        var namedNames = hasNamed ? namedArgs!.Select(na => na.Name).ToArray() : null;
        var positionalTypes = hasNamed
            ? null
            : instance.Ids.Select(id => id.Accept(new TypeInferenceVisitor(local)) ?? typeof(object)).ToArray();

        if (!local.TryResolveBuildingMethod(
                buildingType,
                instance.Id.IdName,
                instance.Ids.Count,
                namedNames,
                positionalTypes,
                out var pendingMethod,
                out var completedBaseMethod))
        {
            return false;
        }

        MethodInfo targetMethod;
        Type[] paramTypes;
        string[] paramNames;
        bool isStatic;

        if (pendingMethod is not null)
        {
            targetMethod = pendingMethod.Method;
            paramTypes = pendingMethod.ParameterTypes;
            paramNames = pendingMethod.ParameterNames;
            returnType = pendingMethod.ReturnType;
            isStatic = pendingMethod.IsStatic;
        }
        else if (completedBaseMethod is not null)
        {
            var ps = completedBaseMethod.GetParameters();
            targetMethod = completedBaseMethod;
            paramTypes = ps.Select(p => p.ParameterType).ToArray();
            paramNames = ps.Select(p => p.Name ?? string.Empty).ToArray();
            returnType = completedBaseMethod.ReturnType;
            isStatic = completedBaseMethod.IsStatic;
        }
        else
        {
            return false;
        }

        // 若静态方法通过非无副作用表达式调用，退回动态路径以免丢失左侧求值。
        // 泛型类型引用（Result<any,any>.Ok(...)）只是类型名，没有运行期副作用。
        if (isStatic && left is not (ThisExpression or LangId or GenericInstanceExpression { IsFunctionCall: false }))
        {
            return false;
        }

        LangExpression[] orderedArgs;
        if (hasNamed)
        {
            var reordered = new LangExpression?[paramTypes.Length];
            for (var i = 0; i < instance.Ids.Count; i++)
            {
                reordered[i] = instance.Ids[i];
            }

            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var namedArg in namedArgs!)
            {
                if (!seenNames.Add(namedArg.Name))
                {
                    throw new ArgumentError(namedArg.Position,
                        $"方法 '{instance.Id.IdName}' 的命名参数 '{namedArg.Name}' 重复");
                }

                var paramIndex = Array.FindIndex(paramNames, name => name == namedArg.Name);
                if (paramIndex < 0)
                {
                    throw new ArgumentError(namedArg.Position,
                        $"方法 '{instance.Id.IdName}' 没有名为 '{namedArg.Name}' 的参数");
                }

                if (reordered[paramIndex] is not null)
                {
                    throw new ArgumentError(namedArg.Position,
                        $"方法 '{instance.Id.IdName}' 的参数 '{namedArg.Name}' 已由位置参数提供");
                }

                reordered[paramIndex] = namedArg.Value;
            }

            for (var i = 0; i < paramTypes.Length; i++)
            {
                if (reordered[i] is null)
                {
                    throw new ArgumentError(operation.Position,
                        $"方法 '{instance.Id.IdName}' 缺少必需参数 '{(string.IsNullOrEmpty(paramNames[i]) ? $"arg{i}" : paramNames[i])}'");
                }
            }

            orderedArgs = reordered.Select(expr => expr!).ToArray();
        }
        else
        {
            orderedArgs = instance.Ids.ToArray();
        }

        if (!isStatic)
        {
            left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        }

        for (var i = 0; i < orderedArgs.Length; i++)
        {
            orderedArgs[i].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var actualType = orderedArgs[i].Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (NeedConversion(actualType, paramTypes[i]))
            {
                EmitArgumentConversion(ilGenerator, actualType, paramTypes[i]);
            }
        }

        ilGenerator.Emit(isStatic ? OpCodes.Call : OpCodes.Callvirt, targetMethod);
        return true;
    }

    /// <summary>
    /// 处理带命名实参的普通实例方法调用（如 <c>calc.compute(op: "add", y: 15, x: 25)</c>）。
    /// </summary>
    private static Type GenerateNamedArgumentInstanceMethodCall(
        LangExpression left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Type leftType,
        Operation operation)
    {
        var namedArgs = instance.NamedArgs!;
        var totalArgs = instance.Ids.Count + namedArgs.Count;

        // 先按名字与参数总数找候选方法；若有重载，优先所有命名参数名都匹配的那个。
        // 形参多于实参时，缺位必须能在默认值登记表中补齐。
        var candidates = leftType.GetMethods()
            .Where(method => method.Name == instance.Id.IdName)
            .ToList();

        var m = candidates.FirstOrDefault(method =>
                {
                    var ps = method.GetParameters();
                    return ps.Length >= totalArgs &&
                           namedArgs.All(na => ps.Any(p => p.Name == na.Name)) &&
                           (ps.Length == totalArgs ||
                            local.TryGetClassMethodDefaults(leftType, instance.Id.IdName, ps.Length, out _));
                })
                ?? candidates.FirstOrDefault(method => method.GetParameters().Length == totalArgs);

        if (m is null)
        {
            throw new InvalidOperationError(operation, $"方法 '{instance.Id.IdName}' 未找到",
                $"无法在类型 '{leftType.Name}' 中找到接受 {totalArgs} 个参数的方法 '{instance.Id.IdName}'");
        }

        var parameters = m.GetParameters();
        var reordered = new LangExpression?[parameters.Length];
        for (var i = 0; i < instance.Ids.Count; i++)
        {
            reordered[i] = instance.Ids[i];
        }

        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var namedArg in namedArgs)
        {
            if (!seenNames.Add(namedArg.Name))
            {
                throw new ArgumentError(namedArg.Position,
                    $"方法 '{instance.Id.IdName}' 的命名参数 '{namedArg.Name}' 重复");
            }

            var paramIndex = Array.FindIndex(parameters, p => p.Name == namedArg.Name);
            if (paramIndex < 0)
            {
                throw new ArgumentError(namedArg.Position,
                    $"方法 '{instance.Id.IdName}' 没有名为 '{namedArg.Name}' 的参数");
            }

            if (reordered[paramIndex] is not null)
            {
                throw new ArgumentError(namedArg.Position,
                    $"方法 '{instance.Id.IdName}' 的参数 '{namedArg.Name}' 已由位置参数提供");
            }

            reordered[paramIndex] = namedArg.Value;
        }

        local.TryGetClassMethodDefaults(leftType, instance.Id.IdName, parameters.Length, out var defaults);
        for (var i = 0; i < parameters.Length; i++)
        {
            reordered[i] ??= defaults is not null && i < defaults.Length ? defaults[i] : null;
            if (reordered[i] is null)
            {
                throw new ArgumentError(operation.Position,
                    $"方法 '{instance.Id.IdName}' 缺少必需参数 '{parameters[i].Name ?? $"arg{i}"}'");
            }
        }

        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argTypes = new List<Type>(parameters.Length);
        foreach (var expr in reordered)
        {
            expr!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argType = expr.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            argTypes.Add(argType);
        }

        EmitInstanceArgumentConversions(ilGenerator, m, argTypes);
        ilGenerator.Emit(m.IsStatic ? OpCodes.Call : OpCodes.Callvirt, m);
        return m.ReturnType;
    }

    /// <summary>
    /// 按目标方法形参类型转换已压栈的实参。
    /// </summary>
    /// <remarks>
    /// 实参先在调用点按原始类型求值（栈上已经有接收者），这里把它们按逆序落到局部变量，
    /// 再按形参类型逐个装箱/拆箱/数值转换后重新压栈；不需要转换时保持原样。
    /// </remarks>
    private static void EmitInstanceArgumentConversions(
        ILGenerator ilGenerator,
        MethodInfo method,
        List<Type> argumentTypes)
    {
        var parameters = method.GetParameters();
        if (parameters.Length != argumentTypes.Count) return;

        var conversions = new (Type From, Type To)[parameters.Length];
        var anyNeeded = false;
        for (var i = 0; i < parameters.Length; i++)
        {
            var from = argumentTypes[i];
            var to = parameters[i].ParameterType;
            conversions[i] = (from, to);
            if (NeedConversion(from, to)) anyNeeded = true;
        }

        if (!anyNeeded) return;

        var locals = new LocalBuilder[argumentTypes.Count];
        for (var i = argumentTypes.Count - 1; i >= 0; i--)
        {
            locals[i] = ilGenerator.DeclareLocal(argumentTypes[i]);
            ilGenerator.Emit(OpCodes.Stloc, locals[i]);
        }

        for (var i = 0; i < argumentTypes.Count; i++)
        {
            ilGenerator.Emit(OpCodes.Ldloc, locals[i]);
            EmitArgumentConversion(ilGenerator, conversions[i].From, conversions[i].To);
        }
    }

    private static bool NeedConversion(Type from, Type to)
    {
        if (from == to) return false;
        if (to == typeof(object)) return from.IsValueType;
        if (to.IsValueType) return from == typeof(object) || IsNumericType(from) || IsNumericType(to);

        // 引用类型之间不做 castclass：`{1, 2, 3}` 的静态类型是 List<object>，
        // 而形参可能写成 list<int>；强行 castclass 会在运行期抛 InvalidCastException，
        // 而这类「集合字面量 vs 具体泛型」的宽松匹配是既有行为，保持原样。
        return false;
    }

    private static void EmitArgumentConversion(ILGenerator ilGenerator, Type from, Type to)
    {
        if (from == to) return;

        if (to == typeof(object))
        {
            if (from.IsValueType) ilGenerator.Emit(OpCodes.Box, from);
            return;
        }

        if (to.IsValueType)
        {
            if (from == typeof(object))
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, to);
                return;
            }

            if (IsNumericType(from) && IsNumericType(to))
            {
                if (to == typeof(double)) ilGenerator.Emit(OpCodes.Conv_R8);
                else if (to == typeof(float)) ilGenerator.Emit(OpCodes.Conv_R4);
                else if (to == typeof(long)) ilGenerator.Emit(OpCodes.Conv_I8);
                else if (to == typeof(short)) ilGenerator.Emit(OpCodes.Conv_I2);
                else if (to == typeof(byte)) ilGenerator.Emit(OpCodes.Conv_U1);
                else if (to == typeof(sbyte)) ilGenerator.Emit(OpCodes.Conv_I1);
                else if (to == typeof(ushort)) ilGenerator.Emit(OpCodes.Conv_U2);
                else if (to == typeof(uint)) ilGenerator.Emit(OpCodes.Conv_U4);
                else if (to == typeof(ulong)) ilGenerator.Emit(OpCodes.Conv_U8);
                else ilGenerator.Emit(OpCodes.Conv_I4);
                return;
            }

            return;
        }

    }

    /// <summary>
    /// 为「原生集合接收者 + 只有解释器实现的实例方法」发射运行期桥接调用。
    /// </summary>
    /// <remarks>
    /// 方法解析、实参包装与结果还原都在
    /// <see cref="IlNativeCollectionBridge"/> 中完成；这里只负责按解析出的
    /// 声明返回类型决定 <c>pop</c> / <c>unbox.any</c> / <c>castclass</c>，
    /// 并与 <see cref="InstanceMethodTypeResolver.InferIlBridgeReturnType"/>
    /// （类型推断）保持同一映射。
    /// </remarks>
    internal static bool TryEmitIlBridgeInstanceMethodCall(
        LangExpression left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Type leftType,
        out Type returnType)
    {
        returnType = typeof(object);

        // 轻量原生快速路径：高频 List<object> / Dictionary<object, object> 方法直接调用静态 Helper，
        // 避免走 IlNativeCollectionBridge 包装成解释器值再回写的开销。
        if (TryEmitFastNativeCollectionHelper(left, instance, ilGenerator, local, leftType, out returnType))
        {
            return true;
        }

        var method = InstanceMethodTypeResolver.ResolveIlBridgeMethod(leftType, instance, local, out var mappedType);
        if (method is null)
        {
            return false;
        }

        Type declaredType;
        try
        {
            declaredType = method.GetReturnType(mappedType, instance.Ids, local);
        }
        catch
        {
            declaredType = typeof(object);
        }

        returnType = InstanceMethodTypeResolver.MapIlBridgeReturnType(declaredType);

        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        if (leftType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, leftType);
        }

        ilGenerator.Emit(OpCodes.Ldstr, instance.Id.IdName);
        ilGenerator.Emit(OpCodes.Ldc_I4, instance.Ids.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < instance.Ids.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            IlValueBridge.EmitLoadWrapped(instance.Ids[index], ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        // 把编译期解析出的具体方法类型传给运行期：同一方法名可能有多个重载
        // （例如 First() / First(predicate)），仅凭参数个数在运行期重新解析会选错。
        ilGenerator.Emit(OpCodes.Ldtoken, method.GetType());
        ilGenerator.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlNativeCollectionBridge).GetMethod(nameof(IlNativeCollectionBridge.Invoke))!);

        if (returnType == typeof(VoidLangValue))
        {
            // 无返回值的方法：桥接调用返回 native 结果（void 为 null），这里换成语言层统一空值，
            // 让「结果被捕获/继续使用」的写法也能生成合法 IL。
            ilGenerator.Emit(OpCodes.Pop);
            ilGenerator.Emit(OpCodes.Ldsfld,
                typeof(VoidLangValue).GetField(nameof(VoidLangValue.Instance))!);
        }
        else if (returnType == typeof(void))
        {
            ilGenerator.Emit(OpCodes.Pop);
        }
        else if (returnType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
        }
        else if (returnType != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Castclass, returnType);
        }

        return true;
    }

    private static bool TryEmitFastNativeCollectionHelper(
        LangExpression left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Type leftType,
        out Type returnType,
        bool skipExpectedReturnCheck = false)
    {
        returnType = typeof(object);
        var name = instance.Id.IdName;
        int argCount = instance.Ids.Count;
        var helperType = typeof(IlFastCollectionHelper);
        MethodInfo? targetMethod = null;

        if (leftType == typeof(List<object>))
        {
            targetMethod = (name, argCount) switch
            {
                ("Add" or "add", 1) => helperType.GetMethod(nameof(IlFastCollectionHelper.ListAddAndReturn)),
                ("Count" or "Length", 0) => helperType.GetMethod(nameof(IlFastCollectionHelper.ListCount)),
                ("IsEmpty", 0) => helperType.GetMethod(nameof(IlFastCollectionHelper.ListIsEmpty)),
                ("Contains", 1) => helperType.GetMethod(nameof(IlFastCollectionHelper.ListContains)),
                ("IndexOf", 1) => helperType.GetMethod(nameof(IlFastCollectionHelper.ListIndexOf)),
                ("Pop", 0) => helperType.GetMethod(nameof(IlFastCollectionHelper.ListPop)),
                ("Clear", 0) => helperType.GetMethod(nameof(IlFastCollectionHelper.ListClear)),
                ("Reverse", 0) => helperType.GetMethod(nameof(IlFastCollectionHelper.ListReverse)),
                ("Join", 1) => helperType.GetMethod(nameof(IlFastCollectionHelper.ListJoin)),
                _ => null
            };
        }
        else if (leftType == typeof(Dictionary<object, object>))
        {
            targetMethod = (name, argCount) switch
            {
                ("Count" or "Length", 0) => helperType.GetMethod(nameof(IlFastCollectionHelper.DictCount)),
                ("IsEmpty", 0) => helperType.GetMethod(nameof(IlFastCollectionHelper.DictIsEmpty)),
                ("ContainsKey", 1) => helperType.GetMethod(nameof(IlFastCollectionHelper.DictContainsKey)),
                ("Remove" or "Delete", 1) => helperType.GetMethod(nameof(IlFastCollectionHelper.DictRemove)),
                ("Clear", 0) => helperType.GetMethod(nameof(IlFastCollectionHelper.DictClear)),
                ("Keys", 0) => helperType.GetMethod(nameof(IlFastCollectionHelper.DictKeys)),
                ("Values", 0) => helperType.GetMethod(nameof(IlFastCollectionHelper.DictValues)),
                _ => null
            };
        }

        if (targetMethod == null)
        {
            return false;
        }

        if (!skipExpectedReturnCheck)
        {
            var expectedReturn = InstanceMethodTypeResolver.InferIlBridgeReturnType(leftType, instance, local);
            if (expectedReturn != null && expectedReturn != targetMethod.ReturnType)
            {
                // 返回类型签名与类型推断不一致时不走快路径，确保与 TypeInferenceVisitor 严格一致
                return false;
            }
        }

        var compiler = RuntimeVisitors.CreateCompiler(ilGenerator, local);
        left.Accept(compiler);
        var parameters = targetMethod.GetParameters();
        for (int i = 0; i < argCount; i++)
        {
            var argExpr = instance.Ids[i];
            var argType = argExpr.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            argExpr.Accept(compiler);
            var paramType = parameters[i + 1].ParameterType;
            IlTypeCoercion.Emit(ilGenerator, argType, paramType);
        }

        ilGenerator.Emit(OpCodes.Call, targetMethod);
        returnType = targetMethod.ReturnType;
        return true;
    }

    internal static Type GenerateLockedVariableMethodCall(
        LangExpression left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Operation operation)
    {
        var methodName = instance.Id.IdName;
        var method = methodName switch
        {
            "Set" when instance.Ids.Count == 1 => typeof(LockedVariableLangValue)
                .GetMethod(nameof(LockedVariableLangValue.SetIlValue)),
            "Get" when instance.Ids.Count == 0 => typeof(LockedVariableLangValue)
                .GetMethod(nameof(LockedVariableLangValue.GetIlValue)),
            "Add" when instance.Ids.Count == 1 => typeof(LockedVariableLangValue)
                .GetMethod(nameof(LockedVariableLangValue.AddIlValue)),
            "Update" when instance.Ids.Count == 1 => typeof(LockedVariableLangValue)
                .GetMethod(nameof(LockedVariableLangValue.UpdateIlValue)),
            "Increment" when instance.Ids.Count == 0 => typeof(LockedVariableLangValue)
                .GetMethod(nameof(LockedVariableLangValue.IncrementIlValue)),
            "Decrement" when instance.Ids.Count == 0 => typeof(LockedVariableLangValue)
                .GetMethod(nameof(LockedVariableLangValue.DecrementIlValue)),
            _ => null
        };

        if (method is null)
        {
            // 已知的原子成员签名不匹配时沿用编译期拒绝契约（如 Increment(1)）。
            if (methodName is "Set" or "Get" or "Add" or "Update" or "Increment" or "Decrement")
            {
                throw new InvalidOperationError(operation,
                    $"锁定变量不支持方法 '{methodName}'");
            }

            // 解释器把未列出的成员转发给内部值处理（Lock("abc").ToStr() 等）；
            // 这里在运行期解包后走同一动态成员分派，保持三种模式的成员集合一致。
            left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(LockedVariableLangValue).GetMethod(nameof(LockedVariableLangValue.GetIlValue))!);
            ilGenerator.Emit(OpCodes.Ldstr, methodName);
            ilGenerator.Emit(OpCodes.Ldc_I4, instance.Ids.Count);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            for (var index = 0; index < instance.Ids.Count; index++)
            {
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4, index);
                instance.Ids[index].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                var argumentType = instance.Ids[index].Accept(new TypeInferenceVisitor(local));
                if (argumentType is { IsValueType: true })
                {
                    ilGenerator.Emit(OpCodes.Box, argumentType);
                }

                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }

            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(InvokeDynamicObjectMethod))!);
            return typeof(object);
        }

        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        foreach (var argument in instance.Ids)
        {
            argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (argumentType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, argumentType);
            }
        }

        ilGenerator.Emit(OpCodes.Callvirt, method);
        return method.ReturnType;
    }

    internal static bool IsNumericType(Type type) => type == typeof(int) || type == typeof(double) ||
                                                     type == typeof(float) || type == typeof(long) ||
                                                     type == typeof(short) || type == typeof(byte);

    private static bool IsAsyncSequenceStaticReceiver(Type type)
    {
        if (type == typeof(NativeAsyncSequenceValue) ||
            type == typeof(AsyncSequenceLangValue) ||
            type == typeof(IAsyncSequenceProvider) ||
            type == typeof(IlAsyncGeneratorStream) ||
            typeof(IAsyncSequenceProvider).IsAssignableFrom(type) ||
            typeof(IlAsyncGeneratorStream).IsAssignableFrom(type))
        {
            return true;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>))
        {
            return true;
        }

        return typeof(IEnumerable<Type>).IsAssignableFrom(type) &&
               type.GetInterfaces().Any(candidate =>
                   candidate.IsGenericType &&
                   candidate.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>));
    }

    /// <summary>
    /// 为静态类型未知的接收者生成运行期实例方法调用。
    /// </summary>
    internal static Type GenerateDynamicObjectMethodCall(
        LangExpression left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var receiverType = left.Accept(new TypeInferenceVisitor(local));
        if (receiverType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, receiverType);
        }

        // 动态集合接收者保留运行期 guard；0/1 实参无需先分配 object[]。
        // 命名实参与其它元数沿用既有分派。
        if (instance.NamedArgs.Count == 0 &&
            ((instance.Ids.Count == 0 && instance.Id.IdName is "Count" or "Length" or "IsEmpty") ||
             (instance.Ids.Count == 1 && instance.Id.IdName is "Add" or "add")))
        {
            ilGenerator.Emit(OpCodes.Ldstr, instance.Id.IdName);
            if (instance.Ids.Count == 1)
            {
                var argument = instance.Ids[0];
                argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                var argumentType = argument.Accept(new TypeInferenceVisitor(local));
                if (argumentType is { IsValueType: true }) ilGenerator.Emit(OpCodes.Box, argumentType);
            }
            ilGenerator.Emit(OpCodes.Call, typeof(DotOperatorILHelper).GetMethod(
                instance.Ids.Count == 0 ? nameof(InvokeDynamicObjectMethod0) : nameof(InvokeDynamicObjectMethod1))!);
            return typeof(object);
        }

        ilGenerator.Emit(OpCodes.Ldstr, instance.Id.IdName);
        ilGenerator.Emit(OpCodes.Ldc_I4, instance.Ids.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));

        for (var index = 0; index < instance.Ids.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            instance.Ids[index].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = instance.Ids[index].Accept(new TypeInferenceVisitor(local));
            if (argumentType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, argumentType);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        if (instance.NamedArgs.Count > 0)
        {
            ilGenerator.Emit(OpCodes.Ldc_I4, instance.NamedArgs.Count);
            ilGenerator.Emit(OpCodes.Newarr, typeof(string));
            for (var index = 0; index < instance.NamedArgs.Count; index++)
            {
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4, index);
                ilGenerator.Emit(OpCodes.Ldstr, instance.NamedArgs[index].Name);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }

            ilGenerator.Emit(OpCodes.Ldc_I4, instance.NamedArgs.Count);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            for (var index = 0; index < instance.NamedArgs.Count; index++)
            {
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4, index);
                var namedArgument = instance.NamedArgs[index].Value;
                namedArgument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                var namedArgumentType = namedArgument.Accept(new TypeInferenceVisitor(local));
                if (namedArgumentType is { IsValueType: true })
                {
                    ilGenerator.Emit(OpCodes.Box, namedArgumentType);
                }

                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }

            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(InvokeDynamicObjectMethodNamed))!);
            return typeof(object);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(DotOperatorILHelper).GetMethod(nameof(InvokeDynamicObjectMethod))!);
        return typeof(object);
    }

    // 只快取原生 List<object?> 的已有行为；其他类型继续交给通用语言分派。
    // 无静态缓存、无持有集合的额外对象，别名和逃逸仍共享原集合。
    public static object? InvokeDynamicObjectMethod0(object? receiver, string methodName)
    {
        if (receiver is List<object?> list)
        {
            switch (methodName)
            {
                case "Count": case "Length": return list.Count;
                case "IsEmpty": return list.Count == 0;
            }
        }
        return InvokeDynamicObjectMethod(receiver, methodName, []);
    }

    public static object? InvokeDynamicObjectMethod1(object? receiver, string methodName, object? argument)
    {
        if (receiver is List<object?> list && methodName is "Add" or "add")
        {
            argument = argument is LangValueType value ? IlValueBridge.Unwrap(value) : argument;
            // 与解释器 ListLangValue.Add 的锁语义保持一致：并发模式下 List<T> 的
            // _size 读改写在多线程 Add 时会丢失元素。
            lock (list)
            {
                list.Add(argument);
            }

            return argument;
        }
        return InvokeDynamicObjectMethod(receiver, methodName, [argument]);
    }

    /// <summary>
    /// 使用运行期 CLR 类型调用对象方法，供静态类型为 <see cref="object"/> 的链式访问使用。
    /// </summary>
    public static object? InvokeDynamicObjectMethod(object? receiver, string methodName, object?[] arguments)
    {
        return InvokeDynamicObjectMethodCore(receiver, methodName, arguments);
    }

    public static object? InvokeDynamicObjectMethodNamed(object? receiver, string methodName, object?[] arguments,
        string?[]? namedNames, object?[]? namedValues)
    {
        if (LangErrorBridge.GetErrorCapture(receiver) is not null)
        {
            var position = IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();
            if (BusinessErrorRuntime.GetState(receiver) is not null)
            {
                if (LangErrorBridge.TryInvokeMember(receiver, methodName, arguments,
                        namedNames, namedValues, position, out var businessResult))
                    return businessResult;
            }
            else
            {
                return LangErrorBridge.InvokeMemberOrThrow(receiver, methodName, arguments,
                    namedNames, namedValues, position);
            }
        }

        if (Runtime.AsyncSequenceInstanceRuntime.IsAsyncMethodName(methodName) &&
            (Runtime.AsyncSequenceInstanceRuntime.IsAsyncReceiver(receiver) ||
             (methodName == "AsAsync" && Runtime.AsyncSequenceInstanceRuntime.CanHandleAsAsync(receiver))))
        {
            return Runtime.AsyncSequenceInstanceRuntime.InvokeDynamicNamed(
                receiver, methodName, arguments, namedNames, namedValues);
        }

        if (Runtime.LazySequenceInstanceRuntime.IsLazyReceiver(receiver))
        {
            return Runtime.LazySequenceInstanceRuntime.InvokeDynamicNamed(
                receiver, methodName, arguments, namedNames, namedValues);
        }

        return InvokeDynamicObjectMethod(receiver, methodName, arguments);
    }

    private static object? InvokeDynamicObjectMethodCore(object? receiver, string methodName, object?[] arguments)
    {
        if (LangErrorBridge.GetErrorCapture(receiver) is not null)
        {
            var position = IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();
            if (BusinessErrorRuntime.GetState(receiver) is not null)
            {
                if (LangErrorBridge.TryInvokeMember(receiver, methodName, arguments, null, null,
                        position, out var businessResult))
                    return businessResult;
            }
            else
            {
                return LangErrorBridge.InvokeMemberOrThrow(receiver, methodName, arguments, null, null, position);
            }
        }

        // 语言层 GetType() 与全局 TypeOf 等价；null 也给出 "Null"，不落到 CLR 反射。
        if (methodName == "GetType" && arguments.Length == 0)
        {
            return ReflectionHelper.TypeOf(receiver);
        }

        if (receiver is null)
        {
            // 与解释器/VM 一致：空引用的 ToStr() 返回 "null"。
            if (methodName == "ToStr" && arguments.Length == 0)
            {
                return "null";
            }

            throw new NullReferenceException($"无法在 null 上调用方法 '{methodName}'");
        }

        if (methodName == "ToStr" && arguments.Length == 0)
        {
            return Runtime.VMValueFormatter.ToDisplayString(receiver);
        }

        if (Runtime.AsyncSequenceInstanceRuntime.IsAsyncMethodName(methodName) &&
            (Runtime.AsyncSequenceInstanceRuntime.IsAsyncReceiver(receiver) ||
             (methodName == "AsAsync" && Runtime.AsyncSequenceInstanceRuntime.CanHandleAsAsync(receiver))))
        {
            return Runtime.AsyncSequenceInstanceRuntime.InvokeDynamic(receiver, methodName, arguments);
        }

        if (Runtime.LazySequenceInstanceRuntime.IsLazyReceiver(receiver))
        {
            return Runtime.LazySequenceInstanceRuntime.InvokeDynamic(receiver, methodName, arguments);
        }

        // 用户类实例（LangObject 子类）自身没有同名方法时，回退到按类名登记的扩展方法。
        if (receiver is LangObject classReceiver)
        {
            var wrappedArguments = arguments
                .Select(argument => (LangExpression)IlValueBridge.Wrap(argument))
                .ToList();
            var receiverClassName = classReceiver.GetType().Name;
            var extensionScope = Compiler.RuntimeGlobalWriter.CurrentManager?.Extensions;
            var classExtension = extensionScope?.ResolveClassMethod(
                receiverClassName, methodName, wrappedArguments, local: null);
            if (classExtension is null &&
                Old8Lang.Execution.UnionRuntime.TryGetUnionParts(classReceiver, out var unionClassName, out _, out _, out _) &&
                !string.Equals(unionClassName, receiverClassName, StringComparison.Ordinal))
            {
                classExtension = extensionScope?.ResolveClassMethod(
                    unionClassName, methodName, wrappedArguments, local: null);
            }
            if (classExtension is ExtensionMethodWrapper wrapper)
            {
                return ExtensionMethodWrapper.InvokeNativeExtension(wrapper, classReceiver, arguments);
            }
        }

        if (receiver is IDictionary dictionary &&
            methodName.Equals("GetOrElse", StringComparison.OrdinalIgnoreCase) && arguments.Length == 2)
        {
            return dictionary.Contains(arguments[0]!) ? dictionary[arguments[0]!] : arguments[1];
        }

        var type = receiver.GetType();
        if (arguments.Length == 0 && methodName is "Count" or "Length")
        {
            // 静态类型为 object 的元组（切片结果、字典键值对）是原生 ValueTuple，
            // 其 Length 只以 ITuple 显式实现存在，反射查不到属性。
            if (receiver is System.Runtime.CompilerServices.ITuple dynamicTuple)
            {
                return dynamicTuple.Length;
            }

            var property = type.GetProperty(methodName, BindingFlags.Public | BindingFlags.Instance);
            if (property?.CanRead == true)
            {
                return property.GetValue(receiver);
            }

            // Old8Lang 的集合同时允许 Count()/Length()；CLR List<T> 仅公开 Count。
            if (receiver is ICollection collection)
            {
                return collection.Count;
            }
        }

        // 字典索引后的集合静态类型为 object；数组本身没有 Old8Lang 的 Reduce CLR 方法。
        // 在运行期重新桥接为语言值，复用已验证的 Reduce helper。兼容历史的
        // Reduce(initialValue, reducer) 调用形式，同时保留 API 文档的 reducer-first 形式。
        if (methodName.Equals("Reduce", StringComparison.OrdinalIgnoreCase) && arguments.Length == 2 &&
            receiver is IEnumerable)
        {
            var collection = IlValueBridge.Wrap(receiver);
            var first = IlValueBridge.Wrap(arguments[0]);
            var second = IlValueBridge.Wrap(arguments[1]);
            if (first is FuncLangValue)
            {
                return InstanceMethods.Implementations.Generic.LangListReduceMethod
                    .ReduceWithInitialHelper(collection, first, second);
            }

            if (second is FuncLangValue)
            {
                return InstanceMethods.Implementations.Generic.LangListReduceMethod
                    .ReduceWithInitialHelper(collection, second, first);
            }
        }

        // 锁定包装器（R02）：动态接收者也要提供与解释器一致的成员矩阵；
        // CLR 方法名是 *IlValue，按语言成员名反射找不到，需显式分派。
        if (receiver is LockedVariableLangValue lockedVariable)
        {
            switch (methodName)
            {
                case "Get" when arguments.Length == 0:
                    return lockedVariable.GetIlValue();
                case "Set" when arguments.Length == 1:
                    lockedVariable.SetIlValue(arguments[0]);
                    return null;
                case "Update" when arguments.Length == 1:
                    return lockedVariable.UpdateIlValue(arguments[0]);
                case "Increment" when arguments.Length == 0:
                    return lockedVariable.IncrementIlValue();
                case "Decrement" when arguments.Length == 0:
                    return lockedVariable.DecrementIlValue();
                case "Add" when arguments.Length == 1:
                    return lockedVariable.AddIlValue(arguments[0]);
                default:
                    // 解释器把未知成员转发给内部值处理，动态路径保持同一语义。
                    return InvokeDynamicObjectMethod(lockedVariable.GetIlValue(), methodName, arguments);
            }
        }

        // 静态类型为 object 的运行期值是语言值（如 Thread.Join 返回的结果）：
        // 用解释器的实例方法表分派，保证 list.Count() / list.Add() 等与解释器一致。
        // 装箱 char（字符串 for-in 的元素、动态 char 槽位）也走这里：System.Char 上
        // 没有语言的实例方法（ToUpper/ToInt 等在 CLR 里是静态方法），按反射调用会报
        // 「方法未找到」，与解释器、VM 的 Char 语义不一致。
        var languageReceiver = receiver as LangValueType ?? WrapDynamicCharReceiver(receiver);
        if (languageReceiver is not null)
        {
            // IL 代码生成不经过解释器的实例方法分派；动态分派同样要先确保注册表已初始化。
            InstanceMethodInitializer.EnsureInitialized();
            var wrappedArguments = arguments
                .Select(argument => (LangExpression)IlValueBridge.Wrap(argument))
                .ToList();
            var runtimeExtensionScope = Compiler.RuntimeGlobalWriter.CurrentManager?.Extensions;
            var instanceMethod = ScopedInstanceMethodResolver
                .ResolveMethod(runtimeExtensionScope, languageReceiver.GetType(), methodName, wrappedArguments, local: null);

            if (instanceMethod is not null)
            {
                var manager = Compiler.RuntimeGlobalWriter.CurrentManager ??
                              new Interpreter.VariateManager();
                var result = instanceMethod.Execute(languageReceiver, wrappedArguments, manager, new SourcePosition());
                // VoidLangValue 保留语言值形态：解包成原生 null 后，后续 ToStr()/字符串拼接
                // 会按 NullLangValue 语义得到 "null"，与解释器的空字符串不一致。
                return result is VoidLangValue ? result : IlValueBridge.Unwrap(result);
            }

            // 注册表声明了同名语言方法、但实参超出声明形参：按语言口径报参数错误，
            // 不能继续回落 CLR 同名方法（如 int.ToString(string) 的格式化重载）。
            if (ScopedInstanceMethodResolver.TryGetDeclaredMaxArgumentCount(
                    Compiler.RuntimeGlobalWriter.CurrentManager?.Extensions, [languageReceiver.GetType()],
                    methodName, out var declaredMaxArgumentCount) &&
                arguments.Length > declaredMaxArgumentCount)
            {
                throw new ArgumentError(new SourcePosition(),
                    $"方法 '{methodName}' 期望最多 {declaredMaxArgumentCount} 个参数，实际提供了 {arguments.Length} 个");
            }
        }

        // 字典索引或动态变量得到的集合静态类型是 object；运行期再判定它是否为原生集合，
        // 是则复用语言实例方法桥接，保证与解释器一致的方法集合（Chunk / GroupBy / Permutations 等）。
        if ((receiver is Array || receiver is IDictionary || receiver is IList) &&
            IlNativeCollectionBridge.TryInvoke(receiver, methodName, arguments, methodType: null,
                out var languageResult))
        {
            return languageResult;
        }

        // 同名 CLR 实例方法存在、但没有形参个数匹配的重载：按语言口径报参数错误，
        // 避免静默截断（Equals(a, b) 命中 object.Equals(object, object) 式的误判）。
        if (!typeof(LangObject).IsAssignableFrom(type))
        {
            // 内置值类型映射到语言类型后，先按注册表声明的形参上限判定，
            // 保证动态接收者与静态类型接收者的报错口径一致。
            var mappedLanguageType = InstanceMethodTypeResolver.MapToLangValueType(type);
            if (ScopedInstanceMethodResolver.TryGetDeclaredMaxArgumentCount(
                    Compiler.RuntimeGlobalWriter.CurrentManager?.Extensions, [mappedLanguageType], methodName,
                    out var declaredLanguageMax) &&
                arguments.Length > declaredLanguageMax)
            {
                throw new ArgumentError(new SourcePosition(),
                    $"方法 '{methodName}' 期望最多 {declaredLanguageMax} 个参数，实际提供了 {arguments.Length} 个");
            }

            var sameNameMethods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(candidate => candidate.Name == methodName)
                .ToArray();
            if (sameNameMethods.Length > 0 &&
                !sameNameMethods.Any(candidate => candidate.GetParameters() is [.., var last] &&
                                                  last.GetCustomAttribute<ParamArrayAttribute>() is not null) &&
                arguments.Length > sameNameMethods.Max(candidate => candidate.GetParameters().Length))
            {
                var declaredMax = sameNameMethods.Max(candidate => candidate.GetParameters().Length);
                throw new ArgumentError(new SourcePosition(),
                    $"方法 '{methodName}' 期望最多 {declaredMax} 个参数，实际提供了 {arguments.Length} 个");
            }
        }

        var method = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(candidate => candidate.Name == methodName && ParametersMatch(candidate.GetParameters(), arguments))
            .OrderBy(candidate => candidate.GetParameters().Length)
            .FirstOrDefault();

        // 若精确匹配未命中，尝试安全的数值拓宽匹配（如 int -> double / long，与解释器/VM 的原生调用一致）。
        var usedNumericWidening = false;
        if (method is null)
        {
            method = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(candidate => candidate.Name == methodName &&
                                    ParametersMatch(candidate.GetParameters(), arguments, allowNumericWidening: true))
                .OrderBy(candidate => candidate.GetParameters().Length)
                .FirstOrDefault();
            usedNumericWidening = method is not null;
        }

        // 类体内的 this.method() 走这里分派：语言层的 private 方法在 CLR 上是私有方法，
        // 只在公有方法里找不到时再退到非公有成员，避免误绑到基类的内部方法。
        method ??= type.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(candidate => candidate.Name == methodName && ParametersMatch(candidate.GetParameters(), arguments))
            .OrderBy(candidate => candidate.GetParameters().Length)
            .FirstOrDefault();

        if (method is null)
        {
            method = type.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(candidate => candidate.Name == methodName &&
                                    ParametersMatch(candidate.GetParameters(), arguments, allowNumericWidening: true))
                .OrderBy(candidate => candidate.GetParameters().Length)
                .FirstOrDefault();
            usedNumericWidening = method is not null;
        }

        if (method is null)
        {
            // 类体内（含泛型类特化）通过 `this.field(args)` 调用函数值字段
            var field = type.GetField(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (field is not null)
            {
                var fieldValue = field.GetValue(receiver);
                if (fieldValue is Delegate or FuncLangValue or AsyncFuncLangValue)
                {
                    return IlValueBridge.InvokeFunctionValue(fieldValue, arguments);
                }
            }

            var property = type.GetProperty(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (property?.CanRead == true)
            {
                var propValue = property.GetValue(receiver);
                if (propValue is Delegate or FuncLangValue or AsyncFuncLangValue)
                {
                    return IlValueBridge.InvokeFunctionValue(propValue, arguments);
                }
            }

            // 语言类实例缺少方法：与解释器/虚拟机一致报 METHOD_NOT_FOUND_ERROR，
            // 让 catch 能拿到带有 ErrorCode 的语言错误对象。
            if (receiver is LangObject)
            {
                InstanceMethodInitializer.EnsureInitialized();
                var wrappedArguments = arguments
                    .Select(argument => (LangExpression)IlValueBridge.Wrap(argument))
                    .ToList();
                var builtinMethod = ScopedInstanceMethodResolver
                    .ResolveMethod(Compiler.RuntimeGlobalWriter.CurrentManager?.Extensions,
                        [typeof(LangValueType)], methodName, wrappedArguments, local: null);
                if (builtinMethod is not null)
                {
                    var manager = Compiler.RuntimeGlobalWriter.CurrentManager ??
                                  new Interpreter.VariateManager();
                    var builtinResult = builtinMethod.Execute(IlValueBridge.Wrap(receiver), wrappedArguments,
                        manager, new SourcePosition());
                    return builtinResult is VoidLangValue ? builtinResult : IlValueBridge.Unwrap(builtinResult);
                }

                throw new MethodNotFoundError(new LangId(methodName), methodName, type.Name);
            }

            throw new MissingMethodException(type.FullName, methodName);
        }

        var invokeArguments = usedNumericWidening
            ? ConvertWidenedArguments(method.GetParameters(), arguments)
            : arguments;

        try
        {
            return method.Invoke(receiver, invokeArguments);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            var inner = exception.InnerException;
            // 原生 CLR 对象实例方法抛出的普通宿主异常（非 Old8Exception / 常见系统映射异常）：
            // 与解释器 NativeAnyLangValue.Dot 一致映射为 InvalidOperationError，并捕获当前 IL 源码位置。
            if (receiver is not LangObject &&
                receiver is not LangValueType &&
                inner is not Old8Exception and not DivideByZeroException and not FormatException
                    and not IndexOutOfRangeException and not NullReferenceException
                    and not HostArgumentException and not ArgumentException)
            {
                var pos = Old8Lang.Compiler.Helpers.IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0);
                throw new InvalidOperationError(pos, inner.Message, innerException: inner);
            }

            ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
    }

    /// <summary>
    /// 动态接收者是装箱 <see cref="char"/> 时包装成语言 Char 值，供实例方法表分派；
    /// 其它接收者返回 <c>null</c>，保持原有反射分派路径。
    /// </summary>
    private static LangValueType? WrapDynamicCharReceiver(object? receiver) =>
        receiver is char ? IlValueBridge.Wrap(receiver) : null;

    internal static bool ParametersMatch(ParameterInfo[] parameters, object?[] arguments,
        bool allowNumericWidening = false)
    {
        if (parameters.Length != arguments.Length)
        {
            return false;
        }

        for (var index = 0; index < parameters.Length; index++)
        {
            var argument = arguments[index];
            var parameterType = parameters[index].ParameterType;
            if (argument is null)
            {
                if (parameterType.IsValueType && Nullable.GetUnderlyingType(parameterType) is null)
                {
                    return false;
                }

                continue;
            }

            if (parameterType.IsInstanceOfType(argument))
            {
                continue;
            }

            if (allowNumericWidening && CanWidenNumeric(argument, parameterType))
            {
                continue;
            }

            return false;
        }

        return true;
    }

    private static bool CanWidenNumeric(object argument, Type parameterType)
    {
        var targetType = Nullable.GetUnderlyingType(parameterType) ?? parameterType;
        if (targetType == typeof(double))
        {
            return argument is sbyte or byte or short or ushort or int or uint or long or ulong or float;
        }

        if (targetType == typeof(float))
        {
            return argument is sbyte or byte or short or ushort or int or uint or long or ulong;
        }

        if (targetType == typeof(long))
        {
            return argument is sbyte or byte or short or ushort or int or uint;
        }

        if (targetType == typeof(int))
        {
            return argument is sbyte or byte or short or ushort;
        }

        return false;
    }

    private static object?[] ConvertWidenedArguments(ParameterInfo[] parameters, object?[] arguments)
    {
        var converted = new object?[arguments.Length];
        for (var index = 0; index < arguments.Length; index++)
        {
            var argument = arguments[index];
            var parameterType = parameters[index].ParameterType;
            if (argument is null || parameterType.IsInstanceOfType(argument))
            {
                converted[index] = argument;
                continue;
            }

            var targetType = Nullable.GetUnderlyingType(parameterType) ?? parameterType;
            converted[index] = Convert.ChangeType(argument, targetType, System.Globalization.CultureInfo.InvariantCulture);
        }

        return converted;
    }

    /// <summary>
    /// <c>super.field</c> 读/写前先判父类存在：没有父类时在访问点发射可被语言 catch 的
    /// INVALID_OPERATION_ERROR（与解释器/虚拟机同码同文）。有父类时返回 true，由调用方
    /// 继续按原有字段访问路径发射。
    /// </summary>
    internal static bool EmitSuperFieldParentGuard(
        ILGenerator ilGenerator,
        LocalManager local,
        LangExpression operation,
        SourcePosition position)
    {
        var currentType = local.InClassEnv;
        if (currentType is null)
        {
            throw new InvalidOperationError(operation, "super 只能在具有父类的实例方法中使用");
        }

        var parentType = currentType.BaseType;
        if (parentType is not null && parentType != typeof(object) && parentType != typeof(LangObject))
        {
            return true;
        }

        ilGenerator.Emit(OpCodes.Ldstr, ResolveLanguageClassName(currentType, local));
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowNoParentClass))!);
        return false;
    }

    private static bool IsBusinessClassType(Type? type) =>
        type is not null && (type == typeof(BusinessErrorObject) ||
                             BusinessErrorRuntime.TryGetInfo(type, out _));

    private static SourcePosition ResolveErrorMemberPosition(int line, int column, string? fileName) =>
        line > 0
            ? new SourcePosition(line, column, string.IsNullOrEmpty(fileName) ? null : fileName)
            : IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();

    public static object? ReadBusinessErrorMember(object? receiver, string propertyName,
        int line, int column, string? fileName)
    {
        var position = ResolveErrorMemberPosition(line, column, fileName);
        return LangErrorBridge.ReadMember(receiver, propertyName, position);
    }

    public static object? InvokeBusinessErrorMember(object? receiver, string methodName, object?[] arguments,
        string?[]? namedNames, object?[]? namedValues, int line, int column, string? fileName)
    {
        var position = ResolveErrorMemberPosition(line, column, fileName);
        return LangErrorBridge.InvokeMemberOrThrow(receiver, methodName, arguments, namedNames, namedValues,
            position);
    }

    private static Type EmitBusinessErrorMethodCall(LangExpression left, Instance instance,
        ILGenerator ilGenerator, LocalManager local, Operation operation)
    {
        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var receiverType = left.Accept(new TypeInferenceVisitor(local));
        if (receiverType is { IsValueType: true })
            ilGenerator.Emit(OpCodes.Box, receiverType);

        ilGenerator.Emit(OpCodes.Ldstr, instance.Id.IdName);
        ilGenerator.Emit(OpCodes.Ldc_I4, instance.Ids.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < instance.Ids.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            var argument = instance.Ids[index];
            argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = argument.Accept(new TypeInferenceVisitor(local));
            if (argumentType is { IsValueType: true })
                ilGenerator.Emit(OpCodes.Box, argumentType);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        if (instance.NamedArgs is { Count: > 0 } namedArgs)
        {
            ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
            ilGenerator.Emit(OpCodes.Newarr, typeof(string));
            for (var index = 0; index < namedArgs.Count; index++)
            {
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4, index);
                ilGenerator.Emit(OpCodes.Ldstr, namedArgs[index].Name);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }

            ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            for (var index = 0; index < namedArgs.Count; index++)
            {
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4, index);
                var namedArgument = namedArgs[index].Value;
                namedArgument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                var namedArgumentType = namedArgument.Accept(new TypeInferenceVisitor(local));
                if (namedArgumentType is { IsValueType: true })
                    ilGenerator.Emit(OpCodes.Box, namedArgumentType);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }
        }
        else
        {
            ilGenerator.Emit(OpCodes.Ldnull);
            ilGenerator.Emit(OpCodes.Ldnull);
        }

        var position = operation.Position.Line > 0 ? operation.Position : instance.Position;
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        ilGenerator.Emit(OpCodes.Ldstr, position.FileName ?? string.Empty);
        ilGenerator.Emit(OpCodes.Call,
            typeof(DotOperatorILHelper).GetMethod(nameof(InvokeBusinessErrorMember))!);
        return typeof(object);
    }

    /// <summary>
    /// 生成字段和属性访问的IL代码
    /// </summary>
    internal static Type GenerateFieldOrPropertyAccess(
        LangExpression? left,
        LangId id,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Operation operation)
    {
        // super.field：没有父类的类里使用 super 与 super.method() 同口径，
        // 在访问点抛运行期 INVALID_OPERATION_ERROR，而不是落到 LangObject 反射报 ATTRIBUTE_ERROR。
        if (left is SuperExpression &&
            !EmitSuperFieldParentGuard(ilGenerator, local, operation, id.Position))
        {
            return typeof(object);
        }

        var isModuleQualifiedClass = TryResolveModuleQualifiedClass(left, local, out var resolvedModuleClassType, out _);
        if (isModuleQualifiedClass && resolvedModuleClassType is not null)
        {
            leftType = resolvedModuleClassType;
        }

        if (left is LangId { IdName: var timeClass } && TimeValueRuntime.IsStaticClass(timeClass))
        {
            ilGenerator.Emit(OpCodes.Ldstr, timeClass);
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            ilGenerator.Emit(OpCodes.Ldc_I4, 0);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            ilGenerator.Emit(OpCodes.Ldc_I4, id.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, id.Position.Column);
            ilGenerator.Emit(OpCodes.Ldstr, id.Position.FileName ?? string.Empty);
            ilGenerator.Emit(OpCodes.Call,
                typeof(TimeValueRuntime).GetMethod(nameof(TimeValueRuntime.InvokeStaticForIl))!);
            return typeof(object);
        }

        if (leftType == typeof(LockedVariableLangValue) && id.IdName == "Value")
        {
            left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(LockedVariableLangValue).GetMethod(nameof(LockedVariableLangValue.GetIlValue))!);
            return typeof(object);
        }

        // 锁定变量的其他成员访问与解释器一致：转发给内部值。静态类型只有包装器，
        // 成员是否存在只能运行期判定，未知成员按内部值的类型报 ATTRIBUTE_ERROR。
        if (leftType == typeof(LockedVariableLangValue))
        {
            left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            // 传入成员访问处的位置：运行期报 ATTRIBUTE_ERROR 时不能退回 0:0。
            ilGenerator.Emit(OpCodes.Ldc_I4, id.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, id.Position.Column);
            ilGenerator.Emit(OpCodes.Ldstr, id.Position.FileName ?? "");
            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(GetLockedVariableProperty))!);
            return typeof(object);
        }

        // 检查是否是枚举类型的静态成员访问
        if (leftType is not null && leftType.IsEnum)
        {
            // 枚举成员访问：直接加载枚举值（整数）
            var field = leftType.GetField(id.IdName);
            if (field is null)
            {
                // 与解释器/虚拟机同口径：缺失成员是 NAME_ERROR，消息为「名称 'Color.Yellow' 未定义」。
                // IL 在编译期发现，因而由编译包装层报告，但错误码与消息保持一致。
                throw new NameError(operation, $"{leftType.Name}.{id.IdName}");
            }

            // 获取枚举成员的值（整数）
            var enumValue = field.GetRawConstantValue();
            if (enumValue is int intValue)
            {
                // 直接加载整数常量
                ilGenerator.Emit(OpCodes.Ldc_I4, intValue);
            }
            else
            {
                throw new InvalidOperationError(operation, $"无法获取枚举成员 {id.IdName} 的值");
            }

            // 与解释器/虚拟机一致：枚举值保留枚举身份（as string 取成员名、
            // 跨枚举比较能区分类型），显示/ToStr/type()/比较等按 int 处理的地方
            // 已在各自助手内补齐。
            return leftType;
        }

        // union 无负载标签：稳定标签名写入隐藏存储后返回实例。
        if ((left is LangId || left is GenericInstanceExpression { IsFunctionCall: false } || isModuleQualifiedClass) &&
            leftType is not null &&
            Old8Lang.Execution.UnionRuntime.TryGetIlUnion(leftType, out _))
        {
            ilGenerator.Emit(OpCodes.Ldtoken, leftType);
            ilGenerator.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            ilGenerator.Emit(OpCodes.Ldc_I4, operation.Position.Line > 0 ? operation.Position.Line : id.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, operation.Position.Column > 0 ? operation.Position.Column : id.Position.Column);
            ilGenerator.Emit(OpCodes.Call,
                typeof(Old8Lang.Execution.UnionRuntime).GetMethod(nameof(Old8Lang.Execution.UnionRuntime.CreateIlNullaryUnion))!);
            return typeof(object);
        }

        // 用户定义类的静态字段/属性访问。这里不能先加载 left：类名仅用于
        // 类型解析，在运行期没有对应的局部变量。
        if (left is GenericInstanceExpression { IsFunctionCall: false } &&
            local.FieldVar.TryGetValue(id.IdName, out var genericStaticField) && genericStaticField.IsStatic)
        {
            ilGenerator.Emit(OpCodes.Ldsfld, genericStaticField);
            return genericStaticField.FieldType;
        }

        if ((left is LangId || left is GenericInstanceExpression { IsFunctionCall: false } || isModuleQualifiedClass) &&
            leftType is not null)
        {
            // TypeBuilder 在 CreateType 前不支持 GetField；当前类的字段已经由
            // ClassInit 放进 FieldVar，可直接复用 FieldBuilder。
            FieldInfo? staticField = leftType is TypeBuilder && leftType == local.InClassEnv
                ? local.FieldVar.GetValueOrDefault(id.IdName)
                : leftType.GetField(id.IdName,
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            if (staticField is not null && !staticField.IsStatic)
            {
                staticField = null;
            }

            // 泛型类的静态字段属于未特化的类本身：特化类型不各存一份，
            // Holder<int>.count 要落到同名外壳类型的静态字段上（跨特化共享）。
            if (staticField is null &&
                left is GenericInstanceExpression { IsFunctionCall: false } staticOwner &&
                TryResolveGenericStaticShell(staticOwner, local) is { } shellType)
            {
                var shellField = shellType.GetField(id.IdName,
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                if (shellField is { IsStatic: true })
                {
                    ilGenerator.Emit(OpCodes.Ldsfld, shellField);
                    return shellField.FieldType;
                }
            }

            if (staticField is not null)
            {
                ilGenerator.Emit(OpCodes.Ldsfld, staticField);
                return isModuleQualifiedClass
                    ? EmitModuleAliasValueType(ilGenerator, staticField.FieldType)
                    : staticField.FieldType;
            }

            // 未完成的 TypeBuilder 不支持反射查询属性；该路径随后会按实例字段
            // 的运行期反射回退处理。
            if (leftType is not TypeBuilder)
            {
                var staticProperty = leftType.GetProperty(id.IdName,
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                var staticGetter = staticProperty?.GetGetMethod();
                if (staticGetter is not null && staticGetter.IsStatic)
                {
                    ilGenerator.Emit(OpCodes.Call, staticGetter);
                    return isModuleQualifiedClass
                        ? EmitModuleAliasValueType(ilGenerator, staticProperty!.PropertyType)
                        : staticProperty!.PropertyType;
                }
            }
        }

        // 普通实例成员访问
        left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 可选链（?.）只保护它直接作用的那一跳：`b?.child.tag` 里 child 为 null 时，
        // 随后的普通 `.` 直接在 null 上 ldfld，泄漏宿主 NullReferenceException（RUNTIME_ERROR）。
        // 这里对引用类型接收者补一次语言级空引用检查，统一成 NULL_REFERENCE_ERROR。
        if (operation.Left is Operation { Opera: LangTokenType.QuestionDot } &&
            leftType is { IsValueType: false } && leftType != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.GuardNonNullReceiver))!);
        }

        if (leftType is not null && IsBusinessClassType(leftType) &&
            BusinessErrorRuntime.IsReservedMember(id.IdName))
        {
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            ilGenerator.Emit(OpCodes.Ldc_I4, id.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, id.Position.Column);
            ilGenerator.Emit(OpCodes.Ldstr, id.Position.FileName ?? string.Empty);
            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(ReadBusinessErrorMember))!);
            return typeof(object);
        }

        // 泛型类特化尚未完成时，参数类型可能是当前的 TypeBuilder（例如
        // ComparableBox<T>.compare(other: ComparableBox<T>)）。DynamicMethod
        // 不能可靠地把该未完成类型的 FieldBuilder 直接作为 ldfld 操作数；
        // 运行期通过反射读取，并按字段的已知类型还原栈值，避免生成无效 IL。
        if (leftType is TypeBuilder && local.FieldVar.TryGetValue(id.IdName, out var pendingField))
        {
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(GetDynamicObjectProperty))!);
            if (pendingField.FieldType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, pendingField.FieldType);
            }
            else if (pendingField.FieldType != typeof(object))
            {
                ilGenerator.Emit(OpCodes.Castclass, pendingField.FieldType);
            }

            return pendingField.FieldType;
        }

        // 字典或列表索引的静态类型是 object 时，在运行期解析成员；否则嵌套
        // 集合（例如 person["scores"].Length）无法进入下方的 CLR 属性分支。
        if (leftType == typeof(object))
        {
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(GetDynamicObjectProperty))!);
            return typeof(object);
        }

        // 原生 Task 的 Result 不能直接调用 CLR getter：失败时抛 AggregateException，
        // 与解释器/VM 的语言错误口径不一致。统一经 TaskLangValue.GetTaskResultForIl 读取。
        if (leftType is not null && typeof(Task).IsAssignableFrom(leftType) &&
            leftType != typeof(Task) && id.IdName == "Result")
        {
            ilGenerator.Emit(OpCodes.Call,
                typeof(TaskLangValue).GetMethod(nameof(TaskLangValue.GetTaskResultForIl))!);
            return typeof(object);
        }

        // 语言层列表把 Length 视作与 Count 等价的集合长度属性（ListLangValue.Dot 的约定），
        // 但它不是 CLR 集合；直接调用 GetLength()，否则会落到 CLR 字段/属性查找并报
        // 「类型 ListLangValue 没有属性 Length」。
        if (id.IdName == "Length" && typeof(ListLangValue).IsAssignableFrom(leftType))
        {
            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(ListLangValue).GetMethod(nameof(ListLangValue.GetLength))!);
            return typeof(int);
        }

        // 查询绑定变量（join ... into g / select ... into h）的静态类型是 LangValueType，
        // 分组结果在运行期是 ListLangValue；编译期看不到 GetLength，按运行期实际值分派。
        if (id.IdName is "Length" or "Count" && leftType == typeof(LangValueType))
        {
            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(RuntimeLangValueLength))!);
            return typeof(int);
        }

        // 命名字段元组：按字段名在运行期查索引，保持与解释器 ATTRIBUTE_ERROR 同口径。
        if (leftType == typeof(Old8Lang.Execution.NamedTupleValue))
        {
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            ilGenerator.Emit(OpCodes.Call,
                typeof(Old8Lang.Execution.NamedTupleRuntime).GetMethod(nameof(Old8Lang.Execution.NamedTupleRuntime.ReadMember))!);
            return typeof(object);
        }

        // 特殊处理 ValueTuple 的 Length
        if (leftType!.FullName?.StartsWith("System.ValueTuple") == true && id.IdName == "Length")
        {
            // 弹出栈顶的 Tuple 实例 (因为我们不需要它来获取长度，如果是常量长度)
            ilGenerator.Emit(OpCodes.Pop);

            // 计算长度
            int length = GetValueTupleLength(leftType);
            ilGenerator.Emit(OpCodes.Ldc_I4, length);
            return typeof(int);
        }

        // Old8Lang 中 Length 是集合长度的通用属性；原生 List<T>、Dictionary<K,V>
        // 等 CLR ICollection 只提供 Count 属性。保持该语言层别名，避免链式调用
        // 结果在 IL 模式下因静态类型是 List<object?> 而无法访问 Length。
        if (id.IdName == "Length" && typeof(ICollection).IsAssignableFrom(leftType) && !leftType.IsValueType)
        {
            var collectionCount = typeof(ICollection).GetProperty(nameof(ICollection.Count))!.GetGetMethod()!;
            ilGenerator.Emit(OpCodes.Callvirt, collectionCount);
            return typeof(int);
        }

        // 语言层字典的点访问是键访问（DictionaryLangValue.Dot 的约定）：Count/Length 为长度、
        // Keys/Values 为集合，其余成员按字符串键取值，缺失报 KEY_ERROR 而不是 ATTRIBUTE_ERROR。
        // Count/Length 仍走 CLR 属性（字典本身就提供 Count，长度口径一致）。
        if (typeof(IDictionary).IsAssignableFrom(leftType) && !leftType.IsValueType &&
            id.IdName is not ("Count" or "Length"))
        {
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            if (id.IdName is "Keys" or "Values")
            {
                // 返回原生列表静态类型，后续 Length()/Join() 才能按集合继续解析。
                ilGenerator.Emit(OpCodes.Call,
                    typeof(DotOperatorILHelper).GetMethod(nameof(GetDictionaryCollection))!);
                return typeof(List<object>);
            }

            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(GetDictionaryMember))!);
            return typeof(object);
        }

        var syntheticGetter = FindSyntheticPropertyAccessor(leftType, id.IdName, isWrite: false, local, out _);
        if (syntheticGetter is not null)
        {
            EnsureSyntheticAccessorAccessible(syntheticGetter, leftType, local, id.IdName, id.Position);
            ilGenerator.Emit(syntheticGetter.IsStatic ? OpCodes.Call : OpCodes.Callvirt, syntheticGetter);
            return GetSyntheticAccessorReturnType(syntheticGetter, leftType, local);
        }

        var instanceField = leftType.GetField(id.IdName);
        if (instanceField is null)
        {
            var p = leftType.GetProperty(id.IdName);
            if (p is null)
            {
                // 「存在但不可访问」与「不存在」区分开：语言层 private/protected 字段在 IL 里
                // 是 CLR Private/Family，公开查找落空但非公开查找命中时应报 ACCESS_VIOLATION_ERROR，
                // 与解释器/虚拟机同一错误码（IL 在编译期报告）。
                var hiddenField = leftType.GetField(id.IdName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                if (hiddenField is { IsPrivate: true } or { IsFamily: true })
                {
                    throw new AccessViolationError(id.Position, id.IdName,
                        Old8Lang.Runtime.VMReflectionHelper.DescribeTypeName(leftType),
                        hiddenField.IsPrivate ? "private" : "protected");
                }

                // 与解释器/虚拟机同口径：缺失成员是 ATTRIBUTE_ERROR，类型名按语言口径。
                // IL 在编译期发现，因而由编译包装层报告，但错误码与消息保持一致。
                throw new AttributeError(id.Position, id.IdName,
                    Old8Lang.Runtime.VMReflectionHelper.DescribeTypeName(leftType));
            }

            var getMethod = p.GetGetMethod();
            if (getMethod is null)
            {
                throw new InvalidOperationError(operation, $"属性 {id.IdName} 没有公开的 getter 方法");
            }

            ilGenerator.Emit(OpCodes.Call, getMethod);
            return p.PropertyType;
        }

        ilGenerator.Emit(OpCodes.Ldfld, instanceField);
        return instanceField.FieldType;
    }

    /// <summary>
    /// 静态类型为 <see cref="LangValueType"/> 的接收者读取 <c>Length</c>。
    /// </summary>
    /// <remarks>
    /// 查询的绑定局部变量统一声明为语言值基类（见 <c>BindLinqVariable</c>），
    /// 但 group join 的分组值运行期是 <see cref="ListLangValue"/>。基类上没有
    /// <c>GetLength</c>，编译期直接查成员会报「类型 LangValueType 没有属性 Length」。
    /// 这里在运行期按实际值判断：语言层集合取长度，其它值保持解释器同类的「没有属性」错误。
    /// </remarks>
    public static int RuntimeLangValueLength(LangValueType receiver)
    {
        if (receiver is ILangList list)
        {
            return list.GetLength();
        }

        throw new AttributeError(new SourcePosition(), "Length", receiver.GetType().Name);
    }

    /// <summary>
    /// 静态类型为原生字典的接收者按语言层 Dot 语义读取键值。
    /// </summary>
    /// <remarks>
    /// 解释器对字典的 <c>d.x</c> 先取内建成员（Count/Length/Keys/Values），
    /// 其余按字符串键取值，缺失抛 <see cref="KeyError"/>；IL 的原生字典若直接走
    /// CLR 属性查找会把缺失键报成 ATTRIBUTE_ERROR，与另外两种模式不一致。
    /// </remarks>
    public static object? GetDictionaryMember(IDictionary dict, string name)
    {
        if (dict.Contains(name))
        {
            return dict[name];
        }

        throw new KeyError(
            Old8Lang.Compiler.Helpers.IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(),
            name);
    }

    /// <summary>字典的 <c>Keys</c> / <c>Values</c> 按语言层集合返回原生列表。</summary>
    public static List<object?> GetDictionaryCollection(IDictionary dict, string name) =>
        name == "Keys"
            ? dict.Keys.Cast<object?>().ToList()
            : dict.Values.Cast<object?>().ToList();

    /// <summary>
    /// 静态类型为 <see cref="LangValueType"/> 的接收者调用 <c>Count()</c>。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="RuntimeLangValueLength"/> 同一形态：实例方法注册表按基类查不到
    /// <c>Count</c>，运行期确认实际值是语言层集合后再取计数；非集合值抛与解释器
    /// 相同的 <see cref="AttributeError"/>。
    /// </remarks>
    public static int RuntimeLangValueCount(LangValueType receiver)
    {
        if (receiver is ILangList list)
        {
            return list.GetLength();
        }

        throw new AttributeError(new SourcePosition(), "Count", receiver.GetType().Name);
    }

    /// <summary>
    /// 获取静态类型为 <see cref="object"/> 的接收者成员。
    /// 语言层把集合 <c>Length</c> 视为通用长度属性，CLR 集合则通常只公开 <c>Count</c>。
    /// </summary>
    public static object? GetDynamicObjectProperty(object? receiver, string propertyName)
    {
        if (receiver is null or NullLangValue)
        {
            // 语言层空引用错误（NULL_REFERENCE_ERROR），不再泄漏宿主 NullReferenceException
            throw new NullReferenceError(new SourcePosition(), propertyName);
        }

        // lock() 包装器的 .Value 是语言层的内层值；反射看不到同名公共成员，必须解包，
        // 否则把包装器当普通对象反射会报 Member '.Value' not found（G1/T10）。
        if (receiver is LockedVariableLangValue locked && propertyName == "Value")
        {
            return locked.GetIlValue();
        }

        if (LangErrorBridge.GetErrorCapture(receiver) is not null)
        {
            var position = IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();
            if (BusinessErrorRuntime.GetState(receiver) is not null)
            {
                if (LangErrorBridge.TryReadMember(receiver, propertyName, position, out var businessResult))
                    return businessResult;
            }
            else
            {
                return LangErrorBridge.ReadMember(receiver, propertyName, position);
            }
        }

        if (receiver is DictionaryLangValue languageDictionary)
        {
            switch (propertyName)
            {
                case "Count":
                case "Length":
                    return languageDictionary.Value.Count;
                case "Keys":
                    return languageDictionary.Value.Select(pair => IlValueBridge.Unwrap(pair.Key)).ToList();
                case "Values":
                    return languageDictionary.Value.Select(pair => IlValueBridge.Unwrap(pair.Value)).ToList();
                default:
                    return IlValueBridge.Unwrap(
                        languageDictionary.Get(new StringLangValue(propertyName)));
            }
        }

        if (receiver is LangValueType languageValue && propertyName is "Count" or "Length" &&
            languageValue is ILangList languageList)
        {
            return languageList.GetLength();
        }

        if (receiver is IDictionary dictionary && dictionary.Contains(propertyName))
        {
            return dictionary[propertyName];
        }

        // IL 的 catch 变量是 ExceptionWrapper，不继承 Old8Exception；语言层仍按异常对象
        // 访问 e.ErrorCode / e.Message 等成员，与解释器 ErrorLangValue、VM 的口径一致。
        if (receiver is ExceptionWrapper { Exception: Old8Exception old8Exception })
        {
            switch (propertyName)
            {
                case "ErrorCode":
                    return old8Exception.ErrorCode;
                case "Message":
                    return old8Exception.FriendlyMessage;
                case "FriendlyMessage":
                    return old8Exception.FriendlyMessage;
                case "Type":
                    return old8Exception.GetType().Name;
                case "Suggestion":
                    return old8Exception.Suggestion;
            }
        }

        if (propertyName == "Length" && receiver is ICollection collection)
        {
            return collection.Count;
        }

        if (receiver is Old8Lang.Execution.NamedTupleValue)
        {
            return Old8Lang.Execution.NamedTupleRuntime.GetDynamicProperty(receiver, propertyName);
        }

        if (receiver is TupleLangValue tupleLanguageValue)
        {
            if (tupleLanguageValue.TryGetFieldValue(propertyName, out var tupleFieldValue))
                return IlValueBridge.Unwrap(tupleFieldValue);
            throw new AttributeError(new SourcePosition(), propertyName, "Tuple");
        }

        // 静态类型为 object 的元组（切片结果、字典键值对）是原生 ValueTuple，
        // 其 Length 只以 ITuple 显式实现存在，反射查不到公共属性。
        if (propertyName is "Length" or "Count" &&
            receiver is System.Runtime.CompilerServices.ITuple dynamicTuple)
        {
            return dynamicTuple.Length;
        }

        // Task.Result 走语言层的 Await 语义：失败/取消按语言错误抛出，
        // 而不是把 AggregateException 或 TargetInvocationException 交给 catch。
        if (receiver is Task rawTask && propertyName == "Result")
        {
            return TaskLangValue.GetTaskResultForIl(rawTask);
        }

        var receiverType = receiver.GetType();
        var syntheticGetter = receiverType.GetMethod(
            Old8Lang.AST.PropertyRuntime.GetterName(propertyName),
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (syntheticGetter is not null)
        {
            try
            {
                return syntheticGetter.Invoke(receiver, null);
            }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        var property = receiverType.GetProperty(propertyName,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (property?.CanRead == true)
        {
            try
            {
                return property.GetValue(receiver);
            }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        var field = receiverType.GetField(propertyName,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (field is not null)
        {
            return field.GetValue(receiver);
        }

        // 与解释器/虚拟机一致：成员不存在按语言 ATTRIBUTE_ERROR 报错。
        // 例如 throw "boom" 后访问 e.Message，得到「类型 'String' 没有属性 'Message'」。
        throw new AttributeError(
            new SourcePosition(),
            propertyName,
            Old8Lang.Runtime.VMReflectionHelper.DescribeValueType(receiver));
    }

    /// <summary>
    /// 锁定变量的成员读取（解释器 <c>LockedVariableLangValue.Dot</c> 语义的薄适配）：
    /// <c>.Value</c> 直接取内部值，其余成员转发给内部值；未知成员报 ATTRIBUTE_ERROR
    /// （与解释器/虚拟机一致），而不是 IL 编译期的 INVALID_OPERATION_ERROR。
    /// </summary>
    public static object? GetLockedVariableProperty(object? receiver, string propertyName,
        int positionLine = 0, int positionColumn = 0, string? positionFileName = null)
    {
        // 优先使用成员访问处的源码位置；缺省时回落到语句级位置标记，避免 0:0。
        var position = positionLine > 0
            ? new SourcePosition(positionLine, positionColumn,
                string.IsNullOrEmpty(positionFileName) ? null : positionFileName)
            : IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();

        if (receiver is not LockedVariableLangValue locked)
        {
            throw new AttributeError(position, propertyName,
                receiver is null ? "null" : VMReflectionHelper.DescribeValueType(receiver));
        }

        if (propertyName == "Value")
        {
            return locked.GetIlValue();
        }

        try
        {
            return GetDynamicObjectProperty(locked.GetIlValue(), propertyName);
        }
        catch (AttributeError)
        {
            // 转发到内部值后仍找不到成员：类型名按内部值的语言类型（如 String），
            // 不暴露 LockedVariable 包装器，位置用成员访问处。
            throw new AttributeError(position, propertyName,
                VMReflectionHelper.DescribeValueType(locked.GetIlValue()));
        }
    }

    /// <summary>
    /// 为捕获类实例的动态 lambda 写入字段或属性（外部写入路径，受约束字段禁止改写）。
    /// </summary>
    public static void SetDynamicObjectProperty(object? receiver, string propertyName, object? value)
        => SetDynamicObjectPropertyCore(receiver, propertyName, value, allowInvariantFieldWrite: false);

    /// <summary>
    /// 当前类内部（含方法体中的 lambda/defer 闭包）写入自身字段；允许写本类受约束字段。
    /// </summary>
    public static void SetDynamicObjectPropertyInCurrentClass(object? receiver, string propertyName, object? value)
        => SetDynamicObjectPropertyCore(receiver, propertyName, value, allowInvariantFieldWrite: true);

    private static void SetDynamicObjectPropertyCore(object? receiver, string propertyName, object? value,
        bool allowInvariantFieldWrite)
    {
        if (receiver is null)
        {
            throw new NullReferenceException($"无法在 null 上设置成员 '{propertyName}'");
        }

        if (LangErrorBridge.GetErrorCapture(receiver) is not null)
        {
            var isBusiness = BusinessErrorRuntime.GetState(receiver) is not null;
            if (!isBusiness || BusinessErrorRuntime.IsReservedMember(propertyName))
            {
                var position = IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();
                throw new AttributeError(position, propertyName, LangErrorBridge.DescribeReceiverType(receiver));
            }
        }

        if (receiver is IDictionary dictionary)
        {
            dictionary[propertyName] = value;
            return;
        }

        var type = receiver.GetType();
        if (!allowInvariantFieldWrite &&
            Old8Lang.Runtime.Contracts.ContractTypeRegistry.TryGet(type, out var invariantContract) &&
            invariantContract is not null &&
            invariantContract.FieldKinds.ContainsKey(propertyName))
        {
            var guardPosition = IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();
            throw new AccessViolationError(guardPosition, propertyName, invariantContract.ClassName, "private");
        }

        var field = type.GetField(propertyName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (field is not null)
        {
            GuardNonNullableFieldWrite(type, propertyName, field.FieldType, value);
            field.SetValue(receiver, value);
            return;
        }

        var property = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (property?.CanWrite == true)
        {
            GuardNonNullableFieldWrite(type, propertyName, property.PropertyType, value);
            property.SetValue(receiver, value);
            return;
        }

        var setter = type.GetMethod(
            Old8Lang.AST.PropertyRuntime.SetterName(propertyName),
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (setter is not null)
        {
            try
            {
                var converted = value is Old8Lang.AST.Expression.LangValueType languageValue
                    ? IlValueBridge.Unwrap(languageValue)
                    : value;
                setter.Invoke(receiver, [converted]);
            }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
            return;
        }

        var initSetter = type.GetMethod(
            Old8Lang.AST.PropertyRuntime.InitSetterName(propertyName),
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (initSetter is not null)
        {
            throw new InvalidOperationError(new SourcePosition(), $"属性 '{propertyName}' 只能在构造阶段写入");
        }

        var errorPosition = IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();
        throw new FieldNotDeclaredError(
            new Old8Lang.AST.Expression.Value.NullLangValue(errorPosition),
            propertyName,
            type.Name);
    }

    /// <summary>
    /// 动态成员写入的 null 守卫：非可空值类型字段拒绝 null（G1），
    /// 避免 FieldInfo.SetValue 在拆箱 null 时退化为 NRE。
    /// </summary>
    private static void GuardNonNullableFieldWrite(Type declaringType, string memberName, Type memberType, object? value)
    {
        if (value is not (null or NullLangValue))
        {
            return;
        }

        if (!memberType.IsValueType || Nullable.GetUnderlyingType(memberType) is not null)
        {
            return;
        }

        throw new TypeError(new SourcePosition(), memberType.Name, "null",
            $"字段 '{declaringType.Name}.{memberName}' 类型不匹配");
    }

    /// <summary>
    /// 生成索引访问的IL代码
    /// </summary>
    internal static Type GenerateIndexAccess(
        LangExpression? left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Type rightType,
        Operation operation)
    {
        left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        right!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 处理不同类型的索引访问
        if (leftType == typeof(object[]))
        {
            // 数组索引访问（负索引 -1 表示最后一个元素）
            EmitIntIndexConversion(ilGenerator, rightType);
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetArrayItem))!);
            return typeof(object);
        }

        if (leftType != null && typeof(IList).IsAssignableFrom(leftType) &&
            !leftType.IsArray && leftType != typeof(string))
        {
            // 列表索引访问：走非泛型 IList 接口。
            // 列表字面量可能是 List<int> / List<string> 等具体泛型，
            // 而 list 参数在 IL 里静态类型是 List<object>；直接 callvirt List<object>.get_Item
            // 会在运行期把 List<int> 当 List<object> 使用，导致内存访问越界。
            // 负索引由 IlIndexHelper 归一化。
            EmitIntIndexConversion(ilGenerator, rightType);
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetListItem))!);
            return typeof(object);
        }

        if (leftType == typeof(Dictionary<object, object>))
        {
            // Dictionary<TKey, TValue>索引访问，调用索引器的getter方法
            var indexer = typeof(Dictionary<object, object>).GetProperty("Item")!;
            ilGenerator.Emit(OpCodes.Callvirt, indexer.GetGetMethod()!);
            return typeof(object);
        }

        if (leftType == typeof(string))
        {
            // 字符串索引访问（负索引 -1 表示最后一个字符）
            EmitIntIndexConversion(ilGenerator, rightType);
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetStringChar))!);
            return typeof(char);
        }

        if (leftType?.FullName?.StartsWith("System.ValueTuple") == true)
        {
            // ValueTuple 索引访问
            if (right is IntLangValue { Value: >= 0 } intVal)
            {
                // 如果是非负常量索引，优化为字段访问
                return GenerateValueTupleItemAccess(ilGenerator, leftType, intVal.Value);
            }

            // 变量索引或负常量索引：装箱为 ITuple 并经 IlIndexHelper 归一化下标
            ilGenerator.Emit(OpCodes.Box, leftType);
            EmitIntIndexConversion(ilGenerator, rightType);
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetTupleItem))!);
            return typeof(object);
        }

        if (leftType == typeof(object))
        {
            // Object类型，可能是字典、列表或数组
            // 策略：先存储到局部变量，然后依次尝试类型转换
            return GenerateDynamicIndexAccess(ilGenerator, rightType);
        }

        // 默认情况，尝试装箱并调用索引器
        if (rightType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, rightType);
        }

        var defaultIndexer = leftType!.GetProperty("Item");
        if (defaultIndexer is null)
            throw new InvalidOperationError(operation, $"类型 '{leftType.Name}' 不支持索引访问");
        ilGenerator.Emit(OpCodes.Callvirt, defaultIndexer.GetGetMethod()!);
        return typeof(object);
    }

    /// <summary>
    /// 保证栈上的索引值是 <see cref="int"/>（IlIndexHelper 的参数类型）。
    /// </summary>
    internal static void EmitIntIndexConversion(ILGenerator ilGenerator, Type rightType)
    {
        if (rightType == typeof(object))
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
        }
        else if (rightType == typeof(long))
        {
            ilGenerator.Emit(OpCodes.Conv_I4);
        }
        else if (rightType != typeof(int))
        {
            ilGenerator.Emit(OpCodes.Pop);
            ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(rightType));
            ilGenerator.Emit(OpCodes.Call, typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowIndexTypeMismatch))!);
        }
    }

    /// <summary>
    /// 生成动态索引访问的IL代码（用于 object 类型）
    /// </summary>
    public static Type GenerateDynamicIndexAccess(ILGenerator ilGenerator, Type rightType)
    {
        // 栈上已经有: leftValue, rightValue。字典键不必是 int，因此统一把两个
        // 值装箱后交给运行期辅助器分派。
        if (rightType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, rightType);
        }
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetDynamicObjectItem))!);
        return typeof(object);
    }

    public static int GetValueTupleLength(Type type)
    {
        if (type.FullName?.StartsWith("System.ValueTuple") != true) return 0;
        var fields = type.GetFields();
        int count = fields.Length;
        // 如果最后一个字段是 Rest (ITuple)，则递归计算
        if (count == 8 && fields[7].Name == "Rest")
        {
            return 7 + GetValueTupleLength(fields[7].FieldType);
        }

        return count;
    }

    public static Type GenerateValueTupleItemAccess(ILGenerator ilGenerator, Type tupleType, int index)
    {
        // 索引越界检查应该在编译期还是运行期？这里假设调用者已经验证或由运行时异常处理
        // ValueTuple 的字段是 Item1, Item2...
        if (index < 7)
        {
            var field = tupleType.GetField($"Item{index + 1}");
            if (field == null)
            {
                // 可能是短元组，索引越界
                throw new InvalidOperationException($"无法访问 ValueTuple 的索引 {index}: 字段 Item{index + 1} 不存在");
            }

            ilGenerator.Emit(OpCodes.Ldfld, field);
            return field.FieldType;
        }

        var restField = tupleType.GetField("Rest");
        if (restField == null)
        {
            throw new InvalidOperationException($"无法访问 ValueTuple 的索引 {index}: Rest 字段不存在");
        }

        ilGenerator.Emit(OpCodes.Ldfld, restField);
        return GenerateValueTupleItemAccess(ilGenerator, restField.FieldType, index - 7);
    }

}
