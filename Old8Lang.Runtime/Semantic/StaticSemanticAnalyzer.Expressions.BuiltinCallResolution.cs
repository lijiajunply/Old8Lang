using Old8Lang.AST;
using Old8Lang.AST.Expression;

namespace Old8Lang.Semantic;

partial class StaticSemanticAnalyzer
{
    private StaticType ResolveBuiltinScalarMethod(
        StaticType receiverType,
        string methodName,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        StaticType? expected)
    {
        _ = position;
        _ = expected;
        foreach (var arg in arguments)
        {
            if (arg is not LambdaExpression) InferExpression(arg);
        }

        foreach (var named in namedArguments) InferExpression(named.Value);
        if (!RuntimeSemanticBridge.TryResolveInstanceMethod(receiverType, methodName, arguments, null,
                out var result, out _))
            return Unknown;
        return result.IsFunc ? Unknown : result;
    }

    private StaticType ResolveCall(
        string name,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        StaticType? receiverType,
        StaticType? expected,
        IReadOnlyList<StaticType>? explicitTypeArgs,
        LangExpression? callExpression)
    {
        if (string.Equals(name, "isnull", StringComparison.OrdinalIgnoreCase) && arguments.Count == 1)
        {
            InferExpression(arguments[0]);
            return StaticType.Bool;
        }

        if (Functions.TryGetValue(name, out var userCandidates) && userCandidates.Count > 0)
        {
            var overloads = userCandidates.Where(f => f.MethodOwner is null || receiverType is null).ToList();
            if (overloads.Count > 0)
                return InvokeOverloads(name, overloads, arguments, namedArguments, position, expected,
                    explicitTypeArgs, receiverType, callExpression);
        }

        if (Classes.TryGetValue(name, out var classDecl))
        {
            var argTypes = new List<StaticType>();
            for (var i = 0; i < arguments.Count; i++)
            {
                var paramIndex = i < classDecl.RecordFields.Count ? i : -1;
                var expectedField = paramIndex >= 0 ? StaticType.Parse(classDecl.RecordFields[paramIndex].Type) : null;
                argTypes.Add(arguments[i] is LambdaExpression lambda
                    ? AnalyzeLambda(lambda, null, expectedField, "构造函数实参", out _)
                    : InferExpression(arguments[i], expectedField));
                if (expectedField is not null && !argTypes[^1].IsUnknown &&
                    !StaticType.IsAssignableTo(argTypes[^1], expectedField, out var reason))
                {
                    var field = classDecl.RecordFields[paramIndex];
                    Report(StaticDiagnosticCodes.TypeMismatch,
                        $"构造 {classDecl.Name} 时字段 '{field.Name}' 需要 {expectedField.DisplayName}，实参为 {argTypes[^1].DisplayName}（{reason}）",
                        arguments[i].Position, "declaration", proofError: true,
                        related: [MakeRelated(field.Position, $"字段声明位置 {classDecl.Name}.{field.Name}")]);
                }
            }

            foreach (var named in namedArguments)
            {
                var field = classDecl.RecordFields.FirstOrDefault(f => f.Name == named.Name);
                var fieldType = field is null ? Unknown : StaticType.Parse(field.Type);
                var actual = InferExpression(named.Value, fieldType.IsUnknown ? null : fieldType);
                if (field is not null && !actual.IsUnknown && !StaticType.IsAssignableTo(actual, fieldType, out var reason))
                {
                    Report(StaticDiagnosticCodes.TypeMismatch,
                        $"构造 {classDecl.Name} 时字段 '{field.Name}' 需要 {fieldType.DisplayName}，实参为 {actual.DisplayName}（{reason}）",
                        named.Value.Position, "declaration", proofError: true,
                        related: [MakeRelated(field.Position, $"字段声明位置 {classDecl.Name}.{field.Name}")]);
                }
            }

            // P3：唯一显式 init 构造器复用与实例方法相同的静态前置检查；
            // 重载构造器无法静态唯一确定目标时保持未知，交由运行时检查。
            var initCandidates = classDecl.Methods.Where(method => method.Name == "init").ToList();
            if (initCandidates.Count == 1)
            {
                CheckContractCall(initCandidates[0], arguments, namedArguments, position);
            }

            if (classDecl.IsRecord)
            {
                var providedNames = namedArguments.Select(n => n.Name).ToHashSet(StringComparer.Ordinal);
                var positional = arguments.Count;
                for (var i = 0; i < classDecl.RecordFields.Count; i++)
                {
                    var field = classDecl.RecordFields[i];
                    var provided = i < positional || providedNames.Contains(field.Name);
                    if (!provided && field.DefaultValue is null)
                    {
                        var insertion = BuildMissingFieldFix(classDecl, field, callExpression ?? arguments.FirstOrDefault() ?? null);
                        Report(StaticDiagnosticCodes.TypeMismatch,
                            $"构造 {classDecl.Name} 缺少必需字段 '{field.Name}'",
                            position, "declaration", proofError: true,
                            fixTitle: insertion is null ? null : $"补上字段 '{field.Name}'",
                            fixKind: StaticQuickFixKinds.AddRequiredField,
                            edits: insertion is null ? null : [insertion],
                            fixDescription: "插入字段占位后需填写值并重新检查。",
                            related: [MakeRelated(field.Position, $"字段声明位置 {classDecl.Name}.{field.Name}")]);
                    }
                }
            }

            var initializers = GetCallInitializers(callExpression);
            var initializedNames = new HashSet<string>(StringComparer.Ordinal);
            if (initializers is { Count: > 0 })
            {
                foreach (var initializer in initializers)
                {
                    initializedNames.Add(initializer.Name);
                    FieldDecl? property = null;
                    if (classDecl.Fields.TryGetValue(initializer.Name, out var foundProperty))
                        property = foundProperty;
                    else if (classDecl.RecordFields.FirstOrDefault(f => f.Name == initializer.Name) is { } recordProperty)
                        property = new FieldDecl(recordProperty.Name, StaticType.Parse(recordProperty.Type),
                            recordProperty.Position, false, true, true, classDecl.Name);
                    var propertyType = property?.Type ?? Unknown;
                    var valueType = InferExpression(initializer.Value, propertyType.IsUnknown ? null : propertyType);
                    if (property is not null && !propertyType.IsUnknown && !valueType.IsUnknown &&
                        !StaticType.IsAssignableTo(valueType, propertyType, out var reason))
                    {
                        Report(StaticDiagnosticCodes.TypeMismatch,
                            $"初始化属性 '{classDecl.Name}.{initializer.Name}' 需要 {propertyType.DisplayName}，实值为 {valueType.DisplayName}：{reason}",
                            initializer.Position, "declaration", proofError: true,
                            related: [MakeRelated(property.Position, $"属性声明位置 {classDecl.Name}.{property.Name}")]);
                    }
                }
            }

            foreach (var requiredField in GetRequiredFields(classDecl, new HashSet<string>(StringComparer.Ordinal)))
            {
                if (initializedNames.Contains(requiredField.Name)) continue;
                Report(StaticDiagnosticCodes.TypeMismatch,
                    $"构造 {classDecl.Name} 缺少必填属性 '{requiredField.Name}'；请在对象初始化器中赋值",
                    position, "declaration", proofError: true,
                    related: [MakeRelated(requiredField.Position, $"属性声明位置 {classDecl.Name}.{requiredField.Name}")]);
            }

            var resultType = new StaticType(classDecl.Name,
                explicitTypeArgs is { Count: > 0 } ? explicitTypeArgs : null);
            AddEvidence("call", name, position, resultType, TypeEvidenceKind.Declaration,
                SemanticUnknownReason.None, classDecl.IsRecord ? "record 构造" : "类构造",
                classDecl.Identity, classDecl.Identity, CurrentScope?.Identity);
            return resultType;
        }

        if (TryResolveBuiltinFunction(name, arguments, namedArguments, position, expected, out var builtinReturn))
            return builtinReturn;

        // Lambda variable / function-typed variable call.
        var variable = LookupVariable(ResolveCanonical(name));
        if (variable is not null)
        {
            var type = EffectiveFlowType(ResolveCanonical(name), variable);
            var checkSignature = type.IsFunc && type.Arguments.Count > 0 && namedArguments.Count == 0 &&
                                 !arguments.Any(arg => arg is SpreadElementExpression);
            var parameters = type.FunctionParameters;
            if (checkSignature && arguments.Count != parameters.Count)
                Report(StaticDiagnosticCodes.TypeMismatch,
                    $"函数变量 '{name}' 需要 {parameters.Count} 个参数，实际提供 {arguments.Count} 个",
                    position, "declaration", proofError: true);

            for (var i = 0; i < arguments.Count; i++)
            {
                if (arguments[i] is LambdaExpression) continue;
                var parameter = checkSignature && i < parameters.Count ? parameters[i] : null;
                var actual = InferExpression(arguments[i], parameter);
                if (parameter is not null && !HasUnresolvedGenericParameter(parameter) &&
                    !HasUnresolvedGenericParameter(actual) && !StaticType.IsAssignableTo(actual, parameter, out var reason))
                    Report(StaticDiagnosticCodes.TypeMismatch,
                        $"函数变量 '{name}' 的第 {i + 1} 个参数需要 {parameter.DisplayName}，实际为 {actual.DisplayName}（{reason}）",
                        arguments[i].Position, "declaration", proofError: true);
            }

            if (type.IsFunc)
            {
                WithdrawClosureWrites(ResolveCanonical(name));
                for (var i = 0; i < arguments.Count && i < parameters.Count; i++)
                {
                    if (arguments[i] is LambdaExpression nested)
                        AnalyzeLambda(nested, null, parameters[i], "函数类型实参", out _);
                }

                var returnType = type.FunctionReturn.IsUnknown ? Unknown : type.FunctionReturn;
                AddEvidence("call", name, position, returnType,
                    type.FunctionReturn.IsUnknown ? TypeEvidenceKind.Unknown : TypeEvidenceKind.Inferred,
                    type.FunctionReturn.IsUnknown ? SemanticUnknownReason.TargetTypeUnknown : SemanticUnknownReason.None,
                    "通过函数类型变量调用", variable.Identity, variable.Identity, variable.ScopeIdentity);
                return returnType;
            }

            return Unknown;
        }

        foreach (var arg in arguments)
        {
            if (arg is not LambdaExpression) InferExpression(arg);
        }

        AddEvidence("call", name, position, Unknown, TypeEvidenceKind.Unknown, SemanticUnknownReason.NoBinding,
            $"未找到可调用目标 '{name}'", null, null, CurrentScope?.Identity);
        return Unknown;
    }

}
