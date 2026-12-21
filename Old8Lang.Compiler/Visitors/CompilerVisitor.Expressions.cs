using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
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
            // 被 `del` 过的绑定读取前检查有效性字段（未跟踪的名称不发射指令）。
            // match 分支绑定遮蔽同名提升变量期间，删除状态属于外层变量，不适用于分支绑定。
            if (!asyncStateMachine.IsVariableShadowed(node.IdName))
            {
                asyncStateMachine.EmitCheckDeletionValid(ilGenerator, node.IdName);
            }

            if (asyncStateMachine.TryLoadVariable(ilGenerator, node.IdName))
            {
                return null;
            }

            // 顶层变量由运行期全局槽位承载；异步函数也要和同步函数读同一份槽位，
            // 否则续体线程只能看到自己的状态机字段。模式绑定遮蔽同名全局时让位给分支槽位。
            if (!asyncStateMachine.IsVariableShadowed(node.IdName) &&
                local.Globals is { } globalScope && globalScope.IsSlotScoped(node.IdName))
            {
                Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitLoadGlobal(
                    ilGenerator, local, globalScope.ResolveSlotName(node.IdName),
                    globalScope.GetScopedType(node.IdName));
                return null;
            }
        }

        if (local.TryGetSharedCapturedLocal(node.IdName, out var sharedCaptured))
        {
            local.EmitLoadSharedCapturedLocalGuarded(ilGenerator, node.IdName, sharedCaptured);
            EmitNarrowedCaptureCoercion(node.IdName, sharedCaptured.Type);
            return null;
        }

        if (local.TryGetCapturedLocal(node.IdName, out var captured))
        {
            local.EmitLoadCapturedLocalGuarded(ilGenerator, node.IdName, captured);
            EmitNarrowedCaptureCoercion(node.IdName, captured.Type);
            return null;
        }

        // 模块内联期间，模块自己的顶层变量读自己的隔离槽位；导入方遗留的同名裸名局部变量
        // 属于导入方作用域，不能遮蔽模块槽位（批次 51）。
        if (!local.IsCatchShadowed(node.IdName) &&
            local.IsTopLevelScope && local.Globals is { } moduleGlobals &&
            moduleGlobals.IsOwnModuleSlotScoped(node.IdName))
        {
            Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitLoadGlobal(
                ilGenerator, local, moduleGlobals.ResolveSlotName(node.IdName),
                moduleGlobals.GetScopedType(node.IdName));
            return null;
        }

        // 参数和局部变量遮蔽同名字段；字段可通过 node.member 显式访问。
        var value = local.GetLocalVar(node.IdName);
        if (value is not null)
        {
            local.EmitCheckDeletionFlag(ilGenerator, node.IdName);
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
            local.EmitCheckDeletionFlag(ilGenerator, node.IdName);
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

        // 检查是否为字段 (在类的方法中，含沿父链继承的实例/静态字段)
        if (local.FieldVar.TryGetValue(node.IdName, out var field))
        {
            // 静态字段属于类型本身，与实例方法/静态方法都无关，必须用 ldsfld；
            // 走实例路径会为无参静态方法生成 `ldarg.0` + `ldfld`，CLR 判为无效程序。
            if (field.IsStatic)
            {
                ilGenerator.Emit(OpCodes.Ldsfld, field);
                return null;
            }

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
        if (local.Globals is { } globals && globals.IsSlotScoped(node.IdName))
        {
            Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitLoadGlobal(
                ilGenerator, local, globals.ResolveSlotName(node.IdName),
                globals.GetScopedType(node.IdName));
            return null;
        }

        // 如果找不到，且没有其他匹配，抛出错误
        // 之前的实现盲目使用 Ldarg_0，这可能掩盖了错误
        local.ReportError($"变量 '{node.IdName}' 未声明", node.Position);
    
    
        return null;
    }

    /// <summary>
    /// 闭包捕获槽位读取后按当前流敏感窄化补拆箱/铸铁。
    /// </summary>
    /// <remarks>
    /// 捕获槽位（共享单元或闭包环境数组）按捕获时的静态类型还原，通常是 object；
    /// 窄化分支内（<c>x is int</c>）参与运算前必须再按窄化类型拆箱，
    /// 否则对象引用会被当成原生值参与算术，得到垃圾值。
    /// </remarks>
    private void EmitNarrowedCaptureCoercion(string name, Type storageType)
    {
        if (local.NarrowedVarTypes.TryGetValue(name, out var narrowedType) && narrowedType != storageType)
        {
            IlTypeCoercion.Emit(ilGenerator, storageType, narrowedType);
        }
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
            node.Cases.Any(c => c.Type == PatternType.TypeMatch && matchValueType == typeof(object)) ||
            node.Cases.Any(c => c.UnionPattern is not null) ||
            node.Cases.Any(c => c.Type is PatternType.Object or PatternType.List or PatternType.Union);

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
            var shadowedLocals = new Dictionary<string, (LocalBuilder? Local, bool HasType, Type? Type, bool HasNarrowed, Type? Narrowed)>();
            var addedBindings = new List<string>();

            // 分支绑定会遮蔽同名闭包捕获与流敏感窄化：编译守卫/结果期间摘下捕获映射、
            // 移除窄化条目，让名字解析落到模式绑定槽位；分支编译结束原样放回。
            var detachedCaptured = DetachCapturedLocalsForCase(matchCase);
            var caseBindingNames = CollectMatchBindingNames(matchCase);
            // 异步状态机把外层变量提升为字段，绑定同名时守卫/结果必须读分支槽位而非字段。
            local.AsyncStateMachineGenerator?.BeginShadowVariables(caseBindingNames);
            try
            {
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
                        local.NarrowedVarTypes.Remove(bindingName);
                    }
                }

                // 计算并存储结果：先转换成汇合类型，再装箱进 object 槽位。
                var resultType = matchCase.ResultExpression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                matchCase.ResultExpression.Accept(this);
                if (!NoNormalExitType.Is(resultType))
                {
                    IlTypeCoercion.Emit(ilGenerator, resultType, matchResultType);
                    if (matchResultType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, matchResultType);
                    }

                    ilGenerator.Emit(OpCodes.Stloc, resultLocal);
                    ilGenerator.Emit(OpCodes.Br, endLabel);
                }
                // 无正常出口的分支在求值处即抛出，不留下值，也没有需要汇合的结果。
            }
            finally
            {
                local.AsyncStateMachineGenerator?.EndShadowVariables(caseBindingNames);
                RestoreCapturedLocals(detachedCaptured);
            }

            ilGenerator.MarkLabel(nextCaseLabel);
            foreach (var bindingName in addedBindings)
            {
                if (shadowedLocals.TryGetValue(bindingName, out var shadowed))
                {
                    // 槽位映射与类型元数据分开恢复：形参没有 LocalVar 槽位，
                    // 但它的 LocalVarTypes 仍可能被绑定写入 object，必须一并还原。
                    if (shadowed.Local is not null)
                    {
                        local.AddLocalVar(bindingName, shadowed.Local);
                    }
                    else
                    {
                        local.RemoveLocalVar(bindingName);
                    }

                    if (shadowed.HasType)
                    {
                        local.LocalVarTypes[bindingName] = shadowed.Type!;
                    }
                    else
                    {
                        local.LocalVarTypes.Remove(bindingName);
                    }

                    if (shadowed.HasNarrowed)
                    {
                        local.NarrowedVarTypes[bindingName] = shadowed.Narrowed!;
                    }
                    else
                    {
                        local.NarrowedVarTypes.Remove(bindingName);
                    }
                }
                else
                {
                    local.RemoveLocalVar(bindingName);
                    local.LocalVarTypes.Remove(bindingName);
                    local.NarrowedVarTypes.Remove(bindingName);
                }
            }
        }

        // 所有 case 都不匹配，抛出异常（与解释器/VM 同一错误码与消息）
        ilGenerator.Emit(OpCodes.Ldstr, "Match 表达式没有匹配的分支");
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowInvalidOperation))!);
        ilGenerator.Emit(OpCodes.Throw);

        // 结束标签
        ilGenerator.MarkLabel(endLabel);

        // 全部分支都必然抛出：没有结果值可还原，调用方按「无正常出口」处理。
        if (NoNormalExitType.Is(matchResultType))
        {
            return null;
        }

        // 加载结果并按推断类型还原（与各分支的装箱对应）
        ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
        if (matchResultType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, matchResultType);
        }
        else if (matchResultType != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Castclass, matchResultType);
        }

        return null;
    }

    private void SaveShadowedLocal(string bindingName, Dictionary<string, (LocalBuilder? Local, bool HasType, Type? Type, bool HasNarrowed, Type? Narrowed)> shadowedLocals)
    {
        var outerLocal = local.GetLocalVar(bindingName);
        var hasType = local.LocalVarTypes.TryGetValue(bindingName, out var outerType);
        var hasNarrowed = local.NarrowedVarTypes.TryGetValue(bindingName, out var outerNarrowed);
        if (hasType || hasNarrowed || outerLocal is not null)
        {
            // 槽位、声明类型与窄化类型各自独立记录是否存在，恢复时逐项还原，
            // 避免「有槽位无类型」或「有窄化无槽位」等组合被合并写错。
            shadowedLocals[bindingName] = (outerLocal, hasType, outerType, hasNarrowed, outerNarrowed);
        }
        else
        {
            shadowedLocals[bindingName] = (null, false, null, false, null);
        }
    }

    /// <summary>
    /// 分支编译前摘下同名闭包捕获映射。只影响编译期的名称解析，
    /// 不读写捕获环境或共享单元；无绑定名的分支返回空表。
    /// </summary>
    private List<(string Name, SharedCapturedLocal? Shared, CapturedLocal? Captured)> DetachCapturedLocalsForCase(
        MatchCase matchCase)
    {
        var detached = new List<(string Name, SharedCapturedLocal? Shared, CapturedLocal? Captured)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var bindingName in CollectMatchBindingNames(matchCase))
        {
            if (!seen.Add(bindingName)) continue;
            var (shared, captured) = local.DetachCapturedLocal(bindingName);
            if (shared is not null || captured is not null)
            {
                detached.Add((bindingName, shared, captured));
            }
        }

        return detached;
    }

    private void RestoreCapturedLocals(
        List<(string Name, SharedCapturedLocal? Shared, CapturedLocal? Captured)> detached)
    {
        foreach (var (name, shared, captured) in detached)
        {
            local.RestoreCapturedLocal(name, shared, captured);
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

            case PatternType.Object:
                return matchCase.ObjectPattern is not null;

            case PatternType.List:
                return matchCase.ListPattern is not null;

            case PatternType.Union:
                return matchCase.UnionPattern is not null;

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

    /// <summary>编译 union 结构模式测试：成功写入绑定并跳到匹配分支，失败走 fallback/下一分支。</summary>
    private bool IsKnownUnionTypeName(string typeName) => ResolveUnionPatternType(typeName) is not null;

    private Old8Lang.Execution.UnionPatternResolution? ResolveUnionPatternType(string typeName)
    {
        if (string.IsNullOrEmpty(typeName)) return null;
        var segments = typeName.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length > 1 &&
            local.ModuleAliasExports.TryGetValue(segments[0], out var exports))
        {
            var relative = string.Join('.', segments.Skip(1));
            if (exports.Classes.TryGetValue(relative, out var exportedClass) &&
                Old8Lang.Execution.UnionRuntime.TryGetIlUnion(exportedClass, out var exportedInfo))
                return new Old8Lang.Execution.UnionPatternResolution(exportedInfo.Identity, exportedInfo.ClassName);
            if (exports.GenericClasses.TryGetValue(relative, out var exportedTemplate) &&
                exportedTemplate.IsUnion)
                return new Old8Lang.Execution.UnionPatternResolution(
                    exportedTemplate.DeclarationIdentity, exportedTemplate.ClassName);
        }

        if (local.ClassVar.TryGetValue(typeName, out var type) &&
            Old8Lang.Execution.UnionRuntime.TryGetIlUnion(type, out var info))
            return new Old8Lang.Execution.UnionPatternResolution(info.Identity, info.ClassName);
        if (local.GenericClasses.TryGetValue(typeName, out var template) && template.IsUnion)
            return new Old8Lang.Execution.UnionPatternResolution(
                template.DeclarationIdentity, template.ClassName);
        return null;
    }

    private void EmitUnionStructuralTest(
        StructuralUnionPattern unionPattern,
        LocalBuilder boxedMatchValueLocal,
        Label nextCaseLabel,
        Label? fallbackLabel,
        Label successLabel,
        Dictionary<string, (LocalBuilder? Local, bool HasType, Type? Type, bool HasNarrowed, Type? Narrowed)> shadowedLocals,
        List<string> addedBindings)
    {
        var patternId = IlMatchRegistry.RegisterStructuralPattern(unionPattern, ResolveUnionPatternType);
        var bindingNames = Old8Lang.Execution.StructuralPatternRuntime.CollectBindingNames(unionPattern);
        var structuralBindingsLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, patternId);
        ilGenerator.Emit(OpCodes.Ldloc, boxedMatchValueLocal);
        ilGenerator.Emit(OpCodes.Ldloca, structuralBindingsLocal);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlMatchRegistry).GetMethod(nameof(IlMatchRegistry.TryMatchStructural))!);
        ilGenerator.Emit(OpCodes.Brfalse, fallbackLabel ?? nextCaseLabel);
        for (var index = 0; index < bindingNames.Length; index++)
        {
            var bindingName = bindingNames[index];
            SaveShadowedLocal(bindingName, shadowedLocals);
            addedBindings.Add(bindingName);
            var bindingLocal = ilGenerator.DeclareLocal(typeof(object));
            ilGenerator.Emit(OpCodes.Ldloc, structuralBindingsLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            ilGenerator.Emit(OpCodes.Ldelem_Ref);
            ilGenerator.Emit(OpCodes.Stloc, bindingLocal);
            local.AddLocalVar(bindingName, bindingLocal);
            local.LocalVarTypes[bindingName] = typeof(object);
            local.NarrowedVarTypes.Remove(bindingName);
        }
        if (fallbackLabel is not null)
            ilGenerator.Emit(OpCodes.Br, successLabel);
    }

    private void EmitNativeMatchCaseCheckAndBind(
        MatchCase matchCase,
        LocalBuilder typedMatchValueLocal,
        Type matchValueType,
        LocalBuilder? boxedMatchValueLocal,
        Label nextCaseLabel,
        Dictionary<string, (LocalBuilder? Local, bool HasType, Type? Type, bool HasNarrowed, Type? Narrowed)> shadowedLocals,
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
                    local.NarrowedVarTypes.Remove(name);
                }
                break;

            case PatternType.Value:
            {
                var patternExpr = matchCase.Pattern!;
                if (matchCase.UnionPattern is not null && IsKnownUnionTypeName(matchCase.UnionPattern.TypeName))
                {
                    var unionDone = ilGenerator.DefineLabel();
                    EmitUnionStructuralTest(matchCase.UnionPattern, boxedMatchValueLocal!, nextCaseLabel, null,
                        unionDone, shadowedLocals, addedBindings);
                    ilGenerator.MarkLabel(unionDone);
                    break;
                }
                Label? unionMatchedFallbackLabel = null;
                Label? unionMatchedDoneLabel = null;
                if (matchCase.UnionPattern is not null)
                {
                    unionMatchedFallbackLabel = ilGenerator.DefineLabel();
                    unionMatchedDoneLabel = ilGenerator.DefineLabel();
                    EmitUnionStructuralTest(matchCase.UnionPattern, boxedMatchValueLocal!, nextCaseLabel,
                        unionMatchedFallbackLabel.Value, unionMatchedDoneLabel.Value, shadowedLocals, addedBindings);
                    ilGenerator.MarkLabel(unionMatchedFallbackLabel.Value);
                }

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
                    // 装箱枚举行按 int32 比较，与解释器/虚拟机的 match 语义一致。
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.EqualsForDynamic))!);
                    ilGenerator.Emit(OpCodes.Brfalse, nextCaseLabel);
                }
                if (unionMatchedDoneLabel is not null)
                    ilGenerator.MarkLabel(unionMatchedDoneLabel.Value);
                break;
            }

            case PatternType.Union:
            {
                if (matchCase.UnionPattern is null)
                {
                    ilGenerator.Emit(OpCodes.Br, nextCaseLabel);
                    break;
                }
                var unionDone = ilGenerator.DefineLabel();
                EmitUnionStructuralTest(matchCase.UnionPattern, boxedMatchValueLocal!, nextCaseLabel, null,
                    unionDone, shadowedLocals, addedBindings);
                ilGenerator.MarkLabel(unionDone);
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
                        local.NarrowedVarTypes.Remove(name);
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
                        local.NarrowedVarTypes.Remove(name);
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

            case PatternType.Object:
            case PatternType.List:
            {
                // 结构模式在本端编译：描述符进共享注册表，运行期由
                // StructuralPatternDescriptor.TryMatch 返回原始绑定；
                // 守卫条件随后由 ConditionIlHelper 原生编译，因此可访问形参、this、
                // 闭包捕获与 IL 编译函数，不再经过解释器桥接的局部变量打包。
                var pattern = matchCase.Type == PatternType.Object
                    ? (StructuralPattern)matchCase.ObjectPattern!
                    : matchCase.ListPattern!;
                var patternId = IlMatchRegistry.RegisterStructuralPattern(pattern, ResolveUnionPatternType);
                var bindingNames = Old8Lang.Execution.StructuralPatternRuntime.CollectBindingNames(pattern);

                ilGenerator.Emit(OpCodes.Ldc_I4, patternId);
                ilGenerator.Emit(OpCodes.Ldloc, boxedMatchValueLocal!);
                var structuralBindingsLocal = ilGenerator.DeclareLocal(typeof(object[]));
                ilGenerator.Emit(OpCodes.Ldloca, structuralBindingsLocal);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlMatchRegistry).GetMethod(nameof(IlMatchRegistry.TryMatchStructural))!);
                ilGenerator.Emit(OpCodes.Brfalse, nextCaseLabel);

                for (var index = 0; index < bindingNames.Length; index++)
                {
                    var bindingName = bindingNames[index];
                    SaveShadowedLocal(bindingName, shadowedLocals);
                    addedBindings.Add(bindingName);

                    var bindingLocal = ilGenerator.DeclareLocal(typeof(object));
                    ilGenerator.Emit(OpCodes.Ldloc, structuralBindingsLocal);
                    ilGenerator.Emit(OpCodes.Ldc_I4, index);
                    ilGenerator.Emit(OpCodes.Ldelem_Ref);
                    ilGenerator.Emit(OpCodes.Stloc, bindingLocal);
                    local.AddLocalVar(bindingName, bindingLocal);
                    local.LocalVarTypes[bindingName] = typeof(object);
                    local.NarrowedVarTypes.Remove(bindingName);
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
            PatternType.Object => Old8Lang.Execution.StructuralPatternRuntime.CollectBindingNames(matchCase.ObjectPattern),
            PatternType.List => Old8Lang.Execution.StructuralPatternRuntime.CollectBindingNames(matchCase.ListPattern),
            PatternType.Union => Old8Lang.Execution.StructuralPatternRuntime.CollectBindingNames(matchCase.UnionPattern),
            PatternType.Value when matchCase.UnionPattern is not null =>
                Old8Lang.Execution.StructuralPatternRuntime.CollectBindingNames(matchCase.UnionPattern),
            _ => []
        };
    }
}
