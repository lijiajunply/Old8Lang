using Old8Lang.AST;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Syntax;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Execution;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.LangParser;

using Old8Lang.Error.Enhanced;
namespace Old8Lang.AST.Visitor;

partial class TypeInferenceVisitor
{
    public Type VisitListComprehension(ListComprehension node)
    {

        return typeof(List<object>);
    
    
    }

    /// <summary>
    /// 惰性推导式：IL 模式以原生 CLR 对象序列表示元素。
    /// </summary>
    public Type VisitLazyComprehension(LazyComprehension node)
    {

        return typeof(NativeLazySequenceValue);

    }

    public Type VisitLazySequenceLangValue(LazySequenceLangValue node)
    {

        return typeof(LazySequenceLangValue);

    }

    public Type VisitListLangValue(ListLangValue node)
    {

        // 与 LoadIlValue 保持一致：列表字面量在 IL 模式下统一是 List<object>
        return typeof(List<object>);
    
    
    }

    public Type VisitMethodOverloadList(MethodOverloadList node)
    {
        // MethodOverloadList 是方法重载列表，返回 Delegate 类型
        // 避免循环调用 OutputType -> Accept -> VisitMethodOverloadList -> OutputType
        return typeof(Delegate);
    }

    public Type VisitNestedIndexAccess(NestedIndexAccess node)
    {

        if (node.IsSafe)
            return typeof(object);

        var baseType = node.BaseExpression.Accept(this) ?? typeof(object);

        if (baseType == typeof(string))
        {
            return typeof(char);
        }

        if (baseType.IsArray)
        {
            return baseType.GetElementType() ?? typeof(object);
        }

        if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(List<>))
        {
            return baseType.GetGenericArguments()[0];
        }

        if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            return baseType.GetGenericArguments()[1];
        }

        // 处理 ValueTuple 类型
        if (baseType.FullName?.StartsWith("System.ValueTuple") == true)
        {
            // 如果索引是常量，我们可以推断出具体的元素类型
            if (node.NestedIndex is ILiteralSyntax { Kind: LiteralKind.Int, LiteralValue: int indexValue })
            {
                var index = indexValue;
                var elementType = node.GetValueTupleElementType(baseType, index);
                if (elementType != null)
                {
                    return elementType;
                }
            }

            // 如果索引不是常量，返回 object（因为 ITuple 索引器返回 object）
        }

        return typeof(object);
    
    
    }

    public Type VisitNestedSliceAccess(NestedSliceAccess node)
    {

        var baseType = node.BaseExpression.Accept(this);

        // 如果基础类型为null，返回object类型
        if (baseType is null)
        {
            return typeof(object);
        }

        // 切片操作返回与基础类型相同的类型
        // 例如：object[] 切片后仍然是 object[]，List<object> 切片后仍然是 List<object>
        return baseType;
    
    
    }

    public Type VisitNullLangValue(NullLangValue node)
    {

return typeof(object);
    
    }

    public Type VisitRangeLangValue(RangeLangValue node) =>
        node.Start?.Accept(this) == typeof(char) ? typeof(char[]) : typeof(int[]);

    public Type VisitSliceLangValue(SliceLangValue node)
    {

        // 获取 Id 的类型
        var idType = node.Id.Accept(this);

        // 如果类型为 null 或值类型（如 ValueTuple，运行期切片返回 object/object[]），返回 object 类型
        if (idType is null || idType.IsValueType)
        {
            return typeof(object);
        }

        // 切片操作返回与原类型相同的类型
        return idType;
    
    
    }

    public Type VisitStringLangValue(StringLangValue node)
    {

return node.Value.GetType();
    
    }

    public Type VisitStringTemplateValue(StringTemplateValue node)
    {

        return typeof(string);
    
    
    }

    public Type? VisitSuperProxy(SuperProxy node)
    {

        // super 表达式返回父类实例，类型为 object
        return typeof(object);
    
    
    }

    public Type VisitTaskClassLangValue(TaskClassLangValue node)
    {

        return typeof(Type);
    
    
    }

    public Type VisitTaskCompletionSourceLangValue(TaskCompletionSourceLangValue node)
    {

        return typeof(TaskCompletionSource<LangValueType>);
    
    
    }

    public Type? VisitTaskFactoryClassLangValue(TaskFactoryClassLangValue node)
    {
        return typeof(object);
    }

    public Type? VisitTaskFactoryStaticMethodWrapper(TaskFactoryStaticMethodWrapper node)
    {
        return typeof(object);
    }

    public Type VisitTaskLangValue(TaskLangValue node)
    {

        return typeof(Task<object>);
    
    
    }

    public Type? VisitDateTimeLangValue(DateTimeLangValue node) => typeof(DateTimeLangValue);
    public Type? VisitTimeSpanLangValue(TimeSpanLangValue node) => typeof(TimeSpanLangValue);
    public Type? VisitDateTimeClassLangValue(DateTimeClassLangValue node) => typeof(DateTimeClassLangValue);
    public Type? VisitTimeSpanClassLangValue(TimeSpanClassLangValue node) => typeof(TimeSpanClassLangValue);

    public Type? VisitTaskSchedulerClassLangValue(TaskSchedulerClassLangValue node)
    {
        return typeof(object);
    }

    public Type? VisitTaskSchedulerLangValue(TaskSchedulerLangValue node)
    {
        return typeof(object);
    }

    public Type VisitTaskStaticMethodWrapper(TaskStaticMethodWrapper node)
    {

        return typeof(Type);
    
    
    }

    public Type? VisitThreadClassLangValue(ThreadClassLangValue node)
    {
        return typeof(object);
    }

    public Type VisitThreadLangValue(ThreadLangValue node)
    {

        return typeof(ThreadLangValue);
    
    
    }

    public Type? VisitThreadStaticMethodWrapper(ThreadStaticMethodWrapper node)
    {
        return typeof(object);
    }

    public Type VisitTupleLangValue(TupleLangValue node)
    {
        if (node.HasNamedFields) return typeof(Old8Lang.Execution.NamedTupleValue);
        var types = node.Elements.Select(e => e.Accept(this) ?? typeof(object)).ToArray();
        return node.GetValueTupleTypeForCompiler(types);
    
    
    }

    public Type VisitTypeLangValue(TypeLangValue node)
    {

        // TypeLangValue 表示类型信息，输出为 TypeLangValue 类型
        return typeof(TypeLangValue);
    
    
    }

    public Type VisitVoidLangValue(VoidLangValue node)
    {

        // IL 里该节点按约定压入 VoidLangValue 单例（语言层 void 是值），
        // 推断类型必须与发射一致，语句丢弃与返回值转换才能正确出栈。
        return typeof(VoidLangValue);
    
    
    }

    public Type VisitMatchExpression(MatchExpression node)
    {

        // 各分支结果类型按 TypeUnifier 合并：全同取该类型，数值提升为 double，
        // 值类型与引用类型混合退化为 object。IL 发射端会按这个类型统一装箱/还原。
        if (node.Cases.Count == 0)
        {
            return typeof(object);
        }

        var caseTypes = new List<Type?>(node.Cases.Count);
        foreach (var matchCase in node.Cases)
        {
            // 分支绑定在分支内遮蔽外层同名变量；推断分支结果前把绑定名临时视作
            // object（与 IL 实际写入的动态绑定槽一致），推断完完整恢复。
            var shadowed = ShadowStructuralPatternBindings(matchCase);
            try
            {
                using (OperationTypeCache.Bypass())
                {
                    caseTypes.Add(matchCase.ResultExpression.Accept(this));
                }
            }
            finally
            {
                RestoreStructuralPatternBindings(shadowed);
            }
        }

        return TypeUnifier.FindCommonType(caseTypes);
    
    
    }

    private List<(string Name, bool HadLocal, LocalBuilder? Local, bool HadNarrowed, Type? Narrowed, bool HadType, Type? Type)>
        ShadowStructuralPatternBindings(MatchCase matchCase)
    {
        var saved = new List<(string Name, bool HadLocal, LocalBuilder? Local, bool HadNarrowed, Type? Narrowed, bool HadType, Type? Type)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in CollectShadowBindingNames(matchCase))
        {
            if (!seen.Add(name)) continue;
            var hadLocal = local.LocalVar.TryGetValue(name, out var previousLocal);
            var hadNarrowed = local.NarrowedVarTypes.TryGetValue(name, out var previousNarrowed);
            var hadType = local.LocalVarTypes.TryGetValue(name, out var previousType);
            saved.Add((name, hadLocal, previousLocal, hadNarrowed, previousNarrowed, hadType, previousType));
            local.LocalVar.Remove(name);
            local.NarrowedVarTypes.Remove(name);
            local.LocalVarTypes[name] = typeof(object);
        }

        return saved;
    }

    private static IEnumerable<string> CollectShadowBindingNames(MatchCase matchCase)
    {
        return matchCase.Type switch
        {
            PatternType.VariableBinding or PatternType.TypeMatch =>
                matchCase.BindingVariable is { Length: > 0 } name ? [name] : [],
            PatternType.Tuple =>
                matchCase.TuplePattern?.Elements
                    .Where(element => element.Variable is not null)
                    .Select(element => element.Variable!) ?? [],
            PatternType.Object => StructuralPatternRuntime.CollectBindingNames(matchCase.ObjectPattern),
            PatternType.List => StructuralPatternRuntime.CollectBindingNames(matchCase.ListPattern),
            _ => []
        };
    }

    private void RestoreStructuralPatternBindings(
        List<(string Name, bool HadLocal, LocalBuilder? Local, bool HadNarrowed, Type? Narrowed, bool HadType, Type? Type)> saved)
    {
        foreach (var (name, hadLocal, previousLocal, hadNarrowed, previousNarrowed, hadType, previousType) in saved)
        {
            if (hadLocal && previousLocal is not null) local.LocalVar[name] = previousLocal;
            else local.LocalVar.Remove(name);
            if (hadNarrowed && previousNarrowed is not null) local.NarrowedVarTypes[name] = previousNarrowed;
            else local.NarrowedVarTypes.Remove(name);
            if (hadType && previousType is not null) local.LocalVarTypes[name] = previousType;
            else local.LocalVarTypes.Remove(name);
        }
    }

    public Type VisitEnumLangValue(EnumLangValue node)
    {
        // 枚举值的类型是 int（枚举的底层类型）
        return typeof(int);
    }

    public Type VisitGenericInstanceExpression(GenericInstanceExpression node)
    {

        // IL 模式下的类型推断
        // 对于泛型实例，需要根据基础表达式和类型参数推断最终类型

        // 获取基础表达式名称
        if (node.BaseExpression is not LangId identifier)
        {
            return typeof(object);
        }

        var name = identifier.IdName;

        // 判断是泛型类还是泛型函数
        if (local.GenericClasses.TryGetValue(name, out var typeTemplate))
        {
            // 泛型类实例化：返回特化后的类型
            var typeMapping = node.CreateTypeMapping(typeTemplate.GenericParameters, local);
            var specializedType = CompilerIlSpecialization.CreateGenericClassSpecialization(typeTemplate, typeMapping, local);
            return specializedType;
        }

        if (local.GenericFunctions.TryGetValue(name, out var genericFunc))
        {
            // 泛型函数调用：返回类型与特化方法声明共用同一入口（含无注解时的函数体推断）。
            var typeMapping = node.CreateTypeMapping(genericFunc.GenericParameters, local);
            var resolver = new GenericTypeResolver(typeMapping, local, local.Interpreter);
            var genericReturnType = CompilerIlSpecialization.ResolveSpecializedReturnType(genericFunc, resolver, local);
            return genericReturnType;
        }

        // 默认返回 object 类型
        return typeof(object);
    
    
    }

    public Type VisitLinqExpression(LinqExpression node)
    {

        if (node.CanGenerateStreamingQuery())
        {
            return typeof(List<object>);
        }
        // 非流式 IL 路径最终调用 ConvertToListLangValue。
        return typeof(ListLangValue);
    
    
    }

    public Type? VisitAssertClassLangValue(AssertClassLangValue node)
    {

        return typeof(Delegate);
    
    
    }

    public Type VisitAssertStaticMethodWrapper(AssertStaticMethodWrapper node)
    {

        return typeof(Delegate);
    
    
    }

    public Type? VisitLockedVariableLangValue(LockedVariableLangValue node)
    {
        return typeof(object);
    }

    public Type? VisitMockLibClassLangValue(MockLibClassLangValue node)
    {

        return typeof(MockLib.MockObject);
    
    
    }

    public Type VisitMockLibStaticMethodWrapper(MockLibStaticMethodWrapper node)
    {

        return typeof(MockLib.MockObject);
    
    
    }

    public Type VisitMockObjectLangValue(MockObjectLangValue node)
    {

        return typeof(MockLib.MockObject);
    
    
    }

    public Type? VisitTestRunnerClassLangValue(TestRunnerClassLangValue node)
    {

        return typeof(Delegate);
    
    
    }

    public Type VisitTestRunnerStaticMethodWrapper(TestRunnerStaticMethodWrapper node)
    {

        return typeof(Delegate);
    
    
    }

    public Type? VisitAsyncFuncLangValue(AsyncFuncLangValue node)
    {
        // 迁移自 AsyncFuncLangValue.OutputType()
        var parameterTypes = node.Ids!
            .Select(item => item.Accept(new TypeInferenceVisitor(local)))
            .ToArray();
        var returnType = typeof(Task<object>);
        return System.Linq.Expressions.Expression.GetDelegateType(
            [.. parameterTypes!.Cast<Type>(), returnType]);
    }

    public Type? VisitNativeAnyLangValue(NativeAnyLangValue node)
    {
        return typeof(object);
    }

    public Type? VisitVMThreadLangValue(VMThreadLangValue node)
    {
        return typeof(object);
    }

    /// <summary>
    /// 推断正在构建类（TypeBuilder）**自身已登记**方法调用的返回类型；解析不到返回 null。
    /// 仅处理待编译的类自身方法，不处理基类方法（调用方保留原有回退顺序）。
    /// </summary>
    /// <summary>
    /// 调用实参展开的点方法调用返回类型：展开后的实参个数运行期才确定，
    /// 取同名候选方法的返回类型；全部一致才保留精确类型，否则退化为 object。
    /// </summary>
    private Type? TryInferSpreadMethodReturnType(Operation node, Instance instance, Type? leftType)
    {
        var methodName = instance.Id.IdName;
        var isStaticCall = node.Left is LangId classId &&
                           !local.LocalVar.ContainsKey(classId.IdName) &&
                           !local.ArgumentIndices.ContainsKey(classId.IdName) &&
                           (local.ClassVar.ContainsKey(classId.IdName) ||
                            local.GenericClasses.ContainsKey(classId.IdName));
        var returnTypes = new List<Type>();

        void Add( Type returnType)
        {
            returnTypes.Add(returnType == typeof(void) ? typeof(VoidLangValue) : returnType);
        }

        if (leftType is TypeBuilder buildingType)
        {
            Type? current = buildingType;
            while (current is TypeBuilder currentBuilder)
            {
                if (local.BuildingClassMethods.TryGetValue(currentBuilder, out var pendingMethods))
                {
                    foreach (var pending in pendingMethods)
                    {
                        if (pending.Name == methodName && pending.IsStatic == isStaticCall)
                            Add(pending.ReturnType);
                    }
                }
                current = currentBuilder.BaseType;
            }
            if (current is not null && current != typeof(object))
            {
                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                           BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
                foreach (var method in current.GetMethods(flags))
                {
                    if (method.Name == methodName && method.IsStatic == isStaticCall)
                        Add(method.ReturnType);
                }
            }
        }
        else if (leftType is not null && leftType != typeof(object))
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                       BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
            foreach (var method in leftType.GetMethods(flags))
            {
                if (method.Name == methodName && method.IsStatic == isStaticCall)
                    Add(method.ReturnType);
            }
        }

        if (returnTypes.Count == 0)
            return null;
        var distinct = returnTypes.Distinct().ToArray();
        return distinct.Length == 1 ? distinct[0] : typeof(object);
    }

} 
