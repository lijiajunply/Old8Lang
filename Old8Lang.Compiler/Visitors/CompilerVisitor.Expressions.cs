using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Error;
using Old8Lang.Runtime;
using System.Reflection.Emit;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// CompilerVisitor - Expression 节点的 Visit 方法实现
/// </summary>
public partial class CompilerVisitor
{
    /// <summary>
    /// 访问 LangId 节点
    /// </summary>
    public object? VisitLangId(LangId node)
    {

        // 首先检查是否是全局静态类
        if (local.GlobalStaticClasses.TryGetValue(node.IdName, out var staticClassInstance))
        {
            // 将静态类实例加载到栈上
            staticClassInstance.Accept(this);
            return null;
        }

        // 如果在异步状态机中，优先读取已提升的字段；不是提升变量时继续走常规解析链，
        // 让模块静态类、具名函数值等标识符仍能按普通 IL 路径解析。
        if (local.AsyncStateMachineGenerator is { } asyncStateMachine)
        {
            if (asyncStateMachine.TryLoadVariable(ilGenerator, node.IdName)) return null;

            // 顶层变量由运行期全局槽位承载；异步函数也要和同步函数读同一份槽位，
            // 否则续体线程只能看到自己的状态机字段。
            if (local.Globals is { } globalScope && globalScope.IsSlot(node.IdName))
            {
                Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitLoadGlobal(
                    ilGenerator, local, node.IdName, globalScope.GetType(node.IdName));
                return null;
            }
        }

        if (local.TryGetSharedCapturedLocal(node.IdName, out var sharedCaptured))
        {
            local.EmitLoadSharedCaptureEnvironment(ilGenerator);
            ilGenerator.Emit(OpCodes.Ldc_I4, sharedCaptured.Index);
            ilGenerator.Emit(OpCodes.Ldelem_Ref);
            if (sharedCaptured.Type.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, sharedCaptured.Type);
            }
            else if (sharedCaptured.Type != typeof(object) && sharedCaptured.Type is not System.Reflection.Emit.TypeBuilder)
            {
                ilGenerator.Emit(OpCodes.Castclass, sharedCaptured.Type);
            }

            return null;
        }

        if (local.TryGetCapturedLocal(node.IdName, out var captured))
        {
            local.EmitLoadCapturedEnvironment(ilGenerator);
            ilGenerator.Emit(OpCodes.Ldc_I4, captured.Index);
            ilGenerator.Emit(OpCodes.Ldelem_Ref);
            if (captured.Type.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, captured.Type);
            }
            else if (captured.Type != typeof(object))
            {
                ilGenerator.Emit(OpCodes.Castclass, captured.Type);
            }

            return null;
        }

        // 参数和局部变量遮蔽同名字段；字段可通过 node.member 显式访问。
        var value = local.GetLocalVar(node.IdName);
        if (value is not null)
        {
            ilGenerator.Emit(OpCodes.Ldloc, value);
            // 流敏感窄化：槽位通常是 object，分支内按窄化类型补 unbox/cast。
            if (local.NarrowedVarTypes.TryGetValue(node.IdName, out var narrowedType) &&
                narrowedType != value.LocalType)
            {
                IlTypeCoercion.Emit(ilGenerator, value.LocalType, narrowedType);
            }

            return null;
        }

        if (local.ArgumentIndices.TryGetValue(node.IdName, out var argIndex))
        {
            if (argIndex == 0) ilGenerator.Emit(OpCodes.Ldarg_0);
            else if (argIndex == 1) ilGenerator.Emit(OpCodes.Ldarg_1);
            else if (argIndex == 2) ilGenerator.Emit(OpCodes.Ldarg_2);
            else if (argIndex == 3) ilGenerator.Emit(OpCodes.Ldarg_3);
            else if (argIndex <= 255) ilGenerator.Emit(OpCodes.Ldarg_S, (byte)argIndex);
            else ilGenerator.Emit(OpCodes.Ldarg, argIndex);

            // 参数槽位通常是 object，分支内窄化后读取要按参数的实际类型拆箱。
            if (local.NarrowedVarTypes.TryGetValue(node.IdName, out var narrowedParameterType))
            {
                var declaredType = local.LocalVarTypes.GetValueOrDefault(node.IdName, typeof(object));
                if (declaredType != narrowedParameterType)
                {
                    IlTypeCoercion.Emit(ilGenerator, declaredType, narrowedParameterType);
                }
            }

            return null;
        }

        // 检查是否为字段 (在类的方法中)
        if (local.FieldVar.TryGetValue(node.IdName, out var field))
        {
            // 确保我们在实例方法中（有 node 指针）
            // 加载 node
            ilGenerator.Emit(OpCodes.Ldarg_0);
            // 加载字段
            ilGenerator.Emit(OpCodes.Ldfld, field);
            return null;
        }

        // 具名函数在 IL 模式下也可以作为「函数值」传递（例如传入 List.FindAll 这类高阶方法）。
        // 这里从已编译的委托表里取出对应的 DynamicMethod，注册成一个委托常量后加载。
        if (LangIdCompilerHelper.TryGetFunctionMethod(node.IdName, local, out var functionMethod))
        {
            if (local.IsPersistedAssemblyMode)
            {
                Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitStaticMethodDelegate(ilGenerator, functionMethod);
                return null;
            }

            if (local.CompilationSession is CompilationSession session)
            {
                session.EmitLoadFunctionValue(ilGenerator, functionMethod);
                return null;
            }

            var functionValueId = CompiledDelegateRegistry.RegisterFunctionValue(functionMethod);
            ilGenerator.Emit(OpCodes.Ldc_I4, functionValueId);
            ilGenerator.Emit(OpCodes.Call,
                typeof(CompiledDelegateRegistry).GetMethod(nameof(CompiledDelegateRegistry.Get))!);
            return null;
        }

        // 被函数体访问的顶层变量存放在运行期全局槽位中：
        // 读取时按变量名从全局环境取回，而不是复用 OldLangRun 的 LocalBuilder。
        if (local.Globals is { } globals && globals.IsSlot(node.IdName))
        {
            Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitLoadGlobal(
                ilGenerator, local, node.IdName, globals.GetType(node.IdName));
            return null;
        }

        // 如果找不到，且没有其他匹配，抛出错误
        // 之前的实现盲目使用 Ldarg_0，这可能掩盖了错误
        local.ReportError($"变量 '{node.IdName}' 未声明", node.Position);
    
    
        return null;
    }

    /// <summary>
    /// 访问 MatchExpression 节点（编译器）
    /// 优先将 Wildcard / VariableBinding / Value / Range / TypeMatch 直接编译为原生 IL，
    /// 仅对复杂解构（如 TuplePattern）按需回退到 IlMatchRegistry。
    /// </summary>
    public object? VisitMatchExpression(MatchExpression node)
    {
        var endLabel = ilGenerator.DefineLabel();
        var resultLocal = ilGenerator.DeclareLocal(typeof(object));

        // 汇合类型必须只计算一次：各分支按它转换后再装箱，末尾按它还原。
        var matchResultType = node.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (matchResultType == typeof(void))
        {
            matchResultType = typeof(object);
        }

        // 计算并保存原始类型的 match 值（避免原生分支无谓装箱）
        node.MatchValue.Accept(this);
        var matchValueType = node.MatchValue.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (matchValueType == typeof(void))
        {
            matchValueType = typeof(object);
        }

        var typedMatchValueLocal = ilGenerator.DeclareLocal(matchValueType);
        ilGenerator.Emit(OpCodes.Stloc, typedMatchValueLocal);

        // 判断是否有分支需要回退到 IlMatchRegistry（只有存在此类分支时才分配作用域打包数组与装箱槽）
        bool anyFallbackCase = false;
        foreach (var c in node.Cases)
        {
            if (!CanCompileMatchCaseNatively(c, matchValueType))
            {
                anyFallbackCase = true;
                break;
            }
        }

        LocalBuilder? boxedMatchValueLocal = null;
        LocalBuilder? boundValuesLocal = null;
        LocalBuilder? scopeNamesLocal = null;
        LocalBuilder? scopeValuesLocal = null;

        bool needsBoxedLocal = anyFallbackCase ||
            node.Cases.Any(c => c.Type == PatternType.TypeMatch && matchValueType == typeof(object));

        if (needsBoxedLocal)
        {
            boxedMatchValueLocal = ilGenerator.DeclareLocal(typeof(object));
            ilGenerator.Emit(OpCodes.Ldloc, typedMatchValueLocal);
            if (matchValueType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, matchValueType);
            }
            ilGenerator.Emit(OpCodes.Stloc, boxedMatchValueLocal);
        }

        if (anyFallbackCase)
        {
            boundValuesLocal = ilGenerator.DeclareLocal(typeof(object[]));
            scopeNamesLocal = ilGenerator.DeclareLocal(typeof(string[]));
            scopeValuesLocal = ilGenerator.DeclareLocal(typeof(object[]));
            EmitMatchScopeArrays(ilGenerator, local, scopeNamesLocal, scopeValuesLocal);
        }

        foreach (var matchCase in node.Cases)
        {
            var nextCaseLabel = ilGenerator.DefineLabel();
            var shadowedLocals = new Dictionary<string, (LocalBuilder Local, Type? Type)>();
            var addedBindings = new List<string>();

            if (CanCompileMatchCaseNatively(matchCase, matchValueType))
            {
                EmitNativeMatchCaseCheckAndBind(
                    matchCase,
                    typedMatchValueLocal,
                    matchValueType,
                    boxedMatchValueLocal,
                    nextCaseLabel,
                    shadowedLocals,
                    addedBindings);
            }
            else
            {
                var bindingNames = CollectMatchBindingNames(matchCase);
                var caseId = IlMatchRegistry.Register(matchCase, bindingNames);

                ilGenerator.Emit(OpCodes.Ldc_I4, caseId);
                ilGenerator.Emit(OpCodes.Ldloc, boxedMatchValueLocal!);
                ilGenerator.Emit(OpCodes.Ldloc, scopeNamesLocal!);
                ilGenerator.Emit(OpCodes.Ldloc, scopeValuesLocal!);
                ilGenerator.Emit(OpCodes.Ldloca, boundValuesLocal!);
                ilGenerator.Emit(OpCodes.Call, typeof(IlMatchRegistry).GetMethod(nameof(IlMatchRegistry.TryMatch))!);
                ilGenerator.Emit(OpCodes.Brfalse, nextCaseLabel);

                for (var index = 0; index < bindingNames.Length; index++)
                {
                    var bindingName = bindingNames[index];
                    SaveShadowedLocal(bindingName, shadowedLocals);
                    addedBindings.Add(bindingName);

                    var bindingLocal = ilGenerator.DeclareLocal(typeof(object));
                    ilGenerator.Emit(OpCodes.Ldloc, boundValuesLocal!);
                    ilGenerator.Emit(OpCodes.Ldc_I4, index);
                    ilGenerator.Emit(OpCodes.Ldelem_Ref);
                    ilGenerator.Emit(OpCodes.Stloc, bindingLocal);
                    local.AddLocalVar(bindingName, bindingLocal);
                    local.LocalVarTypes[bindingName] = typeof(object);
                }
            }

            // 计算并存储结果：先转换成汇合类型，再装箱进 object 槽位。
            var resultType = matchCase.ResultExpression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            matchCase.ResultExpression.Accept(this);
            IlTypeCoercion.Emit(ilGenerator, resultType, matchResultType);
            if (matchResultType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, matchResultType);
            }

            ilGenerator.Emit(OpCodes.Stloc, resultLocal);
            ilGenerator.Emit(OpCodes.Br, endLabel);

            ilGenerator.MarkLabel(nextCaseLabel);
            foreach (var bindingName in addedBindings)
            {
                if (shadowedLocals.TryGetValue(bindingName, out var shadowed))
                {
                    local.AddLocalVar(bindingName, shadowed.Local);
                    if (shadowed.Type is not null)
                    {
                        local.LocalVarTypes[bindingName] = shadowed.Type;
                    }
                }
                else
                {
                    local.RemoveLocalVar(bindingName);
                }
            }
        }

        // 所有 case 都不匹配，抛出异常
        var exceptionCtor = typeof(InvalidOperationError).GetConstructor([typeof(IOldLangTree), typeof(string)])!;
        ilGenerator.Emit(OpCodes.Ldnull); // IOldLangTree 参数
        ilGenerator.Emit(OpCodes.Ldstr, "Match 表达式没有匹配的分支");
        ilGenerator.Emit(OpCodes.Newobj, exceptionCtor);
        ilGenerator.Emit(OpCodes.Throw);

        // 结束标签
        ilGenerator.MarkLabel(endLabel);

        // 加载结果并按推断类型还原（与各分支的装箱对应）
        ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
        if (matchResultType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, matchResultType);
        }

        return null;
    }

    private void SaveShadowedLocal(string bindingName, Dictionary<string, (LocalBuilder Local, Type? Type)> shadowedLocals)
    {
        var outerLocal = local.GetLocalVar(bindingName);
        if (outerLocal is not null)
        {
            shadowedLocals[bindingName] = (outerLocal,
                local.LocalVarTypes.TryGetValue(bindingName, out var outerType) ? outerType : outerLocal.LocalType);
        }
    }

    private static bool CanCompileMatchCaseNatively(MatchCase matchCase, Type matchValueType)
    {
        switch (matchCase.Type)
        {
            case PatternType.Wildcard:
            case PatternType.VariableBinding:
                return true;

            case PatternType.Value:
                return matchCase.Pattern != null;

            case PatternType.Range:
                if (matchCase.RangePattern == null) return false;
                return matchValueType == typeof(int) || matchValueType == typeof(double) || matchValueType == typeof(char);

            case PatternType.TypeMatch:
                return TryResolveNativeMatchClrType(matchCase.TypeAnnotation, out _);

            default:
                return false;
        }
    }

    private static bool TryResolveNativeMatchClrType(string? typeAnnotation, out Type clrType)
    {
        clrType = typeof(object);
        if (string.IsNullOrEmpty(typeAnnotation)) return false;

        switch (typeAnnotation.Trim().ToLowerInvariant())
        {
            case "int": clrType = typeof(int); return true;
            case "double": clrType = typeof(double); return true;
            case "string": clrType = typeof(string); return true;
            case "bool": clrType = typeof(bool); return true;
            case "char": clrType = typeof(char); return true;
            default: return false;
        }
    }

    private void EmitNativeMatchCaseCheckAndBind(
        MatchCase matchCase,
        LocalBuilder typedMatchValueLocal,
        Type matchValueType,
        LocalBuilder? boxedMatchValueLocal,
        Label nextCaseLabel,
        Dictionary<string, (LocalBuilder Local, Type? Type)> shadowedLocals,
        List<string> addedBindings)
    {
        switch (matchCase.Type)
        {
            case PatternType.Wildcard:
                break;

            case PatternType.VariableBinding:
                if (!string.IsNullOrEmpty(matchCase.BindingVariable))
                {
                    var name = matchCase.BindingVariable;
                    SaveShadowedLocal(name, shadowedLocals);
                    addedBindings.Add(name);
                    var bindLocal = ilGenerator.DeclareLocal(matchValueType);
                    ilGenerator.Emit(OpCodes.Ldloc, typedMatchValueLocal);
                    ilGenerator.Emit(OpCodes.Stloc, bindLocal);
                    local.AddLocalVar(name, bindLocal);
                    local.LocalVarTypes[name] = matchValueType;
                }
                break;

            case PatternType.Value:
            {
                var patternExpr = matchCase.Pattern!;
                var patternType = patternExpr.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);

                if ((matchValueType == typeof(int) && patternType == typeof(int)) ||
                    (matchValueType == typeof(double) && patternType == typeof(double)) ||
                    (matchValueType == typeof(bool) && patternType == typeof(bool)) ||
                    (matchValueType == typeof(char) && patternType == typeof(char)) ||
                    (matchValueType == typeof(long) && patternType == typeof(long)))
                {
                    ilGenerator.Emit(OpCodes.Ldloc, typedMatchValueLocal);
                    patternExpr.Accept(this);
                    ilGenerator.Emit(OpCodes.Ceq);
                    ilGenerator.Emit(OpCodes.Brfalse, nextCaseLabel);
                }
                else if (matchValueType == typeof(string) && patternType == typeof(string))
                {
                    ilGenerator.Emit(OpCodes.Ldloc, typedMatchValueLocal);
                    patternExpr.Accept(this);
                    ilGenerator.Emit(OpCodes.Call, typeof(string).GetMethod(nameof(string.Equals), [typeof(string), typeof(string)])!);
                    ilGenerator.Emit(OpCodes.Brfalse, nextCaseLabel);
                }
                else
                {
                    ilGenerator.Emit(OpCodes.Ldloc, typedMatchValueLocal);
                    if (matchValueType.IsValueType) ilGenerator.Emit(OpCodes.Box, matchValueType);
                    patternExpr.Accept(this);
                    if (patternType.IsValueType) ilGenerator.Emit(OpCodes.Box, patternType);
                    ilGenerator.Emit(OpCodes.Call, typeof(object).GetMethod(nameof(object.Equals), [typeof(object), typeof(object)])!);
                    ilGenerator.Emit(OpCodes.Brfalse, nextCaseLabel);
                }
                break;
            }

            case PatternType.Range:
            {
                var range = matchCase.RangePattern!;
                var startType = range.Start.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                var endType = range.End.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);

                // 下界检查：若 IncludeStart 为 true，val < start 跳 nextCase；否则 val <= start 跳 nextCase
                ilGenerator.Emit(OpCodes.Ldloc, typedMatchValueLocal);
                range.Start.Accept(this);
                IlTypeCoercion.Emit(ilGenerator, startType, matchValueType);
                ilGenerator.Emit(range.IncludeStart ? OpCodes.Blt : OpCodes.Ble, nextCaseLabel);

                // 上界检查：若 IncludeEnd 为 true，val > end 跳 nextCase；否则 val >= end 跳 nextCase
                ilGenerator.Emit(OpCodes.Ldloc, typedMatchValueLocal);
                range.End.Accept(this);
                IlTypeCoercion.Emit(ilGenerator, endType, matchValueType);
                ilGenerator.Emit(range.IncludeEnd ? OpCodes.Bgt : OpCodes.Bge, nextCaseLabel);
                break;
            }

            case PatternType.TypeMatch:
            {
                TryResolveNativeMatchClrType(matchCase.TypeAnnotation, out var targetClrType);
                if (matchValueType == targetClrType)
                {
                    if (!string.IsNullOrEmpty(matchCase.BindingVariable))
                    {
                        var name = matchCase.BindingVariable;
                        SaveShadowedLocal(name, shadowedLocals);
                        addedBindings.Add(name);
                        var bindLocal = ilGenerator.DeclareLocal(targetClrType);
                        ilGenerator.Emit(OpCodes.Ldloc, typedMatchValueLocal);
                        ilGenerator.Emit(OpCodes.Stloc, bindLocal);
                        local.AddLocalVar(name, bindLocal);
                        local.LocalVarTypes[name] = targetClrType;
                    }
                }
                else if (matchValueType == typeof(object))
                {
                    ilGenerator.Emit(OpCodes.Ldloc, boxedMatchValueLocal!);
                    ilGenerator.Emit(OpCodes.Isinst, targetClrType);
                    ilGenerator.Emit(OpCodes.Brfalse, nextCaseLabel);

                    if (!string.IsNullOrEmpty(matchCase.BindingVariable))
                    {
                        var name = matchCase.BindingVariable;
                        SaveShadowedLocal(name, shadowedLocals);
                        addedBindings.Add(name);
                        var bindLocal = ilGenerator.DeclareLocal(targetClrType);
                        ilGenerator.Emit(OpCodes.Ldloc, boxedMatchValueLocal!);
                        ilGenerator.Emit(targetClrType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, targetClrType);
                        ilGenerator.Emit(OpCodes.Stloc, bindLocal);
                        local.AddLocalVar(name, bindLocal);
                        local.LocalVarTypes[name] = targetClrType;
                    }
                }
                else
                {
                    // 静态类型明确不匹配，直接跳到下一个分支
                    ilGenerator.Emit(OpCodes.Br, nextCaseLabel);
                    return;
                }
                break;
            }
        }

        // 原生评估守卫条件（如果存在）
        if (matchCase.GuardCondition != null)
        {
            Old8Lang.AST.Expression.OperationHelpers.ConditionIlHelper.EmitBoolOperand(matchCase.GuardCondition, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Brfalse, nextCaseLabel);
        }
    }

    /// <summary>
    /// 把当前作用域可见的变量打包成（名字数组，值数组），供 match 的 guard 条件使用。
    /// </summary>
    private static void EmitMatchScopeArrays(ILGenerator ilGenerator, LocalManager local,
        LocalBuilder namesLocal, LocalBuilder valuesLocal)
    {
        // 只打包局部变量：函数形参在不同编译上下文里的 ldarg 下标并不一致
        // （普通函数从 0 开始，类方法与 lambda 的 0 号是 this / 闭包环境数组），
        // 盲目按 ArgumentIndices 发 ldarg 会生成无效 IL。
        var variables = local.LocalVar.ToList();

        ilGenerator.Emit(OpCodes.Ldc_I4, variables.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        var slot = 0;
        foreach (var (name, _) in variables)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, slot++);
            ilGenerator.Emit(OpCodes.Ldstr, name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Stloc, namesLocal);

        ilGenerator.Emit(OpCodes.Ldc_I4, variables.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        slot = 0;
        foreach (var (_, variable) in variables)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, slot++);
            ilGenerator.Emit(OpCodes.Ldloc, variable);
            if (variable.LocalType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, variable.LocalType);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Stloc, valuesLocal);
    }

    /// <summary>
    /// 收集一个 match 分支会绑定的变量名（顺序即运行期返回值顺序）。
    /// </summary>
    private static string[] CollectMatchBindingNames(MatchCase matchCase)
    {
        return matchCase.Type switch
        {
            PatternType.VariableBinding or PatternType.TypeMatch =>
                matchCase.BindingVariable is { Length: > 0 } name ? [name] : [],
            PatternType.Tuple =>
                matchCase.TuplePattern?.Elements
                    .Where(element => element.Variable is not null)
                    .Select(element => element.Variable!)
                    .ToArray() ?? [],
            _ => []
        };
    }
}
