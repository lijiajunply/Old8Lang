using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Syntax;
using Old8Lang.Runtime;

namespace Old8Lang.Execution;

/// <summary>IL 联合类型元数据登记：类型身份由 CLR 类型本身承担。</summary>
public sealed class IlUnionInfo(
    object identity,
    string className,
    IReadOnlyList<UnionTagSyntax> tags,
    IReadOnlyList<string>? typeArguments = null)
{
    public object Identity { get; } = identity;
    public string ClassName { get; } = className;
    public IReadOnlyList<UnionTagSyntax> Tags { get; } = tags;
    public IReadOnlyList<string> TypeArguments { get; } = typeArguments ?? [];
}

/// <summary>模式类型名解析结果：把模块别名/导入名解析到声明身份与类型实参要求。</summary>
public sealed class UnionPatternResolution(
    object? identity,
    string className,
    IReadOnlyList<string>? typeArguments = null)
{
    public object? Identity { get; } = identity;
    public string ClassName { get; } = className;
    public IReadOnlyList<string> TypeArguments { get; } = typeArguments ?? [];
}

/// <summary>跨后端共享的 union 值读取与身份登记。</summary>
public static class UnionRuntime
{
    /// <summary>生成可跨重解析/序列化重建的声明身份键；同一源码位置与声明名稳定一致。</summary>
    public static object CreateDeclarationIdentity(SourcePosition position, string declarationName)
    {
        var fileName = position.FileName ?? string.Empty;
        // 虚拟源码名（如 <ResultPrelude>）不是文件系统路径，保持原样避免绑定工作目录。
        if (!string.IsNullOrEmpty(fileName) && !(fileName.StartsWith('<') && fileName.EndsWith('>')))
        {
            try
            {
                fileName = Path.GetFullPath(fileName);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 非法路径保持原值，身份仍由行号/列号/声明名区分。
            }
        }
        return $"union:{fileName}:{position.Line}:{position.Column}:{declarationName}";
    }

    private static readonly ConditionalWeakTable<Type, IlUnionInfo> IlUnions = new();
    private static readonly object IlUnionsGate = new();

    public static void RegisterIlUnion(Type type, string className, IReadOnlyList<UnionTagSyntax> tags) =>
        RegisterIlUnion(type, className, tags, null);

    public static void RegisterIlUnion(
        Type type,
        string className,
        IReadOnlyList<UnionTagSyntax> tags,
        object? identity,
        IReadOnlyList<string>? typeArguments = null)
    {
        lock (IlUnionsGate)
        {
            IlUnions.Remove(type);
            IlUnions.Add(type, new IlUnionInfo(
                identity ?? new object(), className, [.. tags], typeArguments?.ToArray()));
        }
    }

    public static bool TryGetIlUnion(Type type, out IlUnionInfo info)
    {
        lock (IlUnionsGate)
        {
            if (IlUnions.TryGetValue(type, out info!))
                return true;
        }
        // TypeBuilder（含持久化构建器创建后仍暴露的实例）不支持反射读取自定义特性；
        // 静态登记表未命中时直接按非 union 处理，持久化产物的特性在独立进程加载后生效。
        if (type is TypeBuilder)
        {
            info = null!;
            return false;
        }
        var attribute = type.GetCustomAttribute<IlUnionMetadataAttribute>(inherit: false);
        if (attribute is null)
        {
            info = null!;
            return false;
        }
        lock (IlUnionsGate)
        {
            if (IlUnions.TryGetValue(type, out info!))
                return true;
            info = new IlUnionInfo(
                string.IsNullOrEmpty(attribute.DeclarationIdentity) ? new object() : attribute.DeclarationIdentity,
                attribute.ClassName,
                attribute.Tags,
                attribute.TypeArguments);
            IlUnions.Add(type, info);
            return true;
        }
    }

    /// <summary>
    /// 把 union 声明元数据写入生成类型，使持久化 IL DLL 在独立进程加载后仍可识别标签与身份。
    /// </summary>
    public static void ApplyIlUnionMetadata(
        TypeBuilder typeBuilder,
        string className,
        IReadOnlyList<UnionTagSyntax> tags,
        object? identity = null,
        IReadOnlyList<string>? typeArguments = null)
    {
        var constructor = typeof(IlUnionMetadataAttribute).GetConstructor(
            [typeof(string), typeof(string), typeof(string), typeof(string)])!;
        var attribute = new CustomAttributeBuilder(constructor,
        [
            className,
            identity?.ToString() ?? "",
            JsonSerializer.Serialize(typeArguments ?? []),
            SerializeUnionTags(tags)
        ]);
        typeBuilder.SetCustomAttribute(attribute);
    }

    private static string SerializeUnionTags(IReadOnlyList<UnionTagSyntax> tags) =>
        JsonSerializer.Serialize(tags
            .Select(tag => new[] { tag.Name }
                .Concat(tag.Fields.Select(field => $"{field.Name}\u001F{field.Type}"))
                .ToArray())
            .ToArray());

    private static UnionTagSyntax[] ParseUnionTags(string json)
    {
        var raw = JsonSerializer.Deserialize<string[][]>(json) ?? [];
        return [.. raw.Select(parts =>
        {
            var name = parts.Length > 0 ? parts[0] : "";
            var fields = parts.Skip(1).Select(part =>
            {
                var separator = part.IndexOf('\u001F');
                return separator < 0
                    ? new UnionTagFieldSyntax(part, "", default)
                    : new UnionTagFieldSyntax(part[..separator], part[(separator + 1)..], default);
            }).ToArray();
            return new UnionTagSyntax(name, fields, default);
        })];
    }

    /// <summary>IL 模式无负载标签值构造：按稳定标签名写入隐藏存储。</summary>
    public static object CreateIlNullaryUnion(Type type, string tagName, int line, int column)
    {
        var position = new SourcePosition(line, column);
        if (!TryGetIlUnion(type, out var info))
            throw new Error.InvalidOperationError(position, $"类型 '{type.Name}' 不是 union 类型");
        var tag = info.Tags.FirstOrDefault(t => string.Equals(t.Name, tagName, StringComparison.Ordinal));
        if (tag is null)
            throw new Error.InvalidOperationError(position, $"union '{info.ClassName}' 不存在标签 '{tagName}'");
        if (tag.HasPayload)
            throw new Error.InvalidOperationError(position,
                $"union 标签 '{info.ClassName}.{tagName}' 需要负载，必须使用构造语法");
        var instance = Activator.CreateInstance(type, nonPublic: true)
            ?? throw new Error.InvalidOperationError(position, $"无法构造 union '{info.ClassName}'");
        SetIlField(instance, UnionRuntimeSyntax.TagFieldName, tagName);
        var maxArity = info.Tags.Count == 0 ? 0 : info.Tags.Max(t => t.Fields.Count);
        for (var i = 0; i < maxArity; i++)
            SetIlField(instance, UnionRuntimeSyntax.ArgFieldName(i), null);
        return instance;
    }

    private static void SetIlField(object instance, string fieldName, object? value)
    {
        var type = instance.GetType();
        var field = type.GetField(AST.PropertyRuntime.BackingFieldName(fieldName),
                            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.FlattenHierarchy)
                        ?? type.GetField(fieldName,
                            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.FlattenHierarchy);
        if (field is null)
            throw new Error.InvalidOperationError(new SourcePosition(),
                $"union '{type.Name}' 缺少内部字段 '{fieldName}'");
        field.SetValue(instance, value);
    }

    public static bool TryGetUnionParts(
        object? value,
        out string className,
        out string tagName,
        out IReadOnlyList<UnionTagSyntax> tags,
        out IReadOnlyList<object?> payload) =>
        TryGetUnionParts(value, out className, out tagName, out tags, out payload, out _, out _);

    public static bool TryGetUnionParts(
        object? value,
        out string className,
        out string tagName,
        out IReadOnlyList<UnionTagSyntax> tags,
        out IReadOnlyList<object?> payload,
        out object? identity,
        out IReadOnlyList<string> typeArguments)
    {
        className = "";
        tagName = "";
        tags = [];
        payload = [];
        identity = null;
        typeArguments = [];

        string? rawTag = null;
        List<object?>? rawPayload;
        switch (value)
        {
            case AnyLangValue { Metadata.IsUnion: true } any:
                className = any.Metadata.ClassName;
                tags = any.Metadata.UnionTags;
                identity = any.Metadata.UnionIdentity;
                typeArguments = any.Metadata.UnionTypeArguments;
                any.InstanceData.TryGetValue(
                    AST.PropertyRuntime.BackingFieldName(UnionRuntimeSyntax.TagFieldName), out var tagValue);
                rawTag = tagValue switch
                {
                    StringLangValue text => text.Value,
                    NullLangValue => null,
                    _ => tagValue?.ToString()
                };
                rawPayload = ReadAnyPayload(any, tags);
                break;

            case BytecodeObjectInstance { Metadata: { IsUnion: true } } vm:
                className = vm.Metadata.UnionDeclarationName ?? vm.Metadata.Name;
                tags = [.. vm.Metadata.UnionTags.Select(ToSyntaxTag)];
                identity = vm.Metadata.UnionIdentity;
                typeArguments = vm.Metadata.UnionTypeArguments;
                var tagBacking = AST.PropertyRuntime.BackingFieldName(UnionRuntimeSyntax.TagFieldName);
                if (vm.TryGetFieldVmValue(tagBacking, out var vmTag))
                    rawTag = vmTag.ToObject()?.ToString();
                else if (vm.Fields.TryGetValue(tagBacking, out var vmRaw))
                    rawTag = ExtractScalarText(vmRaw);
                rawPayload = ReadVmPayload(vm, tags);
                break;

            case LangObject il when TryGetIlUnion(il.GetType(), out var info):
                className = info.ClassName;
                tags = info.Tags;
                identity = info.Identity;
                typeArguments = info.TypeArguments;
                rawTag = ExtractScalarText(ReadIlField(il, UnionRuntimeSyntax.TagFieldName));
                rawPayload = tags.Count == 0
                    ? []
                    : ReadIlPayload(il, tags.Max(t => t.Fields.Count));
                break;

            case Old8Lang.Runtime.IlSupport.IlClassInstance ilUnion when ilUnion.IsUnionInstance:
                className = ilUnion.UnionTypeName ?? ilUnion.ClassName;
                tags = [.. (ilUnion.UnionTags ?? []).Select(tag => new UnionTagSyntax(
                    tag.Name,
                    [.. tag.Fields.Select(field => new UnionTagFieldSyntax(field.Name, field.Type, default))],
                    default))];
                identity = ilUnion.UnionDeclarationIdentity;
                typeArguments = ilUnion.UnionTypeArguments;
                rawTag = ilUnion.UnionTagName;
                rawPayload = [.. ilUnion.UnionPayload ?? []];
                break;

            default:
                return false;
        }

        if (string.IsNullOrEmpty(rawTag))
            return false;
        tagName = rawTag;
        payload = rawPayload ?? [];
        return true;
    }

    /// <summary>按模板后端的值布局构造指定标签的新 union 值（序列化恢复用）。</summary>
    public static object CreateUnionFromTemplate(object template, string tagName, IReadOnlyList<object?> payload,
        SourcePosition position)
    {
        if (!TryGetUnionParts(template, out _, out _, out var tags, out _))
            throw new Error.InvalidOperationError(position, "恢复 union 的模板不是 union 实例");
        var tag = tags.FirstOrDefault(t => string.Equals(t.Name, tagName, StringComparison.Ordinal));
        if (tag is null)
            throw new Error.InvalidOperationError(position, $"union 不存在标签 '{tagName}'");
        if (tag.Fields.Count != payload.Count)
            throw new Error.InvalidOperationError(position,
                $"union 标签 '{tagName}' 需要 {tag.Fields.Count} 个负载，JSON 提供 {payload.Count} 个");

        var maxArity = tags.Count == 0 ? 0 : tags.Max(t => t.Fields.Count);
        switch (template)
        {
            case AnyLangValue any:
            {
                var clone = new AnyLangValue(any.ClassId, any.Metadata, any.Position)
                {
                    TypeArgumentMapping = any.TypeArgumentMapping
                };
                foreach (var (key, value) in any.InstanceData)
                    clone.InstanceData[key] = value;
                clone.InstanceScope.Interpreter = any.InstanceScope.Interpreter;
                clone.InstanceScope.StandardLibraries = any.InstanceScope.StandardLibraries;
                clone.InstanceScope.AddImportInfoRange(any.InstanceScope.ImportInfos);
                clone.InstanceData[AST.PropertyRuntime.BackingFieldName(UnionRuntimeSyntax.TagFieldName)] =
                    new StringLangValue(tagName);
                for (var i = 0; i < maxArity; i++)
                    clone.InstanceData[AST.PropertyRuntime.BackingFieldName(UnionRuntimeSyntax.ArgFieldName(i))] =
                        i < payload.Count
                            ? payload[i] as LangValueType ?? (payload[i] is null ? NullLangValue.Instance : LangValueType.ObjToValue(payload[i]))
                            : NullLangValue.Instance;
                return clone;
            }
            case BytecodeObjectInstance vm:
            {
                var clone = vm.CloneForRecord();
                clone.SetRecordField(AST.PropertyRuntime.BackingFieldName(UnionRuntimeSyntax.TagFieldName),
                    VmValue.FromObject(tagName));
                for (var i = 0; i < maxArity; i++)
                    clone.SetRecordField(AST.PropertyRuntime.BackingFieldName(UnionRuntimeSyntax.ArgFieldName(i)),
                        VmValue.FromObject(i < payload.Count ? payload[i] : null));
                return clone;
            }
            case LangObject il:
            {
                var clone = typeof(object).GetMethod("MemberwiseClone",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(il, null)!;
                SetIlField(clone, UnionRuntimeSyntax.TagFieldName, tagName);
                for (var i = 0; i < maxArity; i++)
                    SetIlField(clone, UnionRuntimeSyntax.ArgFieldName(i), i < payload.Count ? payload[i] : null);
                return clone;
            }
            case Old8Lang.Runtime.IlSupport.IlClassInstance ilTemplate:
                return ilTemplate.CreateUnionFromTemplate(tagName, payload);
            default:
                throw new Error.InvalidOperationError(position, "恢复 union 的模板类型不受支持");
        }
    }

    private static List<object?> ReadAnyPayload(AnyLangValue any, IReadOnlyList<UnionTagSyntax> tags)
    {
        var maxArity = tags.Count == 0 ? 0 : tags.Max(t => t.Fields.Count);
        var list = new List<object?>(maxArity);
        for (var i = 0; i < maxArity; i++)
        {
            var backing = AST.PropertyRuntime.BackingFieldName(UnionRuntimeSyntax.ArgFieldName(i));
            list.Add(any.InstanceData.TryGetValue(backing, out var value) ? value : NullLangValue.Instance);
        }
        return list;
    }

    private static List<object?> ReadVmPayload(BytecodeObjectInstance vm, IReadOnlyList<UnionTagSyntax> tags)
    {
        var maxArity = tags.Count == 0 ? 0 : tags.Max(t => t.Fields.Count);
        var list = new List<object?>(maxArity);
        for (var i = 0; i < maxArity; i++)
        {
            var backing = AST.PropertyRuntime.BackingFieldName(UnionRuntimeSyntax.ArgFieldName(i));
            if (vm.TryGetFieldVmValue(backing, out var vmValue))
                list.Add(vmValue.ToObject());
            else if (vm.Fields.TryGetValue(backing, out var raw))
                list.Add(raw);
            else
                list.Add(null);
        }
        return list;
    }

    private static List<object?> ReadIlPayload(LangObject il, int maxArity)
    {
        var list = new List<object?>(maxArity);
        for (var i = 0; i < maxArity; i++)
            list.Add(ReadIlField(il, UnionRuntimeSyntax.ArgFieldName(i)));
        return list;
    }

    private static object? ReadIlField(LangObject instance, string fieldName)
    {
        var type = instance.GetType();
        var backing = type.GetField(
            AST.PropertyRuntime.BackingFieldName(fieldName),
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.FlattenHierarchy);
        if (backing is not null)
            return backing.GetValue(instance);
        var getter = type.GetMethod(
            AST.PropertyRuntime.GetterName(fieldName),
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy);
        return getter?.Invoke(instance, null);
    }

    private static string? ExtractScalarText(object? value) => value switch
    {
        null or NullLangValue => null,
        string s => s,
        StringLangValue s => s.Value,
        _ => value.ToString()
    };

    private static UnionTagSyntax ToSyntaxTag(UnionTagMetadata tag) =>
        new(tag.Name,
            [.. tag.Fields.Select(f => new UnionTagFieldSyntax(f.Name, f.TypeName, default))],
            default);

    /// <summary>
    /// 解析并校验 union 合成 init 的实参：未知标签、负载类型/槽位错误与重复 init 统一抛出 TypeError。
    /// </summary>
    public static void ValidateUnionInitCall(object? instance, IReadOnlyList<object?> arguments, SourcePosition position)
    {
        var found = false;
        var className = "";
        IReadOnlyList<UnionTagSyntax> tags = [];
        Dictionary<string, string>? typeMapping = null;
        switch (instance)
        {
            case AnyLangValue { Metadata.IsUnion: true } any:
                found = true;
                className = any.Metadata.ClassName;
                tags = any.Metadata.UnionTags;
                if (any.TypeArgumentMapping is { Count: > 0 } mapping)
                {
                    typeMapping = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var (parameter, argument) in mapping)
                        typeMapping[parameter] = NormalizeTypeArgumentName(argument.Name);
                }
                break;
            case BytecodeObjectInstance { Metadata.IsUnion: true } vm:
                found = true;
                className = vm.Metadata.UnionDeclarationName ?? vm.Metadata.Name;
                tags = [.. vm.Metadata.UnionTags.Select(ToSyntaxTag)];
                break;
            case LangObject il when TryGetIlUnion(il.GetType(), out var info):
                found = true;
                className = info.ClassName;
                tags = info.Tags;
                break;
            case Old8Lang.Runtime.IlSupport.IlClassInstance ilUnion when ilUnion.IsUnionInstance:
                found = true;
                className = ilUnion.UnionTypeName ?? ilUnion.ClassName;
                tags = [.. (ilUnion.UnionTags ?? []).Select(tag => new UnionTagSyntax(
                    tag.Name,
                    [.. tag.Fields.Select(field => new UnionTagFieldSyntax(field.Name, field.Type, default))],
                    default))];
                var genericParams = ilUnion.UnionGenericParameters;
                var concreteArgs = ilUnion.UnionTypeArguments;
                if (genericParams.Length > 0 && concreteArgs.Length == genericParams.Length)
                {
                    typeMapping = new Dictionary<string, string>(StringComparer.Ordinal);
                    for (var index = 0; index < genericParams.Length; index++)
                        typeMapping[genericParams[index]] = NormalizeTypeArgumentName(concreteArgs[index]);
                }
                break;
        }

        if (!found)
            throw new Error.TypeError(position, "union 构造守卫只能用于 union 实例");

        if (TryGetUnionParts(instance, out _, out _, out _, out _))
            throw new Error.TypeError(position, $"union '{className}' 实例不能重复调用 init");

        if (arguments.Count == 0)
            throw new Error.TypeError(position, $"union '{className}' 构造缺少标签名");

        var tagName = arguments[0] switch
        {
            StringLangValue text => text.Value,
            string text => text,
            _ => null
        };
        if (tagName is null)
            throw new Error.TypeError(position, "string",
                DescribeUnionPayloadType(arguments[0]), "union 构造的标签名必须是字符串");

        var tag = tags.FirstOrDefault(candidate => string.Equals(candidate.Name, tagName, StringComparison.Ordinal));
        if (tag is null)
            throw new Error.TypeError(position, $"union '{className}' 不存在标签 '{tagName}'（未知标签）");

        var maxArity = tags.Count == 0 ? 0 : tags.Max(candidate => candidate.Fields.Count);
        if (arguments.Count - 1 != maxArity)
            throw new Error.TypeError(position,
                $"union 标签 '{className}.{tagName}' 的构造参数数量不匹配：内部构造需要 {maxArity} 个负载槽位");

        for (var i = 0; i < maxArity; i++)
        {
            var rawValue = arguments[i + 1];
            var actualType = DescribeUnionPayloadType(rawValue);
            if (i < tag.Fields.Count)
            {
                var field = tag.Fields[i];
                var expectedType = ResolveTypeParameters(field.Type, typeMapping);
                if (typeMapping is null && expectedType.Length == 1 && char.IsUpper(expectedType[0]))
                    continue;
                if (!TypeSystem.TypeChecker.IsAssignmentCompatible(expectedType, actualType) &&
                    !Old8Lang.Runtime.IlSupport.IlTypeIntrinsics.Matches(rawValue, expectedType))
                    throw new Error.TypeError(position, expectedType, actualType,
                        $"union 标签 '{className}.{tagName}' 的负载字段 '{field.Name}' 类型不匹配");
            }
            else if (actualType != "null")
            {
                throw new Error.TypeError(position, "null", actualType,
                    $"union 标签 '{className}.{tagName}' 不接受额外负载");
            }
        }
    }

    /// <summary>把标签字段类型中的泛型参数按当前特化映射替换。</summary>
    public static string ResolveTypeParameters(string typeText, IReadOnlyDictionary<string, string>? mapping)
    {
        if (string.IsNullOrEmpty(typeText) || mapping is null || mapping.Count == 0)
            return typeText;
        var builder = new System.Text.StringBuilder(typeText.Length);
        var i = 0;
        while (i < typeText.Length)
        {
            if (char.IsLetter(typeText[i]) || typeText[i] == '_')
            {
                var start = i;
                i++;
                while (i < typeText.Length && (char.IsLetterOrDigit(typeText[i]) || typeText[i] == '_'))
                    i++;
                var token = typeText[start..i];
                builder.Append(mapping.TryGetValue(token, out var replacement) ? replacement : token);
            }
            else
            {
                builder.Append(typeText[i]);
                i++;
            }
        }
        return builder.ToString();
    }

    private static string DescribeUnionPayloadType(object? value) => value switch
    {
        null => "null",
        NullLangValue => "null",
        StringLangValue or string => "string",
        IntLangValue or int or long or short or byte or sbyte or uint or ulong or ushort => "int",
        DoubleLangValue or double or float or decimal => "double",
        BoolLangValue or bool => "bool",
        CharLangValue or char => "char",
        LangValueType langValue => TypeSystem.TypeChecker.GetLangValueType(langValue),
        BytecodeObjectInstance bytecodeObject => bytecodeObject.ClassName,
        Old8Lang.Runtime.IlSupport.IlClassInstance classInstance => classInstance.ClassName,
        LangObject langObject when TryGetIlUnion(langObject.GetType(), out var info) => info.ClassName,
        _ => VMReflectionHelper.DescribeValueType(value)
    };

    /// <summary>
    /// 生成用于 JSON 持久化的外部声明身份：
    /// 项目/包内使用 <c>project:&lt;逻辑项目身份&gt;:&lt;项目根相对路径&gt;</c>（逻辑身份取
    /// <c>o8package.json</c> 的显式非空 name；无有效 name 时使用独立绝对定位），保证同一项目内完整相对路径
    /// 唯一且项目整体搬迁（身份与相对路径不变）可重定位；无稳定项目根的独立脚本使用
    /// <c>standalone:&lt;规范化绝对路径&gt;</c> 作为唯一定位（移动/改名改变身份，须迁移或重序列化）；
    /// 虚拟源码名与空文件名保持原样（空文件名仅限同一内联源码上下文）。
    /// </summary>
    public static string GetExternalDeclarationIdentity(object? identity)
    {
        if (identity is not string text || !text.StartsWith("union:", StringComparison.Ordinal))
            return identity?.ToString() ?? "";
        var body = text["union:".Length..];
        var c3 = body.LastIndexOf(':');
        var c2 = c3 > 0 ? body.LastIndexOf(':', c3 - 1) : -1;
        var c1 = c2 > 0 ? body.LastIndexOf(':', c2 - 1) : -1;
        if (c1 < 0 || c2 < 0 || c3 < 0)
            return text;
        var fileName = body[..c1];
        var line = body[(c1 + 1)..c2];
        var column = body[(c2 + 1)..c3];
        var name = body[(c3 + 1)..];
        return $"union:{ToExternalModuleKey(fileName)}:{line}:{column}:{name}";
    }

    private static string ToExternalModuleKey(string fileName)
    {
        if (string.IsNullOrEmpty(fileName))
            return string.Empty;
        if (fileName.StartsWith('<') && fileName.EndsWith('>'))
            return fileName;
        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(fileName);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return $"standalone:{EncodePath(fileName.Replace('\\', '/'))}";
        }

        var directory = Path.GetDirectoryName(fullPath);
        var project = FindProjectIdentity(directory);
        if (project is not null)
        {
            var relative = Path.GetRelativePath(project.RootPath, fullPath);
            var normalizedRelative = relative.Replace('\\', '/');
            if (!Path.IsPathRooted(relative) &&
                normalizedRelative != ".." &&
                !normalizedRelative.StartsWith("../", StringComparison.Ordinal))
            {
                return $"project:{Uri.EscapeDataString(project.Identity)}:{EncodePath(normalizedRelative)}";
            }
        }

        return $"standalone:{EncodePath(fullPath.Replace('\\', '/'))}";
    }

    private sealed record ProjectIdentity(string RootPath, string Identity);

    private static ProjectIdentity? FindProjectIdentity(string? startDirectory)
    {
        if (string.IsNullOrEmpty(startDirectory))
            return null;
        var directory = new DirectoryInfo(startDirectory);
        while (directory is not null)
        {
            var packageFile = Path.Combine(directory.FullName, "o8package.json");
            if (File.Exists(packageFile))
            {
                var packageName = TryReadPackageName(packageFile);
                return string.IsNullOrEmpty(packageName)
                    ? null
                    : new ProjectIdentity(directory.FullName, packageName);
            }

            if (Directory.Exists(Path.Combine(directory.FullName, ".git")) ||
                File.Exists(Path.Combine(directory.FullName, ".git")) ||
                File.Exists(Path.Combine(directory.FullName, "Old8Lang.slnx")))
            {
                // 文件夹名不是显式逻辑身份，同名克隆不能因此互相恢复 JSON。
                return null;
            }

            directory = directory.Parent;
        }
        return null;
    }

    private static string? TryReadPackageName(string packageFile)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(packageFile));
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("name", out var nameElement) &&
                nameElement.ValueKind == JsonValueKind.String)
            {
                var name = nameElement.GetString()?.Trim();
                if (!string.IsNullOrEmpty(name))
                    return name;
            }
        }
        catch (Exception caughtException) when (caughtException is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            // 清单损坏或不可读时不猜测项目身份，使用独立绝对定位。
        }
        return null;
    }

    private static string EncodePath(string path) =>
        string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    /// <summary>
    /// 外部持久化格式的类型实参规范化：基础类型三端统一语言名，any/object 统一为 any。
    /// </summary>
    public static string NormalizeExternalTypeArgument(string name)
    {
        var normalized = NormalizeTypeArgumentName(name);
        return normalized is "object" or "any" or "dynamic" ? "any" : normalized;
    }

    public static IReadOnlyList<string> NormalizeExternalTypeArguments(IReadOnlyList<string> typeArguments) =>
        [.. typeArguments.Select(NormalizeExternalTypeArgument)];

    public static bool TypeArgumentsMatch(IReadOnlyList<string> patternArguments,
        IReadOnlyList<string> actualArguments)
    {
        if (patternArguments.Count == 0)
            return true;
        if (patternArguments.Count != actualArguments.Count)
            return false;
        for (var i = 0; i < patternArguments.Count; i++)
        {
            if (!string.Equals(NormalizeTypeArgumentName(patternArguments[i]),
                    NormalizeTypeArgumentName(actualArguments[i]), StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    public static string NormalizeTypeArgumentName(string name)
    {
        var trimmed = name.Trim();
        return trimmed switch
        {
            "Int" or "Int32" or "Int64" or "System.Int32" or "System.Int64" => "int",
            "Double" or "Single" or "System.Double" or "System.Single" => "double",
            "Bool" or "Boolean" or "System.Boolean" => "bool",
            "String" or "System.String" => "string",
            "Char" or "System.Char" => "char",
            "Object" or "System.Object" => "object",
            "Any" => "any",
            "Void" or "System.Void" => "void",
            _ => trimmed
        };
    }

    internal static bool MatchesTypeName(string patternTypeName, string className)
    {
        if (string.Equals(patternTypeName, className, StringComparison.Ordinal))
            return true;
        // 支持带模块限定的类型名前缀（Module.Type）；基本名仍须一致。
        var dot = patternTypeName.LastIndexOf('.');
        return dot >= 0 && string.Equals(patternTypeName[(dot + 1)..], className, StringComparison.Ordinal);
    }
}

/// <summary>持久化 IL 类型上的 union 声明元数据；运行时由 <see cref="UnionRuntime.TryGetIlUnion"/> 读取。</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class IlUnionMetadataAttribute : Attribute
{
    public string ClassName { get; }
    public string DeclarationIdentity { get; }
    public string[] TypeArguments { get; }
    public IReadOnlyList<UnionTagSyntax> Tags { get; }

    public IlUnionMetadataAttribute(
        string className,
        string declarationIdentity,
        string typeArgumentsJson,
        string tagsJson)
    {
        ClassName = className;
        DeclarationIdentity = declarationIdentity;
        TypeArguments = JsonSerializer.Deserialize<string[]>(typeArgumentsJson) ?? [];
        Tags = ParseTags(tagsJson);
    }

    private static UnionTagSyntax[] ParseTags(string json)
    {
        var raw = JsonSerializer.Deserialize<string[][]>(json) ?? [];
        return [.. raw.Select(parts =>
        {
            var name = parts.Length > 0 ? parts[0] : "";
            var fields = parts.Skip(1).Select(part =>
            {
                var separator = part.IndexOf('\u001F');
                return separator < 0
                    ? new UnionTagFieldSyntax(part, "", default)
                    : new UnionTagFieldSyntax(part[..separator], part[(separator + 1)..], default);
            }).ToArray();
            return new UnionTagSyntax(name, fields, default);
        })];
    }
}
