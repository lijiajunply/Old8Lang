using System.Diagnostics.CodeAnalysis;
using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;

using Old8Lang.AST.Visitor;
using Old8Lang.Runtime.IlSupport;
using System.Globalization;

namespace Old8Lang.Compiler.CodeGeneration;

/// <summary>IL 模式下调用已导入的标准库模块（模块对象调用与 <c>from</c> 选择性导入的函数）。</summary>
public static class StandardLibraryILHelper
{
    public static bool TryResolve(LangExpression? left, LangExpression? right, LocalManager local,
        [NotNullWhen(true)] out UnifiedModule? module, [NotNullWhen(true)] out Instance? call)
    {
        module = null;
        call = null;
        if (left is not LangId id || right is not Instance instance ||
            local.GetLocalVar(id.IdName) is not null || local.ArgumentIndices.ContainsKey(id.IdName) ||
            local.LocalVarTypes.ContainsKey(id.IdName) || local.FieldVar.ContainsKey(id.IdName) ||
            !local.GlobalStaticClasses.TryGetValue(id.IdName, out var value) || value is not UnifiedModule library)
            return false;

        module = library;
        call = instance;
        return true;
    }

    /// <summary>
    /// 判断调用是否指向 <c>import { F } from "Module"</c> 导入的标准库函数（局部名遮蔽时不算）。
    /// </summary>
    public static bool TryResolveFunction(LangExpression? expression, LocalManager local,
        [NotNullWhen(true)] out object? function, [NotNullWhen(true)] out Instance? call)
    {
        function = null;
        call = null;
        if (expression is not Instance instance)
            return false;
        var name = instance.Id.IdName;
        if (local.GetLocalVar(name) is not null || local.ArgumentIndices.ContainsKey(name) ||
            local.LocalVarTypes.ContainsKey(name) || local.FieldVar.ContainsKey(name) ||
            local.CapturedLocals.ContainsKey(name) ||
            !local.GlobalStaticClasses.TryGetValue(name, out var value) ||
            value is not (FuncLangValue { Method: not null } or NativeAnyLangValue))
            return false;

        function = value;
        call = instance;
        return true;
    }

    public static Type GetReturnType(UnifiedModule module, Instance call)
    {
        var symbol = module.GetSymbol(call.Id.IdName);
        // 模块导出的原生类：Net.HttpWebClient() 按解释器语义实例化，结果是原生对象
        if (symbol is NativeAnyLangValue)
            return typeof(object);
        if (symbol is not FuncLangValue { Method: not null } function)
            throw new InvalidOperationError(call, $"标准库 '{module.ModuleName}' 没有方法 '{call.Id.IdName}'");
        return NativeReturnType(function.Method.ReturnType);
    }

    public static Type GetFunctionReturnType(object function) =>
        function is FuncLangValue { Method: not null } native ? NativeReturnType(native.Method.ReturnType) : typeof(object);

    public static Type EmitCall(UnifiedModule module, Instance call, ILGenerator il, LocalManager local) =>
        EmitInvoke(module, call.Id.IdName, GetReturnType(module, call), call, il, local);

    public static Type EmitFunctionCall(object function, Instance call, ILGenerator il, LocalManager local) =>
        EmitInvoke(function, call.Id.IdName, GetFunctionReturnType(function), call, il, local);

    private static Type EmitInvoke(object target, string methodName, Type resultType, Instance call, ILGenerator il,
        LocalManager local)
    {
        // void 原生方法在语言层的结果是 VoidLangValue（与解释器/VM 一致）。
        // 不能只 Pop：调用结果被赋值或参与运算时栈上必须有值，否则生成无效 IL。
        var returnsVoid = ReturnsVoid(target, methodName);
        if (returnsVoid)
            resultType = typeof(object);

        // 持久化 DLL 模式：避免通过 RuntimeConstantRegistry 嵌入进程内对象 ID，
        // 直接记录静态 CLR 方法的 DeclaringType + Name，脱离编译器进程独立运行。
        if (local.IsPersistedAssemblyMode &&
            TryResolveStaticClrMethod(target, methodName, out var staticMethod))
        {
            il.Emit(OpCodes.Ldtoken, staticMethod.DeclaringType!);
            il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
            il.Emit(OpCodes.Ldstr, staticMethod.Name);
            EmitObjectArray(il, local, call.Ids);
            il.Emit(OpCodes.Call, typeof(StandardLibraryILHelper).GetMethod(nameof(InvokeClrStaticMethod))!);

            if (returnsVoid)
            {
                il.Emit(OpCodes.Pop);
                EmitVoidSentinel(il);
                return typeof(object);
            }

            if (resultType == typeof(double))
                il.Emit(OpCodes.Call, typeof(StandardLibraryILHelper).GetMethod(nameof(ToDoubleResult))!);
            else if (resultType.IsValueType)
                il.Emit(OpCodes.Unbox_Any, resultType);
            else if (resultType != typeof(object))
                il.Emit(OpCodes.Castclass, resultType);
            return resultType;
        }

        il.Emit(OpCodes.Ldc_I4, RuntimeConstantRegistry.Register(target));
        il.Emit(OpCodes.Call, typeof(RuntimeConstantRegistry).GetMethod(nameof(RuntimeConstantRegistry.Get))!);
        il.Emit(OpCodes.Ldstr, methodName);

        EmitObjectArray(il, local, call.Ids);

        var named = call.NamedArgs ?? [];
        il.Emit(OpCodes.Ldc_I4, named.Count);
        il.Emit(OpCodes.Newarr, typeof(string));
        for (var index = 0; index < named.Count; index++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, index);
            il.Emit(OpCodes.Ldstr, named[index].Name);
            il.Emit(OpCodes.Stelem_Ref);
        }

        EmitObjectArray(il, local, [.. named.Select(item => item.Value)]);

        // 调用点位置：模块桥接抛出的语言错误必须指向源码调用处，而不是 0:0。
        il.Emit(OpCodes.Ldc_I4, call.Position.Line);
        il.Emit(OpCodes.Ldc_I4, call.Position.Column);
        il.Emit(OpCodes.Ldstr, call.Position.FileName ?? "");

        il.Emit(OpCodes.Call, typeof(StandardLibraryILHelper).GetMethod(nameof(InvokeTarget))!);
        if (returnsVoid)
        {
            il.Emit(OpCodes.Pop);
            EmitVoidSentinel(il);
            return typeof(object);
        }

        if (resultType == typeof(double))
            il.Emit(OpCodes.Call, typeof(StandardLibraryILHelper).GetMethod(nameof(ToDoubleResult))!);
        else if (resultType.IsValueType)
            il.Emit(OpCodes.Unbox_Any, resultType);
        else if (resultType != typeof(object))
            il.Emit(OpCodes.Castclass, resultType);
        return resultType;
    }

    /// <summary>void 调用的语言层结果：栈上压入 <see cref="VoidLangValue.Instance"/>。</summary>
    private static void EmitVoidSentinel(ILGenerator il)
    {
        il.Emit(OpCodes.Ldsfld, typeof(VoidLangValue).GetField(nameof(VoidLangValue.Instance))!);
    }

    /// <summary>该模块方法或导入函数在 CLR 层是否返回 void。</summary>
    private static bool ReturnsVoid(object target, string methodName) => target switch
    {
        UnifiedModule module => module.GetSymbol(methodName) is FuncLangValue { Method: not null } f &&
                                f.Method.ReturnType == typeof(void),
        FuncLangValue { Method: not null } f => f.Method.ReturnType == typeof(void),
        _ => false
    };

    private static void EmitObjectArray(ILGenerator il, LocalManager local, IReadOnlyList<LangExpression> values)
    {
        il.Emit(OpCodes.Ldc_I4, values.Count);
        il.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < values.Count; index++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, index);
            var argument = values[index];
            argument.Accept(RuntimeVisitors.CreateCompiler(il, local));
            var type = argument.Accept(new TypeInferenceVisitor(local));
            if (type?.IsValueType == true)
                il.Emit(OpCodes.Box, type);
            il.Emit(OpCodes.Stelem_Ref);
        }
    }

    private static Type NativeReturnType(Type type)
    {
        // void 原生方法在语言层返回 VoidLangValue，ILD 的静态结果类型按 object 承载；
        // 若保留 typeof(void)，赋值语句会声明 void 局部并生成无效 IL。
        if (type == typeof(void)) return typeof(object);
        if (type == typeof(int) || type == typeof(double) || type == typeof(bool) ||
            type == typeof(char) || type == typeof(string)) return type;
        if (type == typeof(byte) || type == typeof(short) || type == typeof(sbyte)) return typeof(int);
        // Old8Lang IL 的数值运算以 int / double 为边界；标准库的 long（例如
        // Unix 毫秒时间戳）需要在此处统一为 double，不能作为 object 泄漏。
        if (type == typeof(long) || type == typeof(float) || type == typeof(decimal)) return typeof(double);
        return typeof(object);
    }

    /// <summary>把运行期结果（可能是 int / long / double 等）统一为 double。</summary>
    public static double ToDoubleResult(object? value) => value switch
    {
        null => 0.0,
        double d => d,
        _ => Convert.ToDouble(value, CultureInfo.InvariantCulture)
    };

    public static object? Invoke(UnifiedModule module, string methodName, object?[] args) =>
        InvokeTarget(module, methodName, args, [], []);

    private static bool TryResolveStaticClrMethod(object target, string methodName, [NotNullWhen(true)] out System.Reflection.MethodInfo? method)
    {
        method = null;
        FuncLangValue? funcVal = target switch
        {
            UnifiedModule module => module.GetSymbol(methodName) as FuncLangValue,
            FuncLangValue fn => fn,
            _ => null
        };

        if (funcVal?.Method is { IsStatic: true, DeclaringType: not null } staticMethod)
        {
            method = staticMethod;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 持久化 CLI DLL 运行期标准库静态方法调用入口（不依赖 RuntimeConstantRegistry）。
    /// </summary>
    public static object? InvokeClrStaticMethod(Type declaringType, string clrMethodName, object?[] args)
    {
        var candidates = declaringType
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(m => string.Equals(m.Name, clrMethodName, StringComparison.Ordinal))
            .ToArray();

        foreach (var candidate in candidates)
        {
            var parameters = candidate.GetParameters();
            if (TryBindArguments(parameters, args, out var boundArgs))
            {
                object? raw;
                try
                {
                    raw = candidate.Invoke(null, boundArgs);
                }
                catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
                {
                    // 持久化 DLL 下的原生异常同样要变成语言错误，否则 catch 到的是 .NET 异常对象。
                    throw Runtime.HostExceptionBridge.Translate(ex.InnerException, new SourcePosition());
                }

                return raw is LangValueType langVal ? IlValueBridge.Unwrap(langVal) : raw;
            }
        }

        throw new InvalidOperationException($"无法在类型 '{declaringType.FullName}' 中找到匹配的静态方法 '{clrMethodName}'（参数个数: {args.Length}）");
    }

    private static bool TryBindArguments(
        System.Reflection.ParameterInfo[] parameters,
        object?[] args,
        out object?[] boundArgs)
    {
        boundArgs = new object?[parameters.Length];
        if (args.Length > parameters.Length)
        {
            return false;
        }

        for (int i = 0; i < parameters.Length; i++)
        {
            var param = parameters[i];
            if (i < args.Length)
            {
                var arg = args[i];
                if (arg == null)
                {
                    if (param.ParameterType.IsValueType && Nullable.GetUnderlyingType(param.ParameterType) == null)
                    {
                        return false;
                    }
                    boundArgs[i] = null;
                }
                else if (param.ParameterType.IsInstanceOfType(arg))
                {
                    boundArgs[i] = arg;
                }
                else if (typeof(LangValueType).IsAssignableFrom(param.ParameterType))
                {
                    boundArgs[i] = IlValueBridge.Wrap(arg);
                }
                else if (TryConvertPrimitive(arg, param.ParameterType, out var converted))
                {
                    boundArgs[i] = converted;
                }
                else
                {
                    return false;
                }
            }
            else if (param.HasDefaultValue)
            {
                boundArgs[i] = param.DefaultValue;
            }
            else
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryConvertPrimitive(object value, Type targetType, out object? converted)
    {
        converted = null;
        try
        {
            if (targetType == typeof(double) && value is int or long or float or decimal)
            {
                converted = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                return true;
            }
            if (targetType == typeof(int) && value is long or double or short or byte)
            {
                converted = Convert.ToInt32(value, CultureInfo.InvariantCulture);
                return true;
            }
            if (targetType == typeof(long) && value is int or short or byte)
            {
                converted = Convert.ToInt64(value, CultureInfo.InvariantCulture);
                return true;
            }
            if (targetType == typeof(float) && value is int or long or double)
            {
                converted = Convert.ToSingle(value, CultureInfo.InvariantCulture);
                return true;
            }
            if (targetType == typeof(string))
            {
                converted = value.ToString();
                return true;
            }
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return false;
        }
        return false;
    }

    private static LangValueType InstantiateNativeClass(NativeAnyLangValue nativeClass,
        List<LangExpression> expressions, VariateManager manager)
    {
        var holder = nativeClass.CreateInstanceHolder();
        var values = expressions.Select(item => item.Accept(RuntimeVisitors.CreateInterpreter(manager))).ToList();
        holder.New([.. Apis.ListToObjects(values)]);
        return holder;
    }

    /// <summary>读取 <c>from</c> 导入的原生类的静态成员（如 <c>Vector2.Zero</c>）。</summary>
    public static object? GetStaticMember(object target, string memberName)
    {
        if (target is not NativeAnyLangValue { ClassType: { } type })
            throw new InvalidOperationException($"'{memberName}' 不是可访问静态成员的类型");

        var property = type.GetProperty(memberName,
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        var raw = property is not null
            ? property.GetValue(null)
            : type.GetField(memberName, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                ?.GetValue(null)
              ?? throw new InvalidOperationException($"类型 '{type.Name}' 没有静态成员 '{memberName}'");
        return raw;
    }

    /// <summary><c>Vector2.Zero</c>：左侧是 <c>from</c> 导入的原生类，右侧是成员名。</summary>
    public static bool TryResolveStaticMember(LangExpression? left, LangExpression? right, LocalManager local,
        [NotNullWhen(true)] out NativeAnyLangValue? target, out string memberName)
    {
        target = null;
        memberName = string.Empty;
        if (left is not LangId id || right is not LangId member ||
            local.GetLocalVar(id.IdName) is not null || local.ArgumentIndices.ContainsKey(id.IdName) ||
            local.LocalVarTypes.ContainsKey(id.IdName) || local.FieldVar.ContainsKey(id.IdName) ||
            !local.GlobalStaticClasses.TryGetValue(id.IdName, out var value) || value is not NativeAnyLangValue native)
            return false;

        target = native;
        memberName = member.IdName;
        return true;
    }

    public static Type EmitStaticMember(NativeAnyLangValue target, string memberName, ILGenerator il)
    {
        il.Emit(OpCodes.Ldc_I4, RuntimeConstantRegistry.Register(target));
        il.Emit(OpCodes.Call, typeof(RuntimeConstantRegistry).GetMethod(nameof(RuntimeConstantRegistry.Get))!);
        il.Emit(OpCodes.Ldstr, memberName);
        il.Emit(OpCodes.Call, typeof(StandardLibraryILHelper).GetMethod(nameof(GetStaticMember))!);
        return typeof(object);
    }

    /// <summary>
    /// 解析原生类引用：<c>from</c> 选择性导入名（<c>Vector2</c>）、模块链（<c>Vector.Vector2</c>）
    /// 与模块别名链（<c>V.Vector2</c>）。三者都归一到模块导出的原生类。
    /// </summary>
    public static bool TryResolveNativeClass(LangExpression? left, LocalManager local,
        [NotNullWhen(true)] out NativeAnyLangValue? nativeClass)
    {
        nativeClass = null;
        switch (left)
        {
            case LangId id when !IsShadowed(id.IdName, local):
                if (local.GlobalStaticClasses.TryGetValue(id.IdName, out var imported) &&
                    imported is NativeAnyLangValue fromImport)
                {
                    nativeClass = fromImport;
                    return true;
                }

                return false;

            case Operation { Opera: LangTokenType.Dot } chain when chain.Left is LangId moduleId &&
                                                                   !IsShadowed(moduleId.IdName, local):
                if (!local.GlobalStaticClasses.TryGetValue(moduleId.IdName, out var moduleValue) ||
                    moduleValue is not UnifiedModule module)
                    return false;

                var typeName = chain.Right is LangId typeId ? typeId.IdName : null;
                if (typeName is null)
                    return false;

                if (module.GetSymbol(typeName) is NativeAnyLangValue exported)
                {
                    nativeClass = exported;
                    return true;
                }

                return false;

            default:
                return false;
        }
    }

    private static bool IsShadowed(string name, LocalManager local) =>
        local.GetLocalVar(name) is not null || local.ArgumentIndices.ContainsKey(name) ||
        local.LocalVarTypes.ContainsKey(name) || local.FieldVar.ContainsKey(name) ||
        local.CapturedLocals.ContainsKey(name);

    /// <summary><c>Vector.Vector2.Zero</c> / <c>V.VectorN.Zero</c>：读取原生类静态属性或字段。</summary>
    public static Type EmitNativeStaticMember(NativeAnyLangValue target, string memberName, ILGenerator il)
    {
        EmitNativeClassType(target, il);
        il.Emit(OpCodes.Ldstr, memberName);
        il.Emit(OpCodes.Call, typeof(StandardLibraryILHelper).GetMethod(nameof(GetNativeStaticMember))!);
        return typeof(object);
    }

    /// <summary>
    /// <c>Vector.VectorN.Unit(3, 1)</c> / <c>V.Vector2(3.0, 4.0)</c>：调用原生类静态方法或构造函数。
    /// 语义完全委托给 Runtime 的 <see cref="NativeAnyLangValue"/>，与解释器 / VM 保持一致。
    /// </summary>
    public static Type EmitNativeStaticMethod(NativeAnyLangValue target, Instance call, ILGenerator il,
        LocalManager local)
    {
        EmitNativeClassType(target, il);
        il.Emit(OpCodes.Ldstr, call.Id.IdName);
        EmitObjectArray(il, local, call.Ids);

        var named = call.NamedArgs ?? [];
        il.Emit(OpCodes.Ldc_I4, named.Count);
        il.Emit(OpCodes.Newarr, typeof(string));
        for (var index = 0; index < named.Count; index++)
        {
            il.Emit(OpCodes.Dup);
            il.Emit(OpCodes.Ldc_I4, index);
            il.Emit(OpCodes.Ldstr, named[index].Name);
            il.Emit(OpCodes.Stelem_Ref);
        }

        EmitObjectArray(il, local, [.. named.Select(item => item.Value)]);
        il.Emit(OpCodes.Call, typeof(StandardLibraryILHelper).GetMethod(nameof(InvokeNativeStaticMember))!);
        return typeof(object);
    }

    private static void EmitNativeClassType(NativeAnyLangValue target, ILGenerator il)
    {
        if (target.ClassType is null)
            throw new InvalidOperationError(new SourcePosition(), $"'{target.ClassName}' 不是可访问静态成员的原生类");

        // 用类型 token 而不是进程内对象 ID，持久化 DLL 模式也能独立运行
        il.Emit(OpCodes.Ldtoken, target.ClassType);
        il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
    }

    /// <summary>读取原生类的静态成员（属性优先于字段）。</summary>
    public static object? GetNativeStaticMember(Type type, string memberName)
    {
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;

        var property = type.GetProperty(memberName, flags);
        if (property is not null)
            return property.GetValue(null);

        var field = type.GetField(memberName, flags);
        if (field is not null)
            return field.GetValue(null);

        throw new AttributeError(new SourcePosition(), memberName, type.Name);
    }

    /// <summary>调用原生类静态方法；与类同名的调用按构造函数处理。</summary>
    public static object? InvokeNativeStaticMember(Type type, string methodName, object?[] args,
        string[] namedNames, object?[] namedValues)
    {
        // 复用 Runtime 的原生派发：参数绑定、params 展开与错误码都在 NativeAnyLangValue 内完成
        var holder = new NativeAnyLangValue(string.Empty, type.Name, string.Empty) { ClassType = type };
        var manager = new VariateManager();
        var expressions = args.Select(value => (LangExpression)IlValueBridge.Wrap(value)).ToList();
        var named = new List<NamedArgument>();
        for (var index = 0; index < namedNames.Length; index++)
            named.Add(new NamedArgument(namedNames[index], IlValueBridge.Wrap(namedValues[index])));

        var call = new Instance(new LangId(methodName), expressions, named);
        return IlValueBridge.Unwrap(holder.Dot(call, manager));
    }

    /// <summary>调用标准库模块方法或 <c>from</c> 导入的函数；命名实参按形参名绑定。</summary>
    /// <remarks>位置参数来自 IL 调用点，模块桥接抛出的语言错误据此定位到源码调用处。</remarks>
    public static object? InvokeTarget(object target, string methodName, object?[] args, string[] namedNames,
        object?[] namedValues, int positionLine = 0, int positionColumn = 0, string? positionFileName = null)
    {
        var callPosition = new SourcePosition(positionLine, positionColumn,
            string.IsNullOrEmpty(positionFileName) ? null : positionFileName);
        var manager = new VariateManager();
        var expressions = args.Select(value => (LangExpression)IlValueBridge.Wrap(value)).ToList();
        var named = new List<NamedArgument>();
        for (var index = 0; index < namedNames.Length; index++)
            named.Add(new NamedArgument(namedNames[index], IlValueBridge.Wrap(namedValues[index])));

        var raw = target switch
        {
            UnifiedModule module => module.Dot(new Instance(new LangId(methodName), expressions, named, callPosition), manager),
            FuncLangValue function => function.Run(manager, expressions, named, callPosition),
            NativeAnyLangValue nativeClass => InstantiateNativeClass(nativeClass, expressions, manager),
            _ => throw new InvalidOperationException($"不支持的标准库调用目标: {target.GetType().Name}")
        };

        var value = IlValueBridge.Unwrap(raw);
        return value is long longValue ? (double)longValue : value;
    }
}
