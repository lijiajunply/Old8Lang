using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.Error;

namespace Old8Lang.GlobalFunctions.Core;

/// <summary>
/// IL 模式下全局函数的宿主异常边界。
/// </summary>
/// <remarks>
/// 全局函数在 IL 模式里直接调用宿主 API（并发原语、反射等），宿主异常原先会原样逃出，
/// 语言 <c>try/catch</c> 只能拿到裸的宿主消息。解释器（<c>TryExecuteGlobalFunction</c>）
/// 与虚拟机（VM 全局函数调用边界）都已把非 <see cref="Old8Exception"/> 的宿主异常
/// 包成 <c>INVALID_OPERATION_ERROR</c>；这里在 IL 侧补上同一口径。
/// <para>
/// 受保护区域入口要求求值栈为空，而全局函数调用常出现在别的表达式中途（实参、二元运算等），
/// 直接在调用点 <c>BeginExceptionBlock</c> 会生成无效 IL。因此把 try/catch 下沉到
/// 一个与宿主方法同签名的生成的包装方法里：调用点照常压栈后 <c>call wrapper</c>，
/// 包装方法入口栈天然为空，既能包住宿主异常，也不改变调用点栈约定。
/// </para>
/// <para>
/// 包装方法本身是 <see cref="DynamicMethod"/>，只有同样位于 DynamicMethod 里的调用点
/// 才能导入它的令牌；类方法、闭包显示类、异步状态机等方法体由 <see cref="MethodBuilder"/>
/// 生成，跨模块引用 DynamicMethod 会抛
/// 「Unable to import a global method or field from a different module」。
/// 因此这类调用点改用反射桥：把实参装进 <c>object[]</c> 调
/// <see cref="InvokeHostMethod"/>，由 C# 侧统一 try/catch 收口。
/// 两条路径产生的错误对象与消息完全一致。
/// </para>
/// </remarks>
public static class GlobalFunctionIlBoundary
{
    private static readonly ConcurrentDictionary<WrapperKey, MethodInfo> WrapperCache = new();

    private static readonly MethodInfo GetMethodFromHandleMethod =
        typeof(MethodBase).GetMethod(nameof(MethodBase.GetMethodFromHandle), new[] { typeof(RuntimeMethodHandle) })!;

    private static readonly MethodInfo GetMethodFromHandleWithTypeMethod =
        typeof(MethodBase).GetMethod(
            nameof(MethodBase.GetMethodFromHandle),
            new[] { typeof(RuntimeMethodHandle), typeof(RuntimeTypeHandle) })!;

    private static readonly MethodInfo InvokeHostMethodInfo =
        typeof(GlobalFunctionIlBoundary).GetMethod(nameof(InvokeHostMethod))!;

    /// <summary>
    /// 发射一次宿主调用：目标方法会被包进 try/catch，宿主异常统一转成语言级错误。
    /// </summary>
    /// <param name="ilGenerator">当前方法的 IL 生成器</param>
    /// <param name="functionName">语言层函数名（错误消息里使用）</param>
    /// <param name="target">宿主方法</param>
    /// <param name="position">调用点位置（错误对象上使用，与解释器一致）</param>
    public static void EmitCall(ILGenerator ilGenerator, string functionName, MethodInfo target, SourcePosition position)
    {
        if (!CanWrap(target))
        {
            ilGenerator.Emit(OpCodes.Call, target);
            return;
        }

        // MethodBuilder 方法体（类方法、显示类、异步状态机等）不能导入 DynamicMethod 令牌。
        if (IsModuleBackedGenerator(ilGenerator))
        {
            EmitReflectionBridgeCall(ilGenerator, functionName, target, position);
            return;
        }

        ilGenerator.Emit(OpCodes.Call, GetOrCreateWrapper(target, functionName, position));
    }

    /// <summary>
    /// 把宿主异常转成语言级错误：<see cref="Old8Exception"/> 原样返回，其余包成
    /// <c>INVALID_OPERATION_ERROR</c>，消息前缀与解释器/虚拟机完全一致。
    /// </summary>
    public static Exception WrapHostException(
        Exception exception,
        string functionName,
        int line,
        int column,
        string? fileName)
    {
        if (exception is Old8Exception)
            return exception;

        return new InvalidOperationError(
            new SourcePosition(line, column, fileName),
            $"调用全局函数 {functionName} 时发生错误: {exception.Message}");
    }

    /// <summary>
    /// 反射桥：装在非 DynamicMethod 方法体里使用的宿主调用入口，异常口径与包装方法一致。
    /// </summary>
    /// <remarks>由 <see cref="EmitCall"/> 发射的 IL 调用，语言层不应直接使用。</remarks>
    public static object? InvokeHostMethod(
        MethodInfo target,
        object?[] arguments,
        string functionName,
        int line,
        int column,
        string? fileName)
    {
        try
        {
            return target.Invoke(null, arguments);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            throw WrapHostException(exception.InnerException, functionName, line, column, fileName);
        }
        catch (Old8Exception)
        {
            throw;
        }
    }

    /// <summary>
    /// 只有静态、无泛型参数、无 byref/指针/ref struct 的普通方法才能被包装。
    /// </summary>
    private static bool CanWrap(MethodInfo target)
    {
        // 实例方法保持原样：调用点用 callvirt，生成的静态包装方法语义不等价。
        // 动态方法（闭包）没有 DeclaringType，令牌无法被包装方法导入，同样跳过。
        if (!target.IsStatic || target is DynamicMethod || target.DeclaringType is null)
            return false;

        if (target.ContainsGenericParameters || target.ReturnType.IsGenericParameter)
            return false;

        if (!IsValueTypeSafe(target.ReturnType))
            return false;

        foreach (var parameter in target.GetParameters())
        {
            if (!IsValueTypeSafe(parameter.ParameterType))
                return false;
        }

        return true;
    }

    private static bool IsValueTypeSafe(Type type)
    {
        return !type.IsByRef && !type.IsPointer && !type.IsByRefLike && !type.IsGenericParameter;
    }

    /// <summary>
    /// DynamicMethod 的 IL 生成器运行时类型是 <c>DynamicILGenerator</c>，
    /// MethodBuilder 的是 <c>RuntimeILGenerator</c>；.NET 没有公开的 API 区分二者。
    /// </summary>
    private static bool IsModuleBackedGenerator(ILGenerator ilGenerator)
    {
        return !string.Equals(ilGenerator.GetType().Name, "DynamicILGenerator", StringComparison.Ordinal);
    }

    private static MethodInfo GetOrCreateWrapper(MethodInfo target, string functionName, SourcePosition position)
    {
        var key = new WrapperKey(target, functionName, position.Line, position.Column, position.FileName);
        return WrapperCache.GetOrAdd(key, static k => BuildWrapper(k));
    }

    private static MethodInfo BuildWrapper(WrapperKey key)
    {
        var target = key.Target;
        var parameterTypes = target.GetParameters().Select(parameter => parameter.ParameterType).ToArray();
        var wrapper = new DynamicMethod(
            $"$gf_boundary_{target.DeclaringType?.Name}_{target.Name}_{key.FunctionName}_{key.Line}_{key.Column}",
            target.ReturnType,
            parameterTypes,
            typeof(GlobalFunctionIlBoundary).Module,
            true);

        var il = wrapper.GetILGenerator();
        var resultLocal = target.ReturnType == typeof(void) ? null : il.DeclareLocal(target.ReturnType);

        il.BeginExceptionBlock();

        for (var index = 0; index < parameterTypes.Length; index++)
        {
            il.Emit(OpCodes.Ldarg, (short)index);
        }

        il.Emit(OpCodes.Call, target);
        if (resultLocal is not null)
        {
            il.Emit(OpCodes.Stloc, resultLocal);
        }

        il.BeginCatchBlock(typeof(Exception));
        il.Emit(OpCodes.Ldstr, key.FunctionName);
        il.Emit(OpCodes.Ldc_I4, key.Line);
        il.Emit(OpCodes.Ldc_I4, key.Column);
        if (key.FileName is null)
        {
            il.Emit(OpCodes.Ldnull);
        }
        else
        {
            il.Emit(OpCodes.Ldstr, key.FileName);
        }

        il.Emit(OpCodes.Call,
            typeof(GlobalFunctionIlBoundary).GetMethod(nameof(WrapHostException))!);
        il.Emit(OpCodes.Throw);

        il.EndExceptionBlock();

        if (resultLocal is not null)
        {
            il.Emit(OpCodes.Ldloc, resultLocal);
        }

        il.Emit(OpCodes.Ret);
        return wrapper;
    }

    /// <summary>
    /// 在 MethodBuilder 方法体里发射桥调用：实参先落到局部变量，再装进 <c>object[]</c>。
    /// </summary>
    private static void EmitReflectionBridgeCall(
        ILGenerator ilGenerator,
        string functionName,
        MethodInfo target,
        SourcePosition position)
    {
        var parameterTypes = target.GetParameters().Select(parameter => parameter.ParameterType).ToArray();
        var argumentLocals = new LocalBuilder[parameterTypes.Length];

        for (var index = parameterTypes.Length - 1; index >= 0; index--)
        {
            argumentLocals[index] = ilGenerator.DeclareLocal(parameterTypes[index]);
            ilGenerator.Emit(OpCodes.Stloc, argumentLocals[index]);
        }

        EmitTargetMethodInfo(ilGenerator, target);

        ilGenerator.Emit(OpCodes.Ldc_I4, parameterTypes.Length);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < parameterTypes.Length; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            ilGenerator.Emit(OpCodes.Ldloc, argumentLocals[index]);
            if (parameterTypes[index].IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, parameterTypes[index]);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Ldstr, functionName);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        if (position.FileName is null)
        {
            ilGenerator.Emit(OpCodes.Ldnull);
        }
        else
        {
            ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
        }

        ilGenerator.Emit(OpCodes.Call, InvokeHostMethodInfo);

        if (target.ReturnType == typeof(void))
        {
            ilGenerator.Emit(OpCodes.Pop);
            return;
        }

        // 装箱值经 unbox.any 还原；引用类型上 unbox.any 等价于 castclass。
        ilGenerator.Emit(OpCodes.Unbox_Any, target.ReturnType);
    }

    private static void EmitTargetMethodInfo(ILGenerator ilGenerator, MethodInfo target)
    {
        ilGenerator.Emit(OpCodes.Ldtoken, target);
        if (target.DeclaringType is { IsGenericType: true } declaringType)
        {
            ilGenerator.Emit(OpCodes.Ldtoken, declaringType);
            ilGenerator.Emit(OpCodes.Call, GetMethodFromHandleWithTypeMethod);
        }
        else
        {
            ilGenerator.Emit(OpCodes.Call, GetMethodFromHandleMethod);
        }

        ilGenerator.Emit(OpCodes.Castclass, typeof(MethodInfo));
    }

    private readonly record struct WrapperKey(
        MethodInfo Target,
        string FunctionName,
        int Line,
        int Column,
        string? FileName);
}
