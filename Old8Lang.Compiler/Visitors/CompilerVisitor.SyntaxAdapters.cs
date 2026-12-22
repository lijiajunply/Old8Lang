using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Runtime;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using System.Reflection;
using System.Reflection.Emit;

namespace Old8Lang.AST.Visitor;

// IL 后端专属的语法节点适配：标量/集合字面量、简单调用与 lambda 表达式。
public partial class CompilerVisitor
{
    /// <summary>访问嵌套索引表达式。</summary>
    public object? VisitNestedIndexExpression(NestedIndexExpression node) =>
        VisitNestedIndexAccess(LiteralCollectionRuntimeFactory.CreateNestedIndex(node));

    /// <summary>访问嵌套切片表达式。</summary>
    public object? VisitNestedSliceExpression(NestedSliceExpression node) =>
        VisitNestedSliceAccess(LiteralCollectionRuntimeFactory.CreateNestedSlice(node));

    /// <summary>生成索引表达式的 IL。</summary>
    public object? VisitIndexExpression(IndexExpression node) =>
        VisitLangListItem(LiteralCollectionRuntimeFactory.CreateIndex(node));

    /// <summary>生成切片表达式的 IL。</summary>
    public object? VisitSliceExpression(SliceExpression node) =>
        VisitSliceLangValue(LiteralCollectionRuntimeFactory.CreateSlice(node));

    /// <summary>生成范围字面量的 IL。</summary>
    public object? VisitRangeLiteralExpression(RangeLiteralExpression node) =>
        VisitRangeLangValue(LiteralCollectionRuntimeFactory.CreateRange(node));

    /// <summary>生成元组字面量的 IL。</summary>
    public object? VisitTupleLiteralExpression(TupleLiteralExpression node) =>
        VisitTupleLangValue(LiteralCollectionRuntimeFactory.CreateTuple(node));

    /// <summary>生成字典字面量的 IL。</summary>
    public object? VisitDictionaryLiteralExpression(DictionaryLiteralExpression node) =>
        VisitDictionaryLangValue(LiteralCollectionRuntimeFactory.CreateDictionary(node));

    /// <summary>生成列表字面量的 IL。</summary>
    public object? VisitListLiteralExpression(ListLiteralExpression node) =>
        VisitListLangValue(LiteralCollectionRuntimeFactory.CreateList(node));

    /// <summary>生成数组字面量的 IL。</summary>
    public object? VisitArrayLiteralExpression(ArrayLiteralExpression node) =>
        VisitArrayLangValue(new ArrayLangValue(node.Elements, position: node.Position));

    /// <summary>生成标量字面量的 IL。</summary>
    public object? VisitScalarLiteralExpression(ScalarLiteralExpression node) =>
        ScalarLiteralRuntimeValueFactory.Create(node).Accept(this);

    /// <summary>访问简单函数调用。</summary>
    public object? VisitCallExpression(CallExpression node) => node.ToInstance().Accept(this);

    /// <summary>生成 record with 的 IL：目标求值一次，克隆后按顺序求值更新值。</summary>
    public object VisitWithExpression(WithExpression node)
    {
        var targetType = node.Target.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        node.Target.Accept(this);
        if (targetType.IsValueType) ilGenerator.Emit(OpCodes.Box, targetType);
        var targetLocal = ilGenerator.DeclareLocal(typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, targetLocal);

        ilGenerator.Emit(OpCodes.Ldloc, targetLocal);
        ilGenerator.Emit(OpCodes.Call, typeof(RecordRuntime).GetMethod(nameof(RecordRuntime.CloneIlRecord), [typeof(object)])!);
        var cloneLocal = ilGenerator.DeclareLocal(typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, cloneLocal);

        var names = ilGenerator.DeclareLocal(typeof(string[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, node.Updates.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        ilGenerator.Emit(OpCodes.Stloc, names);
        var values = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, node.Updates.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, values);

        for (int i = 0; i < node.Updates.Count; i++)
        {
            var update = node.Updates[i];
            ilGenerator.Emit(OpCodes.Ldloc, names);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldstr, update.Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);

            ilGenerator.Emit(OpCodes.Ldloc, values);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            var valueType = update.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            update.Value.Accept(this);
            if (valueType.IsValueType) ilGenerator.Emit(OpCodes.Box, valueType);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        ilGenerator.Emit(OpCodes.Ldloc, cloneLocal);
        ilGenerator.Emit(OpCodes.Ldloc, names);
        ilGenerator.Emit(OpCodes.Ldloc, values);
        ilGenerator.Emit(OpCodes.Call, typeof(RecordRuntime).GetMethod(nameof(RecordRuntime.ApplyIlRecordUpdates),
            [typeof(object), typeof(string[]), typeof(object[])])!);
        if (typeof(LangObject).IsAssignableFrom(targetType))
        {
            ilGenerator.Emit(OpCodes.Castclass, targetType);
            return targetType;
        }
        return typeof(object);
    }

    /// <summary>访问 lambda 表达式。</summary>
    public object? VisitLambdaExpression(LambdaExpression node) =>
        LambdaExpressionRuntimeFactory.Create(node).Accept(this);

    /// <summary>nameof 在编译期只解析名字与声明成员，并生成常量字符串。</summary>
    public object VisitNameOfExpression(NameOfExpression node) {
        var segments = node.Segments;
        var first = segments[0].IdName;
        var known = local.HasLocalBinding(first) || local.ClassVar.ContainsKey(first) ||
                    local.DelegateVar.ContainsKey(first) ||
                    local.DelegateVar.Keys.Any(k => k.StartsWith(first + "$", StringComparison.Ordinal)) || local.FieldVar.ContainsKey(first) ||
                    local.GlobalStaticClasses.ContainsKey(first) || local.GenericClasses.ContainsKey(first) ||
                    local.InferredFunctionReturnTypes.ContainsKey(first) || local.InferredFunctionParamTypes.ContainsKey(first) ||
                    local.LocalDelegateTypes.ContainsKey(first) || local.GenericFunctions.ContainsKey(first) ||
                    local.FuncParameters.ContainsKey(first) || local.NarrowedVarTypes.ContainsKey(first);
        if (!known)
            throw new NameError(node, first);

        if (segments.Count > 1) {
            var ownerType = ResolveNameOfOwnerType(first);
            if (ownerType is null)
                throw new NameError(node, first + "." + segments[1].IdName);

            var dotted = first;
            foreach (var segment in segments.Skip(1)) {
                dotted += "." + segment.IdName;
                if (ownerType is null || !TryFindNameOfMember(ownerType, segment.IdName, out var memberType))
                    throw new NameError(node, dotted);
                ownerType = memberType;
            }
        }

        ilGenerator.Emit(OpCodes.Ldstr, node.LastName);
        return typeof(string);
    }

    private Type? ResolveNameOfOwnerType(string name)
    {
        if (local.ClassVar.TryGetValue(name, out var cls))
            return cls;
        if (local.InClassEnv is TypeBuilder current && current.Name == name)
            return current;
        if (local.LocalVarTypes.TryGetValue(name, out var localType) && IsNameOfOwnerType(localType))
            return localType;
        if (local.NarrowedVarTypes.TryGetValue(name, out var narrowedType) && IsNameOfOwnerType(narrowedType))
            return narrowedType;

        if (local.LocalVarAnnotations.TryGetValue(name, out var annotation))
        {
            var resolved = ResolveNameOfAnnotationType(annotation);
            if (resolved is not null)
                return resolved;
        }

        foreach (var (_, parameters) in local.FuncParameters)
        {
            var parameter = parameters.FirstOrDefault(p => p.IdName == name);
            if (parameter is null)
                continue;
            var resolved = ResolveNameOfAnnotationType(parameter.AssumptionType);
            if (resolved is not null)
                return resolved;
        }

        return null;
    }

    private static bool IsNameOfOwnerType(Type type) =>
        type != typeof(object) && type != typeof(void) && !type.IsPrimitive && type != typeof(string);

    private Type? ResolveNameOfAnnotationType(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation))
            return null;
        var normalized = annotation.Trim();
        if (normalized.StartsWith("const", StringComparison.Ordinal) && normalized.Length > 5 &&
            char.IsWhiteSpace(normalized[5]))
            normalized = normalized[5..].Trim();
        if (normalized.EndsWith('?'))
            normalized = normalized[..^1].Trim();
        if (normalized.Length == 0)
            return null;

        switch (normalized)
        {
            case "int": return typeof(int);
            case "double": return typeof(double);
            case "string": return typeof(string);
            case "bool": return typeof(bool);
            case "char": return typeof(char);
            case "object": return typeof(object);
        }

        return local.ClassVar.GetValueOrDefault(normalized);
    }

    private bool TryFindNameOfMember(Type ownerType, string memberName, out Type? memberType)
    {
        memberType = null;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
                                   BindingFlags.NonPublic;

        for (var type = ownerType; type is not null && type != typeof(object) && type != typeof(LangObject);
             type = type.BaseType)
        {
            if (type is TypeBuilder builder)
            {
                if (local.BuildingClassMethods.TryGetValue(builder, out var pendingMethods))
                {
                    var matches = pendingMethods.Where(m => m.Name == memberName).ToList();
                    if (matches.Count > 0)
                    {
                        memberType = DistinctMethodReturnType(matches);
                        return true;
                    }
                }

                try
                {
                    var builderFields = builder.GetFields(flags);
                    var field = builderFields.FirstOrDefault(f => f.Name == memberName);
                    if (field is not null)
                    {
                        memberType = field.FieldType;
                        return true;
                    }
                }
                catch (NotSupportedException caughtException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }

                try
                {
                    var builderMethods = builder.GetMethods(flags);
                    if (builderMethods.Any(m => m.Name == memberName))
                    {
                        memberType = null;
                        return true;
                    }
                }
                catch (NotSupportedException caughtException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }

                continue;
            }

            var infoField = type.GetField(memberName, flags) ??
                            type.GetField(memberName, flags | BindingFlags.DeclaredOnly);
            if (infoField is not null)
            {
                memberType = infoField.FieldType;
                return true;
            }

            var property = type.GetProperty(memberName, flags) ??
                           type.GetProperty(memberName, flags | BindingFlags.DeclaredOnly);
            if (property is not null)
            {
                memberType = property.PropertyType;
                return true;
            }

            var methods = type.GetMethods(flags).Where(m => m.Name == memberName).ToList();
            if (methods.Count > 0)
            {
                memberType = methods.Select(m => m.ReturnType).Distinct().Count() == 1
                    ? methods[0].ReturnType
                    : null;
                return true;
            }
        }

        return false;
    }

    private static Type? DistinctMethodReturnType(List<PendingClassMethod> methods)
    {
        var distinct = methods.Select(m => m.ReturnType).Distinct().ToList();
        return distinct.Count == 1 ? distinct[0] : null;
    }
}
