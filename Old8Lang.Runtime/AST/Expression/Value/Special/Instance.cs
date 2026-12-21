using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 实例，a(b,c)，支持命名参数
/// </summary>
public partial class Instance : LangValueType
{
    public List<LangExpression> Ids { get; set; }
    public readonly LangId Id;
    public readonly List<NamedArgument> NamedArgs;

    public List<Old8Lang.AST.Expression.ObjectInitializerMember>? Initializers { get; init; }

    public Instance(LangId langId, List<LangExpression> ids, SourcePosition position = default)
        : base(position)
    {
        Id = langId;
        Ids = ids;
        NamedArgs = [];
    }

    public Instance(LangId langId, List<LangExpression> ids, List<NamedArgument> namedArgs,
        SourcePosition position = default)
        : base(position)
    {
        Id = langId;
        Ids = ids;
        NamedArgs = namedArgs;
    }

    public LangValueType FromClassToResult(LangValueType baseLangValue, VariateManager? manager = null)
    {
        // 1. 首先尝试通过实例方法注册器执行（新系统）
        if (TryExecuteInstanceMethod(baseLangValue, manager ?? new VariateManager(), out var instanceMethodResult))
        {
            return instanceMethodResult!;
        }

        // 2. 如果新系统没有找到方法，使用旧的反射系统（向后兼容）
        var type = baseLangValue.GetType();
        MethodInfo? m = null;

        // 设置执行上下文，以便扩展方法可以访问当前的 VariateManager
        if (manager is not null)
        {
            ValueFunctions.ExecutionContext.SetCurrentManager(manager);
        }

        // Old8Lang 类型的实例方法已经通过 InstanceMethods 系统处理
        // 这里不再需要旧的 ValueFunctions 回退逻辑

        // 如果没有找到扩展方法，尝试在类型本身上查找
        if (m is null)
        {
            type = baseLangValue.GetType();
            // 根据参数数量查找正确的重载
            var allInstanceMethods = type.GetMethods().Where(x => x.Name == Id.IdName).ToArray();
            if (allInstanceMethods is { Length: > 0 })
            {
                // 对于实例方法，预期参数数量 = 传入参数数量
                var expectedParamCount = Ids.Count;
                m = allInstanceMethods.FirstOrDefault(x => x.GetParameters().Length == expectedParamCount) ??
                    allInstanceMethods[0];
            }
        }

        // 如果找不到方法，抛出异常
        if (m is null)
        {
            // 与 typeof()/IL/VM 一致使用语言层类型名，不泄漏 StringLangValue 等内部类型名。
            throw new AttributeError(baseLangValue, Id.IdName, baseLangValue.TypeToString());
        }

        var os = new List<object>();

        // 检查方法是否需要参数
        var parameters = m?.GetParameters() ?? [];

        // 反射兜底此前按参数个数循环、把多余实参直接截断，导致解释器静默忽略
        // `i.ToString("X")` 这类多余实参（IL/VM 会报错）。这里按形参元数拒绝。
        var allowedArgumentCount = m?.IsStatic == true
            ? Math.Max(0, parameters.Length - 1)
            : parameters.Length;
        if (Ids.Count > allowedArgumentCount)
        {
            throw new ArgumentError(Position,
                $"方法 '{Id.IdName}' 期望最多 {allowedArgumentCount} 个参数，实际提供了 {Ids.Count} 个");
        }

        // 对于静态方法（扩展方法），第一个参数是 baseLangValue
        if (m?.IsStatic == true && parameters.Length > 0)
        {
            os.Add(baseLangValue);
        }

        // 只添加与方法参数数量匹配的参数
        for (int i = 0; i < Ids.Count && os.Count < parameters.Length; i++)
        {
            // 对于实例方法，第一个参数已经是实例本身，所以跳过
            if (m?.IsStatic == false && i == 0 && parameters.Length > 0)
            {
                continue;
            }

            // 运行表达式获取参数值
            // 如果参数已经是 LangValueType，则直接使用；否则调用 Run
            // 对于 TaskLangValue 和 ThreadLangValue，优先使用 ExternalManager
            LangValueType argValue;
            if (Ids[i] is LangValueType langValue)
            {
                argValue = langValue;
            }
            else if (baseLangValue is TaskLangValue { ExternalManager: not null } taskLangValue)
            {
                argValue = Ids[i].Accept(RuntimeVisitors.CreateInterpreter(taskLangValue.ExternalManager));
            }
            else if (baseLangValue is ThreadLangValue { ExternalManager: not null } threadLangValue)
            {
                argValue = Ids[i].Accept(RuntimeVisitors.CreateInterpreter(threadLangValue.ExternalManager));
            }
            else if (baseLangValue is FuncLangValue funcLangValue)
            {
                argValue = funcLangValue;
            }
            else
            {
                // 使用传入的 manager 参数来运行表达式，而不是 null
                argValue = Ids[i].Accept(RuntimeVisitors.CreateInterpreter(manager ?? new VariateManager()));
            }

            os.Add(argValue);
        }

        // 补充缺失的参数，包括可选参数的默认值和 SourcePosition 参数
        if (os.Count < parameters.Length)
        {
            for (int i = os.Count; i < parameters.Length; i++)
            {
                if (parameters[i].ParameterType == typeof(SourcePosition))
                {
                    // 使用 Instance 的位置信息
                    os.Add(Position);
                }
                else if (parameters[i].IsOptional || parameters[i].HasDefaultValue)
                {
                    // 使用可选参数的默认值
                    os.Add(parameters[i].DefaultValue!);
                }
            }
        }

        // 对于静态方法，实例参数为 null；对于实例方法，实例参数为 baseLangValue
        object? invokeInstance = m?.IsStatic == false ? baseLangValue : null;

        try
        {
            var r = m?.Invoke(invokeInstance, [.. os]);
            if (r is LangValueType v) return v;
            return ObjToValue(r!);
        }
        finally
        {
            // 清理执行上下文
            ValueFunctions.ExecutionContext.ClearCurrentManager();
        }
    }

    public override string ToString()
    {
        return $"{Id}({string.Join(", ", Ids)})";
    }

    /// <summary>
    /// 生成局部 lambda 委托调用。
    /// 当编译期已知精确委托签名时发射 <c>isinst + callvirt Invoke</c> 零装箱/零反射快路径，
    /// 运行期若被重绑定为不同签名的委托则安全回退到 <see cref="Runtime.DynamicDelegateInvoker"/>。
    /// </summary>
    internal bool TryEmitLocalDelegateCall(ILGenerator ilGenerator, LocalManager local)
    {
        var lambdaLocal = local.GetLocalVar(Id.IdName);
        var capturedDelegate = local.TryGetCapturedLocal(Id.IdName, out var captured) &&
            typeof(Delegate).IsAssignableFrom(captured.Type) &&
            local.LocalDelegateTypes.ContainsKey(Id.IdName);
        var sharedCapturedDelegate = local.TryGetSharedCapturedLocal(Id.IdName, out var sharedCaptured) &&
            typeof(Delegate).IsAssignableFrom(sharedCaptured.Type);
        if (NamedArgs.Count != 0 ||
            !(capturedDelegate || sharedCapturedDelegate ||
              lambdaLocal is not null && typeof(Delegate).IsAssignableFrom(lambdaLocal.LocalType)))
        {
            return false;
        }

        var returnType = local.LocalDelegateReturnTypes.GetValueOrDefault(Id.IdName, typeof(object));
        var compiler = RuntimeVisitors.CreateCompiler(ilGenerator, local);

        // 检查是否具备强类型委托直调条件
        if (local.LocalDelegateTypes.TryGetValue(Id.IdName, out var exactDelegateType) &&
            exactDelegateType.GetMethod("Invoke") is { } invokeMethod &&
            invokeMethod.ReturnType == returnType)
        {
            var invokeParams = invokeMethod.GetParameters();
            if (invokeParams.Length == Ids.Count)
            {
                var argTypes = new Type[Ids.Count];
                var allDirectCompatible = true;
                for (var i = 0; i < Ids.Count; i++)
                {
                    var inferred = Ids[i].Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    argTypes[i] = inferred;
                    var expectedParamType = invokeParams[i].ParameterType;
                    if (inferred != expectedParamType &&
                        !(expectedParamType == typeof(object)) &&
                        !(expectedParamType == typeof(double) && inferred == typeof(int)))
                    {
                        allDirectCompatible = false;
                        break;
                    }
                }

                if (allDirectCompatible)
                {
                    // 仅求值一次：加载委托和所有实参到临时局部变量，避免快慢分支重复求值副作用。
                    var rawDelLocal = ilGenerator.DeclareLocal(typeof(Delegate));
                    Id.Accept(compiler);
                    ilGenerator.Emit(OpCodes.Stloc, rawDelLocal);

                    var argLocals = new LocalBuilder[Ids.Count];
                    for (var i = 0; i < Ids.Count; i++)
                    {
                        Ids[i].Accept(compiler);
                        var argLocal = ilGenerator.DeclareLocal(argTypes[i]);
                        ilGenerator.Emit(OpCodes.Stloc, argLocal);
                        argLocals[i] = argLocal;
                    }

                    var typedDelLocal = ilGenerator.DeclareLocal(exactDelegateType);
                    var slowLabel = ilGenerator.DefineLabel();
                    var endLabel = ilGenerator.DefineLabel();

                    ilGenerator.Emit(OpCodes.Ldloc, rawDelLocal);
                    ilGenerator.Emit(OpCodes.Isinst, exactDelegateType);
                    ilGenerator.Emit(OpCodes.Stloc, typedDelLocal);
                    ilGenerator.Emit(OpCodes.Ldloc, typedDelLocal);
                    ilGenerator.Emit(OpCodes.Brfalse, slowLabel);

                    // 快路径：强类型委托直接 callvirt Invoke，零装箱、零数组分配、零反射
                    ilGenerator.Emit(OpCodes.Ldloc, typedDelLocal);
                    for (var i = 0; i < Ids.Count; i++)
                    {
                        ilGenerator.Emit(OpCodes.Ldloc, argLocals[i]);
                        var expectedParamType = invokeParams[i].ParameterType;
                        if (argTypes[i] != expectedParamType)
                        {
                            if (expectedParamType == typeof(object) && argTypes[i].IsValueType)
                            {
                                ilGenerator.Emit(OpCodes.Box, argTypes[i]);
                            }
                            else if (expectedParamType == typeof(double) && argTypes[i] == typeof(int))
                            {
                                ilGenerator.Emit(OpCodes.Conv_R8);
                            }
                        }
                    }
                    ilGenerator.Emit(OpCodes.Callvirt, invokeMethod);
                    ilGenerator.Emit(OpCodes.Br, endLabel);

                    // 慢路径：重绑定为其他签名委托时的安全回退
                    ilGenerator.MarkLabel(slowLabel);
                    EmitDynamicDelegateInvokeFromLocals(ilGenerator, rawDelLocal, argLocals, argTypes, returnType);

                    ilGenerator.MarkLabel(endLabel);
                    return true;
                }
            }
        }

        // 无强类型签名信息时，也走零数组分配的 DynamicDelegateInvoker.Invoke0/1/1Int/2 快路径
        Id.Accept(compiler);

        EmitDynamicDelegateInvokeExpressions(ilGenerator, local, compiler, Ids, returnType);
        return true;
    }

    private static void EmitDynamicDelegateInvokeFromLocals(
        ILGenerator ilGenerator,
        LocalBuilder rawDelLocal,
        LocalBuilder[] argLocals,
        Type[] argTypes,
        Type returnType)
    {
        ilGenerator.Emit(OpCodes.Ldloc, rawDelLocal);
        switch (argLocals.Length)
        {
            case 0:
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Runtime.DynamicDelegateInvoker).GetMethod(nameof(Runtime.DynamicDelegateInvoker.Invoke0))!);
                break;
            case 1 when argTypes[0] == typeof(int):
                ilGenerator.Emit(OpCodes.Ldloc, argLocals[0]);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Runtime.DynamicDelegateInvoker).GetMethod(nameof(Runtime.DynamicDelegateInvoker.Invoke1Int))!);
                break;
            case 1:
                ilGenerator.Emit(OpCodes.Ldloc, argLocals[0]);
                if (argTypes[0].IsValueType) ilGenerator.Emit(OpCodes.Box, argTypes[0]);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Runtime.DynamicDelegateInvoker).GetMethod(nameof(Runtime.DynamicDelegateInvoker.Invoke1))!);
                break;
            case 2:
                ilGenerator.Emit(OpCodes.Ldloc, argLocals[0]);
                if (argTypes[0].IsValueType) ilGenerator.Emit(OpCodes.Box, argTypes[0]);
                ilGenerator.Emit(OpCodes.Ldloc, argLocals[1]);
                if (argTypes[1].IsValueType) ilGenerator.Emit(OpCodes.Box, argTypes[1]);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Runtime.DynamicDelegateInvoker).GetMethod(nameof(Runtime.DynamicDelegateInvoker.Invoke2))!);
                break;
            default:
                ilGenerator.Emit(OpCodes.Ldc_I4, argLocals.Length);
                ilGenerator.Emit(OpCodes.Newarr, typeof(object));
                for (var i = 0; i < argLocals.Length; i++)
                {
                    ilGenerator.Emit(OpCodes.Dup);
                    ilGenerator.Emit(OpCodes.Ldc_I4, i);
                    ilGenerator.Emit(OpCodes.Ldloc, argLocals[i]);
                    if (argTypes[i].IsValueType) ilGenerator.Emit(OpCodes.Box, argTypes[i]);
                    ilGenerator.Emit(OpCodes.Stelem_Ref);
                }
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Runtime.DynamicDelegateInvoker).GetMethod(nameof(Runtime.DynamicDelegateInvoker.Invoke))!);
                break;
        }

        EmitReturnTypeConversion(ilGenerator, returnType);
    }

    private static void EmitDynamicDelegateInvokeExpressions(
        ILGenerator ilGenerator,
        LocalManager local,
        IVisitor<object?> compiler,
        List<LangExpression> args,
        Type returnType)
    {
        switch (args.Count)
        {
            case 0:
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Runtime.DynamicDelegateInvoker).GetMethod(nameof(Runtime.DynamicDelegateInvoker.Invoke0))!);
                break;
            case 1:
            {
                var argType = args[0].Accept(new TypeInferenceVisitor(local));
                args[0].Accept(compiler);
                if (argType == typeof(int))
                {
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Runtime.DynamicDelegateInvoker).GetMethod(nameof(Runtime.DynamicDelegateInvoker.Invoke1Int))!);
                }
                else
                {
                    if (argType?.IsValueType == true) ilGenerator.Emit(OpCodes.Box, argType);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Runtime.DynamicDelegateInvoker).GetMethod(nameof(Runtime.DynamicDelegateInvoker.Invoke1))!);
                }
                break;
            }
            case 2:
            {
                for (var i = 0; i < 2; i++)
                {
                    args[i].Accept(compiler);
                    var argType = args[i].Accept(new TypeInferenceVisitor(local));
                    if (argType?.IsValueType == true) ilGenerator.Emit(OpCodes.Box, argType);
                }
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Runtime.DynamicDelegateInvoker).GetMethod(nameof(Runtime.DynamicDelegateInvoker.Invoke2))!);
                break;
            }
            default:
                ilGenerator.Emit(OpCodes.Ldc_I4, args.Count);
                ilGenerator.Emit(OpCodes.Newarr, typeof(object));
                for (var i = 0; i < args.Count; i++)
                {
                    ilGenerator.Emit(OpCodes.Dup);
                    ilGenerator.Emit(OpCodes.Ldc_I4, i);
                    args[i].Accept(compiler);
                    var argType = args[i].Accept(new TypeInferenceVisitor(local));
                    if (argType?.IsValueType == true) ilGenerator.Emit(OpCodes.Box, argType);
                    ilGenerator.Emit(OpCodes.Stelem_Ref);
                }
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Runtime.DynamicDelegateInvoker).GetMethod(nameof(Runtime.DynamicDelegateInvoker.Invoke))!);
                break;
        }

        EmitReturnTypeConversion(ilGenerator, returnType);
    }

    private static void EmitReturnTypeConversion(ILGenerator ilGenerator, Type returnType)
    {
        if (returnType == typeof(void))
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
    }

    /// <summary>
    /// 加载参数并进行必要的类型转换
    /// </summary>
    internal void LoadParameterWithConversion(ILGenerator ilGenerator, LocalManager local, LangExpression id,
        Type? idType, Type paramType)
    {
        // 使用LocalManager的ValidateType方法验证参数类型
        if (idType is not null)
        {
            // 执行类型验证，确保参数类型与方法期望的类型兼容
            local.ValidateType(paramType, idType, id.Position);
        }

        // 处理必要的类型转换
        if (idType is not null && paramType != idType)
        {
            if (paramType == typeof(object) && idType.IsValueType)
            {
                // 从值类型转换为object，需要装箱
                ilGenerator.Emit(OpCodes.Box, idType);
            }
            else if (paramType == typeof(int) && idType == typeof(object))
            {
                // 从object转换为int
                ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
            }
            else if (paramType == typeof(double) && idType == typeof(object))
            {
                // 从object转换为double
                ilGenerator.Emit(OpCodes.Unbox_Any, typeof(double));
            }
            else if (paramType == typeof(int) && idType == typeof(double))
            {
                // 从double转换为int
                ilGenerator.Emit(OpCodes.Call, typeof(Convert).GetMethod("ToInt32", [typeof(double)])!);
            }
            else if (paramType == typeof(double) && idType == typeof(int))
            {
                // 从int转换为double
                ilGenerator.Emit(OpCodes.Conv_R8);
            }
            else if (paramType == typeof(string) && idType != typeof(string))
            {
                // 从其他类型转换为string
                if (idType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Call, idType.GetMethod("ToString", Type.EmptyTypes)!);
                }
                else
                {
                    // 引用类型必须虚分派到运行期覆写；非虚 Call 会落到 object.ToString() 返回类型名（如 "System.String"）。
                    // 空引用按 null 透传，避免可空 string 形参收到 null 时在 ToString 处抛空引用。
                    var notNullLabel = ilGenerator.DefineLabel();
                    var doneLabel = ilGenerator.DefineLabel();
                    ilGenerator.Emit(OpCodes.Dup);
                    ilGenerator.Emit(OpCodes.Brtrue, notNullLabel);
                    ilGenerator.Emit(OpCodes.Pop);
                    ilGenerator.Emit(OpCodes.Ldnull);
                    ilGenerator.Emit(OpCodes.Br, doneLabel);
                    ilGenerator.MarkLabel(notNullLabel);
                    ilGenerator.Emit(OpCodes.Callvirt, typeof(object).GetMethod("ToString", Type.EmptyTypes)!);
                    ilGenerator.MarkLabel(doneLabel);
                }
            }
        }
    }
}
