using System.Collections;
using Old8Lang.Syntax;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Runtime;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.TypeSystem;
using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Visitor;

partial class CompilerVisitor
{
    private static string ToLanguageTypeName(Type type)
    {
        if (type == typeof(int)) return "int";
        if (type == typeof(double)) return "double";
        if (type == typeof(string)) return "string";
        if (type == typeof(bool)) return "bool";
        if (type == typeof(char)) return "char";
        if (type == typeof(object)) return "object";
        return type.Name;
    }

    /// <summary>
    /// 检查函数调用的实参静态类型是否与形参不兼容；是则发射运行期 TypeError 并返回 true。
    /// </summary>
    private static bool TryEmitArgumentTypeMismatch(Instance node, System.Reflection.ParameterInfo[] parameters,
        List<LangId>? funcParams, ILGenerator ilGenerator, LocalManager local,
        Type returnType, out Type emittedReturnType)
    {
        emittedReturnType = returnType;

        for (var index = 0; index < node.Ids.Count && index < parameters.Length; index++)
        {
            var argumentType = node.Ids[index].Accept(new TypeInferenceVisitor(local));
            if (argumentType is null)
            {
                continue;
            }

            var parameterType = parameters[index].ParameterType;
            var compatible = parameterType == argumentType ||
                             parameterType == typeof(object) || argumentType == typeof(object) ||
                             parameterType.IsAssignableFrom(argumentType) ||
                             (parameterType == typeof(double) &&
                              (argumentType == typeof(int) || argumentType == typeof(char))) ||
                             // int 形参只接受 char 的无损放宽；double 实参进 int 形参是截断，
                             // 解释器/VM 都按 TYPE_ERROR 处理。
                             (parameterType == typeof(int) && argumentType == typeof(char));
            if (compatible)
            {
                continue;
            }

            var parameterName = index < (funcParams?.Count ?? 0)
                ? funcParams![index].IdName
                : parameters[index].Name ?? $"参数{index + 1}";

            ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(parameterType));
            ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(argumentType));
            ilGenerator.Emit(OpCodes.Ldstr, parameterName);
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowParameterMismatch))!);

            if (returnType == typeof(void))
            {
                ilGenerator.Emit(OpCodes.Pop);
            }
            else if (returnType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
            }
            else if (returnType != typeof(object))
            {
                ilGenerator.Emit(OpCodes.Castclass, returnType);
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// 为同名重载候选打分：返回负值表示实参静态类型与该候选不兼容，不能选中。
    /// 打分用于在「参数个数相同」的重载之间挑最合适的版本（精确匹配 &gt; 可赋值/装箱 &gt; 无损数值放宽）。
    /// 与解释器/VM 语义对齐：double 实参不会隐式落到 int 形参（那会截断小数点后的值），
    /// 因此这类有损收窄一律视为不兼容，让调用回落到泛型特化或运行期判定。
    /// </summary>
    internal static int ScoreOverloadCandidate(MethodInfo method, Type?[] argumentTypes)
    {
        var parameters = method.GetParameters();
        var score = 0;

        for (var index = 0; index < argumentTypes.Length && index < parameters.Length; index++)
        {
            var parameterType = parameters[index].ParameterType;
            var argumentType = argumentTypes[index];

            // 静态类型未知（object/null）：按原宽松策略处理，由运行期决定。
            if (argumentType is null || argumentType == typeof(object))
                continue;

            if (parameterType == argumentType)
            {
                score += 4;
                continue;
            }

            if (parameterType == typeof(object))
            {
                score += 1;
                continue;
            }

            if (parameterType.IsAssignableFrom(argumentType))
            {
                score += 2;
                continue;
            }

            // 无损放宽：int/char 实参可进 double 形参（三模式一致）。
            if (parameterType == typeof(double) &&
                (argumentType == typeof(int) || argumentType == typeof(char)))
            {
                score += 1;
                continue;
            }

            if (parameterType == typeof(int) && argumentType == typeof(char))
            {
                score += 1;
                continue;
            }

            // 其他值类型进 string 形参（ToString 转换）：解释器/VM 的形参类型校验会拒绝
            // 非 string 实参，这里同样视为不兼容，避免静默改变调用语义。
            if (parameterType == typeof(string) && argumentType.IsValueType)
                return -1;

            // 含 double/decimal 等浮点实参进整型形参的有损收窄：不兼容。
            return -1;
        }

        return score;
    }

    private bool TryResolveBusinessClassType(string name, out Type? classType)
    {
        if (local.ClassVar.TryGetValue(name, out var candidate) &&
            BusinessErrorRuntime.TryGetInfo(candidate, out _))
        {
            classType = candidate;
            return true;
        }

        if (local.InClassEnv is TypeBuilder building && building.Name == name &&
            BusinessErrorRuntime.TryGetInfo(building, out _))
        {
            classType = building;
            return true;
        }

        classType = null;
        return false;
    }

    private static bool IsKnownClassConstructionName(string name, LocalManager local)
    {
        if (local.ClassVar.ContainsKey(name))
            return true;
        if (local.InClassEnv is TypeBuilder building && building.Name == name)
            return true;
        return local.ClassVar.Any(pair => pair.Key == name && pair.Value is TypeBuilder);
    }

    private sealed record InitCandidate(
        MethodInfo Method,
        Type[] ParameterTypes,
        string[] ParameterNames,
        LangExpression?[]? Defaults);

    private sealed record InitCallBinding(
        MethodInfo Method,
        Type[] ParameterTypes,
        LangExpression[] Arguments);

    private sealed record InitBindFailure(
        string Message,
        SourcePosition Position);

    private static bool IsDeclaredInitializer(MethodInfo method)
    {
        var parameters = method.GetParameters();
        if (parameters.Length == 0)
            return true;
        return parameters.All(parameter => !string.IsNullOrEmpty(parameter.Name));
    }

    private static List<InitCandidate> CollectDeclaredInitCandidates(Type classType, LocalManager local)
    {
        var candidates = new List<InitCandidate>();
        Type? completedStart = null;

        if (classType is TypeBuilder typeBuilder)
        {
            for (Type? current = typeBuilder; current is TypeBuilder currentBuilder; current = currentBuilder.BaseType)
            {
                if (local.BuildingClassMethods.TryGetValue(currentBuilder, out var pendingMethods))
                {
                    foreach (var pending in pendingMethods)
                    {
                        if (pending.Name != "init" || pending.IsStatic)
                            continue;
                        local.TryGetClassMethodDefaults(currentBuilder, "init", pending.ParameterTypes.Length,
                            out var defaults);
                        candidates.Add(new InitCandidate(
                            pending.Method,
                            pending.ParameterTypes,
                            pending.ParameterNames,
                            defaults.Length == pending.ParameterTypes.Length ? defaults : null));
                    }

                    if (candidates.Count > 0)
                        return candidates;
                }

                if (currentBuilder.BaseType is { } baseType &&
                    baseType is not TypeBuilder &&
                    baseType != typeof(object) &&
                    baseType != typeof(LangObject))
                {
                    completedStart = baseType;
                }
            }
        }
        else
        {
            completedStart = classType;
        }

        if (completedStart is null)
            return candidates;

        var currentType = completedStart;
        while (currentType is not null && currentType != typeof(object) && currentType != typeof(LangObject))
        {
            var declared = currentType
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(method => method.Name == "init" && IsDeclaredInitializer(method));
            foreach (var method in declared)
            {
                var parameters = method.GetParameters();
                local.TryGetClassMethodDefaults(currentType, "init", parameters.Length, out var defaults);
                candidates.Add(new InitCandidate(
                    method,
                    parameters.Select(parameter => parameter.ParameterType).ToArray(),
                    parameters.Select(parameter => parameter.Name ?? string.Empty).ToArray(),
                    defaults.Length == parameters.Length ? defaults : null));
            }

            if (candidates.Count > 0)
                return candidates;

            currentType = currentType.BaseType;
        }

        return candidates;
    }

    private InitCallBinding BindInitArguments(Instance node, List<InitCandidate> candidates)
    {
        var positioned = node.Ids;
        var named = node.NamedArgs ?? new List<NamedArgument>();

        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var namedArg in named)
        {
            if (!seenNames.Add(namedArg.Name))
            {
                throw new ArgumentError(namedArg.Position,
                    $"命名参数 '{namedArg.Name}' 重复指定");
            }
        }

        InitCallBinding? bestBinding = null;
        var bestScore = int.MinValue;
        foreach (var candidate in candidates)
        {
            if (!TryBindInitCandidate(node, candidate, out var binding, out _, out var score))
                continue;

            if (bestBinding is null || score > bestScore)
            {
                bestBinding = binding;
                bestScore = score;
            }
        }

        if (bestBinding is not null)
            return bestBinding;

        var diagnosticCandidate = candidates
            .FirstOrDefault(candidate => named.All(namedArg =>
                candidate.ParameterNames.Contains(namedArg.Name, StringComparer.Ordinal)))
            ?? candidates.FirstOrDefault(candidate =>
                candidate.ParameterTypes.Length == positioned.Count + named.Count)
            ?? candidates[0];

        if (!TryBindInitCandidate(node, diagnosticCandidate, out _, out var failure, out _))
        {
            throw new ArgumentError(failure!.Position, failure.Message);
        }

        throw new ArgumentError(node.Position, "参数错误：无法绑定 init 参数");
    }

    private bool TryBindInitCandidate(
        Instance node,
        InitCandidate candidate,
        out InitCallBinding? binding,
        out InitBindFailure? failure,
        out int score)
    {
        binding = null;
        failure = null;
        score = 0;

        var positioned = node.Ids;
        var named = node.NamedArgs ?? new List<NamedArgument>();
        var hasNamed = named.Count > 0;
        var parameterCount = candidate.ParameterTypes.Length;

        if (positioned.Count > parameterCount)
        {
            failure = hasNamed
                ? new InitBindFailure(
                    $"函数 'init' 期望最多 {parameterCount} 个参数，但位置参数提供了 {positioned.Count} 个",
                    node.Position)
                : new InitBindFailure(
                    $"函数 'init' 期望最多 {parameterCount} 个参数，但实际提供了 {positioned.Count} 个参数",
                    node.Position);
            return false;
        }

        var slots = new LangExpression?[parameterCount];
        for (var i = 0; i < positioned.Count; i++)
            slots[i] = positioned[i];

        foreach (var namedArg in named)
        {
            var index = Array.FindIndex(candidate.ParameterNames,
                name => string.Equals(name, namedArg.Name, StringComparison.Ordinal));
            if (index < 0)
            {
                failure = new InitBindFailure(
                    $"函数 'init' 没有名为 '{namedArg.Name}' 的参数",
                    namedArg.Position);
                return false;
            }

            if (slots[index] is not null)
            {
                failure = new InitBindFailure(
                    $"参数 '{namedArg.Name}' 已经通过位置参数提供，不能重复指定",
                    namedArg.Position);
                return false;
            }

            slots[index] = namedArg.Value;
        }

        for (var i = 0; i < parameterCount; i++)
        {
            if (slots[i] is not null)
                continue;

            var defaultValue = candidate.Defaults is not null && i < candidate.Defaults.Length
                ? candidate.Defaults[i]
                : null;
            if (defaultValue is not null)
            {
                slots[i] = defaultValue;
                continue;
            }

            var parameterName = i < candidate.ParameterNames.Length &&
                                !string.IsNullOrEmpty(candidate.ParameterNames[i])
                ? candidate.ParameterNames[i]
                : $"参数{i}";
            failure = hasNamed
                ? new InitBindFailure(
                    $"函数 'init' 的必需参数 '{parameterName}' (第{i + 1}个参数) 未提供值",
                    node.Position)
                : new InitBindFailure(
                    $"函数 'init' 的参数 '{parameterName}' 缺少实参且没有默认值",
                    node.Position);
            return false;
        }

        if (positioned.Count + named.Count == parameterCount)
            score += 100;
        if (candidate.Defaults is not null)
            score += 10;
        score += named.Count;

        foreach (var namedArg in named)
        {
            var parameterIndex = Array.FindIndex(candidate.ParameterNames,
                name => string.Equals(name, namedArg.Name, StringComparison.Ordinal));
            if (parameterIndex >= 0)
                score += ScoreInitArgumentType(parameterIndex, namedArg.Value, candidate);
        }

        for (var i = 0; i < positioned.Count; i++)
            score += ScoreInitArgumentType(i, positioned[i], candidate);

        binding = new InitCallBinding(candidate.Method, candidate.ParameterTypes,
            slots.Select(slot => slot!).ToArray());
        return true;
    }

    private int ScoreInitArgumentType(int parameterIndex, LangExpression argument, InitCandidate candidate)
    {
        var targetType = candidate.ParameterTypes[parameterIndex];
        if (targetType == typeof(object))
            return 0;

        var argumentType = argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (argumentType == typeof(object))
            return 0;
        if (targetType == argumentType)
            return 2;
        if (targetType.IsAssignableFrom(argumentType))
            return 1;
        return 0;
    }

    public object? VisitInstance(Instance node)
    {
        // 内建类形式构造函数：TaskCompletionSource() / CancellationTokenSource([timeoutMs])
        if (node.Id.IdName == "TaskCompletionSource" && !local.ClassVar.ContainsKey("TaskCompletionSource"))
        {
            if (node.Ids.Count != 0)
            {
                throw new Old8Lang.Error.ArgumentError(node.Position,
                    $"TaskCompletionSource 构造函数期望 0 个参数，但提供了 {node.Ids.Count} 个");
            }

            ilGenerator.Emit(OpCodes.Call,
                typeof(Old8Lang.Compiler.Helpers.IlCompletionSourceHelper)
                    .GetMethod(nameof(Old8Lang.Compiler.Helpers.IlCompletionSourceHelper.CreateTaskCompletionSource))!);
            return null;
        }

        if (node.Id.IdName == "CancellationTokenSource" && !local.ClassVar.ContainsKey("CancellationTokenSource"))
        {
            if (node.Ids.Count == 0)
            {
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Compiler.Helpers.IlCompletionSourceHelper)
                        .GetMethod(nameof(Old8Lang.Compiler.Helpers.IlCompletionSourceHelper.CreateCancellationTokenSource))!);
                return null;
            }

            if (node.Ids.Count == 1)
            {
                node.Ids[0].Accept(this);
                var delayType = node.Ids[0].Accept(new TypeInferenceVisitor(local));
                if (delayType == typeof(object))
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
                }

                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Compiler.Helpers.IlCompletionSourceHelper)
                        .GetMethod(nameof(Old8Lang.Compiler.Helpers.IlCompletionSourceHelper.CreateCancellationTokenSourceWithDelay))!);
                return null;
            }

            throw new Old8Lang.Error.ArgumentError(node.Position,
                $"CancellationTokenSource 构造函数期望 0 或 1 个参数，但提供了 {node.Ids.Count} 个");
        }

        // from "Module" import { F }：直接调用导入的标准库函数
        if (StandardLibraryILHelper.TryResolveFunction(node, local, out var importedFunction, out _))
        {
            StandardLibraryILHelper.EmitFunctionCall(importedFunction, node, ilGenerator, local);
            return null;
        }

        if (LangErrorTypes.IsConstructible(node.Id.IdName) &&
            !LangErrorBridge.IsUserShadowed(local, node.Id.IdName))
        {
            EmitErrorConstructCall(node.Id.IdName, node.Ids, node.NamedArgs, node.Position);
            return null;
        }

        if ((node.NamedArgs?.Count ?? 0) > 0 &&
            !local.DelegateVar.ContainsKey(node.Id.IdName) &&
            !local.LocalDelegateTypes.ContainsKey(node.Id.IdName) &&
            !local.FuncParameters.ContainsKey(node.Id.IdName) &&
            !local.HasLocalBinding(node.Id.IdName) &&
            !local.GenericFunctions.ContainsKey(node.Id.IdName) &&
            TryResolveBusinessClassType(node.Id.IdName, out var namedBusinessType))
        {
            EmitBusinessNamedConstruction(node, namedBusinessType!);
            return null;
        }

        // 调用实参展开（...args）：先按原始项求值并收集，再交给运行期绑定器完成
        // 展开、命名重排、默认值、params 与重载选择，不在 IL 侧回退到解释器函数体。
        if (node.Ids.Any(argument => argument is SpreadElementExpression))
        {
            var spreadCandidates = BuildSpreadCandidates(node.Id.IdName, local);
            if (spreadCandidates.Count > 0)
            {
                EmitSpreadFunctionCall(node, spreadCandidates, ilGenerator, local);
                return null;
            }
            if (local.GenericFunctions.TryGetValue(node.Id.IdName, out var spreadGenericFunc))
            {
                var spreadArgTypes = node.Ids
                    .Select(id => InferGenericSpreadArgumentType(id, local))
                    .ToList();
                var spreadTypeArgs = GenericMethodSpecializer.InferTypeArguments(
                    spreadGenericFunc, spreadArgTypes, local);
                if (spreadTypeArgs is not null)
                {
                    EmitGenericSpreadCall(node.Ids, node.NamedArgs, node.Position, node.Id.IdName,
                        spreadTypeArgs);
                    return null;
                }
            }
        }

        // 纯位置调用：已注册函数但实参数量少于必需参数时，编译期就报 ArgumentError
        // （解释器/VM 在运行期报；这里属于 IL 类型检查的一部分，避免生成错误调用）。
        if ((node.NamedArgs?.Count ?? 0) == 0)
        {
            var positionalCandidates = FindFunctionParameterCandidates(node.Id.IdName, local);
            if (positionalCandidates.Count > 0)
            {
                var canAccept = positionalCandidates.Any(parameters =>
                {
                    if (parameters.Any(parameter => parameter.IsParams))
                    {
                        return true;
                    }

                    var required = parameters.Count(parameter => parameter.DefaultValue is null);
                    return node.Ids.Count >= required && node.Ids.Count <= parameters.Count;
                });

                if (!canAccept)
                {
                    var minRequired = positionalCandidates.Min(parameters =>
                        parameters.Any(parameter => parameter.IsParams)
                            ? 0
                            : parameters.Count(parameter => parameter.DefaultValue is null));
                    var maxAccepted = positionalCandidates.Max(parameters =>
                        parameters.Any(parameter => parameter.IsParams)
                            ? int.MaxValue
                            : parameters.Count);
                    var message = node.Ids.Count < minRequired
                        ? $"函数 '{node.Id.IdName}' 的参数不足：期望至少 {minRequired} 个，实际 {node.Ids.Count} 个"
                        : $"函数 '{node.Id.IdName}' 的参数过多：最多接受 {maxAccepted} 个，实际 {node.Ids.Count} 个";
                    throw new Old8Lang.Error.ArgumentError(node.Position, message);
                }
            }
        }

        // 词法用户绑定优先于同名内置函数（T16）：已有用户函数/局部委托/类/泛型函数
        // 等绑定时，调用按用户绑定编译，不再回落到全局函数注册表。
        var hasUserBinding = node.HasUserBinding(local);

        // 命名实参统一交给解释器语义执行：编译后的委托按位置调用，
        // 这里由 IlRuntimeFunctions.InvokeInstance 重建 Instance，
        // 完成命名重排/默认值/重复参数等校验（与解释器一致）。
        if ((node.NamedArgs?.Count ?? 0) > 0 &&
            !IsKnownClassConstructionName(node.Id.IdName, local))
        {
            var candidates = FindFunctionParameterCandidates(node.Id.IdName, local);
            if (candidates.Count > 0)
            {
                Exception? firstError = null;
                var matched = false;
                foreach (var candidate in candidates)
                {
                    try
                    {
                        ValidateNamedArguments(node, candidate);
                        matched = true;
                        break;
                    }
                    catch (Exception error)
                    {
                        firstError ??= error;
                    }
                }

                if (!matched && firstError is not null)
                {
                    throw firstError;
                }

                // 接收者是局部函数值（lambda 赋值）时，编译期按形参名重排成位置调用。
                if (matched && (local.GetLocalVar(node.Id.IdName) is not null ||
                    local.TryGetCapturedLocal(node.Id.IdName, out _) &&
                    local.LocalDelegateTypes.ContainsKey(node.Id.IdName)))
                {
                    var declared = candidates.First(candidate =>
                    {
                        try
                        {
                            ValidateNamedArguments(node, candidate);
                            return true;
                        }
                        catch
                        {
                            return false;
                        }
                    });

                    var ordered = new List<LangExpression>();
                    for (var index = 0; index < declared.Count; index++)
                    {
                        if (index < node.Ids.Count)
                        {
                            ordered.Add(node.Ids[index]);
                            continue;
                        }

                        var named = node.NamedArgs!.FirstOrDefault(argument =>
                            argument.Name == declared[index].IdName);
                        // params 参数没有默认值：与解释器一致地补一个空数组，
                        // 否则会把 null 当成实参节点传入。
                        if (named is null && declared[index].DefaultValue is null && declared[index].IsParams)
                        {
                            ordered.Add(new ArrayLangValue(new List<LangExpression>(), elementType: null,
                                declared[index].Position));
                            continue;
                        }

                        ordered.Add(named?.Value ?? declared[index].DefaultValue!);
                    }

                    var reordered = new Instance(node.Id, ordered, [], node.Position);
                    reordered.Accept(this);
                    return typeof(object);
                }
            }

            // 已注册全局函数的命名实参：按参数名重排后直接生成原生 IL，
            // 不回退到解释器（回退会把原生集合变成解释器值副本，容量提示等状态随之丢失）。
            if (!hasUserBinding && TryEmitNamedGlobalFunctionCall(node, ilGenerator, local, out var namedGlobalReturnType))
            {
                return namedGlobalReturnType;
            }

            // 类体内裸方法名 + 命名实参（Todo 2063）：按当前正在构建的类解析同类方法，
            // 复用 this.method(命名实参) 的发射（按形参名重排后在类内直接 call/callvirt）。
            // 否则会落到解释器桥接，而桥接的执行管理器里没有类静态方法的绑定，报 NAME_ERROR。
            if (local.InClassEnv is TypeBuilder namedImplicitType &&
                local.TryResolveBuildingMethod(namedImplicitType, node.Id.IdName, node.Ids.Count,
                    node.NamedArgs!.Select(argument => argument.Name).ToArray(), null,
                    out _, out _))
            {
                return DotOperatorILHelper.GenerateInstanceMethodCall(
                    new ThisExpression(node.Position), node, ilGenerator, local, namedImplicitType,
                    new Operation(null, LangTokenType.Dot, null, node.Position));
            }

            EmitInstanceCallViaInterpreter(node, ilGenerator, local);
            return typeof(object);
        }

        // 首先尝试通过全局函数注册器生成 IL 代码
        if (!hasUserBinding && node.TryGenerateGlobalFunctionIl(ilGenerator, local))
        {
            return null;
        }

        if (node.TryEmitLocalDelegateCall(ilGenerator, local))
        {
            return null;
        }

        // 查找匹配的方法
        MethodInfo? matchingMethod = null;
        List<LangId>? funcParams = null;
        string? matchedDelegateKey = null;
        Dictionary<string, ITypeInfo>? inferredTypeArgumentInfos = null;
        // 形参个数匹配、但实参静态类型全部不兼容的候选：泛型也接不住时用它报 TYPE_ERROR。
        (MethodInfo Method, List<LangId>? FuncParams)? pendingOverloadMismatch = null;

        // 首先，尝试通过实际参数类型构建键进行精确匹配
        var actualParamTypes = node.Ids.Select(id => id.Accept(new TypeInferenceVisitor(local))).ToArray();
        var actualParamTypeNames = string.Join("_", actualParamTypes.Select(t => t?.Name ?? "object"));
        var exactDelegateKey = $"{node.Id.IdName}${actualParamTypeNames}";
        // 局部 lambda/委托是词法函数绑定：不能因同名顶层函数已登记在 DelegateVar 中而改调全局函数。
        var isLexicalFunctionBinding = local.LocalDelegateTypes.ContainsKey(node.Id.IdName);

        if (!isLexicalFunctionBinding && local.DelegateVar.TryGetValue(exactDelegateKey, out var exactResult))
        {
            matchingMethod = exactResult;
            local.FuncParameters.TryGetValue(exactDelegateKey, out funcParams);
            matchedDelegateKey = exactDelegateKey;
        }
        else if (!isLexicalFunctionBinding)
        {
            // 精确键未命中时，不再只看参数个数就取第一个候选：同名同参数个数的重载里，
            // 必须按实参静态类型挑最合适的那个。否则 double 实参会落到 int 重载并被截断
            // （解释器/VM 对 double → int 是 TYPE_ERROR，不会隐式转换）。
            // 若当前参数个数组内没有任何类型兼容的候选（例如只有 int/string 专用重载时传 double），
            // 继续尝试需要补默认参数的更多形参版本，仍找不到就交给下方的泛型特化兜底。
            MethodInfo? arityOnlyMethod = null;
            List<LangId>? arityOnlyFuncParams = null;

            for (var paramCount = node.Ids.Count; matchingMethod is null && paramCount <= node.Ids.Count + 10; paramCount++)
            {
                MethodInfo? bestMethod = null;
                string? bestKey = null;
                List<LangId>? bestFuncParams = null;
                var bestScore = -1;

                foreach (var (key, result) in local.DelegateVar)
                {
                    if (!key.StartsWith($"{node.Id.IdName}$", StringComparison.Ordinal))
                        continue;

                    var methodParams = result.GetParameters();
                    if (methodParams.Length != paramCount)
                        continue;

                    local.FuncParameters.TryGetValue(key, out var candidateFuncParams);

                    if (candidateFuncParams is not null && node.Ids.Count <= methodParams.Length)
                    {
                        // 计算必需参数的数量（没有默认值的参数）
                        var requiredParamsCount = candidateFuncParams.Count(t => t.DefaultValue is null);
                        if (node.Ids.Count < requiredParamsCount)
                            continue;
                    }
                    else if (methodParams.Length != node.Ids.Count)
                    {
                        continue;
                    }

                    var score = ScoreOverloadCandidate(result, actualParamTypes);
                    if (score < 0)
                    {
                        // 记住「形参个数匹配但类型不兼容」的候选：若泛型也兜不住，
                        // 用它发与解释器/VM 一致的 TYPE_ERROR。
                        arityOnlyMethod ??= result;
                        arityOnlyFuncParams ??= candidateFuncParams;
                        continue;
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestMethod = result;
                        bestKey = key;
                        bestFuncParams = candidateFuncParams;
                    }
                }

                if (bestMethod is not null)
                {
                    matchingMethod = bestMethod;
                    funcParams = bestFuncParams;
                    matchedDelegateKey = bestKey;
                }
            }

            if (matchingMethod is null && arityOnlyMethod is not null)
            {
                // 泛型特化兜底在下方进行；只有泛型也接不住时才在这里报类型错误。
                pendingOverloadMismatch = (arityOnlyMethod, arityOnlyFuncParams);
            }
        }

        if (!isLexicalFunctionBinding && matchingMethod is null && local.GenericFunctions.TryGetValue(node.Id.IdName, out var genericFunc))
        {
            var inferred = GenericMethodSpecializer.InferTypeArgumentsDetailed(genericFunc, node.Ids, local);

            if (inferred != null)
            {
                inferredTypeArgumentInfos = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal);
                foreach (var (name, sourceName) in inferred.SourceNames)
                {
                    inferredTypeArgumentInfos[name] = new PrimitiveTypeInfo(sourceName);
                }

                // 创建特化版本
                matchingMethod = GenericMethodSpecializer.CreateSpecialization(
                    genericFunc, inferred.Types, local, inferred.SourceNames);
                // 使用函数定义的 Ids 作为参数信息
                funcParams = genericFunc.Ids;
                matchedDelegateKey = GenericMethodSpecializer.BuildSpecializationKey(
                    node.Id.IdName,
                    genericFunc.GenericParameters!.Select(p =>
                        inferred.SourceNames.TryGetValue(p.Name, out var sourceName)
                            ? sourceName
                            : inferred.Types[p.Name].Name));
            }
        }

        // 泛型兜底也没接住，而存在「形参个数匹配、类型不兼容」的重载：与解释器/VM 一致，
        // 发运行期 TYPE_ERROR（例如只有 int 专用重载时传 double），不再生成截断调用。
        if (matchingMethod is null && pendingOverloadMismatch is { } overloadMismatch)
        {
            if (TryEmitArgumentTypeMismatch(node, overloadMismatch.Method.GetParameters(),
                    overloadMismatch.FuncParams, ilGenerator, local, overloadMismatch.Method.ReturnType, out _))
            {
                return null;
            }
        }

        if (matchingMethod is null)
        {
            // 名字不是委托类型的局部变量、也不是已知函数：可能是静态类型为 object 的
            // 函数值（函数返回值、集合里取出的函数值）。此时按运行期实际委托调用，
            // 不能落到下面的「当类名构造实例」分支（那里找不到类会发 ldnull，
            // 结果静默变成 null）。
            if (local.GetLocalVar(node.Id.IdName) is { } functionLocal)
            {
                if (local.AsyncStateMachineGenerator is not { } sm ||
                    !sm.TryLoadVariable(ilGenerator, node.Id.IdName))
                {
                    local.EmitCheckDeletionFlag(ilGenerator, node.Id.IdName);
                    ilGenerator.Emit(OpCodes.Ldloc, functionLocal);
                }
                else
                {
                    sm.EmitCheckDeletionValid(ilGenerator, node.Id.IdName);
                }

                return EmitInvokeFunctionValueCallTyped(ilGenerator, local, node);
            }

            // 闭包捕获的函数值：lambda 里调用外层变量（如装饰器的 f）时，
            // 从当前闭包环境数组取值，再按函数值动态调用。
            if (local.TryGetCapturedLocal(node.Id.IdName, out var capturedFunction))
            {
                local.EmitLoadCapturedLocalGuarded(ilGenerator, node.Id.IdName, capturedFunction);
                return EmitInvokeFunctionValueCallTyped(ilGenerator, local, node);
            }

            // 函数参数调用（高阶函数）：命名函数的参数记录在 ArgumentIndices 里，
            // 不在 LocalVar；直接 ldarg 后按函数值动态调用。
            if (local.ArgumentIndices.TryGetValue(node.Id.IdName, out var parameterIndex))
            {
                local.EmitCheckDeletionFlag(ilGenerator, node.Id.IdName);
                ilGenerator.Emit(OpCodes.Ldarg, parameterIndex);
                return EmitInvokeFunctionValueCallTyped(ilGenerator, local, node);
            }

            // 异步状态机内部定义的局部函数值（如嵌套 async lambda）存储在状态机字段中
            if (local.AsyncStateMachineGenerator is not null &&
                local.AsyncStateMachineGenerator.TryLoadVariable(ilGenerator, node.Id.IdName))
            {
                local.AsyncStateMachineGenerator.EmitCheckDeletionValid(ilGenerator, node.Id.IdName);

                return EmitInvokeFunctionValueCallTyped(ilGenerator, local, node);
            }

            // 顶层全局槽位保存的函数值（如顶层 lambda 在具名函数内被调用）
            if (local.Globals is { } globalSlots && globalSlots.IsSlotScoped(node.Id.IdName))
            {
                Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitLoadGlobal(
                    ilGenerator, local, globalSlots.ResolveSlotName(node.Id.IdName),
                    globalSlots.GetScopedType(node.Id.IdName));
                return EmitInvokeFunctionValueCallTyped(ilGenerator, local, node);
            }

            // 类方法体内的裸实例方法调用（隐式 this，Todo 1598）：解释器/VM 在无同名
            // 全局或局部绑定时按实例方法解析；IL 此前落到下方的类构造分支，报
            // NAME_ERROR。复用 this.method() 的实例调用发射，运行期按实际类型分派。
            // 命名实参的裸调用在上方命名实参分支里已按同类方法重排（Todo 2063）。
            if (local.InClassEnv is TypeBuilder implicitThisType &&
                local.TryResolveBuildingMethod(implicitThisType, node.Id.IdName, node.Ids.Count,
                    null,
                    node.Ids.Select(argument => argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object))
                        .ToArray(),
                    out _, out _))
            {
                var implicitReturnType = DotOperatorILHelper.GenerateInstanceMethodCall(
                    new ThisExpression(node.Position), node, ilGenerator, local, implicitThisType,
                    new Operation(null, LangTokenType.Dot, null, node.Position));
                // 语言层 void 是 VoidLangValue 单例：CLR 方法返回 void 时调用点要补压该单例，
                // 与显式 this.method() 的发射保持一致，避免语句丢弃 Pop 空栈。
                if (implicitReturnType == typeof(void))
                {
                    EmitVoidValueInstance(ilGenerator);
                    return typeof(VoidLangValue);
                }

                return implicitReturnType;
            }

            var classType = local.ClassVar.GetValueOrDefault(node.Id.IdName);
            if (classType is null)
            {
                // 如果找不到类类型，可能是因为类还在编译中
                // 检查是否有对应的TypeBuilder
                if (local.InClassEnv?.Name == node.Id.IdName && local.InClassEnv is TypeBuilder builder)
                {
                    classType = builder;
                }
                else
                {
                    // 在当前编译上下文中查找未完成的类型
                    foreach (var kv in local.ClassVar)
                    {
                        if (kv.Key == node.Id.IdName && kv.Value is TypeBuilder)
                        {
                            classType = kv.Value;
                            break;
                        }
                    }

                    if (classType is null)
                    {
                        // 泛型类没有带类型参数时，IL 模式不做「由构造函数实参推断」，
                        // 此前会静默发 ldnull，随后调用实例方法变成 NRE。这里明确报错。
                        if (local.GenericClasses.TryGetValue(node.Id.IdName, out var genericTypeTemplate))
                        {
                            // 由构造函数实参推断类型参数：按 init 的形参注解与实参静态类型匹配。
                            // 全部泛型参数都能推断出来时才特化；否则仍要求显式书写。
                            var initTemplate = genericTypeTemplate.Variates
                                .Select(pair => pair.Value)
                                .OfType<FuncLangValue>()
                                .FirstOrDefault(func => func.Id?.IdName == "init");

                            var argumentTypes = node.Ids
                                .Select(argument => argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object))
                                .ToList();

                            var inferredMapping = initTemplate?.Ids is { } initParameters
                                ? GenericMethodSpecializer.InferTypeArgumentsFromAnnotations(
                                    initParameters.Select(parameter => parameter.AssumptionType).ToList(), argumentTypes)
                                : null;

                            if (inferredMapping is not null &&
                                genericTypeTemplate.GenericParameters is { } genericParameters &&
                                genericParameters.All(parameter => inferredMapping.ContainsKey(parameter.Name)))
                            {
                                var typeArgumentNames = genericParameters
                                    .Select(parameter => ToLanguageTypeName(inferredMapping[parameter.Name]))
                                    .ToList();

                                var instantiation = new GenericInstanceExpression(
                                    node.Id, typeArgumentNames, node.Ids.ToList(), node.Position);
                                instantiation.HandleGenericClassInstantiation(ilGenerator, local, node.Id.IdName);
                                return null;
                            }

                            throw new CompilerException(
                                $"IL 模式无法从构造函数实参推断泛型类 '{node.Id.IdName}' 的类型参数；" +
                                $"请显式写成 {node.Id.IdName}<int>(...)",
                                node.Position);
                        }

                        // 编译期无法直接解析（相互递归的后定义函数、命名实参、params 变参、
                        // 或真正未定义的函数）：重建 Instance 交给解释器执行。
                        EmitInstanceCallViaInterpreter(node, ilGenerator, local);
                        return typeof(object);
                    }
                }
            }

            if (classType.IsEnum)
            {
                // 枚举类型不可作为构造函数调用；与解释器一致的运行期语言错误（可被 try/catch 捕获）。
                ilGenerator.Emit(OpCodes.Ldstr, $"对象 '{node.Id.IdName}' (类型: Value) 不可调用");
                ilGenerator.Emit(OpCodes.Call,
                    typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowInvalidOperation))!);
                return typeof(object);
            }

            if (node.Ids.Any(argument => argument is SpreadElementExpression) &&
                (node.Initializers is null || node.Initializers.Count == 0) &&
                DotOperatorILHelper.TryEmitSpreadConstructorCall(classType, node, ilGenerator, local, node.Position))
            {
                return null;
            }

            // 获取默认构造函数
            ConstructorInfo? constructorInfo = null;
            if (classType is TypeBuilder)
            {
                if (local.CurrentConstructorBuilder != null && local.InClassEnv == classType)
                {
                    // 如果是在当前正在编译的类中，使用ConstructorBuilder
                    constructorInfo = local.CurrentConstructorBuilder;
                }
                else
                {
                    constructorInfo = classType.GetConstructor(Type.EmptyTypes);
                }
            }
            else
            {
                constructorInfo = classType.GetConstructor(Type.EmptyTypes);
            }

            if (constructorInfo is not null)
            {
                ilGenerator.Emit(OpCodes.Newobj, constructorInfo);
            }

            var localA = ilGenerator.DeclareLocal(classType);
            ilGenerator.Emit(OpCodes.Stloc, localA);
            var isBusinessInstance = BusinessErrorRuntime.TryGetInfo(classType, out _);
            if (isBusinessInstance)
            {
                EmitBusinessBindInstance(localA);
            }

            var initCandidates = CollectDeclaredInitCandidates(classType, local);
            MethodInfo? initFunc = null;
            InitCallBinding? initBinding = null;
            if (initCandidates.Count > 0)
            {
                initBinding = BindInitArguments(node, initCandidates);
                initFunc = initBinding.Method;
            }

            if (initFunc is not null)
            {
                var initArgLocals = new LocalBuilder[initBinding!.Arguments.Length];
                for (var i = 0; i < initBinding.Arguments.Length; i++)
                {
                    var argument = initBinding.Arguments[i];
                    var argumentType = argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    argument.Accept(this);
                    IlTypeCoercion.Emit(ilGenerator, argumentType, initBinding.ParameterTypes[i]);
                    // 全局槽等表达式的发射栈类型可能比推断类型更宽（实测为 object），
                    // 目标形参是非 object 引用类型时补一次铸铁，确保 IL 栈类型与签名一致。
                    if (!initBinding.ParameterTypes[i].IsValueType &&
                        initBinding.ParameterTypes[i] != typeof(object))
                    {
                        ilGenerator.Emit(OpCodes.Castclass, initBinding.ParameterTypes[i]);
                    }
                    initArgLocals[i] = ilGenerator.DeclareLocal(initBinding.ParameterTypes[i]);
                    ilGenerator.Emit(OpCodes.Stloc, initArgLocals[i]);
                }

                ilGenerator.Emit(OpCodes.Ldloc, localA);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Execution.PropertyInitGuard).GetMethod(
                        nameof(Old8Lang.Execution.PropertyInitGuard.Begin))!);
                ilGenerator.Emit(OpCodes.Ldloc, localA);
                foreach (var argLocal in initArgLocals)
                    ilGenerator.Emit(OpCodes.Ldloc, argLocal);
                ilGenerator.Emit(OpCodes.Callvirt, initFunc);
                if (initFunc.ReturnType != typeof(void))
                    ilGenerator.Emit(OpCodes.Pop);
                ilGenerator.Emit(OpCodes.Ldloc, localA);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Execution.PropertyInitGuard).GetMethod(
                        nameof(Old8Lang.Execution.PropertyInitGuard.End))!);
                if (isBusinessInstance)
                {
                    EmitBusinessEnsureInitialized(localA, node.Position);
                }
            }
            else if (isBusinessInstance)
            {
                EmitBusinessDefaultInitialization(localA, node.Ids,
                    node.NamedArgs ?? new List<NamedArgument>(), node.Position);
            }

            if (node.Initializers is { Count: > 0 })
            {
                foreach (var member in node.Initializers)
                {
                    var setter = DotOperatorILHelper.FindSyntheticPropertyAccessor(
                        classType, member.Name, isWrite: true, local, out _);
                    if (setter is not null)
                        DotOperatorILHelper.EnsureSyntheticAccessorAccessible(
                            setter, classType, local, member.Name, member.Position);
                    ilGenerator.Emit(OpCodes.Ldloc, localA);
                    ilGenerator.Emit(OpCodes.Ldstr, member.Name);
                    member.Value.Accept(this);
                    var memberValueType = member.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    if (memberValueType.IsValueType)
                        ilGenerator.Emit(OpCodes.Box, memberValueType);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Old8Lang.Execution.ObjectInitializerRuntime).GetMethod(
                            nameof(Old8Lang.Execution.ObjectInitializerRuntime.SetMemberGuarded))!);
                }
            }
            ilGenerator.Emit(OpCodes.Ldloc, localA);
            ilGenerator.Emit(OpCodes.Call,
                typeof(Old8Lang.Execution.ObjectInitializerRuntime).GetMethod(
                    nameof(Old8Lang.Execution.ObjectInitializerRuntime.ValidateRequired))!);
            ilGenerator.Emit(OpCodes.Pop);

            // 加载对象实例作为返回值
            ilGenerator.Emit(OpCodes.Ldloc, localA);
            return null;
        }

        // 处理所有类型的方法调用，包括DynamicMethod和MethodBuilder
        var matchingParams = matchingMethod.GetParameters();

        // 静态已知的参数类型不匹配：不能直接把 int/string 等不同栈类型 call 进委托，
        // 那会生成无效 IL。改为发运行期 TypeError（与解释器/VM 的 TYPE_ERROR 一致）。
        if (TryEmitArgumentTypeMismatch(node, matchingParams, funcParams, ilGenerator, local,
                matchingMethod.ReturnType, out var mismatchReturnType))
        {
            return mismatchReturnType == typeof(void) ? null : mismatchReturnType;
        }

        // 类方法体是动态程序集模块里的 MethodBuilder，ILGenerator 无法为另一个模块的
        // DynamicMethod（例如类方法体内声明的泛型嵌套函数特化）导入 Call 令牌，会抛
        // "Unable to import a global method or field from a different module"。
        // 与闭包路径一致：先在栈底放一个该签名的委托，实参照常加载，最后 Callvirt Invoke。
        // 闭包/lambda 体本身是 DynamicMethod（IsInDynamicMethod），不需要也不应走这里；
        // 异步状态机有自己的委托注册表路径。
        LocalBuilder? moduleBridgeDelegate = null;
        MethodInfo? moduleBridgeInvoke = null;
        if (matchingMethod is DynamicMethod &&
            local.InClassEnv is not null &&
            !local.IsInDynamicMethod &&
            local.AsyncStateMachineGenerator is null)
        {
            var bridgeSignature = matchingParams
                .Select(parameter => parameter.ParameterType)
                .Concat([matchingMethod.ReturnType])
                .ToArray();
            if (bridgeSignature.Length <= 17 &&
                !bridgeSignature.Any(static type => type.IsByRef || type.IsPointer))
            {
                var bridgeDelegateType = System.Linq.Expressions.Expression.GetDelegateType(bridgeSignature);
                // 委托实例在编译期登记到注册表，生成代码只嵌 id：ModuleBuilder 里的 IL
                // 引用不了 DynamicMethod 的 ldftn 令牌，但可以正常引用注册表的静态方法。
                var bridgeId = CompiledDelegateRegistry.RegisterFunctionValue(matchingMethod);
                moduleBridgeDelegate = ilGenerator.DeclareLocal(bridgeDelegateType);
                ilGenerator.Emit(OpCodes.Ldc_I4, bridgeId);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(CompiledDelegateRegistry).GetMethod(nameof(CompiledDelegateRegistry.Get))!);
                ilGenerator.Emit(OpCodes.Castclass, bridgeDelegateType);
                ilGenerator.Emit(OpCodes.Stloc, moduleBridgeDelegate);
                ilGenerator.Emit(OpCodes.Ldloc, moduleBridgeDelegate);
                moduleBridgeInvoke = bridgeDelegateType.GetMethod("Invoke");
            }
        }

        // 检查是否有 params 参数
        int paramsIndex = -1;
        if (funcParams is not null)
        {
            for (int i = 0; i < funcParams.Count; i++)
            {
                if (funcParams[i].IsParams)
                {
                    paramsIndex = i;
                    break;
                }
            }
        }

        // 如果有 params 参数，需要特殊处理
        if (paramsIndex >= 0)
        {
            // 加载 params 之前的普通参数
            for (var i = 0; i < paramsIndex; i++)
            {
                if (i < node.Ids.Count)
                {
                    var id = node.Ids[i];
                    id.Accept(this);

                    // 参数类型匹配和转换
                    if (i < matchingParams.Length)
                    {
                        var paramType = matchingParams[i].ParameterType;
                        var idType = id.Accept(new TypeInferenceVisitor(local));
                        node.LoadParameterWithConversion(ilGenerator, local, id, idType, paramType);
                    }
                }
            }

            // 处理 params 参数：创建数组
            var paramsParam = matchingParams[paramsIndex];
            var arrayElementType = paramsParam.ParameterType.GetElementType()!;
            var paramsArgsCount = Math.Max(0, node.Ids.Count - paramsIndex);

            // 创建数组：ldc.i4 <count>; newarr <elementType>
            ilGenerator.Emit(OpCodes.Ldc_I4, paramsArgsCount);
            ilGenerator.Emit(OpCodes.Newarr, arrayElementType);

            // 填充数组元素
            for (var i = 0; i < paramsArgsCount; i++)
            {
                var argIndex = paramsIndex + i;
                var id = node.Ids[argIndex];

                // dup 数组引用
                ilGenerator.Emit(OpCodes.Dup);
                // 加载索引
                ilGenerator.Emit(OpCodes.Ldc_I4, i);
                // 加载参数值
                id.Accept(this);

                // 类型转换
                var idType = id.Accept(new TypeInferenceVisitor(local));
                if (idType is not null && arrayElementType != idType)
                {
                    if (arrayElementType == typeof(object) && idType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, idType);
                    }
                    else if (arrayElementType == typeof(int) && idType == typeof(double))
                    {
                        ilGenerator.Emit(OpCodes.Call, typeof(Convert).GetMethod("ToInt32", [typeof(double)])!);
                    }
                    else if (arrayElementType == typeof(double) && idType == typeof(int))
                    {
                        ilGenerator.Emit(OpCodes.Conv_R8);
                    }
                }

                // 存储到数组：stelem <elementType>
                if (arrayElementType == typeof(object))
                {
                    ilGenerator.Emit(OpCodes.Stelem_Ref);
                }
                else if (arrayElementType == typeof(int))
                {
                    ilGenerator.Emit(OpCodes.Stelem_I4);
                }
                else if (arrayElementType == typeof(double))
                {
                    ilGenerator.Emit(OpCodes.Stelem_R8);
                }
                else
                {
                    ilGenerator.Emit(OpCodes.Stelem, arrayElementType);
                }
            }
            // 此时栈顶是填充好的数组，作为 params 参数传递
        }
        else
        {
            // 没有 params 参数，使用原有逻辑
            // 加载实际传递的参数（若实参为 Lambda 且形参为具体委托类型，启用反向参数类型推断）
            for (var i = 0; i < node.Ids.Count; i++)
            {
                var id = node.Ids[i];
                Type[]? expectedLambdaParams = null;
                IReadOnlyList<ITypeInfo?>? expectedLambdaParamTypeInfos = null;
                if ((id is FuncLangValue or LambdaExpression) && i < matchingParams.Length)
                {
                    var targetParamType = matchingParams[i].ParameterType;
                    if (typeof(Delegate).IsAssignableFrom(targetParamType) && targetParamType != typeof(Delegate))
                    {
                        var invokeMethod = targetParamType.GetMethod("Invoke");
                        if (invokeMethod != null)
                        {
                            expectedLambdaParams = invokeMethod.GetParameters().Select(p => p.ParameterType).ToArray();
                        }
                    }
                }

                if ((id is FuncLangValue or LambdaExpression) && i < funcParams?.Count)
                {
                    var resolvedParameterTypes = GenericTypeInference.ResolveFunctionParameterTypes(
                        funcParams[i].AssumptionType, inferredTypeArgumentInfos);
                    if (resolvedParameterTypes is not null)
                    {
                        expectedLambdaParamTypeInfos = resolvedParameterTypes
                            .Select(typeName => (ITypeInfo?)new PrimitiveTypeInfo(typeName))
                            .ToList();
                    }
                }

                if (expectedLambdaParams != null)
                {
                    local.ExpectedLambdaParamTypes.Push(expectedLambdaParams);
                }
                if (expectedLambdaParamTypeInfos != null)
                {
                    local.ExpectedLambdaParamTypeInfos.Push(expectedLambdaParamTypeInfos);
                }

                try
                {
                    id.Accept(this);
                }
                finally
                {
                    if (expectedLambdaParamTypeInfos != null)
                    {
                        local.ExpectedLambdaParamTypeInfos.Pop();
                    }
                    if (expectedLambdaParams != null)
                    {
                        local.ExpectedLambdaParamTypes.Pop();
                    }
                }

                // 确保参数类型匹配
                if (i < matchingParams.Length)
                {
                    var paramType = matchingParams[i].ParameterType;
                    var idType = id.Accept(new TypeInferenceVisitor(local));
                    node.LoadParameterWithConversion(ilGenerator, local, id, idType, paramType);
                }
            }
        }

        // 如果有默认参数需要补充
        if (funcParams is not null && node.Ids.Count < matchingParams.Length)
        {
            // 补充默认参数值
            for (var i = node.Ids.Count; i < funcParams.Count; i++)
            {
                var param = funcParams[i];
                if (param.DefaultValue is not null)
                {
                    // 加载默认参数值
                    param.DefaultValue.Accept(this);

                    // 确保类型匹配
                    var paramType = matchingParams[i].ParameterType;
                    var defaultType = param.DefaultValue.Accept(new TypeInferenceVisitor(local));

                    // 使用LocalManager的ValidateType方法验证默认参数类型
                    if (defaultType is not null)
                    {
                        local.ValidateType(paramType, defaultType, param.Position);
                    }

                    // 处理必要的类型转换
                    if (defaultType is not null && paramType != defaultType)
                    {
                        if (paramType == typeof(object) && defaultType.IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Box, defaultType);
                        }
                        else if (paramType == typeof(int) && defaultType == typeof(double))
                        {
                            ilGenerator.Emit(OpCodes.Call, typeof(Convert).GetMethod("ToInt32", [typeof(double)])!);
                        }
                        else if (paramType == typeof(double) && defaultType == typeof(int))
                        {
                            ilGenerator.Emit(OpCodes.Conv_R8);
                        }
                    }
                }
            }
        }

        // 调用方法：根据方法类型采用不同的调用方式
        if (matchingMethod is DynamicMethod dynamicMethod)
        {
            if (moduleBridgeInvoke is not null && moduleBridgeDelegate is not null)
            {
                // 类方法体（MethodBuilder，属于动态程序集模块）不能直接用 Call 引用
                // 另一个模块里的 DynamicMethod（如泛型特化）：改为经局部委托 Invoke。
                // 委托实例已在加载实参之前压入栈，这里直接按签名调用。
                ilGenerator.Emit(OpCodes.Callvirt, moduleBridgeInvoke);
                EmitVoidValueIfMethodReturnsVoid(ilGenerator, matchingMethod);
            }
            else if (local.AsyncStateMachineGenerator != null && matchedDelegateKey is not null)
            {
                var parameterTypes = matchingParams.Select(p => p.ParameterType).ToArray();
                var argLocals = new LocalBuilder[parameterTypes.Length];
                for (int i = parameterTypes.Length - 1; i >= 0; i--)
                {
                    argLocals[i] = ilGenerator.DeclareLocal(parameterTypes[i]);
                    ilGenerator.Emit(OpCodes.Stloc, argLocals[i]);
                }

                var argsArrayLocal = ilGenerator.DeclareLocal(typeof(object[]));
                ilGenerator.Emit(OpCodes.Ldc_I4, parameterTypes.Length);
                ilGenerator.Emit(OpCodes.Newarr, typeof(object));
                ilGenerator.Emit(OpCodes.Stloc, argsArrayLocal);

                for (int i = 0; i < parameterTypes.Length; i++)
                {
                    ilGenerator.Emit(OpCodes.Ldloc, argsArrayLocal);
                    ilGenerator.Emit(OpCodes.Ldc_I4, i);
                    ilGenerator.Emit(OpCodes.Ldloc, argLocals[i]);
                    if (parameterTypes[i].IsValueType) ilGenerator.Emit(OpCodes.Box, parameterTypes[i]);
                    ilGenerator.Emit(OpCodes.Stelem_Ref);
                }

                if (local.CompilationSession is CompilationSession session)
                {
                    session.EmitInvokeAsyncDelegate(ilGenerator, matchedDelegateKey, dynamicMethod, argsArrayLocal);
                }
                else
                {
                    ilGenerator.Emit(OpCodes.Ldstr, matchedDelegateKey);
                    ilGenerator.Emit(OpCodes.Ldloc, argsArrayLocal);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(CompiledDelegateRegistry).GetMethod(nameof(CompiledDelegateRegistry.Invoke))!);
                }

                var returnType = matchingMethod.ReturnType;
                if (returnType == typeof(void))
                {
                    // 语言层 void 是 VoidLangValue 单例（与解释器/VM 一致），不是“没有值”：
                    // 调用点在栈上仍要留下一个可比较、可赋值、可被语句丢弃的值。
                    ilGenerator.Emit(OpCodes.Pop);
                    EmitVoidValueInstance(ilGenerator);
                }
                else if (returnType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, returnType);
                }
                else if (returnType != typeof(object))
                {
                    ilGenerator.Emit(OpCodes.Castclass, returnType);
                }
            }
            else
            {
                ilGenerator.Emit(OpCodes.Call, dynamicMethod);
                EmitVoidValueIfMethodReturnsVoid(ilGenerator, matchingMethod);
            }
        }
        else
        {
            // 对于普通方法，使用Call指令直接调用
            ilGenerator.Emit(OpCodes.Call, matchingMethod);
            EmitVoidValueIfMethodReturnsVoid(ilGenerator, matchingMethod);
        }
    
    
        return null;
    }


} 
