using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Statement;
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
                        "lambda", out _, null);
                }

                return AnalyzeLambda(lambda, null, expected, "lambda", out _, null);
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
            case TupleLiteralExpression tuple:
                return InferTupleLiteral(tuple, expected);
            case TernaryExpression ternary:
                InferExpression(ternary.Condition);
                var trueType = InferExpression(ternary.TrueExpression, expected);
                var falseType = InferExpression(ternary.FalseExpression, expected);
                return MergeTypes(trueType, falseType);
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

        if (op == LangTokenType.Dot || op == LangTokenType.QuestionDot)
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

        if (op == LangTokenType.And || op == LangTokenType.Or)
        {
            var leftClone = _flow.Clone();
            ApplyConditionPremise(operation.Left, truthy: op == LangTokenType.And, _flow);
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
        var receiverType = receiverExpression is null ? Unknown : InferExpression(receiverExpression, null);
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

    private static string? ExtractMemberName(LangExpression? expression)
    {
        return expression switch
        {
            LangId id => id.IdName,
            CallExpression call => call.Id.IdName,
            FunctionCallExpression { FunctionExpression: LangId id } => id.IdName,
            GenericInstanceExpression { BaseExpression: LangId id } => id.IdName,
            Operation { Opera: LangTokenType.Dot, Right: LangId id } => id.IdName,
            _ => null
        };
    }

    private StaticType LookupMemberType(
        StaticType receiverType,
        string memberName,
        SourcePosition position,
        out TypeEvidenceKind evidenceKind,
        out string? declarationIdentity)
    {
        evidenceKind = TypeEvidenceKind.Inferred;
        declarationIdentity = null;
        if (receiverType.IsUnknown || receiverType.IsNull)
            return Unknown;
        if (receiverType.IsDynamic)
            return Dynamic;

        if (receiverType.IsNullable)
        {
            // Member lookup on nullable receiver uses non-null base but keeps nullability for safe access;
            // caller decides nullability, so preserve base type only.
            receiverType = receiverType.NonNullable();
        }

        if (Classes.TryGetValue(receiverType.Name, out var classDecl))
        {
            if (classDecl.Fields.TryGetValue(memberName, out var field))
            {
                evidenceKind = field.Type.IsUnknown ? TypeEvidenceKind.Unknown : TypeEvidenceKind.Declaration;
                declarationIdentity = $"{classDecl.Uri}#{classDecl.Name}.{field.Name}";
                return field.Type;
            }

            if (classDecl.IsRecord && classDecl.RecordFields.Any(f => f.Name == memberName))
            {
                var rf = classDecl.RecordFields.First(f => f.Name == memberName);
                evidenceKind = TypeEvidenceKind.Declaration;
                declarationIdentity = $"{classDecl.Uri}#{classDecl.Name}.{rf.Name}";
                return StaticType.Parse(rf.Type);
            }

            FunctionDecl? method = classDecl.Methods.FirstOrDefault(m => m.Name == memberName);
            if (method is null && Functions.TryGetValue(memberName, out var methods))
                method = methods.FirstOrDefault(m => m.MethodOwner == classDecl.Name);
            if (method is not null)
            {
                var parameters = method.ParameterTypes.ToList();
                var returnType = method.ReturnType.IsUnknown ? Unknown : method.ReturnType;
                var funcArgs = new List<StaticType>(parameters) { returnType };
                evidenceKind = method.ReturnAnnotation is null ? TypeEvidenceKind.Inferred : TypeEvidenceKind.Declaration;
                declarationIdentity = method.Identity;
                return new StaticType("func", funcArgs);
            }

            if (memberName.StartsWith("get_", StringComparison.Ordinal))
                return LookupMemberType(receiverType, memberName[4..], position, out evidenceKind, out declarationIdentity);

            return Unknown;
        }

        if (Enums.TryGetValue(receiverType.Name, out var enumDecl))
        {
            if (enumDecl.Members.Any(m => m.Name == memberName))
            {
                evidenceKind = TypeEvidenceKind.Declaration;
                declarationIdentity = $"{enumDecl.Identity}.{memberName}";
                return new StaticType(enumDecl.Name);
            }

            return new StaticType(receiverType.Name);
        }

        if (receiverType.Name.Contains('.'))
        {
            var parts = receiverType.Name.Split('.', 2);
            if (Enums.TryGetValue(parts[0], out var qualifiedEnum))
            {
                if (qualifiedEnum.Members.Any(m => m.Name == parts[1] || m.Name == memberName))
                {
                    evidenceKind = TypeEvidenceKind.Declaration;
                    declarationIdentity = $"{qualifiedEnum.Identity}.{memberName}";
                    return new StaticType(qualifiedEnum.Name);
                }

                return new StaticType(receiverType.Name);
            }
        }

        if (receiverType.IsList || receiverType.IsLazy || receiverType.IsDict || receiverType.IsTuple ||
            receiverType.IsTask || receiverType.IsFunc || receiverType.IsPrimitive || receiverType.Name == "string")
        {
            var builtin = LookupBuiltinMember(receiverType, memberName);
            if (builtin is not null)
            {
                evidenceKind = TypeEvidenceKind.Declaration;
                return builtin;
            }
        }

        return Unknown;
    }

    private StaticType? LookupBuiltinMember(StaticType receiverType, string memberName)
    {
        if (receiverType.IsNullable) return null;
        if (!RuntimeSemanticBridge.TryResolveInstanceMethod(receiverType, memberName, [], null,
                out var returnType, out _))
            return null;
        return returnType.IsUnknown ? new StaticType("func") : returnType;
    }

    // ------------------------------------------------------------------
    // Calls
    // ------------------------------------------------------------------
    private StaticType InferCallExpression(FunctionCallExpression call, StaticType? expected)
    {
        var functionExpr = call.FunctionExpression;
        switch (functionExpr)
        {
            case LangId id:
                return ResolveCall(id.IdName, call.Arguments, call.NamedArguments, call.Position, null, expected,
                    explicitTypeArgs: null, callExpression: call);
            case Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot } dot:
                return ResolveMemberCall(dot, call.Arguments, call.NamedArguments, call.Position, expected,
                    explicitTypeArgs: null);
            case GenericInstanceExpression generic:
                return InferGenericInstance(generic, expected);
            default:
                var calleeType = InferExpression(functionExpr, null);
                var argTypes = call.Arguments.Select(a => InferExpression(a)).ToList();
                return calleeType.IsFunc ? calleeType.FunctionReturn : Unknown;
        }
    }

    private StaticType InferGenericInstance(GenericInstanceExpression generic, StaticType? expected)
    {
        var explicitTypes = generic.TypeArguments.Select(t => StaticType.Parse(t)).ToList();
        if (generic.BaseExpression is Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot } dot)
        {
            if (generic.IsFunctionCall)
                return ResolveMemberCall(dot, generic.CallArguments ?? [], generic.NamedArgs ?? [], generic.Position,
                    expected, explicitTypes);
            return LookupMemberType(InferExpression(dot.Left!), ExtractMemberName(dot.Right) ?? string.Empty,
                generic.Position, out _, out _);
        }

        if (generic.BaseExpression is LangId id)
        {
            if (generic.IsFunctionCall)
                return ResolveCall(id.IdName, generic.CallArguments ?? [], generic.NamedArgs ?? [], generic.Position,
                    null, expected, explicitTypes, callExpression: generic);
            if (Classes.TryGetValue(id.IdName, out var classDecl) && generic.TypeArguments.Count > 0)
                return new StaticType(classDecl.Name, generic.TypeArguments.Select(t => StaticType.Parse(t)).ToList());
            if (Functions.TryGetValue(id.IdName, out var funcs))
            {
                var fn = funcs.FirstOrDefault();
                if (fn is not null && fn.GenericParameters.Count == explicitTypes.Count)
                {
                    var map = new Dictionary<string, StaticType>(StringComparer.Ordinal);
                    for (var i = 0; i < explicitTypes.Count; i++) map[fn.GenericParameters[i]] = explicitTypes[i];
                    return fn.ReturnType.Substitute(map);
                }
            }
        }

        if (generic.BaseExpression is LangId id2 && Functions.TryGetValue(id2.IdName, out var funcs2) &&
            funcs2.Count > 0)
        {
            var fn2 = funcs2[0];
            var map2 = new Dictionary<string, StaticType>(StringComparer.Ordinal);
            for (var i = 0; i < Math.Min(explicitTypes.Count, fn2.GenericParameters.Count); i++)
                map2[fn2.GenericParameters[i]] = explicitTypes[i];
            return fn2.ReturnType.Substitute(map2);
        }

        return Unknown;
    }

    private StaticType ResolveMemberCall(
        Operation dot,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        StaticType? expected,
        IReadOnlyList<StaticType>? explicitTypeArgs)
    {
        var receiverType = dot.Left is null ? Unknown : InferExpression(dot.Left);
        var memberName = ExtractMemberName(dot.Right);
        if (memberName is null)
        {
            foreach (var arg in arguments) InferExpression(arg);
            return Unknown;
        }

        // Handle nested member call shape: a.b(args) where right is CallExpression/FunctionCallExpression/GenericInstance.
        if (dot.Right is CallExpression or FunctionCallExpression or GenericInstanceExpression)
        {
            // Receiver type already evaluated; analyze the call with receiver context.
        }

        var isSafe = dot.Opera == LangTokenType.QuestionDot;
        if (!isSafe)
        {
            CheckReceiverNullability(dot, receiverType, memberName);
        }

        return ResolveMethodCall(receiverType, memberName, dot.Left, arguments, namedArguments, position, expected,
            explicitTypeArgs, isSafe);
    }

    private void CheckReceiverNullability(Operation dot, StaticType receiverType, string memberName)
    {
        if (receiverType.IsUnknown || receiverType.IsDynamic) return;
        if (!receiverType.IsNullable && !receiverType.IsNull) return;
        var receiverName = dot.Left is LangId id ? id.IdName : null;
        var canonical = receiverName is not null ? ResolveCanonical(receiverName) : null;
        var provenNull = canonical is not null && _flow.ProvenNull.Contains(canonical);
        if (canonical is not null && _flow.ProvenNonNull.Contains(canonical)) return;
        var message = provenNull
            ? $"对可能为空的接收者 '{receiverName}' 调用 '.{memberName}()'"
            : $"接收者 '{receiverName ?? receiverType.Name}' 的类型 {receiverType.DisplayName} 可能为 null，调用 '.{memberName}()' 可能解引用空值";
        Report(StaticDiagnosticCodes.NullDereference, message, dot.Position, "nullability", proofError: true);
    }

    private StaticType ResolveMethodCall(
        StaticType receiverType,
        string methodName,
        LangExpression? receiverExpression,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        StaticType? expected,
        IReadOnlyList<StaticType>? explicitTypeArgs,
        bool isSafe)
    {
        var receiverName = receiverExpression is LangId rid ? rid.IdName : null;
        if (receiverType.IsUnknown || receiverType.IsNull)
        {
            foreach (var arg in arguments)
            {
                if (arg is not LambdaExpression) InferExpression(arg);
            }

            if (receiverType.IsUnknown && receiverName is not null)
                AddEvidence("call", $"{receiverName}.{methodName}", position, Unknown, TypeEvidenceKind.Unknown,
                    SemanticUnknownReason.TargetTypeUnknown, $"接收者 '{receiverName}' 类型未知，无法解析方法 '{methodName}'",
                    null, null, CurrentScope?.Identity);
            return Unknown;
        }

        if (receiverType.IsDynamic)
        {
            foreach (var arg in arguments)
            {
                if (arg is not LambdaExpression) InferExpression(arg);
            }

            AddEvidence("call", $"{receiverName ?? "dynamic"}.{methodName}", position, Dynamic,
                TypeEvidenceKind.Unknown, SemanticUnknownReason.DynamicType,
                "显式动态边界上的调用保留运行时分派", null, null, CurrentScope?.Identity);
            return Dynamic;
        }

        var baseType = receiverType.IsNullable ? receiverType.NonNullable() : receiverType;

        // Class methods
        if (Classes.TryGetValue(baseType.Name, out var classDecl))
        {
            FunctionDecl? method = null;
            if (Functions.TryGetValue(methodName, out var all))
                method = all.FirstOrDefault(m => m.MethodOwner == classDecl.Name);
            method ??= classDecl.Methods.FirstOrDefault(m => m.Name == methodName);
            if (method is not null)
            {
                var result = InvokeUserFunction(method, arguments, namedArguments, position, expected,
                    explicitTypeArgs, receiverType, methodName, out _);
                return isSafe ? result.AsNullable() : result;
            }

            // Record getter call shape: get_name / set_name
            if (methodName.StartsWith("get_", StringComparison.Ordinal) && classDecl.Fields.TryGetValue(methodName[4..], out var gfield))
                return isSafe ? gfield.Type.AsNullable() : gfield.Type;
            if (methodName.StartsWith("set_", StringComparison.Ordinal))
            {
                foreach (var arg in arguments) InferExpression(arg);
                return StaticType.Void;
            }

            foreach (var arg in arguments)
            {
                if (arg is not LambdaExpression) InferExpression(arg);
            }

            if (methodName == "ToString") return StaticType.String;
            if (methodName == "Equals") return StaticType.Bool;
            AddEvidence("call", $"{baseType.Name}.{methodName}", position, Unknown, TypeEvidenceKind.Unknown,
                SemanticUnknownReason.NoBinding, $"类 '{baseType.Name}' 上未找到方法 '{methodName}'",
                null, null, CurrentScope?.Identity);
            return Unknown;
        }

        // Enum/qualified member call
        if (Enums.ContainsKey(baseType.Name) || baseType.Name.Contains('.'))
        {
            foreach (var arg in arguments)
            {
                if (arg is not LambdaExpression) InferExpression(arg);
            }

            return baseType;
        }

        // Built-in collection and primitive methods.
        if (baseType.IsList || baseType.IsLazy || baseType.IsDict)
            return ResolveCollectionMethod(baseType, methodName, arguments, namedArguments, position, expected,
                receiverName);

        if (baseType.Name == "string")
            return ResolveBuiltinScalarMethod(baseType, methodName, arguments, namedArguments, position, expected);

        if (baseType.IsTask)
        {
            foreach (var arg in arguments)
            {
                if (arg is not LambdaExpression) InferExpression(arg);
            }

            return methodName.ToLowerInvariant() switch
            {
                "wait" => StaticType.Void,
                "result" => baseType.ElementType,
                _ => Unknown
            };
        }

        if (baseType.IsTuple)
        {
            var field = baseType.FindTupleField(methodName);
            if (field is not null) return field;
        }

        foreach (var arg in arguments)
        {
            if (arg is not LambdaExpression) InferExpression(arg);
        }

        AddEvidence("call", $"{baseType.Name}.{methodName}", position, Unknown, TypeEvidenceKind.Unknown,
            SemanticUnknownReason.NoBinding, $"类型 '{baseType.DisplayName}' 上未找到方法 '{methodName}'",
            null, null, CurrentScope?.Identity);
        return Unknown;
    }

    private StaticType ResolveCollectionMethod(
        StaticType receiverType,
        string methodName,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        StaticType? expected,
        string? receiverName)
    {
        var lower = methodName.ToLowerInvariant();
        var element = receiverType.IsDict ? receiverType.ValueType : receiverType.ElementType;
        StaticType? lambdaReturnType = null;
        var lambdaArg = arguments.FirstOrDefault(a => a is LambdaExpression);
        if (lambdaArg is LambdaExpression lambda)
        {
            var expectedLambda = lower switch
            {
                "where" or "filter" or "any" or "all" or "exists" or "find" or "findall" or "count" =>
                    new[] { element, StaticType.Bool },
                "select" or "map" or "project" => new[] { element, expected is { IsList: true } ? expected.ElementType : Unknown },
                "orderby" or "orderbydescending" or "thenby" or "thenbydescending" or "groupby" or "sortby" =>
                    new[] { element, Unknown },
                "selectmany" or "flatmap" => new[] { element, new StaticType("lazy", [Unknown]) },
                "foreach" or "each" => new[] { element, StaticType.Void },
                _ => new[] { element, Unknown }
            };
            var lambdaResult = AnalyzeLambda(lambda, [expectedLambda[0]], expectedLambda[1], $"集合方法 {methodName} 回调",
                out var declaredReturn, receiverName, methodName);
            if (lambdaResult.IsUnknown && !declaredReturn.IsUnknown) lambdaResult = declaredReturn;
            lambdaReturnType = lambdaResult.IsFunc ? lambdaResult.FunctionReturn : lambdaResult;

            if ((lower is "where" or "filter" or "any" or "all" or "exists" or "find" or "findall") &&
                lambdaReturnType.IsUnknown is false && !lambdaReturnType.IsVoid)
            {
                if (!StaticType.IsAssignableTo(lambdaReturnType, StaticType.Bool, out var reason))
                {
                    Report(StaticDiagnosticCodes.TypeMismatch,
                        $"方法 {methodName} 的谓词返回类型应为 bool，但推断为 {lambdaReturnType.DisplayName}（{reason}）",
                        lambda.Position, "call-context", proofError: true,
                        related: [MakeRelated(position, $"调用位置 {methodName}")]);
                }
            }
        }
        else
        {
            foreach (var arg in arguments)
            {
                if (arg is not LambdaExpression) InferExpression(arg);
            }
        }

        foreach (var named in namedArguments)
            InferExpression(named.Value);

        StaticType? projectedElement = null;
        if (lambdaReturnType is { IsUnknown: false, IsVoid: false } && !lambdaReturnType.IsFunc &&
            !lambdaReturnType.Name.Equals("bool", StringComparison.OrdinalIgnoreCase))
        {
            projectedElement = lambdaReturnType.IsList || lambdaReturnType.IsLazy
                ? lambdaReturnType.ElementType
                : lambdaReturnType;
        }

        if (!RuntimeSemanticBridge.TryResolveInstanceMethod(receiverType, methodName, arguments,
                projectedElement, out var result, out var providerName))
        {
            if (!InTrial)
            {
                AddEvidence("call", $"{receiverType.DisplayName}.{methodName}", position, Unknown,
                    TypeEvidenceKind.Unknown, SemanticUnknownReason.NoBinding,
                    $"类型 '{receiverType.DisplayName}' 上未找到实例方法 '{methodName}'",
                    null, null, CurrentScope?.Identity);
            }

            return Unknown;
        }

        if (!result.IsUnknown && !InTrial && providerName is not null)
        {
            AddEvidence("call", $"{receiverType.DisplayName}.{methodName}", position, result,
                TypeEvidenceKind.Inferred, SemanticUnknownReason.None,
                $"返回类型来自运行时实例方法注册表 {providerName}",
                null, null, CurrentScope?.Identity);
        }

        if (result.IsUnknown && !InTrial)
        {
            AddEvidence("call", $"{receiverType.DisplayName}.{methodName}", position, Unknown,
                TypeEvidenceKind.Unknown, SemanticUnknownReason.TargetTypeUnknown,
                $"集合/序列方法 '{methodName}' 的返回类型无法从当前证据确定",
                null, null, CurrentScope?.Identity);
        }

        return result;
    }

    private StaticType ResolveBuiltinScalarMethod(
        StaticType receiverType,
        string methodName,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        StaticType? expected)
    {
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
                    ? AnalyzeLambda(lambda, null, expectedField, "构造函数实参", out _, null, null)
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
            foreach (var arg in arguments)
            {
                if (arg is not LambdaExpression) InferExpression(arg);
            }

            if (type.IsFunc)
            {
                WithdrawClosureWrites(ResolveCanonical(name));
                var expectedParams = type.FunctionParameters;
                for (var i = 0; i < arguments.Count && i < expectedParams.Count; i++)
                {
                    if (arguments[i] is LambdaExpression nested)
                        AnalyzeLambda(nested, null, expectedParams[i], "函数类型实参", out _, null, null);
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

    private bool TryResolveBuiltinFunction(
        string name,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        StaticType? expected,
        out StaticType returnType)
    {
        returnType = Unknown;
        if (!RuntimeSemanticBridge.HasGlobalFunction(name)) return false;
        foreach (var arg in arguments)
        {
            if (arg is LambdaExpression lambda)
                AnalyzeLambda(lambda, null, null, $"内置函数 {name} 实参", out _, null, null);
            else
                InferExpression(arg);
        }

        foreach (var named in namedArguments) InferExpression(named.Value);
        returnType = RuntimeSemanticBridge.ResolveGlobalReturnType(name, arguments);
        return true;
    }

    private StaticType InvokeOverloads(
        string name,
        List<FunctionDecl> candidates,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        StaticType? expected,
        IReadOnlyList<StaticType>? explicitTypeArgs,
        StaticType? receiverType,
        LangExpression? callExpression)
    {
        if (_callDepth > 24)
        {
            Report(StaticDiagnosticCodes.RecursiveInference,
                $"调用 '{name}' 的推断深度超过上限，保留未知识别结果", position, "inference", proofError: false);
            return Unknown;
        }

        var nonLambdaArgTypes = new StaticType?[arguments.Count];
        for (var i = 0; i < arguments.Count; i++)
        {
            if (arguments[i] is LambdaExpression) continue;
            nonLambdaArgTypes[i] = InferExpression(arguments[i]);
        }

        var namedTypes = new Dictionary<string, StaticType>(StringComparer.Ordinal);
        foreach (var named in namedArguments)
        {
            if (named.Value is LambdaExpression) continue;
            namedTypes[named.Name] = InferExpression(named.Value);
        }

        var sharedArgumentTypes = CollectSharedCallConstraints(name, arguments, nonLambdaArgTypes);
        var candidateInfos = new List<StaticCallCandidateInfo>();
        var viable = new List<(FunctionDecl Fn, Dictionary<string, StaticType> Map, StaticType ReturnType, bool TrialValid, string Reason)>();

        foreach (var candidate in candidates)
        {
            var map = new Dictionary<string, StaticType>(StringComparer.Ordinal);
            if (explicitTypeArgs is not null)
            {
                for (var i = 0; i < Math.Min(explicitTypeArgs.Count, candidate.GenericParameters.Count); i++)
                    map[candidate.GenericParameters[i]] = explicitTypeArgs[i];
            }

            var match = MatchCandidateArguments(candidate, arguments, namedArguments, nonLambdaArgTypes, namedTypes, map,
                receiverType, expected, sharedArgumentTypes);
            if (!match.Valid)
            {
                candidateInfos.Add(MakeCandidateInfo(candidate, false, SemanticCandidateStatus.Rejected, match.Reason, match.ReturnType));
                continue;
            }

            // Trial lambda analysis for candidates that still need disambiguation or return inference.
            var trial = TrialCandidate(candidate, arguments, namedArguments, match.Map, receiverType, map, expected);
            if (!trial.Valid)
            {
                candidateInfos.Add(MakeCandidateInfo(candidate, false, SemanticCandidateStatus.Rejected, trial.Reason, trial.ReturnType));
                continue;
            }

            viable.Add((candidate, match.Map, trial.ReturnType, true, trial.Reason));
            candidateInfos.Add(MakeCandidateInfo(candidate, false, SemanticCandidateStatus.Selected, "参数与返回约束匹配", trial.ReturnType));
        }

        if (viable.Count == 0)
        {
            var details = candidateInfos.Count > 0 ? candidateInfos : null;
            if (!InTrial)
            {
                var reasonText = candidateInfos.Count > 0
                    ? string.Join("；", candidateInfos.Select(c => c.Reason))
                    : "没有匹配的重载";
                Report(StaticDiagnosticCodes.TypeMismatch,
                    $"调用 '{name}' 没有可行的重载候选：{reasonText}",
                    position, "overload", proofError: true);
                AddEvidence("call", name, position, Unknown, TypeEvidenceKind.Unknown,
                    SemanticUnknownReason.AmbiguousBinding,
                    $"调用 '{name}' 没有可行的重载候选", null, null, CurrentScope?.Identity, details);
                _calls.AddRange(candidateInfos);
            }

            return Unknown;
        }

        if (viable.Count > 1)
        {
            var ambiguous = candidateInfos.Select(c => c with { Selected = false, Status = "Ambiguous", Reason = "多个候选同分" }).ToList();
            if (!InTrial)
            {
                Report(StaticDiagnosticCodes.AmbiguousCall,
                    $"调用 '{name}' 存在 {viable.Count} 个同分候选，缺少进一步类型证据以确定唯一重载：{string.Join("、", viable.Select(v => v.Fn.Identity))}",
                    position, "overload", proofError: true,
                    related: viable.Select(v => new StaticRelatedLocation(v.Fn.Uri, Math.Max(1, v.Fn.Position.Line),
                        Math.Max(0, v.Fn.Position.Column), Math.Max(1, v.Fn.Position.Line),
                        Math.Max(0, v.Fn.Position.Column), $"候选 {v.Fn.Name}/{v.Fn.Parameters.Count}")).ToArray());
                _calls.AddRange(ambiguous);
                AddEvidence("call", name, position, Unknown, TypeEvidenceKind.Unknown,
                    SemanticUnknownReason.AmbiguousBinding,
                    $"重载候选同分，无法唯一确定 '{name}' 的返回类型，保留未知而不污染候选",
                    null, null, CurrentScope?.Identity, ambiguous);
            }

            return Unknown;
        }

        var selected = viable[0];
        var finalMap = BuildFullMap(selected.Fn, arguments, namedArguments, selected.Map, receiverType);
        var (result, finalReason, finalCandidates) = InvokeSelectedFunction(selected.Fn, arguments, namedArguments,
            position, expected, finalMap, receiverType, name, candidateInfos, recordEvidence: !InTrial);
        AddEvidence("call-result", name, position, result,
            result.IsUnknown ? TypeEvidenceKind.Unknown : TypeEvidenceKind.Inferred,
            result.IsUnknown ? SemanticUnknownReason.TargetTypeUnknown : SemanticUnknownReason.None,
            finalReason, selected.Fn.Identity, selected.Fn.Identity, CurrentScope?.Identity, finalCandidates);
        return result;
    }

    private Dictionary<string, StaticType> BuildFullMap(
        FunctionDecl candidate,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        Dictionary<string, StaticType> partialMap,
        StaticType? receiverType)
    {
        var map = new Dictionary<string, StaticType>(partialMap, StringComparer.Ordinal);
        var namedByParam = new Dictionary<string, LangExpression>(StringComparer.Ordinal);
        foreach (var named in namedArguments) namedByParam[named.Name] = named.Value;
        for (var i = 0; i < candidate.Parameters.Count; i++)
        {
            var param = candidate.Parameters[i];
            var pattern = StaticType.Parse(param.AssumptionType);
            LangExpression? actualExpr = null;
            if (i < arguments.Count)
            {
                actualExpr = arguments[i];
            }
            else if (namedByParam.TryGetValue(param.IdName, out var namedExpr))
            {
                actualExpr = namedExpr;
            }
            else if (i == 0 && receiverType is not null && candidate.MethodOwner is not null)
            {
                actualExpr = null;
            }

            if (actualExpr is LambdaExpression lambda)
            {
                var expectedParam = DeriveLambdaExpectedParameter(pattern, map);
                var expectedRet = DeriveLambdaExpectedReturn(pattern, map);
                _trialDepth++;
                StaticType lambdaType;
                try
                {
                    lambdaType = AnalyzeLambda(lambda, expectedParam is null ? null : [expectedParam], expectedRet,
                        $"调用 {candidate.Name} 的实参 {param.IdName}", out _, null, null);
                }
                finally
                {
                    _trialDepth--;
                }

                if (!pattern.IsUnknown)
                    Unify(pattern, lambdaType, map);
            }
        }

        return map;
    }

    private static StaticType? DeriveLambdaExpectedParameter(StaticType pattern, Dictionary<string, StaticType> map)
    {
        var substituted = pattern.Substitute(map);
        if (substituted.IsFunc && substituted.FunctionParameters.Count > 0)
        {
            var parameter = substituted.FunctionParameters[0];
            return HasUnresolvedGenericParameter(parameter, map) ? null : parameter;
        }
        if (pattern.IsUnknown)
            return null;
        return substituted.IsUnknown || HasUnresolvedGenericParameter(substituted, map) ? null : substituted;
    }

    private static StaticType? DeriveLambdaExpectedReturn(StaticType pattern, Dictionary<string, StaticType> map)
    {
        var substituted = pattern.Substitute(map);
        if (substituted.IsFunc && substituted.FunctionReturn is { IsUnknown: false } ret)
            return HasUnresolvedGenericParameter(ret, map) ? null : ret;
        return null;
    }

    private static bool HasUnresolvedGenericParameter(StaticType type)
    {
        if (type.IsUnknown || type.IsDynamic) return false;
        if (type.Arguments.Count == 0) return IsGenericParameter(type);
        return type.Arguments.Any(HasUnresolvedGenericParameter);
    }

    private static bool HasUnresolvedGenericParameter(StaticType type, IReadOnlyDictionary<string, StaticType> map)
    {
        if (type.IsUnknown || type.IsDynamic) return false;
        if (type.Arguments.Count == 0)
            return IsGenericParameter(type) && !BoundGenericNames(map).Contains(type.Name);
        return type.Arguments.Any(arg => HasUnresolvedGenericParameter(arg, map));
    }

    private static HashSet<string> BoundGenericNames(IReadOnlyDictionary<string, StaticType> map)
    {
        var names = new HashSet<string>(map.Keys, StringComparer.Ordinal);
        foreach (var value in map.Values)
            CollectGenericNames(value, names);
        return names;
    }

    private static void CollectGenericNames(StaticType type, HashSet<string> names)
    {
        if (type.Arguments.Count == 0)
        {
            if (IsGenericParameter(type)) names.Add(type.Name);
            return;
        }

        foreach (var argument in type.Arguments)
            CollectGenericNames(argument, names);
    }

    private StaticType InvokeUserFunction(
        FunctionDecl fn,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        StaticType? expected,
        IReadOnlyList<StaticType>? explicitTypeArgs,
        StaticType? receiverType,
        string? callName,
        out string reason)
    {
        reason = string.Empty;
        var map = new Dictionary<string, StaticType>(StringComparer.Ordinal);
        if (explicitTypeArgs is not null)
        {
            for (var i = 0; i < Math.Min(explicitTypeArgs.Count, fn.GenericParameters.Count); i++)
                map[fn.GenericParameters[i]] = explicitTypeArgs[i];
        }

        var nonLambdaArgTypes = new StaticType?[arguments.Count];
        for (var i = 0; i < arguments.Count; i++)
        {
            if (arguments[i] is LambdaExpression) continue;
            nonLambdaArgTypes[i] = InferExpression(arguments[i]);
        }

        var namedTypes = new Dictionary<string, StaticType>(StringComparer.Ordinal);
        foreach (var named in namedArguments)
        {
            if (named.Value is LambdaExpression) continue;
            namedTypes[named.Name] = InferExpression(named.Value);
        }

        var sharedArgumentTypes = CollectSharedCallConstraints(callName ?? fn.Name, arguments, nonLambdaArgTypes);
        var match = MatchCandidateArguments(fn, arguments, namedArguments, nonLambdaArgTypes, namedTypes, map,
            receiverType, expected, sharedArgumentTypes);
        if (!match.Valid)
        {
            Report(StaticDiagnosticCodes.TypeMismatch, $"调用 '{callName ?? fn.Name}' 的参数不匹配：{match.Reason}",
                position, "call-context", proofError: true,
                related: [MakeRelated(fn.Position, $"声明位置 {fn.Name}")]);
            reason = match.Reason;
            return Unknown;
        }

        var (result, finalReason, _) = InvokeSelectedFunction(fn, arguments, namedArguments, position, expected,
            BuildFullMap(fn, arguments, namedArguments, match.Map, receiverType), receiverType, callName ?? fn.Name,
            null, recordEvidence: !InTrial);
        reason = finalReason;
        return result;
    }

    private (bool Valid, string Reason, StaticType ReturnType, Dictionary<string, StaticType> Map) MatchCandidateArguments(
        FunctionDecl candidate,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        StaticType?[] nonLambdaArgTypes,
        Dictionary<string, StaticType> namedTypes,
        Dictionary<string, StaticType> map,
        StaticType? receiverType,
        StaticType? expected = null,
        IReadOnlyDictionary<int, StaticType>? sharedArgumentTypes = null)
    {
        var namedByName = namedArguments.GroupBy(n => n.Name).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var positionalCount = arguments.Count;
        var hasParams = candidate.Parameters.Count > 0 && candidate.Parameters[^1].IsParams;
        var required = candidate.Parameters.Count(p => p.DefaultValue is null && !p.IsParams);
        var providedCount = positionalCount + namedArguments.Count;
        if (providedCount < required || (!hasParams && providedCount > candidate.Parameters.Count))
            return (false, $"实参数量 {providedCount} 与形参数量 {candidate.Parameters.Count} 不匹配", Unknown, map);

        var usedParams = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < candidate.Parameters.Count; i++)
        {
            var param = candidate.Parameters[i];
            var pattern = StaticType.Parse(param.AssumptionType);
            if (param.IsParams)
            {
                var elemPat = pattern.IsList || pattern.IsLazy ? pattern.ElementType : pattern;
                for (var j = i; j < positionalCount; j++)
                {
                    var actual = nonLambdaArgTypes[j];
                    if (actual is null) continue; // lambda
                    if (!UnifyOrCheck(elemPat, actual, map, out var r))
                        return (false, $"参数 '{param.IdName}'：{r}", Unknown, map);
                }

                continue;
            }

            LangExpression? expr = null;
            StaticType? actualType = null;
            var bound = false;
            if (i < positionalCount)
            {
                expr = arguments[i];
                actualType = nonLambdaArgTypes[i];
                usedParams.Add(param.IdName);
                bound = true;
            }
            else if (namedByName.TryGetValue(param.IdName, out var named))
            {
                expr = named.Value;
                namedTypes.TryGetValue(param.IdName, out actualType);
                usedParams.Add(param.IdName);
                bound = true;
            }
            else if (i == 0 && candidate.MethodOwner is not null && receiverType is not null)
            {
                actualType = receiverType.IsNullable ? receiverType.NonNullable() : receiverType;
                bound = true;
            }

            if (!bound)
            {
                if (param.DefaultValue is null && !(i == 0 && candidate.MethodOwner is not null))
                    return (false, $"缺少参数 '{param.IdName}'", Unknown, map);
                continue;
            }

            if (expr is LambdaExpression) continue; // handled after expected types are threaded
            if ((actualType is null || actualType.IsUnknown) &&
                sharedArgumentTypes is not null && sharedArgumentTypes.TryGetValue(i, out var solvedArgument))
            {
                actualType = solvedArgument;
            }
            if (actualType is null || actualType.IsUnknown) continue;

            if (!pattern.IsUnknown)
            {
                if (IsGenericParameter(pattern) && !map.ContainsKey(pattern.Name) &&
                    sharedArgumentTypes is not null && sharedArgumentTypes.TryGetValue(i, out var sharedForGeneric))
                {
                    map[pattern.Name] = sharedForGeneric;
                }
                if (pattern.IsFunc && actualType.IsFunc)
                {
                    if (!UnifyOrCheck(pattern, actualType, map, out var funcReason))
                        return (false, $"参数 '{param.IdName}'：{funcReason}", Unknown, map);
                }
                else if (!UnifyOrCheck(pattern, actualType, map, out var reason))
                {
                    return (false, $"参数 '{param.IdName}' 期望 {pattern.Substitute(map).DisplayName}，实参为 {actualType.DisplayName}：{reason}", Unknown, map);
                }
            }
        }

        // Unmatched named arguments.
        foreach (var named in namedArguments)
        {
            if (!candidate.Parameters.Any(p => p.IdName == named.Name))
                return (false, $"未知命名参数 '{named.Name}'", Unknown, map);
        }

        // Reverse constraint from return annotation to expected type.
        if (expected is { IsUnknown: false } && !string.IsNullOrWhiteSpace(candidate.ReturnAnnotation))
        {
            var returnPattern = candidate.ReturnType;
            if (!returnPattern.IsUnknown && !returnPattern.IsDynamic)
                Unify(returnPattern, expected, map);
        }

        return (true, "匹配", StaticType.Unknown, map);
    }

    private bool UnifyOrCheck(StaticType pattern, StaticType actual, Dictionary<string, StaticType> map, out string reason)
    {
        reason = string.Empty;
        if (pattern.IsUnknown || pattern.IsDynamic || actual.IsUnknown || actual.IsDynamic)
            return true;

        if (IsGenericParameter(pattern))
        {
            if (map.TryGetValue(pattern.Name, out var existing))
            {
                if (existing.IsUnknown) { map[pattern.Name] = actual; return true; }
                if (existing.IsNull && !actual.IsNull) { map[pattern.Name] = actual; return true; }
                if (actual.IsNull) return true;
                if (existing.Name.Equals(actual.Name, StringComparison.OrdinalIgnoreCase))
                {
                    if (actual.IsNullable && !existing.IsNullable)
                        map[pattern.Name] = existing.AsNullable();
                    return true;
                }

                // 先用既有 TypeConstraintSolver 求解同一泛型参数的合并约束。
                if (TrySolveFlatGenericConflict(pattern.Name, existing, actual, out var solved))
                {
                    map[pattern.Name] = actual.IsNullable ? solved.AsNullable() : solved;
                    return true;
                }

                // 再复用既有 GenericTypeInference 的模式匹配规则处理嵌套/数值提升约束。
                var genericMap = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal)
                {
                    [pattern.Name] = existing.ToTypeInfo()
                };
                if (_genericInference.TryMatchTypePattern(pattern.Name, actual.ToTypeInfo(), genericMap, out var patternReason))
                {
                    map[pattern.Name] = StaticType.FromTypeInfo(genericMap[pattern.Name]);
                    return true;
                }

                if (StaticType.IsAssignableTo(actual, existing, out _) ||
                    StaticType.IsAssignableTo(existing, actual, out _))
                {
                    if (actual.IsNullable && !existing.IsNullable)
                        map[pattern.Name] = existing.AsNullable();
                    return true;
                }

                reason = $"泛型参数 {pattern.Name} 同时被约束为 {existing.DisplayName} 与 {actual.DisplayName}（{patternReason}）";
                return false;
            }

            map[pattern.Name] = actual;
            return true;
        }

        if (pattern.IsFunc && actual.IsFunc)
        {
            if (pattern.Arguments.Count != actual.Arguments.Count)
            {
                reason = $"函数签名参数数量不一致（{pattern.DisplayName} 与 {actual.DisplayName}）";
                return false;
            }

            for (var i = 0; i < pattern.Arguments.Count; i++)
            {
                if (!UnifyOrCheck(pattern.Arguments[i], actual.Arguments[i], map, out reason))
                    return false;
            }

            return true;
        }

        if (pattern.IsNullable && !actual.IsNullable && !actual.IsNull)
        {
            // Nullable target accepts non-null source; compare inner.
            pattern = pattern.NonNullable();
        }

        if (actual.IsNullable && !pattern.IsNullable && !actual.IsNull && !IsGenericParameter(pattern))
        {
            reason = $"可空类型 {actual.DisplayName} 不能赋给非可空类型 {pattern.DisplayName}";
            return false;
        }

        if (!pattern.Name.Equals(actual.Name, StringComparison.OrdinalIgnoreCase))
        {
            if (pattern.Name == "double" && actual.Name == "int") return true;
            if (pattern.Name is "list" or "lazy" && actual.Name is "list" or "lazy")
            {
                if (pattern.Arguments.Count > 0 && actual.Arguments.Count > 0)
                    return UnifyOrCheck(pattern.ElementType, actual.ElementType, map, out reason);
                return true;
            }

            // Named type vs dynamic/object already handled above.
            reason = $"类型不匹配：{actual.DisplayName} 无法赋给 {pattern.DisplayName}";
            return false;
        }

        if (pattern.Arguments.Count != actual.Arguments.Count)
        {
            reason = $"泛型实参数量不一致：{actual.DisplayName} 无法赋给 {pattern.DisplayName}";
            return false;
        }

        for (var i = 0; i < pattern.Arguments.Count; i++)
        {
            if (!UnifyOrCheck(pattern.Arguments[i], actual.Arguments[i], map, out reason))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 用共享约束收集器/求解器合并本次调用的实参类型，供候选匹配与泛型实参映射复用。
    /// </summary>
    private Dictionary<int, StaticType> CollectSharedCallConstraints(
        string targetName,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<StaticType?>? indexedArgumentTypes = null,
        IReadOnlyList<StaticType>? positionalTypes = null)
    {
        var solved = new Dictionary<int, StaticType>();
        var context = new TypeInferenceContext();
        try
        {
            var collector = new TypeConstraintCollector(context, new Old8Lang.Compiler.CodeGeneration.LocalManager());
            var positions = new Dictionary<LangExpression, StaticType>(ReferenceEqualityComparer.Instance);
            if (indexedArgumentTypes is not null)
            {
                for (var i = 0; i < Math.Min(indexedArgumentTypes.Count, arguments.Count); i++)
                {
                    if (indexedArgumentTypes[i] is { IsUnknown: false, IsDynamic: false, IsNull: false } indexed)
                        positions[arguments[i]] = indexed;
                }
            }
            else if (positionalTypes is not null)
            {
                for (var i = 0; i < Math.Min(positionalTypes.Count, arguments.Count); i++)
                {
                    if (positionalTypes[i] is { IsUnknown: false, IsDynamic: false, IsNull: false } indexed)
                        positions[arguments[i]] = indexed;
                }
            }

            collector.CollectFromCallArguments(arguments, targetName, argument =>
            {
                if (!positions.TryGetValue(argument, out var staticType)) return null;
                var clr = staticType.ToClrType();
                return clr == typeof(object) ? null : clr;
            });
            if (context.Constraints.Count == 0) return solved;
            _ = new TypeConstraintSolver(context, _inferenceConfig).Solve();
            for (var i = 0; i < arguments.Count; i++)
            {
                var binding = context.GetTypeBinding(TypeInferenceKeys.Param(targetName, i));
                if (binding is null || binding == typeof(object)) continue;
                var mapped = StaticType.FromClrType(binding);
                if (!mapped.IsUnknown && !mapped.IsDynamic && !mapped.IsNull)
                    solved[i] = mapped;
            }
        }
        catch
        {
            // 静态分析只读，容忍共享访问器无法还原的表达式；其余分析继续使用自身推断结果。
            solved.Clear();
        }

        return solved;
    }

    private Dictionary<int, StaticType> CollectSharedCallConstraints(
        string targetName,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<StaticType?> argumentTypes) =>
        CollectSharedCallConstraints(targetName, arguments, argumentTypes, null);

    private bool TrySolveFlatGenericConflict(
        string parameterName,
        StaticType existing,
        StaticType actual,
        out StaticType merged)
    {
        merged = existing;
        var existingClr = existing.ToClrType();
        var actualClr = actual.ToClrType();
        if (existingClr == typeof(object) || actualClr == typeof(object))
            return false;

        var context = new TypeInferenceContext();
        context.AddConstraint(new TypeConstraint(TypeConstraintKind.Assignment, parameterName, existingClr,
            new SourcePosition(), 1.0));
        context.AddConstraint(new TypeConstraint(TypeConstraintKind.Assignment, parameterName, actualClr,
            new SourcePosition(), 1.0));
        var solver = new TypeConstraintSolver(context, _inferenceConfig);
        if (!solver.Solve())
            return false;

        var binding = context.GetTypeBinding(parameterName);
        if (binding is null || binding == typeof(object))
            return false;
        var resolved = StaticType.FromClrType(binding);
        if (resolved.IsUnknown || resolved.IsDynamic)
            return false;
        merged = resolved;
        return true;
    }

    private static bool IsGenericParameter(StaticType type)
    {
        if (type.Arguments.Count > 0) return false;
        if (type.Name.Length == 0) return false;
        if (type.Name.Length == 1 && char.IsUpper(type.Name[0])) return true;
        return type.Name.StartsWith("T", StringComparison.Ordinal) && type.Name.Length >= 2 &&
               char.IsUpper(type.Name[1]) || type.Name.Equals("K", StringComparison.Ordinal) ||
               type.Name.Equals("V", StringComparison.Ordinal) || type.Name.Equals("U", StringComparison.Ordinal) ||
               type.Name.Equals("R", StringComparison.Ordinal) || type.Name.Equals("E", StringComparison.Ordinal);
    }

    private void Unify(StaticType pattern, StaticType actual, Dictionary<string, StaticType> map)
    {
        if (pattern.IsUnknown || actual.IsUnknown || pattern.IsDynamic || actual.IsDynamic) return;
        if (IsGenericParameter(pattern))
        {
            if (!map.ContainsKey(pattern.Name) || map[pattern.Name].IsUnknown)
                map[pattern.Name] = actual;
            else if (map[pattern.Name].IsNull && !actual.IsNull)
                map[pattern.Name] = actual;
            else if (!map[pattern.Name].Name.Equals(actual.Name, StringComparison.OrdinalIgnoreCase))
            {
                var genericMap = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal)
                {
                    [pattern.Name] = map[pattern.Name].ToTypeInfo()
                };
                var constraints = new List<(string Pattern, ITypeInfo ActualType)>
                {
                    (pattern.Name, actual.ToTypeInfo())
                };
                var inferred = _genericInference.InferTypeArgumentsFromPatterns(constraints, genericMap);
                if (inferred is not null)
                    map[pattern.Name] = StaticType.FromTypeInfo(inferred[pattern.Name]);
            }
            return;
        }

        if (pattern.Name.Equals(actual.Name, StringComparison.OrdinalIgnoreCase) &&
            pattern.Arguments.Count == actual.Arguments.Count)
        {
            for (var i = 0; i < pattern.Arguments.Count; i++)
                Unify(pattern.Arguments[i], actual.Arguments[i], map);
        }
        else if (pattern.IsFunc && actual.IsFunc && pattern.Arguments.Count == actual.Arguments.Count)
        {
            for (var i = 0; i < pattern.Arguments.Count; i++)
                Unify(pattern.Arguments[i], actual.Arguments[i], map);
        }
    }

    private (bool Valid, string Reason, StaticType ReturnType) TrialCandidate(
        FunctionDecl candidate,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        Dictionary<string, StaticType> map,
        StaticType? receiverType,
        Dictionary<string, StaticType> workingMap,
        StaticType? expected)
    {
        _trialDepth++;
        var savedEvidence = _evidence.Count;
        var savedCalls = _calls.Count;
        var savedDiagnostics = _diagnostics.Count;
        var savedFlow = _flow.Clone();
        var savedLambdaConflicts = _lambdaConflictCount;
        var savedLambdaMessage = _lastLambdaConflictMessage;
        try
        {
            var (valid, result, reason) = AnalyzeCandidateBody(candidate, arguments, namedArguments, workingMap, receiverType,
                expected, recordEvidence: false, trial: true);
            return (valid, reason, result);
        }
        finally
        {
            _trialDepth--;
            _lambdaConflictCount = savedLambdaConflicts;
            _lastLambdaConflictMessage = savedLambdaMessage;
            if (_evidence.Count > savedEvidence) _evidence.RemoveRange(savedEvidence, _evidence.Count - savedEvidence);
            if (_calls.Count > savedCalls) _calls.RemoveRange(savedCalls, _calls.Count - savedCalls);
            if (_diagnostics.Count > savedDiagnostics)
                _diagnostics.RemoveRange(savedDiagnostics, _diagnostics.Count - savedDiagnostics);
            _flow.CopyFrom(savedFlow);
        }
    }

    private (StaticType ReturnType, string Reason, IReadOnlyList<StaticCallCandidateInfo>? Details) InvokeSelectedFunction(
        FunctionDecl fn,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        SourcePosition position,
        StaticType? expected,
        Dictionary<string, StaticType> map,
        StaticType? receiverType,
        string callName,
        List<StaticCallCandidateInfo>? candidateInfos,
        bool recordEvidence)
    {
        if (recordEvidence)
        {
            CheckContractCall(fn, arguments, namedArguments, position);
        }

        var (_, result, reason) = AnalyzeCandidateBody(fn, arguments, namedArguments, map, receiverType, expected,
            recordEvidence, trial: false);
        var infos = candidateInfos?.Select(c => c with
        {
            Selected = c.DefinitionUri == fn.Uri && c.DefinitionLine == fn.Position.Line &&
                       c.DefinitionColumn == fn.Position.Column && c.Name == fn.Name,
            Status = c.DefinitionUri == fn.Uri && c.DefinitionLine == fn.Position.Line &&
                     c.DefinitionColumn == fn.Position.Column && c.Name == fn.Name ? "Selected" : c.Status,
            Reason = c.DefinitionUri == fn.Uri && c.DefinitionLine == fn.Position.Line &&
                     c.DefinitionColumn == fn.Position.Column && c.Name == fn.Name ? reason : c.Reason
        }).ToList();
        if (recordEvidence)
        {
            _calls.AddRange(infos ?? [MakeCandidateInfo(fn, true, SemanticCandidateStatus.Selected, reason, result)]);
        }

        return (result, reason, infos);
    }

    private (bool Valid, StaticType ReturnType, string Reason) AnalyzeCandidateBody(
        FunctionDecl fn,
        IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments,
        Dictionary<string, StaticType> map,
        StaticType? receiverType,
        StaticType? expected,
        bool recordEvidence,
        bool trial)
    {
        var namedByName = namedArguments.ToDictionary(n => n.Name, n => n, StringComparer.Ordinal);
        var positionalCount = arguments.Count;
        var paramTypes = new List<StaticType>();
        for (var i = 0; i < fn.Parameters.Count; i++)
        {
            var param = fn.Parameters[i];
            var pattern = StaticType.Parse(param.AssumptionType);
            LangExpression? actualExpr = i < positionalCount
                ? arguments[i]
                : namedByName.TryGetValue(param.IdName, out var named) ? named.Value : null;
            if (actualExpr is null && i == 0 && fn.MethodOwner is not null && receiverType is not null)
            {
                var recvType = receiverType.IsNullable ? receiverType.NonNullable() : receiverType;
                if (!pattern.IsUnknown && !UnifyOrCheck(pattern, recvType, map, out var recvReason))
                {
                    if (!trial)
                        Report(StaticDiagnosticCodes.TypeMismatch,
                            $"方法 '{fn.Name}' 接收者类型 {recvType.DisplayName} 与声明 {pattern.DisplayName} 不匹配：{recvReason}",
                            fn.Position, "call-context", proofError: true);
                    return (false, Unknown, recvReason);
                }

                continue;
            }

            if (actualExpr is LambdaExpression lambda)
            {
                var expectedParam = DeriveLambdaExpectedParameter(pattern, map);
                var expectedReturn = DeriveLambdaExpectedReturn(pattern, map);
                if (expectedReturn is { IsUnknown: false } && IsGenericParameter(pattern) == false &&
                    pattern.IsFunc && pattern.FunctionReturn is not null)
                {
                    expectedReturn = pattern.Substitute(map).FunctionReturn;
                }

                var conflictsBefore = _lambdaConflictCount;
                _lastLambdaConflictMessage = null;
                var lambdaType = AnalyzeLambda(lambda, expectedParam is null ? null : [expectedParam], expectedReturn,
                    $"调用 {fn.Name} 的参数 '{param.IdName}'", out var declaredLambdaReturn, null, null);
                if (!pattern.IsUnknown)
                    Unify(pattern, lambdaType, map);
                if (_lambdaConflictCount != conflictsBefore)
                    return (false, Unknown, _lastLambdaConflictMessage ??
                        $"Lambda 实参 '{param.IdName}' 与候选 {fn.Identity} 冲突");
                continue;
            }

            if (actualExpr is not null && !pattern.IsUnknown)
            {
                var actualType = InferExpression(actualExpr, pattern.Substitute(map));
                if (!actualType.IsUnknown && !pattern.IsUnknown)
                {
                    var substituted = pattern.Substitute(map);
                    if (!StaticType.IsAssignableTo(actualType, substituted, out var reason) &&
                        !UnifyOrCheck(pattern, actualType, map, out _))
                    {
                        if (!trial)
                        {
                            Report(StaticDiagnosticCodes.TypeMismatch,
                                $"调用 '{fn.Name}' 的参数 '{param.IdName}' 需要 {substituted.DisplayName}，实参为 {actualType.DisplayName}（{reason}）",
                                actualExpr.Position, "call-context", proofError: true,
                                related: [MakeRelated(fn.Position, $"函数声明位置 {fn.Name}")]);
                        }

                        return (false, Unknown, reason);
                    }
                }
            }
        }

        var returnPattern = fn.ReturnType;
        var substitutedReturn = returnPattern.Substitute(map);
        if (returnPattern.IsUnknown || returnPattern.IsDynamic || IsGenericParameter(returnPattern) && !map.ContainsKey(returnPattern.Name))
        {
            var inferred = EnsureFunctionReturnInferred(fn, map);
            if (!inferred.IsUnknown)
                substitutedReturn = inferred.Substitute(map);
            else if (IsGenericParameter(returnPattern) && IsGenericParameter(substitutedReturn) == false)
                substitutedReturn = returnPattern.Substitute(map);
        }

        if (expected is { IsUnknown: false } && !expected.IsDynamic && IsGenericParameter(returnPattern) &&
            !map.ContainsKey(returnPattern.Name) && !substitutedReturn.IsUnknown && !substitutedReturn.IsGenericParameterLike())
        {
            if (!StaticType.IsAssignableTo(substitutedReturn, expected, out var retReason) &&
                !StaticType.IsAssignableTo(expected, substitutedReturn, out _))
            {
                if (!trial)
                    Report(StaticDiagnosticCodes.TypeMismatch,
                        $"调用 '{fn.Name}' 的返回类型 {substitutedReturn.DisplayName} 不满足期望类型 {expected.DisplayName}（{retReason}）",
                        fn.Position, "call-context", proofError: true);
            }
        }

        if (substitutedReturn.IsUnknown)
        {
            // IL/VM require concrete types; report an actionable annotation hint.
            if (!trial && _options.TypeInferenceEnabled && (_mode == SemanticTargetMode.Il || _mode == SemanticTargetMode.Vm))
            {
                foreach (var param in fn.Parameters.Where(p => string.IsNullOrWhiteSpace(p.AssumptionType)))
                {
                    var paramType = map.TryGetValue(param.AssumptionType, out var mapped) ? mapped : Unknown;
                }

                if (_options.ExplicitTargetRequested || !IsDynamic)
                {
                    var needsAnnotation = fn.Parameters.Any(p => p.DefaultValue is null && string.IsNullOrWhiteSpace(p.AssumptionType));
                    if (needsAnnotation || string.IsNullOrWhiteSpace(fn.ReturnAnnotation))
                    {
                        Report(StaticDiagnosticCodes.ModeIncompatible,
                            $"目标模式 {_mode} 需要具体类型，无法为 '{fn.Name}' 确定返回类型；请补充参数或返回类型注解，或切换后端",
                            fn.Syntax.Id?.Position ?? fn.Syntax.Position, "mode-compatibility",
                            allowInDynamic: _options.ExplicitTargetRequested);
                    }
                }
            }

            if (!trial)
            {
                AddEvidence("call", fn.Name, fn.Position, Unknown, TypeEvidenceKind.Unknown,
                    SemanticUnknownReason.MissingTypeAnnotation,
                    $"无法确定函数 '{fn.Name}' 的返回类型（递归或缺少证据）", fn.Identity, fn.Identity,
                    CurrentScope?.Identity);
            }
        }

        return (true, substitutedReturn, substitutedReturn.IsUnknown ? "缺少返回类型证据" : "类型已确定");
    }

    private StaticType EnsureFunctionReturnInferred(FunctionDecl fn, Dictionary<string, StaticType> map)
    {
        if (fn.ReturnAnnotation is { Length: > 0 })
            return fn.ReturnType;

        if (fn.CachedInferredReturn is not null)
            return fn.CachedInferredReturn;

        var key = $"return:{fn.Identity}";
        if (!_activeInferenceKeys.Add(key))
        {
            if (IsChecked || IsStrict)
            {
                Report(StaticDiagnosticCodes.RecursiveInference,
                    $"函数 '{fn.Name}' 的返回类型推断形成递归，已停止并保留未知；请补充返回类型注解",
                    fn.Position, "inference", proofError: false);
            }

            return Unknown;
        }

        _callDepth++;
        var declarationKey = $"decl:{_uri}:{RuntimeHelpers.GetHashCode(fn.Syntax)}";
        var hadDeclaration = _analyzedDeclarations.Remove(declarationKey);
        try
        {
            var savedFlow = _flow;
            var savedScopes = _scopes.ToArray();
            _flow = new FlowState();
            var returnType = AnalyzeFunctionDeclaration(fn, receiverType: fn.MethodOwner is null ? null : new StaticType(fn.MethodOwner),
                analyzeBody: true, outerFlow: null);
            if (!returnType.IsUnknown) fn.CachedInferredReturn = returnType;
            _flow = savedFlow;
            while (_scopes.Count > savedScopes.Length) _scopes.Pop();
            return returnType;
        }
        finally
        {
            if (hadDeclaration) _analyzedDeclarations.Add(declarationKey);
            _callDepth--;
            _activeInferenceKeys.Remove(key);
        }
    }

    internal StaticType AnalyzeLambda(
        LambdaExpression lambda,
        IReadOnlyList<StaticType>? expectedParams,
        StaticType? expectedReturn,
        string reason,
        out StaticType declaredReturn,
        string? receiverName = null,
        string? methodName = null)
    {
        declaredReturn = StaticType.Parse(lambda.Id?.AssumptionType);
        var savedFlow = _flow;
        _flow = new FlowState();
        var scopeIdentity = $"lambda:{_uri}:{lambda.Position.Line}:{lambda.Position.Column}:{++_scopeCounter}:{++_lambdaDepth}";
        BeginScope(scopeIdentity, isFunction: true, functionName: "<lambda>");
        var fnCtx = new FunctionContext
        {
            Name = "<lambda>",
            Identity = scopeIdentity,
            DeclaredReturn = declaredReturn,
            IsAsync = lambda.IsAsync,
            ScopeIdentity = scopeIdentity,
            IsLambda = true
        };
        _functionStack.Push(fnCtx);

        var paramInfos = new List<(string Name, StaticType Type, bool IsExplicit)>();
        var hadParameterConflict = false;
        for (var i = 0; i < lambda.Parameters.Count; i++)
        {
            var param = lambda.Parameters[i];
            var explicitType = StaticType.Parse(param.AssumptionType);
            var expectedParam = expectedParams is not null && i < expectedParams.Count ? expectedParams[i] : Unknown;
            var boundType = explicitType.IsUnknown ? expectedParam : explicitType;
            var explicitReason = string.Empty;
            if (!explicitType.IsUnknown && !expectedParam.IsUnknown && !expectedParam.IsDynamic &&
                !StaticType.IsAssignableTo(explicitType, expectedParam, out explicitReason) &&
                !StaticType.IsAssignableTo(expectedParam, explicitType, out _))
            {
                hadParameterConflict = true;
                _lambdaConflictCount++;
                _lastLambdaConflictMessage =
                    $"Lambda 参数 '{param.IdName}' 的显式注解 {explicitType.DisplayName} 与调用上下文期望 {expectedParam.DisplayName} 冲突：{explicitReason}";
                if (!InTrial)
                {
                    Report(StaticDiagnosticCodes.TypeMismatch,
                        _lastLambdaConflictMessage,
                        param.Position, "call-context", proofError: true);
                }
            }

            var varInfo = new VarInfo
            {
                Name = param.IdName,
                Type = boundType,
                IsExplicit = !explicitType.IsUnknown,
                IsDynamicBoundary = boundType.IsDynamic,
                IsMutable = true,
                Identity = BindingIdentity(param.IdName, param.Position, $"{scopeIdentity}#{param.IdName}", "Parameter"),
                ScopeIdentity = scopeIdentity,
                Position = param.Position,
                Depth = _functionStack.Count
            };
            CurrentScope.Variables[param.IdName] = varInfo;
            _flow.Variables[param.IdName] = varInfo;
            paramInfos.Add((param.IdName, boundType, !explicitType.IsUnknown));

            if (!InTrial && !param.IdName.StartsWith("<>__o8", StringComparison.Ordinal))
            {
                AddEvidence("lambda-parameter", param.IdName, param.Position, boundType,
                    !explicitType.IsUnknown ? TypeEvidenceKind.ExplicitAnnotation :
                    boundType.IsUnknown ? TypeEvidenceKind.Unknown : TypeEvidenceKind.Inferred,
                    boundType.IsUnknown ? SemanticUnknownReason.MissingTypeAnnotation : SemanticUnknownReason.None,
                    boundType.IsUnknown
                        ? $"Lambda 参数 '{param.IdName}' 缺少显式注解且调用上下文无法推断"
                        : explicitType.IsUnknown
                            ? $"从上下文 {reason} 推断 Lambda 参数类型"
                            : "来自显式参数注解",
                    varInfo.Identity, varInfo.Identity, scopeIdentity);

                if (explicitType.IsUnknown && boundType.IsUnknown && (IsStrict))
                {
                    var fixEdits = BuildLambdaAnnotationEdit(param, boundType);
                    Report(StaticDiagnosticCodes.UnknownEvidence,
                        $"Lambda 参数 '{param.IdName}' 缺少可推断的类型证据（上下文：{reason}）；请补充参数注解或显式使用 any",
                        param.Position, "unknown-evidence", proofError: true,
                        fixTitle: fixEdits is null ? "显式标记为 any" : $"为参数 '{param.IdName}' 补充注解",
                        fixKind: fixEdits is null ? StaticQuickFixKinds.MakeExplicitDynamic : StaticQuickFixKinds.AddLambdaAnnotation,
                        edits: fixEdits ?? BuildExplicitDynamicAnnotationEdit(param));
                }
                else if (explicitType.IsUnknown && boundType.IsUnknown && IsChecked)
                {
                    Report(StaticDiagnosticCodes.UnknownEvidence,
                        $"Lambda 参数 '{param.IdName}' 的类型未知：{reason} 未提供足够证据",
                        param.Position, "unknown-evidence", proofError: true);
                }
            }
        }

        AnalyzeBlockBody(lambda.Body, createScope: true);
        var bodyReturn = declaredReturn.IsUnknown ? MergeReturnTypes(fnCtx.ReturnTypes) : declaredReturn;
        if (!declaredReturn.IsUnknown)
        {
            foreach (var ret in fnCtx.ReturnTypes)
            {
                if (!ret.IsUnknown && !StaticType.IsAssignableTo(ret, declaredReturn, out var reasonRet) && !InTrial)
                {
                    Report(StaticDiagnosticCodes.TypeMismatch,
                        $"Lambda 返回类型 {ret.DisplayName} 与声明的 {declaredReturn.DisplayName} 冲突：{reasonRet}",
                        lambda.Position, "return", proofError: true);
                }
            }
        }

        if (!hadParameterConflict && expectedReturn is { IsUnknown: false, IsDynamic: false } &&
            !HasUnresolvedGenericParameter(expectedReturn) && !bodyReturn.IsUnknown &&
            !StaticType.IsAssignableTo(bodyReturn, expectedReturn, out var expectedReason))
        {
            _lambdaConflictCount++;
            if (!InTrial)
            {
                var existingFix = _diagnostics.LastOrDefault();
                Report(StaticDiagnosticCodes.TypeMismatch,
                    $"Lambda 返回类型 {bodyReturn.DisplayName} 不满足调用上下文期望 {expectedReturn.DisplayName}：{expectedReason}",
                    lambda.Position, "call-context", proofError: true);
            }
        }

        var resultType = new StaticType("func", [.. paramInfos.Select(p => p.Type), bodyReturn]);
        if (!InTrial)
        {
            AddEvidence("lambda-result", $"<lambda>{lambda.Position.Line}:{lambda.Position.Column}",
                lambda.Position, resultType,
                bodyReturn.IsUnknown ? TypeEvidenceKind.Unknown : TypeEvidenceKind.Inferred,
                bodyReturn.IsUnknown ? SemanticUnknownReason.MissingTypeAnnotation : SemanticUnknownReason.None,
                bodyReturn.IsUnknown ? "Lambda 返回类型未知" : $"Lambda 返回类型由控制流推断（{reason}）",
                scopeIdentity, scopeIdentity, scopeIdentity);

            // Provide annotation quick fixes for omitted parameters when types were inferred.
            foreach (var param in lambda.Parameters.Where(p => string.IsNullOrWhiteSpace(p.AssumptionType)))
            {
                var inferred = paramInfos.FirstOrDefault(p => p.Name == param.IdName);
                if (!inferred.Type.IsUnknown && param.Position.Line > 0)
                {
                    // Evidence already carries inferred type; quick fix is surfaced on relevant diagnostics.
                }
            }
        }

        var capturedWrites = new HashSet<string>(StringComparer.Ordinal);
        foreach (var assigned in fnCtx.AssignedNames)
        {
            if (assigned == "<await>") continue;
            var outer = LookupOuterVariable(assigned, scopeIdentity);
            if (outer is not null) capturedWrites.Add(assigned);
        }

        if (capturedWrites.Count > 0)
        {
            _lambdaCapturedByNode[lambda] = capturedWrites;
        }

        _functionStack.Pop();
        EndScope();
        _flow = savedFlow;
        foreach (var assigned in fnCtx.AssignedNames)
        {
            if (assigned == "<await>")
            {
                WithdrawProofsAfterAwait();
                continue;
            }

            var canonical = ResolveCanonical(assigned);
            _flow.ProvenNonNull.Remove(canonical);
            if (_flow.Variables.TryGetValue(canonical, out var assignedVar) && assignedVar.IsMutable)
                _flow.ProvenNull.Remove(canonical);
        }

        _lambdaDepth--;
        return resultType;
    }

    internal StaticType AnalyzeFunctionDeclaration(
        FunctionDecl fn,
        StaticType? receiverType,
        bool analyzeBody,
        FlowState? outerFlow)
    {
        return AnalyzeFunctionDeclaration(fn.Syntax, receiverType, analyzeBody, fn.Position);
    }

    private IReadOnlyList<StaticTextEdit>? BuildLambdaAnnotationEdit(LangId param, StaticType type)
    {
        if (type.IsUnknown || param.Position.Line <= 0) return null;
        var col = param.Position.Column + param.IdName.Length;
        return [new StaticTextEdit(_uri, param.Position.Line, col, param.Position.Line, col, $": {type.DisplayName}")];
    }

    private IReadOnlyList<StaticTextEdit>? BuildExplicitDynamicAnnotationEdit(LangId param)
    {
        if (param.Position.Line <= 0) return null;
        var col = param.Position.Column + param.IdName.Length;
        return [new StaticTextEdit(_uri, param.Position.Line, col, param.Position.Line, col, ": any")];
    }

    private static StaticType MergeReturnTypes(IEnumerable<StaticType> types)
    {
        var list = types.Where(t => !t.IsVoid).ToList();
        if (list.Count == 0) return StaticType.Void;
        var merged = list[0];
        for (var i = 1; i < list.Count; i++) merged = MergeTypes(merged, list[i]);
        return merged;
    }

    private StaticType InferListLiteral(IReadOnlyList<LangExpression> elements, string container, StaticType? expected)
    {
        var expectedElement = expected is { IsList: true } or { IsLazy: true } ? expected.ElementType : null;
        StaticType? elementType = null;
        foreach (var element in elements)
        {
            var type = element is LambdaExpression lambda
                ? AnalyzeLambda(lambda, null, expectedElement, "列表字面量", out _, null, null)
                : InferExpression(element, expectedElement);
            elementType = elementType is null ? type : MergeTypes(elementType, type);
        }

        return new StaticType(container, [elementType ?? expectedElement ?? Unknown]);
    }

    private StaticType InferDictionaryLiteral(DictionaryLiteralExpression dict, StaticType? expected)
    {
        StaticType? keyType = null;
        StaticType? valueType = null;
        var expectedKey = expected is { IsDict: true } ? expected.KeyType : Unknown;
        var expectedValue = expected is { IsDict: true } ? expected.ValueType : Unknown;
        foreach (var entry in dict.Entries)
        {
            var key = InferExpression(entry.Key, expectedKey.IsUnknown ? null : expectedKey);
            var value = InferExpression(entry.Value, expectedValue.IsUnknown ? null : expectedValue);
            keyType = keyType is null ? key : MergeTypes(keyType, key);
            valueType = valueType is null ? value : MergeTypes(valueType, value);
        }

        return new StaticType("dict", [keyType ?? Unknown, valueType ?? Unknown]);
    }

    private StaticType InferTupleLiteral(TupleLiteralExpression tuple, StaticType? expected)
    {
        var args = new List<StaticType>();
        for (var i = 0; i < tuple.Elements.Count; i++)
        {
            var expectedElement = expected is { IsTuple: true } && i < expected.Arguments.Count ? expected.Arguments[i] : null;
            args.Add(InferExpression(tuple.Elements[i], expectedElement));
        }

        return new StaticType("tuple", args, false, tuple.FieldNames);
    }

    private StaticType InferIndex(LangId target, LangExpression key, bool isSafe, SourcePosition position)
    {
        var targetType = InferIdentifier(target, true);
        InferExpression(key);
        if (!isSafe && (targetType.IsNullable || targetType.IsNull))
        {
            Report(StaticDiagnosticCodes.NullDereference,
                $"索引访问目标 '{target.IdName}' 的类型 {targetType.DisplayName} 可能为 null",
                position, "nullability", proofError: true);
        }

        if (targetType.IsList || targetType.IsLazy || targetType.IsTuple)
        {
            var elem = targetType.IsTuple ? MergeTypes(targetType.ElementType, targetType.Arguments.LastOrDefault() ?? Unknown) : targetType.ElementType;
            return isSafe ? elem.AsNullable() : elem;
        }

        if (targetType.IsDict)
            return isSafe ? targetType.ValueType.AsNullable() : targetType.ValueType;
        if (targetType.Name == "string")
            return StaticType.Char;
        return isSafe ? Unknown : Unknown;
    }

    private StaticType InferNestedIndex(NestedIndexExpression index)
    {
        var targetType = InferExpression(index.Target);
        InferExpression(index.Index);
        if (!index.IsSafe && (targetType.IsNullable || targetType.IsNull))
        {
            Report(StaticDiagnosticCodes.NullDereference,
                $"索引访问目标的类型 {targetType.DisplayName} 可能为 null", index.Position, "nullability", proofError: true);
        }

        StaticType result = targetType.IsList || targetType.IsLazy ? targetType.ElementType
            : targetType.IsDict ? targetType.ValueType
            : targetType.Name == "string" ? StaticType.Char : Unknown;
        return index.IsSafe ? result.AsNullable() : result;
    }

    private StaticType InferPatternCondition(PatternConditionExpression pattern)
    {
        var matchedType = InferExpression(pattern.MatchedValue);
        if (pattern.BindingName is not null)
        {
            var bound = pattern.TypeName is { Length: > 0 } tn ? StaticType.Parse(tn) : matchedType;
            AddBinding(pattern.BindingName, bound, explicitType: pattern.TypeName is { Length: > 0 },
                pattern.MatchedValue.Position, isDynamicBoundary: false);
        }

        foreach (var binding in pattern.BindingNames)
        {
            AddBinding(binding, matchedType, explicitType: false, pattern.MatchedValue.Position, isDynamicBoundary: false);
        }

        return StaticType.Bool;
    }

    private StaticType InferLinqExpression(LinqExpression linq, StaticType? expected)
    {
        // LINQ syntax is lowered to collection calls with lambdas; reuse collection inference when possible.
        return TryInferLinq(linq, expected);
    }

    private StaticType TryInferLinq(LinqExpression linq, StaticType? expected)
    {
        // Minimal support: infer from the LINQ expression's source expression if exposed.
        var property = linq.GetType().GetProperties()
            .FirstOrDefault(p => typeof(LangExpression).IsAssignableFrom(p.PropertyType) &&
                                 p.Name.Contains("Source", StringComparison.OrdinalIgnoreCase));
        if (property?.GetValue(linq) is LangExpression source)
        {
            var sourceType = InferExpression(source);
            return sourceType.IsList || sourceType.IsLazy ? new StaticType("list", [sourceType.ElementType]) : Unknown;
        }

        return Unknown;
    }

    private StaticType InferListComprehension(ListComprehension comprehension, StaticType? expected)
    {
        var element = StaticType.Unknown;
        foreach (var expr in SafeChildExpressions(comprehension))
        {
            element = InferExpression(expr);
        }

        return new StaticType("list", [element]);
    }

    private StaticType InferLazyComprehension(LazyComprehension comprehension, StaticType? expected)
    {
        var element = StaticType.Unknown;
        foreach (var expr in SafeChildExpressions(comprehension))
        {
            element = InferExpression(expr);
        }

        return new StaticType("lazy", [element]);
    }

    private StaticType InferDslExpression(DslExpression dsl)
    {
        foreach (var expr in SafeChildExpressions(dsl)) InferExpression(expr);
        return Unknown;
    }

    private StaticType InferStringTemplate(StringTemplateValue template)
    {
        foreach (var expr in SafeChildExpressions(template)) InferExpression(expr);
        return StaticType.String;
    }

    private IEnumerable<LangExpression> SafeChildExpressions(object node)
    {
        foreach (var property in node.GetType().GetProperties())
        {
            if (property.GetIndexParameters().Length > 0) continue;
            object? value;
            try { value = property.GetValue(node); }
            catch { continue; }
            if (value is LangExpression expression)
            {
                yield return expression;
            }
            else if (value is System.Collections.IEnumerable enumerable and not string)
            {
                foreach (var item in enumerable)
                {
                    if (item is LangExpression itemExpr) yield return itemExpr;
                }
            }
        }
    }

    private StaticType InferUnknownExpression(LangExpression expression)
    {
        foreach (var child in SafeChildExpressions(expression))
            InferExpression(child);
        return Unknown;
    }

    internal StaticType ResolveTypeAnnotation(LangExpression? expression)
    {
        if (expression is null) return Unknown;
        if (expression is LangId id)
            return StaticType.Parse(id.IdName);
        if (expression is ScalarLiteralExpression { Kind: LiteralKind.String } scalar && scalar.LiteralValue is string s)
            return StaticType.Parse(s);
        var text = expression.ToString();
        return StaticType.Parse(text);
    }

    private FunctionDecl? FindCurrentDeclaredFunction()
    {
        var ctx = CurrentFunctionContext();
        if (ctx is null) return null;
        foreach (var list in Functions.Values)
        {
            foreach (var fn in list)
            {
                if (fn.Identity == ctx.Identity || fn.Name == ctx.Name) return fn;
            }
        }

        return null;
    }

    internal FunctionContext? CurrentFunctionContext() => _functionStack.Count > 0 ? _functionStack.Peek() : null;

    internal ClassDecl? ResolveClass(string? name) =>
        name is not null && Classes.TryGetValue(name, out var cls) ? cls : null;

    internal StaticType? LookupFlowType(string name)
    {
        if (_flow.Variables.TryGetValue(name, out var varInfo))
            return EffectiveFlowType(name, varInfo);
        return null;
    }

    internal VarInfo? LookupVariable(string name)
    {
        if (_flow.Variables.TryGetValue(name, out var flowVar)) return flowVar;
        foreach (var scope in _scopes)
        {
            if (scope.Variables.TryGetValue(name, out var scoped)) return scoped;
        }

        if (Globals.TryGetValue(name, out var global)) return global;
        return null;
    }

    private string ResolveCanonical(string name)
    {
        var guard = 0;
        var current = name;
        while (_flow.Aliases.TryGetValue(current, out var alias) && guard++ < 8)
            current = alias;
        return current;
    }

    internal StaticType EffectiveFlowType(string name, VarInfo variable)
    {
        var canonical = ResolveCanonical(name);
        if (_flow.ProvenNull.Contains(canonical)) return StaticType.Null;
        var type = variable.Type;
        if (_flow.ProvenNonNull.Contains(canonical) && type.IsNullable)
            return type.NonNullable();
        return type;
    }

    internal void MarkAssigned(string canonicalName)
    {
        if (_flow.Variables.TryGetValue(canonicalName, out var varInfo))
            varInfo.IsMutable = true;
        _flow.ProvenNonNull.Remove(canonicalName);
        _flow.ProvenNull.Remove(canonicalName);
        if (CurrentFunctionContext() is { } ctx)
        {
            ctx.AssignedNames.Add(canonicalName);
        }

        foreach (var writeSet in _tryWriteStacks)
        {
            writeSet.Add(canonicalName);
        }
    }

    private void WithdrawClosureWrites(string canonicalName)
    {
        if (!_closureWritesByVariable.TryGetValue(canonicalName, out var writes)) return;
        foreach (var name in writes)
        {
            var canonical = ResolveCanonical(name);
            _flow.ProvenNonNull.Remove(canonical);
            _flow.ProvenNull.Remove(canonical);
        }
    }

    private void WithdrawProofsAfterAwait()
    {
        // Stable readonly locals may keep proofs; shared/mutable state proofs are withdrawn after await.
        foreach (var key in _flow.ProvenNonNull.ToList())
        {
            var variable = LookupVariableRaw(key);
            if (variable is null || variable.IsMutable || variable.Depth < _functionStack.Count || variable.IsFieldOrProperty)
                _flow.ProvenNonNull.Remove(key);
        }

        foreach (var key in _flow.ProvenNull.ToList())
        {
            var variable = LookupVariableRaw(key);
            if (variable is null || variable.IsMutable || variable.Depth < _functionStack.Count)
                _flow.ProvenNull.Remove(key);
        }
    }

    private VarInfo? LookupVariableRaw(string name)
    {
        return _flow.Variables.TryGetValue(name, out var v) ? v : LookupVariable(name);
    }

    private VarInfo? LookupOuterVariable(string name, string currentScopeIdentity)
    {
        foreach (var scope in _scopes)
        {
            if (scope.Identity == currentScopeIdentity) continue;
            if (scope.Variables.TryGetValue(name, out var info)) return info;
        }

        return Globals.TryGetValue(name, out var global) ? global : null;
    }

    private static bool TryGetIdentifierName(LangExpression? expression, out string name)
    {
        name = string.Empty;
        if (expression is LangId id)
        {
            name = id.IdName;
            return true;
        }

        return false;
    }

    private static SourcePosition? GetPosition(LangExpression? expression) => expression?.Position;

    internal static StaticRelatedLocation MakeRelated(SourcePosition position, string message) =>
        new(string.Empty, Math.Max(1, position.Line), Math.Max(0, position.Column),
            Math.Max(1, position.Line), Math.Max(0, position.Column), message);

    private StaticCallCandidateInfo MakeCandidateInfo(
        FunctionDecl candidate,
        bool selected,
        SemanticCandidateStatus status,
        string reason,
        StaticType returnType)
    {
        return new StaticCallCandidateInfo(
            candidate.Name,
            candidate.Identity,
            candidate.MethodOwner is null ? "function" : "method",
            candidate.Uri,
            Math.Max(1, candidate.Position.Line),
            Math.Max(0, candidate.Position.Column),
            returnType.IsUnknown ? "unknown" : returnType.DisplayName,
            candidate.Parameters.Count,
            candidate.Parameters.Count(p => p.DefaultValue is null && !p.IsParams),
            selected,
            status.ToString(),
            reason,
            string.Join(", ", candidate.Parameters.Select(p =>
                $"{p.IdName}{(string.IsNullOrWhiteSpace(p.AssumptionType) ? string.Empty : ": " + p.AssumptionType)}")));
    }

    private StaticTextEdit? BuildMissingFieldFix(ClassDecl classDecl, RecordFieldSyntax field, LangExpression? node)
    {
        // Provide a fix only when the constructor call is on the current URI and we can find its closing parenthesis.
        if (node is null) return null;
        var source = _options.SourceText;
        if (string.IsNullOrEmpty(source)) return null;
        var pos = node.Position;
        if (pos.Line <= 0) return null;
        var lines = source.Replace("\r\n", "\n").Split('\n');
        if (pos.Line > lines.Length) return null;
        var line = pos.Line - 1;
        var searchText = string.Join("\n", lines.Skip(line));
        var openIndex = searchText.IndexOf('(');
        if (openIndex < 0) return null;
        var depth = 0;
        var closeIndex = -1;
        for (var i = openIndex; i < searchText.Length; i++)
        {
            if (searchText[i] == '(') depth++;
            else if (searchText[i] == ')')
            {
                depth--;
                if (depth == 0) { closeIndex = i; break; }
            }
        }

        if (closeIndex < 0) return null;
        var absoluteOffset = (line == 0 ? 0 : lines.Take(line).Sum(l => l.Length + 1)) + closeIndex;
        var (closeLine, closeCol) = OffsetToPosition(source, absoluteOffset);
        var hasArgs = closeIndex > openIndex + 1;
        var prefix = hasArgs ? ", " : string.Empty;
        return new StaticTextEdit(_uri, closeLine, closeCol, closeLine, closeCol,
            $"{prefix}{field.Name}: ");
    }

    internal (int Line, int Column) OffsetToPosition(string source, int offset)
    {
        var normalized = source.Replace("\r\n", "\n");
        var line = 1;
        var col = 0;
        for (var i = 0; i < Math.Min(offset, normalized.Length); i++)
        {
            if (normalized[i] == '\n') { line++; col = 0; }
            else col++;
        }

        return (line, col);
    }
}

internal static class StaticTypeExtensions
{
    public static StaticType NumericOr(this StaticType type, StaticType fallback) =>
        type.IsNumeric ? type : fallback;

    public static bool IsGenericParameterLike(this StaticType type) =>
        type.Arguments.Count == 0 && (type.Name.Length == 1 ? char.IsUpper(type.Name[0]) : false);

    public static string NormalizeEnumName(this StaticType type) =>
        type.Name.Contains('.') ? type.Name.Split('.')[0] : type.Name;
}
