using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Compiler;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Runtime;

/// <summary>
/// 一次持久化编译期间登记的结构模式快照；用于把运行期缺少的匹配描述写入产物初始化器。
/// </summary>
public sealed class IlMatchPersistenceCapture : IDisposable
{
    internal readonly List<IlMatchPersistedRegistration> Registrations = [];
    private readonly IlMatchPersistenceCapture? _previous;
    private bool _disposed;

    internal IlMatchPersistenceCapture(IlMatchPersistenceCapture? previous)
    {
        _previous = previous;
    }

    public IReadOnlyList<IlMatchPersistedRegistration> Entries => Registrations;

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        IlMatchRegistry.RestorePersistenceCapture(_previous);
    }
}

/// <summary>持久化结构模式登记：编号与编译期发射调用一致。</summary>
public sealed record IlMatchPersistedRegistration(int Id, string DescriptorJson, string? ResolutionsJson);

/// <summary>
/// IL 模式 match 表达式的分支注册表。
/// </summary>
/// <remarks>
/// IL 后端把每个 <see cref="MatchCase"/> 在编译期登记进来，运行期按 id 调用
/// <see cref="MatchCaseRuntimeExtensions.IsMatch"/>，直接复用解释器已验证的模式语义
/// （值匹配、变量绑定、元组解构、类型匹配、范围匹配与 guard 条件），
/// 避免在 IL 里再实现一套注定与解释器不一致的匹配逻辑。
/// 绑定出来的变量按编译期确定的名字顺序返回，供调用点写回局部变量。
/// </remarks>
public static class IlMatchRegistry
{
    private static readonly Dictionary<int, (MatchCase Case, string[] Bindings)> Cases = [];
    private static readonly Dictionary<int, object?[]> StructuralDescriptors = [];
    private static readonly Dictionary<int, Dictionary<string, UnionPatternResolution>> StructuralResolvers = [];
    private static readonly Lock RegistryLock = new();
    private static readonly AsyncLocal<IlMatchPersistenceCapture?> PersistenceCapture = new();
    private static int _nextId;

    public static IlMatchPersistenceCapture BeginPersistenceCapture()
    {
        var capture = new IlMatchPersistenceCapture(PersistenceCapture.Value);
        PersistenceCapture.Value = capture;
        return capture;
    }

    internal static void RestorePersistenceCapture(IlMatchPersistenceCapture? previous) =>
        PersistenceCapture.Value = previous;

    /// <summary>持久化 DLL 在独立进程初始化时恢复结构模式登记。</summary>
    public static void RegisterPersistedStructuralPattern(int id, string descriptorJson, string? resolutionsJson)
    {
        var descriptor = DeserializeDescriptor(JsonSerializer.Deserialize<JsonElement>(descriptorJson));
        Dictionary<string, UnionPatternResolution>? resolutions = null;
        if (!string.IsNullOrEmpty(resolutionsJson))
        {
            using var document = JsonDocument.Parse(resolutionsJson);
            resolutions = new Dictionary<string, UnionPatternResolution>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                var parts = property.Value;
                var identity = parts[0].ValueKind == JsonValueKind.Null ? null : parts[0].GetString();
                var className = parts[1].GetString() ?? "";
                var typeArguments = parts[2].EnumerateArray()
                    .Select(item => item.GetString() ?? "")
                    .ToArray();
                resolutions[property.Name] = new UnionPatternResolution(identity, className, typeArguments);
            }
        }

        lock (RegistryLock)
        {
            StructuralDescriptors[id] = descriptor;
            if (resolutions is { Count: > 0 })
                StructuralResolvers[id] = resolutions;
            else
                StructuralResolvers.Remove(id);
            if (id > _nextId)
                _nextId = id;
        }
    }

    private static object?[] DeserializeDescriptor(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Array)
            return [];
        var items = new object?[element.GetArrayLength()];
        var index = 0;
        foreach (var item in element.EnumerateArray())
        {
            items[index++] = item.ValueKind switch
            {
                JsonValueKind.Array => DeserializeDescriptor(item),
                JsonValueKind.String => item.GetString(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number => item.TryGetInt32(out var intValue) ? intValue : item.GetDouble(),
                _ => null
            };
        }
        return items;
    }

    private static object?[] PrepareDescriptorForPersistence(object?[] descriptor) =>
        descriptor.Select(PrepareDescriptorValue).ToArray()!;

    private static object? PrepareDescriptorValue(object? value) => value switch
    {
        null => null,
        string or bool or int or long or double => value,
        object?[] nested => PrepareDescriptorForPersistence(nested),
        LangValueType lang => PrepareDescriptorValue(IlValueBridge.Unwrap(lang)),
        System.Collections.IEnumerable sequence => sequence.Cast<object?>().Select(PrepareDescriptorValue).ToArray(),
        _ => value.ToString()
    };

    /// <summary>
    /// 登记一个分支，返回运行期使用的 id。
    /// </summary>
    public static int Register(MatchCase matchCase, string[] bindingNames)
    {
        lock (RegistryLock)
        {
            var id = ++_nextId;
            Cases[id] = (matchCase, bindingNames);
            return id;
        }
    }

    /// <summary>
    /// 判断值是否匹配指定分支，并返回绑定变量的值（顺序与登记时一致）。
    /// </summary>
    /// <param name="id">分支 id</param>
    /// <param name="value">被匹配的值</param>
    /// <param name="scopeNames">调用点可见的变量名（用于 guard 条件引用外层变量）</param>
    /// <param name="scopeValues">与 <paramref name="scopeNames"/> 一一对应的变量值</param>
    /// <param name="boundValues">匹配成功时，按登记顺序返回的绑定变量值</param>
    public static bool TryMatch(int id, object? value, string[]? scopeNames, object?[]? scopeValues,
        [NotNullWhen(true)] out object?[]? boundValues)
    {
        boundValues = null;

        MatchCase matchCase;
        string[] bindingNames;
        lock (RegistryLock)
        {
            if (!Cases.TryGetValue(id, out var entry))
            {
                return false;
            }

            (matchCase, bindingNames) = entry;
        }

        var manager = RuntimeGlobalWriter.CurrentManager ?? new VariateManager();
        var wrapped = IlValueBridge.Wrap(value);

        // 把调用点可见的变量塞进一个子作用域：guard 条件里引用外层变量
        // （`case x:int if x > threshold ->`）时解释器才解析得到。
        var addedScope = false;
        if (scopeNames is { Length: > 0 } && scopeValues is not null &&
            scopeValues.Length == scopeNames.Length)
        {
            manager.AddChildren();
            addedScope = true;
            for (var index = 0; index < scopeNames.Length; index++)
            {
                manager.Set(new LangId(scopeNames[index]), IlValueBridge.Wrap(scopeValues[index]));
            }
        }

        bool matched;
        Dictionary<string, LangValueType>? bound;
        try
        {
            matched = matchCase.IsMatch(wrapped, manager, out bound);
        }
        finally
        {
            if (addedScope)
            {
                manager.RemoveChildren();
            }
        }

        if (!matched)
        {
            return false;
        }

        boundValues = new object?[bindingNames.Length];
        for (var index = 0; index < bindingNames.Length; index++)
        {
            boundValues[index] = bound is not null && bound.TryGetValue(bindingNames[index], out var boundValue)
                ? IlValueBridge.Unwrap(boundValue)
                : null;
        }

        return true;
    }

    /// <summary>
    /// 登记一个结构模式（编码为常量池描述符），返回运行期使用的 id。
    /// IL 原生结构分支只传描述符与匹配值，不再需要打包调用点局部变量。
    /// </summary>
    public static int RegisterStructuralPattern(
        StructuralPattern pattern,
        Func<string, UnionPatternResolution?>? resolveUnionType = null)
    {
        var descriptor = StructuralPatternDescriptor.Encode(pattern);
        var resolutions = new Dictionary<string, UnionPatternResolution>(StringComparer.Ordinal);
        if (resolveUnionType is not null)
            CollectUnionResolutions(descriptor, resolveUnionType, resolutions);
        lock (RegistryLock)
        {
            var id = ++_nextId;
            StructuralDescriptors[id] = descriptor;
            if (resolutions.Count > 0)
                StructuralResolvers[id] = resolutions;
            var capture = PersistenceCapture.Value;
            if (capture is not null)
            {
                var descriptorJson = JsonSerializer.Serialize(PrepareDescriptorForPersistence(descriptor));
                string? resolutionsJson = null;
                if (resolutions.Count > 0)
                {
                    var payload = resolutions.ToDictionary(
                        pair => pair.Key,
                        pair => (object?[])
                        [
                            pair.Value.Identity?.ToString(),
                            pair.Value.ClassName,
                            pair.Value.TypeArguments.ToArray()
                        ]);
                    resolutionsJson = JsonSerializer.Serialize(payload);
                }
                capture.Registrations.Add(new IlMatchPersistedRegistration(id, descriptorJson, resolutionsJson));
            }
            return id;
        }
    }

    private static void CollectUnionResolutions(
        object?[] descriptor,
        Func<string, UnionPatternResolution?> resolveUnionType,
        Dictionary<string, UnionPatternResolution> resolutions)
    {
        if (descriptor.Length >= 2 && descriptor[0] is "u" && descriptor[1] is string rootTypeName)
        {
            if (!resolutions.ContainsKey(rootTypeName) && resolveUnionType(rootTypeName) is { } resolution)
                resolutions[rootTypeName] = resolution;
        }

        foreach (var item in descriptor)
        {
            if (item is not object?[] nested)
                continue;
            CollectUnionResolutions(nested, resolveUnionType, resolutions);
        }
    }

    /// <summary>
    /// 按结构模式描述符匹配原生值，返回按绑定名顺序排列的原始绑定；不匹配返回 false。
    /// 匹配语义与解释器/VM 共用 <see cref="StructuralPatternDescriptor.TryMatch"/>，
    /// 原生值与语言值（字典/数组/List/类实例）均由共享运行时直接识别。
    /// </summary>
    public static bool TryMatchStructural(int id, object? value,
        [NotNullWhen(true)] out object?[]? boundValues)
    {
        boundValues = null;
        object?[] descriptor;
        Dictionary<string, UnionPatternResolution>? resolutions;
        lock (RegistryLock)
        {
            if (!StructuralDescriptors.TryGetValue(id, out var registered))
            {
                return false;
            }

            descriptor = registered;
            StructuralResolvers.TryGetValue(id, out resolutions);
        }

        boundValues = StructuralPatternDescriptor.TryMatch(descriptor, value,
            resolutions is null
                ? null
                : name => resolutions.TryGetValue(name, out var resolution) ? resolution : null);
        return boundValues is not null;
    }
}
