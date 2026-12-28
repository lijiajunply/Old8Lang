using System.Globalization;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;

/// <summary>生成方法与测试数据的真实取值来源。</summary>
internal interface IScriptValueSource
{
    string Generate(IMethodSymbol method, IReadOnlyList<object?> arguments, SyntaxNode use);

    /// <summary>读取测试数据目录中的文件；不存在时返回 null。</summary>
    string? ReadTestData(string fileName);

    IReadOnlyList<(string Name, string Text)> ReadProvider(ISymbol entry, string property);
}

/// <summary>调用已编译基准程序集中的同名生成方法，并读取源码目录中的 TestData。</summary>
internal sealed class RuntimeScriptValues(Assembly assembly, string? testDataDirectory) : IScriptValueSource
{
    private const BindingFlags AnyMethod =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    public string Generate(IMethodSymbol method, IReadOnlyList<object?> arguments, SyntaxNode use)
    {
        var type = assembly.GetType(MetadataName(method.ContainingType))
                   ?? throw new UnresolvedOriginException(use, $"程序集中找不到类型 {method.ContainingType.ToDisplayString()}。");
        var target = type.GetMethods(AnyMethod).SingleOrDefault(item =>
                         item.Name == method.Name &&
                         item.GetParameters().Select(static parameter => parameter.ParameterType.Name)
                             .SequenceEqual(method.Parameters.Select(static parameter => parameter.Type.MetadataName)))
                     ?? throw new UnresolvedOriginException(use, $"程序集中找不到方法 {method.ToDisplayString()}。");
        var converted = target.GetParameters().Select((parameter, index) => arguments[index] is { } value
            ? Convert.ChangeType(value, parameter.ParameterType, CultureInfo.InvariantCulture)
            : null).ToArray();

        // 入口已证明不读取实例状态，无需运行构造函数或 GlobalSetup。
        var instance = target.IsStatic ? null : System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
        try
        {
            return (string?)target.Invoke(instance, converted)
                ?? throw new UnresolvedOriginException(use, $"生成方法 {method.Name} 返回 null。");
        }
        catch (TargetInvocationException error) when (error.InnerException is { } inner &&
            inner is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            throw new UnresolvedOriginException(use, $"Generator {method.Name} threw {inner.GetType().Name}.");
        }
    }

    public string? ReadTestData(string fileName)
    {
        if (testDataDirectory is null)
        {
            return null;
        }

        var path = Path.Combine(testDataDirectory, fileName);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    public IReadOnlyList<(string Name, string Text)> ReadProvider(ISymbol entry, string property)
    {
        var type = assembly.GetType(MetadataName(entry.ContainingType))
            ?? throw new InvalidOperationException("Source provider type missing.");
        var value = entry switch
        {
            IMethodSymbol method when method.Parameters.IsEmpty => type.GetMethods(AnyMethod)
                .Single(item => item.Name == method.Name && item.GetParameters().Length == 0).Invoke(null, null),
            IPropertySymbol member => type.GetProperty(member.Name, AnyMethod)!.GetValue(null),
            _ => throw new InvalidOperationException("Provider entry must have no arguments.")
        };
        var result = new List<(string, string)>();
        IEnumerable<object> records = value is System.Collections.IEnumerable sequence and not string
            ? sequence.Cast<object>() : [value ?? throw new InvalidOperationException("Empty provider.")];
        foreach (var original in records)
        {
            var record = original.GetType().GetProperty("Probe")?.GetValue(original) ?? original;
            var name = (string?)record.GetType().GetProperty("Name")?.GetValue(record)
                ?? throw new InvalidOperationException("Provider record has no name.");
            var member = record.GetType().GetProperty(property)
                ?? throw new InvalidOperationException("Provider record property missing.");
            var source = member.GetValue(record);
            if (source is null) continue; // Optional Setup/Additional absent, not an empty script.
            if (source is string text) result.Add((name, text));
            else if (source is IEnumerable<string> additional)
                result.AddRange(additional.Select((text, index) => ($"{name}[{index}]", text)));
            else throw new InvalidOperationException("Unknown provider property shape.");
        }

        return result;
    }

    private static string MetadataName(INamedTypeSymbol type) => type.ContainingType is { } outer
        ? $"{MetadataName(outer)}+{type.MetadataName}"
        : $"{type.ContainingNamespace.ToDisplayString()}.{type.MetadataName}";
}

/// <summary>一份待解析脚本：稳定 ID、真实文本、C# 位置与全部消费点。</summary>
internal sealed record ScriptOrigin(string Id, string Text, SyntaxNode? Site, bool IsLiteral, SortedSet<string> Consumers)
{
    public int LineCount { get; } = Text.AsSpan().Count('\n') + 1;

    /// <summary>脚本行换算回 C# 行；生成脚本与数据文件给出其声明位置。</summary>
    public string SourceLocation(int scriptLine)
    {
        if (Site is null)
        {
            return Id;
        }

        var file = Site.SyntaxTree.FilePath;
        var start = Site.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
        if (!IsLiteral || Site is not LiteralExpressionSyntax literal)
        {
            return $"{file}:{start}";
        }

        var offset = literal.Token.Kind() switch
        {
            SyntaxKind.MultiLineRawStringLiteralToken => scriptLine,
            SyntaxKind.StringLiteralToken when literal.Token.Text.StartsWith('@') => scriptLine - 1,
            _ => 0
        };
        return $"{file}:{start + offset}";
    }
}

/// <summary>基准脚本清单：任何未解析来源、过期登记、孤立字面量或数据文件差异都进入 <see cref="Problems"/>。</summary>
internal sealed record BenchmarkScriptInventory(
    IReadOnlyList<ScriptOrigin> Origins, IReadOnlyList<string> Problems, int SinkCount)
{
    private static bool IsSourceParameter(IMethodSymbol method, IParameterSymbol parameter)
    {
        var type = method.ContainingType.ToDisplayString();
        var assembly = method.ContainingAssembly.Name;
        return parameter.Type.SpecialType == SpecialType.System_String && (type switch
        {
            "Old8Lang.Interpreter.LangInterpreter" =>
                assembly == "Old8Lang.Interpreter" && method.Name is "Build" or "BuildModule" or "Tokenize" && parameter.Ordinal == 0,
            "Old8Lang.Interpreter.ILangInterpreter" =>
                assembly == "Old8Lang.Runtime" && method.Name is "Build" or "BuildModule" && parameter.Ordinal == 0,
            "Old8Lang.LangParser.LangTokenizer" =>
                assembly == "Old8Lang.Core" && method.Name is "Tokenize" or "TokenizeOptimized" or "TokenizeWithDirectives" or "TokenizeWithDirectivesAndDocs" && parameter.Ordinal == 0,
            "Old8Lang.LangParser.LangParser" =>
                assembly == "Old8Lang.Syntax" && method.MethodKind == MethodKind.Constructor && parameter.Name == "sourceCode",
            _ => false
        });
    }

    public static BenchmarkScriptInventory Build(
        BenchmarkSourceModel model,
        ScriptRegistry registry,
        IScriptValueSource values,
        IReadOnlyDictionary<string, string>? testData = null,
        IReadOnlyCollection<string>? expectedTestData = null)
    {
        if (model.CompilationErrors is { Count: > 0 } errors)
        {
            return new([], [.. errors.Select(static item => $"基准源码无法建立语义模型：{item}")], 0);
        }

        var problems = new List<string>();
        var origins = new SortedDictionary<string, ScriptOrigin>(StringComparer.Ordinal);
        var verifier = new PureMemberVerifier(model);
        var resolver = new ScriptOriginResolver(model, registry, verifier, values);

        VerifyProviders(model, registry, verifier, problems);
        if (problems.Count > 0)
        {
            // 目录未证明无副作用时不得枚举。
            return new([], problems, 0);
        }

        var sinks = FindSinks(model, registry, resolver, problems);
        foreach (var sink in sinks)
        {
            Collect(sink, BenchmarkSourceModel.Location(sink), resolver, origins, problems);
        }

        CheckTestData(testData, expectedTestData, origins, problems);
        CheckRegistrations(registry, resolver.UsedRegistrations, origins.Keys, problems);
        CheckOrphanLiterals(model, resolver.CoveredNodes, problems);
        return new([.. origins.Values], problems, sinks.Count);
    }

    private static void Collect(
        ExpressionSyntax source,
        string consumer,
        ScriptOriginResolver resolver,
        SortedDictionary<string, ScriptOrigin> origins,
        List<string> problems)
    {
        IReadOnlyList<ResolvedValue> resolved;
        resolver.UnusedWrapperHit = false;
        try
        {
            resolved = resolver.Resolve(source);
        }
        catch (UnresolvedOriginException error)
        {
            problems.Add($"未解析来源 {consumer} {BenchmarkSourceModel.MemberName(source)}: {error.Message}");
            return;
        }

        if (resolved.Count == 0)
        {
            if (!resolver.UnusedWrapperHit)
            {
                problems.Add($"未解析来源 {consumer} {BenchmarkSourceModel.MemberName(source)}: 没有任何取值。");
            }

            return;
        }

        foreach (var value in resolved)
        {
            if (ReferenceEquals(value.Value, ScriptOriginResolver.ExternalCorpus))
            {
                continue;
            }

            if (value.Value is not string text || string.IsNullOrWhiteSpace(text))
            {
                problems.Add($"空脚本来源 {consumer} {value.Id}: 只追到空值，可能遗漏真实赋值。");
                continue;
            }

            if (!origins.TryGetValue(value.Id, out var origin))
            {
                origin = new ScriptOrigin(value.Id, text, value.Site, value.IsLiteral, new SortedSet<string>(StringComparer.Ordinal));
                origins.Add(value.Id, origin);
            }
            else if (origin.Text != text)
            {
                problems.Add($"来源 ID 冲突 {value.Id}: 同一 ID 对应不同脚本。");
            }

            origin.Consumers.Add(consumer);
        }
    }

    /// <summary>Old8Lang 程序集中接收源码字符串的调用，以及写出 .old8 文件的调用。</summary>
    private static List<ExpressionSyntax> FindSinks(
        BenchmarkSourceModel model, ScriptRegistry registry, ScriptOriginResolver resolver, List<string> problems)
    {
        var sinks = new List<ExpressionSyntax>();
        foreach (var node in model.Nodes<ExpressionSyntax>())
        {
            var arguments = node switch
            {
                InvocationExpressionSyntax invocation => invocation.ArgumentList,
                BaseObjectCreationExpressionSyntax creation => creation.ArgumentList,
                _ => null
            };
            if (arguments is null || model.SymbolOf(node) is not IMethodSymbol method)
            {
                continue;
            }

            if (node is InvocationExpressionSyntax call && ScriptPathResolver.WriteOf(model, call) is { } write)
            {
                if (IsScriptWrite(model, registry, resolver, write.Path, write.Contents, problems))
                {
                    sinks.Add(write.Contents);
                }

                continue;
            }

            if (model.IsSource(method) ||
                method.ContainingAssembly?.Name.StartsWith("Old8Lang", StringComparison.Ordinal) != true)
            {
                continue;
            }

            sinks.AddRange(model.MapArguments(arguments, method)
                .Where(item => IsSourceParameter(method, item.Key))
                .Select(static item => item.Value));
        }

        return sinks;
    }

    private static bool IsScriptWrite(
        BenchmarkSourceModel model,
        ScriptRegistry registry,
        ScriptOriginResolver resolver,
        ExpressionSyntax path,
        ExpressionSyntax contents,
        List<string> problems)
    {
        IReadOnlyList<string?> extensions;
        try
        {
            extensions = new ScriptPathResolver(model, resolver).WriteExtensions(path, new BindingScope(), 0);
        }
        catch (UnresolvedOriginException)
        {
            // 路径变量的写法无法追踪：按未知目标处理，由下方内容与登记判定，不会被当作通过。
            extensions = [null];
        }

        var hasScript = extensions.Any(static item => string.Equals(item, ".old8", StringComparison.OrdinalIgnoreCase));
        var hasUnknown = extensions.Count == 0 || extensions.Any(static item => string.IsNullOrEmpty(item));

        if (hasScript && !hasUnknown)
        {
            return true;
        }

        if (!hasScript && !hasUnknown)
        {
            return false;
        }

        if (!hasScript && IsJson(model, contents))
        {
            return false;
        }

        var member = BenchmarkSourceModel.MemberName(path);
        if (!hasScript && registry.NonScriptWrites.ContainsKey(member))
        {
            resolver.UsedRegistrations.Add($"write:{member}");
            return false;
        }

        problems.Add($"未登记的写文件目标 {BenchmarkSourceModel.Location(path)} {member}: 无法判断是否写出脚本。");
        return hasScript;
    }

    private static bool IsJson(BenchmarkSourceModel model, ExpressionSyntax contents)
    {
        var value = model.SymbolOf(contents) is ILocalSymbol local &&
                    ScriptOriginResolver.Declaration<VariableDeclaratorSyntax>(local)?.Initializer is { } initializer
            ? initializer.Value
            : contents;
        return value is InvocationExpressionSyntax &&
               model.SymbolOf(value) is IMethodSymbol { Name: "Serialize", ContainingType.Name: "JsonSerializer" };
    }

    private static void VerifyProviders(
        BenchmarkSourceModel model, ScriptRegistry registry, PureMemberVerifier verifier, List<string> problems)
    {
        foreach (var entry in registry.Providers.SelectMany(static item => item.Entries))
        {
            var matches = model.Nodes<MemberDeclarationSyntax>().Where(item =>
                item is MethodDeclarationSyntax or PropertyDeclarationSyntax && BenchmarkSourceModel.MemberName(item) == entry).ToArray();
            if (matches.Length != 1 || model.DeclaredSymbolOf(matches[0]) is not { } symbol)
            {
                problems.Add($"过期或歧义登记 {entry}: expected exactly one catalog entry, found {matches.Length}.");
                continue;
            }

            var closure = verifier.Verify(symbol);
            problems.AddRange(closure.Violations.Select(item => $"目录 {entry} 未证明无副作用：{item}"));
        }
    }

    private static void CheckTestData(
        IReadOnlyDictionary<string, string>? files,
        IReadOnlyCollection<string>? expected,
        SortedDictionary<string, ScriptOrigin> origins,
        List<string> problems)
    {
        if (files is null || expected is null)
        {
            return;
        }

        problems.AddRange(expected.Where(item => !files.ContainsKey(item)).Select(static item => $"缺少测试数据 TestData/{item}。"));
        problems.AddRange(files.Keys.Where(item => !expected.Contains(item)).Select(static item => $"未登记的测试数据 TestData/{item}。"));
        foreach (var (name, text) in files)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                problems.Add($"空脚本来源 TestData/{name}。");
                continue;
            }
            var id = $"TestData/{name}";
            if (origins.TryGetValue(id, out var origin))
            {
                origins[id] = origin with { Site = null };
            }
            else
            {
                origins.Add(id, new ScriptOrigin(id, text, null, false, new SortedSet<string>(StringComparer.Ordinal)));
            }
        }
    }

    private static void CheckRegistrations(
        ScriptRegistry registry, HashSet<string> used, IEnumerable<string> originIds, List<string> problems)
    {
        var registered = registry.Providers.Select(static item => $"provider:{item.RecordType}")
            .Concat(registry.Samples.Keys.Select(static item => $"sample:{item}"))
            .Concat(registry.UnusedWrappers.Keys.Select(static item => $"unused:{item}"))
            .Concat(registry.ExternalCorpora.Keys.Select(static item => $"external:{item}"))
            .Concat(registry.NonScriptWrites.Keys.Select(static item => $"write:{item}"));
        problems.AddRange(registered.Where(item => !used.Contains(item)).Select(static item => $"过期登记 {item}: 扫描中未命中。"));
        string[] ids = [.. originIds];
        problems.AddRange(registry.ExpectedSyntaxErrors.Keys
            .Where(id => !ids.Contains(id, StringComparer.Ordinal))
            .Select(static prefix => $"过期登记 {prefix}: 没有对应的非法脚本。"));
        foreach (var pending in registry.PendingSyntaxOracles)
        {
            var matches = ids.Where(id => id.Split('@')[0] == pending).ToArray();
            problems.Add($"BLOCKED_REAL_ORACLE {pending}: expected one exact source, found {matches.Length}; capture SyntaxError type/code/line/column/message and text hash before accepting it.");
        }
    }

    /// <summary>含赋值箭头的字面量若不属于任何已解析来源，说明有脚本绕过了已知消费点。</summary>
    private static void CheckOrphanLiterals(BenchmarkSourceModel model, List<SyntaxNode> covered, List<string> problems)
    {
        var literals = model.Nodes<ExpressionSyntax>()
            .Where(static item => item is InterpolatedStringExpressionSyntax ||
                                  (item is LiteralExpressionSyntax && item.IsKind(SyntaxKind.StringLiteralExpression)))
            .Where(static item => item.ToString().Contains("<-", StringComparison.Ordinal))
            .Where(item => !IsCovered(item, covered) && !IsReadResultMetadataMirror(model, item, covered));
        problems.AddRange(literals.Select(static item =>
            $"孤立脚本字面量 {BenchmarkSourceModel.Location(item)} {BenchmarkSourceModel.MemberName(item)}: 没有可追踪的消费点。"));
    }

    /// <summary>与同方法内已覆盖脚本字面量文本完全一致、且仅作 ReadResult 元数据构造实参的字面量。</summary>
    private static bool IsReadResultMetadataMirror(BenchmarkSourceModel model, ExpressionSyntax node, List<SyntaxNode> covered)
    {
        if (model.ConstantOf(node) is not { HasValue: true, Value: string text }) return false;
        if (node.Parent is not ArgumentSyntax { Parent.Parent: BaseObjectCreationExpressionSyntax creation } ||
            model.TypeOf(creation)?.Name != "InterpreterProbeScenario" ||
            creation.Parent is not ArgumentSyntax { Parent.Parent: InvocationExpressionSyntax readCall } ||
            model.SymbolOf(readCall) is not IMethodSymbol { Name: "ReadResult", ContainingType.Name: "InterpreterProbeSupport" })
            return false;
        var owner = BenchmarkSourceModel.MemberName(node);
        return covered.Any(item =>
            item.SyntaxTree == node.SyntaxTree &&
            BenchmarkSourceModel.MemberName(item) == owner &&
            item is ExpressionSyntax expr &&
            model.ConstantOf(expr) is { HasValue: true, Value: string coveredText } &&
            coveredText == text);
    }

    private static bool IsCovered(SyntaxNode node, List<SyntaxNode> covered) =>
        covered.Any(item => item.SyntaxTree == node.SyntaxTree && item.Span.Contains(node.Span));
}
