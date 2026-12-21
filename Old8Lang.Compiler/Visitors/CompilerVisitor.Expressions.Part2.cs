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

/// <summary>Partial implementation split from CompilerVisitor.Expressions.</summary>
public partial class CompilerVisitor
{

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
