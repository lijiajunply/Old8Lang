using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.AsyncGeneration;
using Old8Lang.Interpreter;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;
using Old8Lang.Semantic;

namespace Old8Lang.Compiler.CodeGeneration;

public partial class LocalManager
{
    /// <summary>
    /// 把外层作用域的声明注解带入内层作用域（闭包体、子块），
    /// 使内层写回外层带注解变量时仍按原注解拒绝 null（G1）。
    /// </summary>
    public void InheritLocalVarAnnotations(LocalManager parent)
    {
        foreach (var (name, annotation) in parent.LocalVarAnnotations)
        {
            InheritedLocalVarAnnotations[name] = annotation;
        }

        foreach (var (name, annotation) in parent.InheritedLocalVarAnnotations)
        {
            InheritedLocalVarAnnotations.TryAdd(name, annotation);
        }

        // 外层 const 随捕获进入内层函数：闭包写回外层 const 仍需拒绝（同名遮蔽由查询侧过滤）。
        foreach (var name in parent.ReadonlyNames)
        {
            InheritedReadonlyNames.Add(name);
        }

        foreach (var name in parent.InheritedReadonlyNames)
        {
            InheritedReadonlyNames.Add(name);
        }
    }

    private static void CopyEntries<TKey, TValue>(Dictionary<TKey, TValue> source, Dictionary<TKey, TValue> target)
        where TKey : notnull
    {
        foreach (var (key, value) in source)
        {
            target[key] = value;
        }
    }

    private static void CopySet<T>(HashSet<T> source, HashSet<T> target)
    {
        foreach (var item in source)
        {
            target.Add(item);
        }
    }

    private static void ReplaceEntries<TKey, TValue>(Dictionary<TKey, TValue> source, Dictionary<TKey, TValue> target)
        where TKey : notnull
    {
        target.Clear();
        CopyEntries(source, target);
    }

    /// <summary>
    /// 克隆当前LocalManager实例
    /// </summary>
    /// <returns>克隆后的LocalManager实例</returns>
    /// <remarks>
    /// 克隆过程会复制所有字典和属性，但不会复制InClassEnv，因为它是init-only属性
    /// </remarks>
    public LocalManager Clone()
    {
        var cloned = new LocalManager
        {
            FilePath = FilePath,
            Interpreter = Interpreter,
            InClassEnv = InClassEnv,
            BreakLabel = BreakLabel,
            ContinueLabel = ContinueLabel,
            DynamicAssembly = DynamicAssembly,
            DynamicModule = DynamicModule,
            CompilationSession = CompilationSession,
            SessionModuleProvider = SessionModuleProvider,
            Globals = Globals,
            IsTopLevelScope = IsTopLevelScope,
            BuildingClassMethods = BuildingClassMethods,
            ClassMethodDefaults = ClassMethodDefaults,
            CapturedEnvironmentLocal = CapturedEnvironmentLocal,
            IsInDynamicMethod = IsInDynamicMethod,
            DeletionScope = DeletionScope,
            ClassDeclarations = ClassDeclarations
        };

        CopyEntries(LocalVar, cloned.LocalVar);
        CopyEntries(DelegateVar, cloned.DelegateVar);
        CopyEntries(CapturedLocals, cloned.CapturedLocals);
        CopyEntries(SharedCapturedLocals, cloned.SharedCapturedLocals);
        // 绑定注解随捕获进入内层函数：闭包写回仍按外层声明注解拒绝 null（G1）。
        CopyEntries(LocalVarAnnotations, cloned.LocalVarAnnotations);
        CopyEntries(InheritedLocalVarAnnotations, cloned.InheritedLocalVarAnnotations);
        CopySet(ReadonlyNames, cloned.ReadonlyNames);
        CopySet(InheritedReadonlyNames, cloned.InheritedReadonlyNames);
        CopyEntries(AnnotationClearedFlags, cloned.AnnotationClearedFlags);
        CopyEntries(DeletionValidityFlags, cloned.DeletionValidityFlags);
        CopySet(LockedNames, cloned.LockedNames);
        CopyEntries(LocalDelegateReturnTypes, cloned.LocalDelegateReturnTypes);
        CopyEntries(LocalDelegateTypes, cloned.LocalDelegateTypes);
        CopyEntries(ClassVar, cloned.ClassVar);
        CopyEntries(FieldVar, cloned.FieldVar);
        CopyEntries(FuncParameters, cloned.FuncParameters);
        CopyEntries(ArgumentIndices, cloned.ArgumentIndices);
        CopyEntries(GlobalStaticClasses, cloned.GlobalStaticClasses);
        // 程序级类型推断结果只读，子作用域直接共享，避免重复推断。
        CopyEntries(InferredFunctionParamTypes, cloned.InferredFunctionParamTypes);
        CopyEntries(InferredFunctionReturnTypes, cloned.InferredFunctionReturnTypes);
        CopyEntries(PrecomputedSlotTypes, cloned.PrecomputedSlotTypes);
        CopyEntries(LogicalVarTypes, cloned.LogicalVarTypes);
        CopyEntries(NarrowedVarTypes, cloned.NarrowedVarTypes);
        return cloned;
    }

    /// <summary>
    /// 从克隆实例中恢复当前LocalManager的状态
    /// </summary>
    /// <param name="cloned">克隆的LocalManager实例</param>
    /// <remarks>
    /// 恢复过程会替换当前实例的所有字典和属性，但不会修改InClassEnv，因为它是init-only属性
    /// </remarks>
    public void Restore(LocalManager cloned)
    {
        CapturedEnvironmentLocal = cloned.CapturedEnvironmentLocal;
        ReplaceEntries(cloned.LocalVar, LocalVar);
        ReplaceEntries(cloned.DelegateVar, DelegateVar);
        ReplaceEntries(cloned.CapturedLocals, CapturedLocals);
        ReplaceEntries(cloned.SharedCapturedLocals, SharedCapturedLocals);
        ReplaceEntries(cloned.DeletionValidityFlags, DeletionValidityFlags);
        ReplaceEntries(cloned.LocalDelegateReturnTypes, LocalDelegateReturnTypes);
        ReplaceEntries(cloned.LocalDelegateTypes, LocalDelegateTypes);
        ReplaceEntries(cloned.ClassVar, ClassVar);
        ReplaceEntries(cloned.FieldVar, FieldVar);
        // 恢复其他属性（注意：InClassEnv是init-only属性，不能修改）
        FilePath = cloned.FilePath;
        BreakLabel = cloned.BreakLabel;
        ContinueLabel = cloned.ContinueLabel;
        ReplaceEntries(cloned.GlobalStaticClasses, GlobalStaticClasses);
        ReplaceEntries(cloned.InferredFunctionParamTypes, InferredFunctionParamTypes);
        ReplaceEntries(cloned.InferredFunctionReturnTypes, InferredFunctionReturnTypes);
        ReplaceEntries(cloned.PrecomputedSlotTypes, PrecomputedSlotTypes);
        ReplaceEntries(cloned.LogicalVarTypes, LogicalVarTypes);
        ReplaceEntries(cloned.NarrowedVarTypes, NarrowedVarTypes);
    }

    /// <summary>
    /// 获取指定名称的局部变量
    /// </summary>
    /// <param name="name">变量名</param>
    /// <returns>LocalBuilder实例，如果变量不存在则返回null</returns>
    public LocalBuilder? GetLocalVar(string name)
    {
        return LocalVar.GetValueOrDefault(name);
    }

    /// <summary>
    /// 获取 lambda 闭包变量的槽位描述。
    /// </summary>
    public bool TryGetCapturedLocal(string name, [NotNullWhen(true)] out CapturedLocal? captured)
    {
        return CapturedLocals.TryGetValue(name, out captured) && captured is not null;
    }

    /// <summary>
    /// 添加局部变量
    /// </summary>
    /// <param name="name">变量名</param>
    /// <param name="index">LocalBuilder实例</param>
    public void AddLocalVar(string name, LocalBuilder index)
    {
        LocalVar[name] = index;
    }

    /// <summary>
    /// 移除指定名称的局部变量
    /// </summary>
    /// <param name="name">变量名</param>
    public void RemoveLocalVar(string name)
    {
        LocalVar.Remove(name);
    }

    /// <summary>
    /// 检查是否存在指定名称的局部变量
    /// </summary>
    /// <param name="name">变量名</param>
    /// <returns>如果变量存在则返回true，否则返回false</returns>
    public bool IsHasVar(string name) => LocalVar.ContainsKey(name);

    /// <summary>
    /// 获取局部变量的数量
    /// </summary>
    /// <returns>局部变量的数量</returns>
    public int GetCount() => LocalVar.Count;

    /// <summary>
    /// 获取或创建局部变量
    /// </summary>
    /// <param name="name">变量名</param>
    /// <param name="type">变量类型</param>
    /// <returns>LocalBuilder实例</returns>
    public LocalBuilder GetOrCreateLocalVar(string name, Type type)
    {
        if (LocalVar.TryGetValue(name, out var localVar))
        {
            return localVar;
        }
        
        // 创建新的局部变量
        throw new InvalidOperationException("GetOrCreateLocalVar方法需要ILGenerator实例来创建新的局部变量");
    }

    /// <summary>
    /// 获取或创建局部变量（带ILGenerator实例）
    /// </summary>
    /// <param name="ilGenerator">ILGenerator实例</param>
    /// <param name="name">变量名</param>
    /// <param name="type">变量类型</param>
    /// <returns>LocalBuilder实例</returns>
    public LocalBuilder GetOrCreateLocalVar(ILGenerator ilGenerator, string name, Type type)
    {
        if (LocalVar.TryGetValue(name, out var localVar))
        {
            return localVar;
        }

        // 创建新的局部变量
        localVar = ilGenerator.DeclareLocal(type);
        LocalVar[name] = localVar;
        return localVar;
    }

    /// <summary>
    /// 尝试推断变量的类型
    /// </summary>
    /// <param name="variableName">变量名</param>
    /// <returns>推断出的类型，如果无法推断则返回null</returns>
    public Type? TryInferVariableType(string variableName)
    {
        // 首先检查 LocalVarTypes 中是否已有类型记录
        if (LocalVarTypes.TryGetValue(variableName, out var type))
        {
            return type;
        }

        // 检查是否为函数参数
        foreach (var (funcKey, paramList) in FuncParameters)
        {
            var param = paramList.FirstOrDefault(p => p.IdName == variableName);
            if (param is not null)
            {
                return param.Accept(new TypeInferenceVisitor(this));
            }
        }

        // 检查是否为字段
        if (FieldVar.TryGetValue(variableName, out var fieldInfo))
        {
            return fieldInfo.FieldType;
        }

        return null;
    }

    /// <summary>
    /// 记录推断出的变量类型
    /// </summary>
    /// <param name="variableName">变量名</param>
    /// <param name="inferredType">推断出的类型</param>
    public void RecordInferredType(string variableName, Type inferredType)
    {
        if (!LocalVarTypes.ContainsKey(variableName))
        {
            LocalVarTypes[variableName] = inferredType;

            if (TypeInferenceConfig.Instance.DebugOutput)
            {
                Console.WriteLine($"  ✓ 记录推断类型: {variableName} = {inferredType.Name}");
            }
        }
    }

    /// <summary>
    /// 批量记录推断出的类型
    /// </summary>
    /// <param name="inferredTypes">变量名到类型的映射</param>
    public void RecordInferredTypes(Dictionary<string, Type> inferredTypes)
    {
        foreach (var (varName, type) in inferredTypes)
        {
            RecordInferredType(varName, type);
        }
    }

    /// <summary>
    /// 加载变量值到栈顶（抽象了局部变量和异步状态机字段的差异）
    /// </summary>
    public void LoadVariable(ILGenerator il, string name, SourcePosition position)
    {
        if (AsyncStateMachineGenerator != null)
        {
            AsyncStateMachineGenerator.EmitCheckDeletionValid(il, name);
            AsyncStateMachineGenerator.LoadVariable(il, name);
            return;
        }

        if (LocalVar.TryGetValue(name, out var local))
        {
            il.Emit(OpCodes.Ldloc, local);
        }
        else
        {
            // 如果没找到，可能是编译错误，或者逻辑错误
            // 这里抛出异常，由调用者捕获或直接导致编译失败
            ReportError($"变量 '{name}' 未声明", position);
        }
    }

    /// <summary>
    /// 将栈顶值存储到变量（抽象了局部变量和异步状态机字段的差异）
    /// </summary>
    public void StoreVariable(ILGenerator il, string name, SourcePosition position)
    {
        if (AsyncStateMachineGenerator != null)
        {
            AsyncStateMachineGenerator.StoreVariable(il, name);
            AsyncStateMachineGenerator.EmitMarkDeletionValid(il, name);
            return;
        }

        if (LocalVar.TryGetValue(name, out var local))
        {
            il.Emit(OpCodes.Stloc, local);
        }
        else
        {
            ReportError($"变量 '{name}' 未声明", position);
        }
    }

    /// <summary>
    /// 定义新变量（抽象了局部变量和异步状态机字段的差异）
    /// </summary>
    public void DefineVariable(ILGenerator il, string name, Type type)
    {
        if (AsyncStateMachineGenerator != null)
        {
            AsyncStateMachineGenerator.DefineVariable(name, type);
            // 若字段已存在，必须保留字段实际类型，不能被后续动态类型（如 object）覆盖
            LocalVarTypes[name] = AsyncStateMachineGenerator.GetVariableType(name) ?? type;
        }
        else
        {
            if (!LocalVar.ContainsKey(name))
            {
                var local = il.DeclareLocal(type);
                LocalVar[name] = local;
                // 记录类型，以便后续推断
                LocalVarTypes[name] = type;
            }
        }
    }

    /// <summary>
    /// 获取变量的类型（优先使用已推断的类型）
    /// </summary>
    /// <param name="variableName">变量名</param>
    /// <returns>变量类型，如果不存在则返回null</returns>
    public Type? GetVarType(string variableName)
    {
        return TryInferVariableType(variableName);
    }

    /// <summary>
    /// 在正在构建的类型中登记一个方法签名，供同类的后续/前向 <c>this.method()</c> 直接发 <c>callvirt</c> / <c>call</c>。
    /// </summary>
    public void RegisterBuildingClassMethod(TypeBuilder typeBuilder, PendingClassMethod method)
    {
        if (!BuildingClassMethods.TryGetValue(typeBuilder, out var list))
        {
            list = [];
            BuildingClassMethods[typeBuilder] = list;
        }

        list.Add(method);
    }

    /// <summary>
    /// 在正在构建的 <see cref="TypeBuilder"/>（含其继承链）上按名称、实参个数/命名参数与类型解析方法。
    /// 避免在 <c>CreateType()</c> 前调用 <see cref="TypeBuilder.GetMethod"/> 或 <see cref="MethodBuilder.GetParameters"/>。
    /// </summary>
    public bool TryResolveBuildingMethod(
        TypeBuilder typeBuilder,
        string methodName,
        int positionalArgCount,
        IReadOnlyList<string>? namedArgNames,
        IReadOnlyList<Type>? positionalArgTypes,
        out PendingClassMethod? pendingMethod,
        out MethodInfo? completedBaseMethod)
    {
        pendingMethod = null;
        completedBaseMethod = null;

        var totalArgs = positionalArgCount + (namedArgNames?.Count ?? 0);
        var hasNamed = namedArgNames is { Count: > 0 };

        // 1. 沿 TypeBuilder 继承链查找预登记方法
        Type? current = typeBuilder;
        while (current is TypeBuilder currentTb)
        {
            if (BuildingClassMethods.TryGetValue(currentTb, out var methods))
            {
                var candidates = new List<PendingClassMethod>();
                foreach (var method in methods)
                {
                    if (method.Name == methodName && method.ParameterTypes.Length == totalArgs)
                    {
                        candidates.Add(method);
                    }
                }

                if (candidates.Count > 0)
                {
                    pendingMethod = SelectBestPendingCandidate(candidates, namedArgNames, hasNamed, positionalArgTypes);
                    if (pendingMethod is not null)
                    {
                        return true;
                    }
                }
            }

            current = currentTb.BaseType;
        }

        // 2. 在已完成的基类上查找可访问方法（排除 System.Object 兜底以免截走语言 ToStr 等特判）
        if (current is not null && current != typeof(object))
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                       BindingFlags.Instance | BindingFlags.Static;
            var baseCandidates = new List<MethodInfo>();
            foreach (var candidate in current.GetMethods(flags))
            {
                if (candidate.Name == methodName &&
                    (candidate.IsPublic || candidate.IsFamily || candidate.IsFamilyOrAssembly) &&
                    candidate.GetParameters().Length == totalArgs)
                {
                    baseCandidates.Add(candidate);
                }
            }

            if (baseCandidates.Count > 0)
            {
                completedBaseMethod = SelectBestCompletedCandidate(baseCandidates, namedArgNames, hasNamed, positionalArgTypes);
                if (completedBaseMethod is not null)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 登记类方法的默认值表达式（与形参一一对应，无默认值为 null）。
    /// </summary>
    public void RegisterClassMethodDefaults(Type classType, ClassMethodDefaults defaults)
    {
        if (!ClassMethodDefaults.TryGetValue(classType, out var list))
        {
            list = [];
            ClassMethodDefaults[classType] = list;
        }

        list.Add(defaults);
    }

    /// <summary>
    /// 把 <see cref="TypeBuilder"/> 键下的默认值登记转移到 <c>CreateType()</c> 得到的完成类型。
    /// </summary>
    public void CommitClassMethodDefaults(TypeBuilder typeBuilder, Type completedType)
    {
        if (ReferenceEquals(typeBuilder, completedType) ||
            !ClassMethodDefaults.Remove(typeBuilder, out var defaults))
        {
            return;
        }

        ClassMethodDefaults[completedType] = defaults;
    }

    /// <summary>
    /// 查找指定类型与参数个数的方法默认值登记。
    /// </summary>
    public bool TryGetClassMethodDefaults(Type classType, string methodName, int parameterCount,
        out LangExpression?[] defaults)
    {
        defaults = [];
        if (!ClassMethodDefaults.TryGetValue(classType, out var list))
        {
            // 持久化模式会把 Compile 期的 TypeBuilder 烘焙成同名 RuntimeType，
            // 调用点见到的是新实例；键不一致时按类型名回退。
            list = ClassMethodDefaults
                .FirstOrDefault(pair => pair.Key.Name == classType.Name)
                .Value;
            if (list is null)
            {
                return false;
            }
        }

        var entry = list.FirstOrDefault(item =>
            item.Name == methodName && item.Defaults.Length == parameterCount);
        if (entry is null)
        {
            return false;
        }

        defaults = entry.Defaults;
        return true;
    }

} 
