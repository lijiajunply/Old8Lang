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

static partial class DotOperatorILHelper
{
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

} 
