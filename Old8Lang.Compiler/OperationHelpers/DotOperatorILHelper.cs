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
public static partial class DotOperatorILHelper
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

}
