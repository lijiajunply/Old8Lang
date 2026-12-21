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

} 
