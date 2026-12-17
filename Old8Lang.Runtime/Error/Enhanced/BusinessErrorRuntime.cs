using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Runtime;

namespace Old8Lang.Error.Enhanced;

/// <summary>
/// 业务异常类的定义信息。Identity 是后端中的类型身份对象
/// （解释器为 TypeTemplate，IL 为生成的 CLR Type，虚拟机为 ClassMetadata）。
/// </summary>
public sealed class BusinessErrorInfo
{
    public string ClassName { get; }
    public object Identity { get; internal set; }
    public BusinessErrorInfo? Parent { get; }
    public string BuiltinRoot { get; }
    public string DefaultCode { get; }
    public bool HasHttpStatus { get; }
    public bool HasExplicitInit { get; }
    public SourcePosition InitPosition { get; }

    internal BusinessErrorInfo(
        string className,
        object identity,
        BusinessErrorInfo? parent,
        string builtinRoot,
        bool hasExplicitInit,
        SourcePosition initPosition)
    {
        ClassName = className;
        Identity = identity;
        Parent = parent;
        BuiltinRoot = builtinRoot;
        HasHttpStatus = LangErrorTypes.TryGet(builtinRoot, out var descriptor) && descriptor.HasHttpStatus;
        DefaultCode = LangErrorTypes.GetDefaultCode(builtinRoot);
        HasExplicitInit = hasExplicitInit;
        InitPosition = initPosition;
    }

    public bool IsBusinessSubtypeOf(BusinessErrorInfo expected)
    {
        for (var current = this; current is not null; current = current.Parent)
        {
            if (ReferenceEquals(current, expected) || ReferenceEquals(current.Identity, expected.Identity))
                return true;
        }

        return false;
    }

    public bool MatchesBuiltinType(string expectedType) =>
        LangErrorTypes.IsSameOrSubtype(BuiltinRoot, expectedType);
}

/// <summary>
/// 业务异常实例的构造与抛出状态。
/// </summary>
public sealed class BusinessErrorState
{
    public BusinessErrorInfo Info { get; }
    public object Instance { get; }
    public LangErrorBody? Body { get; internal set; }
    public LangThrowRecord? LastRecord { get; internal set; }
    public bool BaseInitialized { get; internal set; }
    public bool ConstructionComplete { get; internal set; }

    internal BusinessErrorState(BusinessErrorInfo info, object instance)
    {
        Info = info;
        Instance = instance;
    }

    public CapturedLangError GetCapture() => new(Body!, LastRecord);

    public void AttachRecord(LangThrowRecord record) => LastRecord = record;
}

/// <summary>
/// IL 模式业务异常类的 CLR 标记基类。业务异常类继承它而不是 CLR 内置异常类型，
/// 其余字段、方法和普通语言类保持一致。
/// </summary>
public abstract class BusinessErrorObject : LangObject
{
}

/// <summary>
/// 共享的业务异常运行时：类型信息登记、构造基部初始化、抛捕匹配与诊断桥接。
/// 信息与实例状态按引用身份存放，不跨模块按短名合并。
/// </summary>
public static class BusinessErrorRuntime
{
    public static readonly IReadOnlySet<string> ReservedMembers =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "Message", "FriendlyMessage", "Type", "ErrorCode", "Cause", "Context", "Value", "Data",
            "Notes", "Position", "StackTrace", "FileName", "Line", "Column", "Frames", "Suggestion",
            "Timestamp", "RequestId", "StatusCode", "Exception", "Count", "Errors",
            "ToStr", "ToString", "AddNote", "GetChain", "GetRootCause", "Format", "ToDict", "Flatten",
            "GetType"
        };

    private static readonly ConditionalWeakTable<object, BusinessErrorInfo> InfoByTypeIdentity = new();
    private static readonly ConditionalWeakTable<object, BusinessErrorState> StateByInstance = new();

    public static bool IsReservedMember(string name) => ReservedMembers.Contains(name);

    public static bool IsBusinessIdentity(object? identity) =>
        identity is not null && InfoByTypeIdentity.TryGetValue(identity, out _);

    public static bool TryGetInfo(object? identity, out BusinessErrorInfo info)
    {
        if (identity is not null && InfoByTypeIdentity.TryGetValue(identity, out var found))
        {
            info = found;
            return true;
        }

        info = null!;
        return false;
    }

    public static bool TryGetState(object? instance, out BusinessErrorState state)
    {
        if (instance is not null && StateByInstance.TryGetValue(instance, out var found))
        {
            state = found;
            return true;
        }

        state = null!;
        return false;
    }

    public static BusinessErrorState? GetState(object? instance) =>
        instance is not null && StateByInstance.TryGetValue(instance, out var state) ? state : null;

    public static BusinessErrorInfo Register(
        string className,
        object identity,
        string? parentName,
        bool hasExplicitInit,
        SourcePosition initPosition,
        Func<string, BusinessErrorInfo?>? resolveBusinessParent = null,
        Func<string, bool>? isShadowedByNonBusiness = null)
    {
        BusinessErrorInfo? parent = null;
        string builtinRoot;

        if (!string.IsNullOrEmpty(parentName))
        {
            parent = resolveBusinessParent?.Invoke(parentName);
            if (parent is not null)
            {
                builtinRoot = parent.BuiltinRoot;
            }
            else if (LangErrorTypes.IsConstructible(parentName) &&
                     (isShadowedByNonBusiness is null || !isShadowedByNonBusiness(parentName)))
            {
                builtinRoot = parentName;
            }
            else
            {
                throw new TypeError(initPosition,
                    $"类 '{className}' 的父类 '{parentName}' 不是可构造的内置错误类型或业务异常类");
            }
        }
        else
        {
            builtinRoot = LangErrorTypes.RuntimeErrorName;
        }

        var info = new BusinessErrorInfo(className, identity, parent, builtinRoot, hasExplicitInit, initPosition);
        if (identity is not null)
            InfoByTypeIdentity.AddOrUpdate(identity, info);
        return info;
    }

    public static void ValidateReservedMembers(
        string className,
        IEnumerable<(string Name, SourcePosition Position)> members)
    {
        foreach (var (name, position) in members)
        {
            if (!IsReservedMember(name))
                continue;

            throw new TypeError(position,
                $"类 '{className}' 声明的成员 '{name}' 与异常诊断保留成员冲突");
        }
    }

    /// <summary>IL 动态类型在 CreateType 前后共享同一份类信息，避免父链身份断开。</summary>
    public static void RebindTypeIdentity(object builderIdentity, object createdIdentity)
    {
        if (InfoByTypeIdentity.TryGetValue(builderIdentity, out var info))
        {
            InfoByTypeIdentity.AddOrUpdate(createdIdentity, info);
            info.Identity = createdIdentity;
        }
    }

    public static void BindBusinessInstance(object? instance)
    {
        if (instance is null || StateByInstance.TryGetValue(instance, out _))
            return;
        if (InfoByTypeIdentity.TryGetValue(instance.GetType(), out var info))
            Attach(instance, info);
    }

    private static SourcePosition MakePosition(int line, int column, string? fileName) =>
        new(line, column, string.IsNullOrEmpty(fileName) ? null : fileName);

    private static List<KeyValuePair<string, object?>> BuildNamed(
        string?[]? namedNames, object?[]? namedValues)
    {
        var names = namedNames ?? [];
        var named = new List<KeyValuePair<string, object?>>(names.Length);
        for (var i = 0; i < names.Length; i++)
        {
            var value = namedValues is not null && i < namedValues.Length ? namedValues[i] : null;
            named.Add(new KeyValuePair<string, object?>(names[i] ?? string.Empty, value));
        }

        return named;
    }

    /// <summary>IL 默认构造：未声明 init 的业务异常按最近可构造签名完成基部初始化。</summary>
    public static void InitializeDefaultBusiness(object? instance, object?[]? positional,
        string?[]? namedNames, object?[]? namedValues, int line, int column, string? fileName)
    {
        if (instance is null || !TryGetState(instance, out _))
            return;
        var position = MakePosition(line, column, fileName);
        InitializeBase(instance, positional ?? [], BuildNamed(namedNames, namedValues), position);
        EnsureInitialized(instance, position);
    }

    /// <summary>IL 显式 init 中的 super.init(...)：只初始化基部，由外层 init 返回时统一校验。</summary>
    public static void InitializeBusinessBaseFromArgs(object? instance, object?[]? positional,
        string?[]? namedNames, object?[]? namedValues, int line, int column, string? fileName)
    {
        if (instance is null || !TryGetState(instance, out _))
            return;
        InitializeBase(instance, positional ?? [], BuildNamed(namedNames, namedValues),
            MakePosition(line, column, fileName));
    }

    public static void EnsureInitializedAt(object? instance, int line, int column, string? fileName)
    {
        if (instance is null)
            return;
        EnsureInitialized(instance, MakePosition(line, column, fileName));
    }

    public static BusinessErrorState Attach(object instance, BusinessErrorInfo info)
    {
        var state = new BusinessErrorState(info, instance);
        StateByInstance.AddOrUpdate(instance, state);
        return state;
    }

    public static BusinessErrorState InitializeBase(
        object instance,
        IReadOnlyList<object?> positional,
        IReadOnlyList<KeyValuePair<string, object?>> named,
        SourcePosition position)
    {
        if (!TryGetState(instance, out var state))
            throw new InvalidOperationError(position, "只有业务异常辅助类可以初始化异常基部");

        if (state.BaseInitialized)
        {
            throw new ConstructorError(position, state.Info.ClassName,
                $"类 '{state.Info.ClassName}' 重复调用 super.init：异常基部已初始化");
        }

        var builtin = LangErrorFactory.Create(state.Info.BuiltinRoot, positional, named, position);
        var body = new LangErrorBody(
            state.Info.ClassName,
            builtin.FullMessage,
            builtin.ErrorCode,
            httpStatusCode: builtin.HttpStatusCode,
            businessInstance: instance);
        body.Notes.AddRange(builtin.Notes);
        body.Suggestion = builtin.Suggestion;
        state.Body = body;
        state.BaseInitialized = true;
        return state;
    }

    public static void EnsureInitialized(object instance, SourcePosition position)
    {
        if (!TryGetState(instance, out var state))
            return;

        if (!state.BaseInitialized || state.Body is null)
        {
            var locate = state.Info.InitPosition.Line > 0 ? state.Info.InitPosition : position;
            throw new ConstructorError(locate, state.Info.ClassName,
                $"类 '{state.Info.ClassName}' 的 init 正常返回前必须调用一次 super.init 初始化异常基部");
        }

        state.ConstructionComplete = true;
    }

    public static CapturedLangError CaptureForThrow(object instance, SourcePosition position)
    {
        if (!TryGetState(instance, out var state) || state.Body is null)
            throw new ConstructorError(position, instance.GetType().Name, "业务异常尚未完成基部初始化");

        var record = LangErrorRuntime.CreateThrownRecord(state.Body, position);
        state.LastRecord = record;
        return new CapturedLangError(state.Body, record);
    }

    public static CapturedLangError? TryGetCapture(object? instance)
    {
        if (instance is null || !StateByInstance.TryGetValue(instance, out var state) || state.Body is null)
            return null;
        return new CapturedLangError(state.Body, state.LastRecord);
    }

    public static string? GetTypeName(object? instance)
    {
        if (instance is null || !StateByInstance.TryGetValue(instance, out var state))
            return null;
        return state.Info.ClassName;
    }

    public static string? GetMessage(object? instance)
    {
        if (instance is null || !StateByInstance.TryGetValue(instance, out var state))
            return null;
        return state.Body?.Message;
    }

    /// <summary>业务异常是否匹配预期业务类型身份。</summary>
    public static bool MatchesBusinessType(object? instance, object expectedTypeIdentity)
    {
        if (!TryGetState(instance, out var state) ||
            !TryGetInfo(expectedTypeIdentity, out var expected))
            return false;
        return state.Info.IsBusinessSubtypeOf(expected);
    }

    /// <summary>
    /// 业务异常对指定名称的匹配：如果当前可见声明解析到业务类型身份，则按身份链比较；
    /// 否则只接受内置错误父类体系的标准子类关系，不做短名跨模块匹配。
    /// </summary>
    public static bool MatchesExpectedName(object? instance, string expectedName,
        object? resolvedExpectedIdentity = null)
    {
        if (!TryGetState(instance, out var state))
            return false;

        if (LangErrorTypes.IsLegacyCatchAll(expectedName))
            return true;

        if (resolvedExpectedIdentity is not null)
        {
            return TryGetInfo(resolvedExpectedIdentity, out var expectedInfo) &&
                   state.Info.IsBusinessSubtypeOf(expectedInfo);
        }

        if (LangErrorTypes.TryGet(expectedName, out _))
            return state.Info.MatchesBuiltinType(expectedName);

        return false;
    }

    public static bool IsBusinessException(object? exceptionOrValue) =>
        exceptionOrValue is not null && StateByInstance.TryGetValue(exceptionOrValue, out _);
}
