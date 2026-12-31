using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

/// <summary>
/// 闭包降级：作为值传递的 lambda 使用定长入口并共用静态描述；只赋值一次的顶层 lambda
/// 另生成强类型方法，由已知调用点直接调用。
/// </summary>
public sealed partial class CSharpTranspiler
{
    private const int MaxFixedParameters = 4;

    private readonly SortedDictionary<string, string> _callableInfos = new(StringComparer.Ordinal);

    private readonly Dictionary<string, DirectLambdaInfo> _topLevelLambdas = new(StringComparer.Ordinal);

    /// <summary>已发射声明的顶层 lambda，以及声明时已确定赋值的顶层变量。</summary>
    private readonly List<(DirectLambdaInfo Info, HashSet<string> Definite)> _declaredTopLevelLambdas = [];

    private bool UsesFixedEntry(FunctionDecl decl) =>
        _typedLowering && decl is { IsLambda: true, IsAsync: false } &&
        decl.Parameters.Count <= MaxFixedParameters && !ContainsYield(decl.Body) &&
        !decl.Parameters.Any(static parameter => parameter.IsParams || HasRealDefaultValue(parameter));

    private static string FixedEntryParameters(FunctionDecl decl) =>
        string.Join(", ", decl.Parameters.Select(static (_, index) => $"object? __a{index}"));

    /// <summary>
    /// 描述缓存必须是静态字段：若放在模块实例上，创建内层闭包的外层 lambda 会捕获模块实例，
    /// 逃逸后经 <c>__manager</c> 一直持有解释器。描述只含常量，随所在程序集卸载。
    /// </summary>
    private string EmitFixedCallable(FunctionDecl decl)
    {
        var field = CSharpIdentifierEscaper.Escape($"{_modulePrefix}__ci{decl.CSharpName}");
        var names = decl.Parameters.Select(static parameter => CSharpLiteralEncoder.String(parameter.IdName));
        var types = decl.Parameters.Select(static parameter =>
            CSharpLiteralEncoder.String(parameter.AssumptionType ?? string.Empty));
        _callableInfos[field] =
            $"private static global::Old8Lang.Runtime.IlSupport.IlCallableInfo? {field};";
        return $"new global::Old8Lang.Runtime.IlSupport.IlCallable({field} ??= " +
               "new global::Old8Lang.Runtime.IlSupport.IlCallableInfo(\"<lambda>\", " +
               $"new string[] {{ {string.Join(", ", names)} }}, ParameterTypes: " +
               $"new string[] {{ {string.Join(", ", types)} }}, BindingName: {CSharpLiteralEncoder.String(decl.Name)}, " +
               $"Position: {PositionExpression(decl.Position)}), " +
               $"new global::Old8Lang.Runtime.IlSupport.IlEntry{decl.Parameters.Count}({decl.CSharpName}))";
    }

    /// <summary>定长入口按形参顺序绑定并校验，错误与参数包形式相同。</summary>
    private void EmitFixedParameterBindings(CSharpSourceWriter writer, FunctionDecl decl)
    {
        for (var index = 0; index < decl.Parameters.Count; index++)
        {
            var parameter = decl.Parameters[index];
            var names = $"{CSharpLiteralEncoder.String(parameter.IdName)}, {CSharpLiteralEncoder.String(decl.Name)}, " +
                        SourceArguments(decl.Position);
            if (parameter.IdName == "_")
            {
                writer.WriteLine($"_ = {FastOps}.Bind(__a{index}, {names});");
                continue;
            }

            var slot = DeclareLocal(null, parameter.IdName, parameter.AssumptionType);
            var annotation = RuntimeAnnotation(NormalizeAnnotation(parameter.AssumptionType));
            if (annotation is not null)
            {
                slot = slot with { AnnotationName = null, AnnotationText = annotation, ClassType = null };
                _scopes.Peek()[parameter.IdName] = slot;
            }

            if (slot.HasDeletion) writer.WriteLine($"bool {slot.AliveName} = true;");
            var value = annotation is null
                ? $"{FastOps}.Bind(__a{index}, {names})"
                : $"{FastOps}.BindValidated(__a{index}, {CSharpLiteralEncoder.String(annotation)}, {names})";
            if (slot.ClrType is null)
            {
                writer.WriteLine($"object? {slot.CSharpName} = {value};");
                continue;
            }

            var type = StaticType.FromClr(slot.ClrType);
            writer.WriteLine($"{type.ClrText} {slot.CSharpName} = " + (IsPlainScalarAnnotation(annotation)
                ? $"{FastOps}.Bind{type.Kind}(__a{index}, {CSharpLiteralEncoder.String(annotation!)}, {names});"
                : $"{ConvertObjectToScalar(value, slot.ClrType)};"));
        }
    }

    private void WriteCallableInfos(CSharpSourceWriter writer)
    {
        foreach (var text in _callableInfos.Values) writer.WriteLine(text);
        _callableInfos.Clear();
    }

    /// <summary>
    /// 找出可直接调用的顶层 lambda：无注解、只在模块顶层赋值一次、从不作为值使用，且返回标量。
    /// 其他模块只能取得变量副本，不会改写；子模块的变量由导入方间接访问，不参与。
    /// </summary>
    private void PlanTopLevelLambdas()
    {
        if (!_typedLowering || !_isRootModule || _functionProfilingEnabled) return;
        var candidates = new Dictionary<string, (SetStatement Declaration, LambdaExpression Lambda)>(StringComparer.Ordinal);
        foreach (var statement in _program.OtherStatements)
        {
            if (statement is not SetStatement
                {
                    Id: { AssumptionType: null or "" } id, LeftExpression: null, DestructuringPattern: null,
                    Value: LambdaExpression lambda
                } set || candidates.ContainsKey(id.IdName) || !_plan.TopLevel.TryGetValue(id.IdName, out var slot) ||
                slot.HasDeletion || slot.CSharpType != "object?" || _imports.Variables.ContainsKey(id.IdName) ||
                _lockedNames.Contains(id.IdName) || FindFunctions(id.IdName).Count > 0 ||
                !TryGetSimpleDirectLambda(lambda, out _) ||
                // 别名遮蔽标量注解名时必须保留别名校验。
                !lambda.Parameters.All(static parameter =>
                    IsPlainScalarAnnotation(NormalizeAnnotation(parameter.AssumptionType))))
                continue;
            candidates[id.IdName] = (set, lambda);
        }

        if (candidates.Count == 0) return;
        var active = new HashSet<string>(candidates.Keys, StringComparer.Ordinal);
        if (!new DirectLambdaUsageScanner(candidates, active, scanClasses: true).ScanStatement(_program)) return;

        ResetScopes();
        PushScope();
        _functionDepth = 1;
        try
        {
            ResolveDirectLambdas(candidates, active, (name, info) => _topLevelLambdas[name] = info);
        }
        catch (Exception exception) when (exception is Old8Lang.Error.Old8Exception or InvalidOperationException)
        {
            // 编译期错误由正式生成按原有顺序报告。
            _topLevelLambdas.Clear();
        }
        finally
        {
            _functionDepth = 0;
            _loweredLeaves.Clear();
            ResetScopes();
        }
    }

    /// <summary>以 lambda 赋值的顶层动态变量；写回时多半保存着函数值。</summary>
    private HashSet<string> TopLevelLambdaVariables()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (!_typedLowering) return names;
        foreach (var statement in _program.OtherStatements)
        {
            if (statement is SetStatement { Id: { } id, Value: LambdaExpression } &&
                _plan.TopLevel.TryGetValue(id.IdName, out var slot) && slot.CSharpType == "object?")
                names.Add(id.IdName);
        }

        return names;
    }

    /// <summary>
    /// 函数值写回宿主时的包装。通用转换对 <c>IlCallable</c> 的结果同样是 <c>NativeAnyLangValue</c>，
    /// 但要先逐项反射判断集合与元组类型；变量若已改存其他值，仍交给通用转换。
    /// </summary>
    private string ExportedFunctionValue(VariableSlotInfo slot)
    {
        var field = FieldName(slot.Name);
        var function = "__exported_" + _localCounter++;
        return $"{field} is global::Old8Lang.Runtime.IlSupport.IlCallable {function} " +
               $"? new global::Old8Lang.AST.Expression.Intermediates.NativeAnyLangValue({function}) : {field}";
    }

    private bool TryLowerTopLevelLambdaCall(string name, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments, SourcePosition position, out Lowered lowered)
    {
        lowered = default;
        if (!_topLevelLambdas.TryGetValue(name, out var info) || FindLocal(name) is not null ||
            (_functionDepth == 0 && _currentClassName is null && !_topLevelAssignedInEmit.Contains(name)) ||
            !TryLowerDirectLambdaCall(info, arguments, namedArguments, position, isTopLevel: true, out lowered))
            return false;
        lowered = lowered with { Code = _globalPrefix + lowered.Code };
        if (!_definiteTopLevel.Contains(name))
        {
            lowered = lowered with
            {
                Code = $"({GlobalInitName(name)} ? {lowered.Code} : throw {FastOps}.UndefinedName(" +
                       $"{CSharpLiteralEncoder.String(name)}, {SourceArguments(position)}))"
            };
        }

        return true;
    }

    /// <summary>
    /// 就地校验某个实参时，其后是否还有未求值且可能产生副作用或报错的实参；此时须改走函数值调用。
    /// </summary>
    private bool ValidatesBeforeEvaluation(DirectLambdaInfo info, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<Lowered> values)
    {
        var validated = false;
        for (var index = 0; index < arguments.Count; index++)
        {
            if (validated && !IsInertArgument(arguments[index])) return true;
            validated |= !TryCoerce(values[index], StaticType.FromClr(info.Parameters[index].ClrType), out _);
        }

        return false;
    }

    /// <summary>求值既无副作用也不会报错的实参：字面量，以及未被 <c>del</c> 的局部变量。</summary>
    private bool IsInertArgument(LangExpression argument) =>
        argument is ScalarLiteralExpression ||
        (argument is LangId id && FindLocal(id.IdName) is { HasDeletion: false });

    /// <summary>声明处记录快照：直接调用只发生在声明之后，快照内的变量无需再检查。</summary>
    private void RecordTopLevelLambda(string name, SetStatement set)
    {
        if (_topLevelLambdas.TryGetValue(name, out var info) && ReferenceEquals(info.Declaration, set))
            _declaredTopLevelLambdas.Add((info, new HashSet<string>(_definiteTopLevel, StringComparer.Ordinal)));
    }

    private void WriteTopLevelLambdas(CSharpSourceWriter writer)
    {
        var definite = _definiteTopLevel;
        foreach (var (info, snapshot) in _declaredTopLevelLambdas)
        {
            _definiteTopLevel = snapshot;
            InTopLevelFunctionContext(() =>
            {
                PushScope();
                _functionDepth = 1;
                EmitDirectLambdaFunction(writer, info, isTopLevel: true);
                _functionDepth = 0;
            });
        }

        _definiteTopLevel = definite;
        _declaredTopLevelLambdas.Clear();
    }
}
