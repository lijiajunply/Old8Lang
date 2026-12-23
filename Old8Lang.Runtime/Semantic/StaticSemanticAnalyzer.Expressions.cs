using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;

namespace Old8Lang.Semantic;

internal sealed partial class StaticSemanticAnalyzer
{
    private int _trialDepth;
    private bool InTrial => _trialDepth > 0;

    internal StaticType InferExpression(LangExpression expression, StaticType? expected = null, bool recordEvidence = true)
    {
        switch (expression)
        {
            case ScalarLiteralExpression literal:
                return InferLiteral(literal);
            case LangId identifier:
                return InferIdentifier(identifier, recordEvidence);
            case LambdaExpression lambda:
                if (expected is { IsFunc: true } && expected.FunctionParameters.Count > 0)
                {
                    return AnalyzeLambda(lambda, expected.FunctionParameters, expected.FunctionReturn,
                        "lambda", out _);
                }

                return AnalyzeLambda(lambda, null, expected, "lambda", out _);
            case FunctionCallExpression call:
                return InferCallExpression(call, expected);
            case CallExpression call:
                return ResolveCall(call.Id.IdName, call.Arguments, call.NamedArguments, call.Position, null, expected,
                    explicitTypeArgs: null, callExpression: call);
            case GenericInstanceExpression generic:
                return InferGenericInstance(generic, expected);
            case PatternConditionExpression patternCondition:
                return InferPatternCondition(patternCondition);
            case Operation operation:
                return InferOperation(operation, expected);
            case ListLiteralExpression list:
                return InferListLiteral(list.Elements, "list", expected);
            case ArrayLiteralExpression array:
                return InferListLiteral(array.Elements, "list", expected);
            case DictionaryLiteralExpression dict:
                return InferDictionaryLiteral(dict, expected);
            case DictionaryComprehensionExpression comprehension:
            {
                foreach (var clause in comprehension.Clauses)
                {
                    InferExpression(clause.Iterable);
                    if (clause.Condition is not null) InferExpression(clause.Condition);
                }
                var keyType = InferExpression(comprehension.Key);
                var valueType = InferExpression(comprehension.Value);
                return new StaticType("dict", [keyType, valueType]);
            }
            case ChainedComparisonExpression chain:
                foreach (var operand in chain.Operands)
                    InferExpression(operand);
                return StaticType.Bool;
            case ComptimeExpression comptime:
                return InferExpression(comptime.Expression);
            case SpreadElementExpression spread:
                return InferExpression(spread.Expression);
            case TupleLiteralExpression tuple:
                return InferTupleLiteral(tuple, expected);
            case TernaryExpression ternary:
            {
                InferExpression(ternary.Condition);
                var knownCondition = EvaluateKnownCondition(ternary.Condition);
                var unreachable = _flow.ContractUnreachable;
                _flow.ContractUnreachable = unreachable || knownCondition is false;
                var trueType = InferExpression(ternary.TrueExpression, expected);
                _flow.ContractUnreachable = unreachable || knownCondition is true;
                var falseType = InferExpression(ternary.FalseExpression, expected);
                _flow.ContractUnreachable = unreachable;
                return MergeTypes(trueType, falseType);
            }
            case IndexExpression index:
                return InferIndex(index.Target, index.Key, index.IsSafe, index.Position);
            case NestedIndexExpression nestedIndex:
                return InferNestedIndex(nestedIndex);
            case SliceExpression slice:
                var sliceType = InferIdentifier(slice.Id, true);
                if (slice.Start is not null) InferExpression(slice.Start);
                if (slice.End is not null) InferExpression(slice.End);
                if (slice.Step is not null) InferExpression(slice.Step);
                if ((sliceType.IsNullable || sliceType.IsNull) && sliceType.IsNullable)
                {
                    Report(StaticDiagnosticCodes.NullDereference, $"切片目标 '{slice.Id.IdName}' 可能为 null",
                        slice.Position, "nullability", proofError: true);
                }
                return sliceType.IsList || sliceType.IsLazy || sliceType.Name == "string" ? sliceType : Unknown;
            case NestedSliceExpression nestedSlice:
                InferExpression(nestedSlice.Target);
                return Unknown;
            case AwaitExpression awaitExpr:
                var awaited = InferExpression(awaitExpr.Expression, expected);
                if (CurrentFunctionContext() is { } fnCtx)
                {
                    fnCtx.AssignedNames.Add("<await>");
                    WithdrawProofsAfterAwait();
                }

                var unwrapped = awaited.IsTask && awaited.Arguments.Count > 0 ? awaited.ElementType : awaited;
                return unwrapped.IsUnknown ? awaited.IsTask ? Unknown : awaited : unwrapped;
            case ThisExpression:
                if (CurrentFunctionContext() is { } current && current.IsLambda == false &&
                    Functions.Values.SelectMany(f => f).Any(f => f.MethodOwner is not null))
                {
                    var fn = FindCurrentDeclaredFunction();
                    if (fn?.MethodOwner is not null)
                        return new StaticType(fn.MethodOwner);
                }

                return Unknown;
            case SuperExpression:
                return Unknown;
            case WithExpression withExpr:
                var targetType = InferExpression(withExpr.Target, expected);
                if (targetType.IsNullable && !targetType.IsUnknown)
                {
                    Report(StaticDiagnosticCodes.NullDereference,
                        $"with 更新的目标类型 {targetType.DisplayName} 可能为 null",
                        withExpr.Target.Position, "nullability", proofError: true);
                }

                foreach (var update in withExpr.Updates)
                {
                    FieldDecl? targetField = null;
                    StaticType fieldType = Unknown;
                    if (!targetType.IsUnknown && !targetType.IsNullable &&
                        Classes.TryGetValue(targetType.Name, out var targetClass))
                    {
                        if (targetClass.Fields.TryGetValue(update.Name, out var field))
                        {
                            targetField = field;
                            fieldType = field.Type;
                        }
                        else
                        {
                            var recordField = targetClass.RecordFields.FirstOrDefault(f => f.Name == update.Name);
                            if (recordField is not null)
                                fieldType = StaticType.Parse(recordField.Type);
                        }
                    }

                    var updateValueType = InferExpression(update.Value, fieldType.IsUnknown ? null : fieldType);
                    if (!fieldType.IsUnknown && !updateValueType.IsUnknown &&
                        !StaticType.IsAssignableTo(updateValueType, fieldType, out var reason))
                    {
                        Report(StaticDiagnosticCodes.TypeMismatch,
                            $"with 更新字段 '{update.Name}' 需要 {fieldType.DisplayName}，实值为 {updateValueType.DisplayName}：{reason}",
                            update.Position, "declaration", proofError: true,
                            related: targetField is null ? null :
                                [MakeRelated(targetField.Position, $"字段声明位置 {targetType.Name}.{targetField.Name}")]);
                    }
                }

                return targetType;
            case NameOfExpression nameOf:
                var result = StaticType.String;
                AddEvidence("nameof", nameOf.ToString(), nameOf.Position, result, TypeEvidenceKind.Declaration,
                    SemanticUnknownReason.None, "nameof 表达式返回字符串");
                return result;
            case ThrowExpression throwExpr:
                if (throwExpr.Expression is not null) InferExpression(throwExpr.Expression);
                if (throwExpr.CauseExpression is not null) InferExpression(throwExpr.CauseExpression);
                return Unknown;
            case PostfixUpdateExpression postfix:
                var postfixType = InferIdentifier(postfix.Target, true);
                MarkAssigned(ResolveCanonical(postfix.Target.IdName));
                return postfixType;
            case LinqExpression linq:
                return InferLinqExpression(linq, expected);
            case ListComprehension listComp:
                return InferListComprehension(listComp, expected);
            case LazyComprehension lazyComp:
                return InferLazyComprehension(lazyComp, expected);
            case RangeLiteralExpression:
                return new StaticType("list", [StaticType.Int]);
            case DslExpression dsl:
                return InferDslExpression(dsl);
            case StringTemplateValue template:
                return InferStringTemplate(template);
            case MatchExpression matchExpression:
                return AnalyzeMatchExpression(matchExpression);
            default:
                return InferUnknownExpression(expression);
        }
    }

    private static IReadOnlyList<ObjectInitializerMember>? GetCallInitializers(LangExpression? callExpression) =>
        callExpression switch
        {
            CallExpression call => call.Initializers,
            FunctionCallExpression functionCall => functionCall.Initializers,
            GenericInstanceExpression generic => generic.Initializers,
            _ => null
        };

    private IEnumerable<FieldDecl> GetRequiredFields(ClassDecl classDecl, HashSet<string> visited)
    {
        if (!visited.Add(classDecl.Name)) yield break;
        if (!string.IsNullOrWhiteSpace(classDecl.Syntax.ParentClassName) &&
            Classes.TryGetValue(classDecl.Syntax.ParentClassName, out var parent))
        {
            foreach (var inherited in GetRequiredFields(parent, visited))
                yield return inherited;
        }

        foreach (var field in classDecl.Fields.Values)
        {
            if (field.IsRequired) yield return field;
        }
    }

    private StaticType InferLiteral(ScalarLiteralExpression literal)
    {
        StaticType type = literal.Kind switch
        {
            LiteralKind.Int => StaticType.Int,
            LiteralKind.Double => StaticType.Double,
            LiteralKind.String or LiteralKind.RawString => StaticType.String,
            LiteralKind.Bool => StaticType.Bool,
            LiteralKind.Char => StaticType.Char,
            LiteralKind.Null => StaticType.Null,
            LiteralKind.Void => StaticType.Void,
            _ => Unknown
        };
        return type;
    }

    private StaticType InferIdentifier(LangId identifier, bool recordEvidence)
    {
        var name = identifier.IdName;
        if (name.StartsWith("<>__o8_compound_", StringComparison.Ordinal))
            return LookupFlowType(name) ?? Unknown;

        var canonical = ResolveCanonical(name);
        var variable = LookupVariable(canonical);
        if (variable is not null)
        {
            var type = EffectiveFlowType(canonical, variable);
            if (recordEvidence && !InTrial)
            {
                AddEvidence("identifier", name, identifier.Position, type,
                    variable.IsExplicit ? TypeEvidenceKind.ExplicitAnnotation :
                    type.IsUnknown ? TypeEvidenceKind.Unknown : TypeEvidenceKind.Inferred,
                    type.IsUnknown ? UnknownReasonFor(variable) :
                    variable.Type.IsDynamic ? SemanticUnknownReason.DynamicType : SemanticUnknownReason.None,
                    type.IsUnknown ? "变量缺少可用类型证据" : "来自作用域绑定",
                    variable.Identity, variable.Identity, variable.ScopeIdentity);
            }

            return type;
        }

        if (Classes.TryGetValue(name, out _))
            return new StaticType(name);
        if (Enums.TryGetValue(name, out _))
            return new StaticType(name);
        if (IsBuiltInConstant(name, out var builtin))
            return builtin;

        // Module prefix or unknown value.
        if (recordEvidence && !InTrial && !name.StartsWith("<>__o8_compound_", StringComparison.Ordinal))
        {
            AddEvidence("identifier", name, identifier.Position, Unknown, TypeEvidenceKind.Unknown,
                SemanticUnknownReason.NoBinding, $"未找到符号 '{name}' 的绑定", null, null, CurrentScope?.Identity);
        }

        return Unknown;
    }

    private static bool IsBuiltInConstant(string name, out StaticType type)
    {
        type = name switch
        {
            "true" or "false" => StaticType.Bool,
            "null" => StaticType.Null,
            _ => Unknown
        };
        return !type.IsUnknown;
    }

    private static SemanticUnknownReason UnknownReasonFor(VarInfo variable)
    {
        if (variable.IsDynamicBoundary) return SemanticUnknownReason.DynamicType;
        if (!variable.IsExplicit) return SemanticUnknownReason.MissingTypeAnnotation;
        return SemanticUnknownReason.TargetTypeUnknown;
    }

    // ------------------------------------------------------------------
    // Operations and member access
    // ------------------------------------------------------------------
    private StaticType InferOperation(Operation operation, StaticType? expected)
    {
        var op = operation.Opera;
        if (operation is PatternConditionExpression patternCondition)
            return InferPatternCondition(patternCondition);

        if (op is LangTokenType.Dot or LangTokenType.QuestionDot)
        {
            if (operation.Right is CallExpression call)
                return ResolveMemberCall(operation, call.Arguments, call.NamedArguments, operation.Position, expected, null);
            if (operation.Right is FunctionCallExpression fcall)
                return ResolveMemberCall(operation, fcall.Arguments, fcall.NamedArguments, operation.Position, expected, null);
            if (operation.Right is GenericInstanceExpression generic && generic.IsFunctionCall)
            {
                var explicitTypes = generic.TypeArguments.Select(t => StaticType.Parse(t)).ToList();
                return ResolveMemberCall(operation, generic.CallArguments ?? [], generic.NamedArgs ?? [],
                    operation.Position, expected, explicitTypes);
            }

            return InferMemberAccess(operation, op == LangTokenType.QuestionDot);
        }

        var left = operation.Left is null ? Unknown : InferExpression(operation.Left);
        if (op == LangTokenType.NullIdentityCheck)
        {
            return StaticType.Bool;
        }

        if (op == LangTokenType.Not && operation.Right is not null)
        {
            InferExpression(operation.Right);
            return StaticType.Bool;
        }

        if (operation.Right is null)
            return InferUnary(op, left);

        if (op == LangTokenType.NullishCoalescing)
        {
            var nullishRight = InferExpression(operation.Right, expected);
            return MergeNullish(left, nullishRight);
        }

        if (op is LangTokenType.And or LangTokenType.Or)
        {
            var leftClone = _flow.Clone();
            var knownLeft = EvaluateKnownCondition(operation.Left);
            ApplyConditionPremise(operation.Left, truthy: op == LangTokenType.And, _flow);
            _flow.ContractUnreachable |= knownLeft is { } left0 && left0 != (op == LangTokenType.And);
            InferExpression(operation.Right);
            var afterRight = _flow.Clone();
            _flow.CopyFrom(FlowState.Merge(leftClone, afterRight));
            return StaticType.Bool;
        }

        var right = InferExpression(operation.Right);

        switch (op)
        {
            case LangTokenType.Plus:
                if (left.Name == "string" || right.Name == "string")
                    return StaticType.String;
                if (left.IsList && right.IsList)
                    return new StaticType("list", [MergeTypes(left.ElementType, right.ElementType)]);
                return NumericResult(left, right);
            case LangTokenType.Minus:
            case LangTokenType.Star:
            case LangTokenType.Slash:
            case LangTokenType.Percent:
            case LangTokenType.Caret:
                if ((op is LangTokenType.Slash || op is LangTokenType.Percent) && left.Name == "int" && right.Name == "int" && op == LangTokenType.Slash)
                    return StaticType.Double;
                return NumericResult(left, right);
            case LangTokenType.GreaterThan:
            case LangTokenType.LessThan:
            case LangTokenType.GreaterThanEquals:
            case LangTokenType.LessThanEquals:
            case LangTokenType.Equals:
            case LangTokenType.NotEquals:
            case LangTokenType.In:
            case LangTokenType.Is:
            case LangTokenType.IsNot:
                return StaticType.Bool;
            case LangTokenType.Xor:
                return StaticType.Bool;
            case LangTokenType.As:
                return ResolveTypeAnnotation(operation.Right);
            default:
                return Unknown;
        }
    }

    private static StaticType InferUnary(LangTokenType op, StaticType operand)
    {
        return op switch
        {
            LangTokenType.Not => StaticType.Bool,
            LangTokenType.Minus or LangTokenType.Plus => operand.IsNumeric ? operand : Unknown,
            LangTokenType.NullIdentityCheck => StaticType.Bool,
            _ => Unknown
        };
    }

    private static StaticType NumericResult(StaticType left, StaticType right)
    {
        if (left.IsUnknown || right.IsUnknown) return Unknown;
        if (left.IsNumeric && right.IsNumeric)
        {
            return StaticType.FromTypeInfo(TypeUnifier.FindLogicalCommonType([left.ToTypeInfo(), right.ToTypeInfo()]));
        }

        if (left.Name == "string" || right.Name == "string") return StaticType.String;
        return Unknown;
    }

    private static StaticType MergeNullish(StaticType left, StaticType right)
    {
        if (left.IsUnknown) return Unknown;
        if (left.IsNull) return right;
        if (!left.IsNullable) return left;
        var nonNullLeft = left.NonNullable();
        return MergeTypes(nonNullLeft, right);
    }

    internal static StaticType MergeTypes(StaticType a, StaticType b)
    {
        if (a.IsUnknown) return b;
        if (b.IsUnknown) return a;
        if (a.IsNull && b.IsNull) return StaticType.Null;
        if (a.IsNull) return b.AsNullable();
        if (b.IsNull) return a.AsNullable();
        if (a.Name.Equals(b.Name, StringComparison.OrdinalIgnoreCase))
        {
            var nullable = a.IsNullable || b.IsNullable;
            if (a.Name.Equals("func", StringComparison.OrdinalIgnoreCase) && a.Arguments.Count == b.Arguments.Count)
            {
                var args = new List<StaticType>();
                for (var i = 0; i < a.Arguments.Count; i++)
                    args.Add(i == a.Arguments.Count - 1 ? MergeTypes(a.Arguments[i], b.Arguments[i]) : a.Arguments[i]);
                return new StaticType("func", args, nullable);
            }

            return new StaticType(a.Name, a.Arguments.Count == 0 ? b.Arguments : a.Arguments, nullable, a.TupleFieldNames);
        }

        if ((a.IsList || a.IsLazy) && (b.IsList || b.IsLazy))
            return new StaticType(a.IsLazy ? "lazy" : "list", [MergeTypes(a.ElementType, b.ElementType)],
                a.IsNullable && b.IsNullable);

        if (a.IsDynamic || b.IsDynamic) return Dynamic;

        // 复用既有 TypeUnifier 的统一合并规则（数值提升、null/联合折叠），不维护第二套合并表。
        var unified = TypeUnifier.FindLogicalCommonType([a.ToTypeInfo(), b.ToTypeInfo()]);
        if (unified is not UnionTypeInfo)
            return StaticType.FromTypeInfo(unified);
        return a.AsNullable();
    }

    private StaticType InferMemberAccess(Operation operation, bool isSafe)
    {
        var receiverExpression = operation.Left;
        var receiverType = receiverExpression is null ? Unknown : InferExpression(receiverExpression);
        var memberName = ExtractMemberName(operation.Right);
        if (memberName is null)
        {
            if (operation.Right is not null) InferExpression(operation.Right);
            return Unknown;
        }

        var receiverName = receiverExpression is LangId rid ? rid.IdName : null;
        var safeReceiver = receiverType.IsDynamic || receiverType.IsUnknown;
        if (!isSafe)
        {
            if (receiverType.IsNullable || receiverType.IsNull)
            {
                var canonical = receiverName is not null ? ResolveCanonical(receiverName) : null;
                var isProvenNull = receiverName is not null && _flow.ProvenNull.Contains(canonical!);
                var message = isProvenNull
                    ? $"对已知可能为空的接收者 '{receiverName ?? "<expr>"}' 进行成员访问 '.{memberName}'，此处确定不会执行"
                    : $"接收者 '{receiverName ?? "<expr>"}' 的类型 {receiverType.DisplayName} 可能为 null，访问成员 '.{memberName}' 可能解引用空值";
                var fix = BuildNullDereferenceFix(operation, receiverExpression!, memberName, receiverName, receiverType);
                Report(StaticDiagnosticCodes.NullDereference, message, operation.Position, "nullability",
                    fix?.Title, fix?.Kind, fix?.Edits, proofError: true);
            }
            else if (receiverType.IsUnknown && !safeReceiver && receiverName is not null)
            {
                ReportUnknownMemberAccess(receiverExpression!, receiverName, operation, memberName);
            }
        }

        var memberType = LookupMemberType(receiverType, memberName, operation.Position, out var memberSource, out var declarationIdentity);
        if (memberType.IsUnknown && receiverType.IsUnknown && receiverName is not null)
        {
            // Unknown receiver: never invent a member type.
            AddEvidence("member", $"{receiverName}.{memberName}", operation.Position, Unknown, TypeEvidenceKind.Unknown,
                SemanticUnknownReason.TargetTypeUnknown,
                $"接收者 '{receiverName}' 类型未知，无法确认成员 '{memberName}'",
                null, null, CurrentScope?.Identity);
            return Unknown;
        }

        if (isSafe)
            memberType = memberType.AsNullable();

        if (!InTrial)
        {
            AddEvidence("member", $"{receiverName ?? receiverType.Name}.{memberName}", operation.Position, memberType,
                memberSource == TypeEvidenceKind.ExplicitAnnotation ? TypeEvidenceKind.ExplicitAnnotation : TypeEvidenceKind.Inferred,
                memberType.IsUnknown ? SemanticUnknownReason.TargetTypeUnknown : SemanticUnknownReason.None,
                memberType.IsUnknown ? $"无法解析成员 '{memberName}'" : "来自类型声明成员",
                declarationIdentity, declarationIdentity, CurrentScope?.Identity);
        }

        return memberType;
    }

    private void ReportUnknownMemberAccess(LangExpression receiverExpression, string receiverName, Operation operation, string memberName)
    {
        _ = operation;
        var variable = LookupVariable(ResolveCanonical(receiverName));
        if (variable is { IsDynamicBoundary: true }) return;
        if (InTrial) return;
        // Only report unknown evidence when the receiver has no usable annotation or inference.
        var nonNull = variable?.Type.IsNullable == true ? variable.Type.NonNullable() : variable?.Type;
        if (nonNull is not null && !nonNull.IsUnknown) return;
        var position = receiverExpression.Position;
        Report(StaticDiagnosticCodes.UnknownEvidence,
            $"成员访问 '.{memberName}' 的类型证据不足：'{receiverName}' 缺少可证明的类型注解或显式动态边界",
            position, "unknown-evidence", proofError: true);
    }

    private StaticQuickFix? BuildNullDereferenceFix(
        Operation operation,
        LangExpression? receiverExpression,
        string memberName,
        string? receiverName,
        StaticType receiverType)
    {
        _ = receiverType;
        if (receiverExpression is null) return null;
        if (receiverExpression is LangId id && id.IdName.StartsWith("<>__o8_compound_", StringComparison.Ordinal)) return null;
        if (operation.Position.Line <= 0 || operation.Position.Column < 0) return null;

        // The parser records the member-access operator position, so replace the single '.'
        // and keep the receiver expression evaluated exactly once.
        var pos = operation.Position;
        var edit = new StaticTextEdit(_uri, pos.Line, pos.Column, pos.Line, pos.Column + 1, "?.");
        var target = receiverName is not null ? $"{receiverName}?.{memberName}" : $"?.{memberName}";
        return new StaticQuickFix(StaticQuickFixKinds.UseSafeAccess,
            $"改用安全访问 '{target}'", [edit],
            "安全访问会保留可空结果并可能改变后续类型，需要重新检查。");
    }

}

internal static class StaticTypeExtensions
{
    extension(StaticType type)
    {
        public StaticType NumericOr(StaticType fallback) =>
            type.IsNumeric ? type : fallback;

        public bool IsGenericParameterLike() =>
            type.Arguments.Count == 0 && (type.Name.Length == 1 ? char.IsUpper(type.Name[0]) : false);

        public string NormalizeEnumName() =>
            type.Name.Contains('.') ? type.Name.Split('.')[0] : type.Name;
    }
}
