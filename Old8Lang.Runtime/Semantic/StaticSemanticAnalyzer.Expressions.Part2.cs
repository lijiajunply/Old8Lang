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

partial class StaticSemanticAnalyzer
{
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

} 
