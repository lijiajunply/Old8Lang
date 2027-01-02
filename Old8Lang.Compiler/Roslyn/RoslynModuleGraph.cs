using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Transpilation;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;

namespace Old8Lang.Compiler.Roslyn;

/// <summary>
/// 多文件模块图：按 import 依赖解析并转译各模块为同一命名空间内的独立模块类，
/// 由根模块统一实例化并按依赖顺序执行，保持模块变量隔离、单次初始化与导出绑定。
/// </summary>
public static class RoslynModuleGraph
{
    private sealed class ModuleNode
    {
        public required int Id { get; init; }
        public string ModuleId => Id == 0 ? "root" : $"m{Id}";
        public string ModulePrefix => Id == 0 ? string.Empty : $"__{ModuleId}_";
        public required string Path { get; init; }
        public required BlockStatement Program { get; init; }
        public required bool IsRoot { get; init; }
        public Dictionary<string, ModuleExportKind> Exports { get; } = new(StringComparer.Ordinal);
        public ModuleImportBindings Bindings { get; } = new();
    }

    private sealed class Builder(StandardLibraryCatalog standardLibraries, ILangInterpreter? interpreter)
    {
        private readonly Dictionary<string, ModuleNode> _nodesByPath = new(StringComparer.Ordinal);
        private readonly List<ModuleNode> _ordered = [];
        private readonly HashSet<string> _visiting = new(StringComparer.Ordinal);
        private int _nextId;

        public (ModuleNode Root, IReadOnlyList<ModuleNode> Ordered) Build(BlockStatement rootProgram, string rootPath)
        {
            var root = new ModuleNode
            {
                Id = 0,
                Path = rootPath,
                Program = rootProgram,
                IsRoot = true
            };
            CollectExports(root);
            ProcessImports(root);
            return (root, _ordered);
        }

        private void ProcessImports(ModuleNode node)
        {
            var canonicalPath = NormalizePath(node.Path);
            _visiting.Add(canonicalPath);
            try
            {
                foreach (var import in EnumerateImports(node.Program.ImportStatements.Concat(node.Program.OtherStatements)))
                {
                    var moduleName = import.ImportString;
                    if (string.IsNullOrWhiteSpace(moduleName) || import.IsDynamicImport) continue;
                    if (standardLibraries.IsStandardLibrary(moduleName))
                    {
                        var libraryInfo = standardLibraries.GetLibraryInfo(moduleName);
                        if (!string.IsNullOrWhiteSpace(libraryInfo?.SourceCode))
                        {
                            var standardKey = "<std>:" + moduleName;
                            if (!_nodesByPath.TryGetValue(standardKey, out var standardProvider))
                            {
                                standardProvider = new ModuleNode
                                {
                                    Id = ++_nextId,
                                    Path = standardKey,
                                    Program = ParseModuleSource(libraryInfo.SourceCode, standardKey),
                                    IsRoot = false
                                };
                                _nodesByPath[standardKey] = standardProvider;
                                ProcessImports(standardProvider);
                                if (!standardProvider.IsRoot) _ordered.Add(standardProvider);
                            }

                            BindImport(node, import, standardProvider);
                        }

                        continue;
                    }

                    var resolver = new ModuleResolver(standardLibraries);
                    var resolution = resolver.ResolveModule(moduleName, node.Path, interpreter?.Manager);
                    if (!resolution.IsSuccess || string.IsNullOrEmpty(resolution.ResolvedPath))
                    {
                        throw new ImportError(import.Position, moduleName, resolution);
                    }

                    var absolutePath = NormalizePath(resolution.ResolvedPath);
                    if (_visiting.Contains(absolutePath))
                    {
                        throw new ImportError(import.Position, moduleName,
                            $"检测到循环依赖：模块 '{moduleName}' 正在导入中");
                    }

                    if (!_nodesByPath.TryGetValue(absolutePath, out var provider))
                    {
                        provider = LoadModule(absolutePath, import);
                        _nodesByPath[absolutePath] = provider;
                        ProcessImports(provider);
                        if (!provider.IsRoot) _ordered.Add(provider);
                    }

                    BindImport(node, import, provider);
                }
            }
            finally
            {
                _visiting.Remove(canonicalPath);
            }
        }

        private static IEnumerable<ImportStatement> EnumerateImports(IEnumerable<OldStatement> statements)
        {
            foreach (var statement in statements)
            {
                switch (statement)
                {
                    case ImportStatement import:
                        yield return import;
                        break;
                    case BlockStatement block:
                        foreach (var nested in EnumerateImports(
                                     block.ImportStatements.Concat(block.OtherStatements)))
                            yield return nested;
                        break;
                    case IfStatement ifStatement:
                        foreach (var child in ifStatement.Children)
                        foreach (var nested in EnumerateImports([child.Block]))
                            yield return nested;
                        if (ifStatement.ElseBlock is not null)
                            foreach (var nested in EnumerateImports([ifStatement.ElseBlock]))
                                yield return nested;
                        break;
                    case WhileStatement whileStatement:
                        foreach (var nested in EnumerateImports([whileStatement.Block]))
                            yield return nested;
                        break;
                    case ForStatement forStatement:
                        foreach (var nested in EnumerateImports([forStatement.Block]))
                            yield return nested;
                        break;
                    case ForInStatement forIn:
                        foreach (var nested in EnumerateImports([forIn.Body]))
                            yield return nested;
                        break;
                    case AsyncForInStatement asyncFor:
                        foreach (var nested in EnumerateImports([asyncFor.Body]))
                            yield return nested;
                        break;
                    case TryStatement tryStatement:
                        foreach (var nested in EnumerateImports([tryStatement.TryBlock]))
                            yield return nested;
                        foreach (var clause in tryStatement.CatchClauses)
                        foreach (var nested in EnumerateImports([clause.Body]))
                            yield return nested;
                        if (tryStatement.ElseBlock is not null)
                            foreach (var nested in EnumerateImports([tryStatement.ElseBlock]))
                                yield return nested;
                        if (tryStatement.FinallyBlock is not null)
                            foreach (var nested in EnumerateImports([tryStatement.FinallyBlock]))
                                yield return nested;
                        break;
                    case SwitchStatement switchStatement:
                        foreach (var switchCase in switchStatement.SwitchCaseList)
                        foreach (var nested in EnumerateImports([switchCase.BlockStatement]))
                            yield return nested;
                        if (switchStatement.DefaultBlockStatement is not null)
                            foreach (var nested in EnumerateImports([switchStatement.DefaultBlockStatement]))
                                yield return nested;
                        break;
                }
            }
        }

        private ModuleNode LoadModule(string absolutePath, ImportStatement import)
        {
            string source;
            try
            {
                source = File.ReadAllText(absolutePath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new ImportError(import.Position, import.ImportString,
                    $"无法读取模块文件 '{absolutePath}'：{exception.Message}");
            }

            var program = interpreter?.BuildModule(source, absolutePath) ?? ParseModuleSource(source, absolutePath);
            var node = new ModuleNode
            {
                Id = ++_nextId,
                Path = absolutePath,
                Program = program,
                IsRoot = false
            };
            CollectExports(node);
            return node;
        }

        private BlockStatement ParseModuleSource(string source, string path)
        {
            var (tokens, directives) = LangParser.LangTokenizer.TokenizeWithDirectives(source,
                new PreprocessorSymbols(interpreter?.ModulePreprocessorSymbols ?? new HashSet<string>()));
            if (tokens is null)
            {
                throw new Old8Exception("IMPORT_ERROR", $"模块 '{path}' 词法分析失败", new SourcePosition());
            }

            var parser = new LangParser.LangParser(tokens, directives, source, path);
            var block = parser.ParseProgram();
            Old8Lang.TypeSystem.TypeAliasRuntime.PrepareModuleProgram(block, path);
            Old8Lang.Execution.ResultPrelude.Inject(block, tokens);
            Old8Lang.Runtime.Contracts.ContractProgramValidator.ValidateProgram(block, path);
            return block;
        }

        private static void CollectExports(ModuleNode node)
        {
            foreach (var statement in node.Program.ImportStatements.Concat(node.Program.OtherStatements))
            {
                switch (statement)
                {
                    case FuncInit { Id: not null } function:
                        node.Exports[function.Id.IdName] = ModuleExportKind.Function;
                        break;
                    case AsyncFuncInit { Id: not null } asyncFunction:
                        node.Exports[asyncFunction.Id.IdName] = ModuleExportKind.Function;
                        break;
                    case ClassInit classInit:
                        node.Exports[classInit.ClassName] = ModuleExportKind.Class;
                        break;
                    case EnumInit enumInit:
                        node.Exports[enumInit.EnumName] = ModuleExportKind.Enum;
                        break;
                    case SetStatement { Id: { } id } when id.IdName != "_":
                        node.Exports[id.IdName] = ModuleExportKind.Variable;
                        break;
                    case TypeAliasDeclaration declaration:
                        node.Exports[declaration.Name] = ModuleExportKind.TypeAlias;
                        break;
                }
            }
        }

        private static void BindImport(ModuleNode node, ImportStatement import, ModuleNode provider)
        {
            var bindings = node.Bindings;
            AddImportedModules(bindings, provider);
            if (import.ModuleAlias is { } alias)
            {
                bindings.ModuleAliases[alias] = new ImportedModuleRef(
                    provider.ModuleId, provider.ModulePrefix, provider.Exports);
                return;
            }

            if (import.FromClause && import.Specifiers.Count > 0)
            {
                foreach (var specifier in import.Specifiers)
                {
                    if (!provider.Exports.TryGetValue(specifier.Name, out var kind))
                    {
                        throw new ImportError(import.Position, import.ImportString,
                            $"模块 '{import.ImportString}' 中未找到符号 '{specifier.Name}'");
                    }

                    if (kind == ModuleExportKind.TypeAlias)
                    {
                        Old8Lang.TypeSystem.TypeAliasRuntime.ImportModuleAliases(provider.Program,
                            [specifier.Name], new Dictionary<string, string> { [specifier.Name] = specifier.Alias });
                        continue;
                    }

                    BindSymbol(bindings, specifier.Alias, kind,
                        new ImportedModuleSymbol(provider.ModuleId, provider.ModulePrefix, specifier.Name));
                }

                return;
            }

            Old8Lang.TypeSystem.TypeAliasRuntime.ImportAllModuleAliases(provider.Program, allowShadow: false);
            foreach (var (name, kind) in provider.Exports)
            {
                if (kind == ModuleExportKind.TypeAlias) continue;
                BindSymbol(bindings, name, kind,
                    new ImportedModuleSymbol(provider.ModuleId, provider.ModulePrefix, name));
            }
        }

        private static void AddImportedModules(ModuleImportBindings target, ModuleNode provider)
        {
            if (!target.ImportedModules.ContainsKey(provider.ModuleId))
            {
                target.ImportedModules[provider.ModuleId] =
                    new ImportedModuleInfo(provider.ModuleId, provider.ModulePrefix, provider.Program,
                        CollectImportedLocalNames(provider));
            }

            foreach (var (moduleId, info) in provider.Bindings.ImportedModules)
            {
                target.ImportedModules.TryAdd(moduleId, info);
            }
        }

        private static IReadOnlyCollection<string> CollectImportedLocalNames(ModuleNode node)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            names.UnionWith(node.Bindings.Variables.Keys);
            names.UnionWith(node.Bindings.Functions.Keys);
            names.UnionWith(node.Bindings.Classes.Keys);
            names.UnionWith(node.Bindings.Enums.Keys);
            names.UnionWith(node.Bindings.ModuleAliases.Keys);
            names.UnionWith(node.Bindings.StandardAliases.Keys);
            names.UnionWith(node.Bindings.StandardMembers.Keys);
            return names;
        }

        private static void BindSymbol(ModuleImportBindings bindings, string localName, ModuleExportKind kind,
            ImportedModuleSymbol symbol)
        {
            switch (kind)
            {
                case ModuleExportKind.Function:
                    bindings.Functions[localName] = symbol;
                    break;
                case ModuleExportKind.Class:
                    bindings.Classes[localName] = symbol;
                    break;
                case ModuleExportKind.Variable:
                    bindings.Variables[localName] = symbol;
                    break;
                case ModuleExportKind.Enum:
                    bindings.Enums[localName] = symbol;
                    break;
                case ModuleExportKind.TypeAlias:
                    break;
            }
        }

        private static string NormalizePath(string path)
        {
            try
            {
                return Path.GetFullPath(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                                  or ArgumentException or NotSupportedException)
            {
                return path;
            }
        }
    }

    public static TranspiledModule Transpile(
        BlockStatement rootProgram,
        string rootPath,
        ILangInterpreter? interpreter,
        StandardLibraryCatalog? standardLibraries = null,
        RoslynPersistedOptions? persisted = null)
    {
        var catalog = standardLibraries ?? interpreter?.Manager.StandardLibraries ??
            StandardLibraryRegistry.DefaultCatalog;
        RoslynFrontendValidation.RunTypeInferenceDiagnostics(rootProgram, rootPath, interpreter);
        var builder = new Builder(catalog, interpreter);
        var (root, ordered) = builder.Build(rootProgram, rootPath);
        var childInfos = ordered
            .Select(node => new ChildModuleInfo(node.ModuleId))
            .ToArray();

        var classFacts = CSharpTranspiler.AnalyzeClassGraph(ordered.Append(root).Select(static node => node.Program));
        var deferredStaticFields = new DeferredStaticFieldRegistry();
        var transpilers = new Dictionary<string, CSharpTranspiler>(StringComparer.Ordinal);
        foreach (var node in ordered)
        {
            transpilers[node.ModuleId] = new CSharpTranspiler(node.Program, node.Path, new CSharpTranspilerOptions(
                ModuleId: node.ModuleId,
                ModulePrefix: node.ModulePrefix,
                IsRootModule: false,
                Imports: node.Bindings,
                ChildModules: null,
                StandardLibraries: catalog,
                Interpreter: interpreter,
                ModuleClassName: persisted?.EntryClassName,
                Persisted: persisted,
                ClassFacts: classFacts,
                DeferredStaticFields: deferredStaticFields));
        }

        var rootTranspiler = new CSharpTranspiler(root.Program, root.Path, new CSharpTranspilerOptions(
            ModuleId: root.ModuleId,
            ModulePrefix: root.ModulePrefix,
            IsRootModule: true,
            Imports: root.Bindings,
            ChildModules: childInfos,
            StandardLibraries: catalog,
            Interpreter: interpreter,
            ModuleClassName: persisted?.EntryClassName,
            Persisted: persisted,
            ClassFacts: classFacts,
            DeferredStaticFields: deferredStaticFields));

        var writer = new CSharpSourceWriter();
        writer.WriteLine("// <auto-generated />");
        writer.WriteLine("#nullable enable");
        var ns = persisted is not null ? persisted.Namespace : CSharpTranspiler.GeneratedNamespace;
        var hasNamespace = !string.IsNullOrWhiteSpace(ns);
        if (hasNamespace)
        {
            writer.WriteLine("namespace " + ns);
            writer.WriteLine("{");
            writer.Indent();
        }

        writer.WriteLine("[global::System.CodeDom.Compiler.GeneratedCode(\"Old8Lang.Compiler.Roslyn\", \"1.0\")]");
        var className = persisted?.EntryClassName ?? CSharpTranspiler.DefaultModuleClassName;
        writer.WriteLine(
            $"public sealed class {className} : global::Old8Lang.Runtime.Contracts.IOld8CompiledModule");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("private global::Old8Lang.Runtime.Contracts.IRuntimeContext __manager = null!;");
        foreach (var node in ordered)
        {
            transpilers[node.ModuleId].WriteModuleMembers(writer);
        }

        rootTranspiler.WriteModuleMembers(writer);
        foreach (var node in ordered)
        {
            transpilers[node.ModuleId].WriteModuleSupport(writer);
        }

        rootTranspiler.WriteModuleSupport(writer);
        foreach (var node in ordered)
        {
            transpilers[node.ModuleId].WriteChildExecuteMethod(writer);
        }

        rootTranspiler.WriteRootExecuteMethod(writer);
        rootTranspiler.WriteExportGlobals(writer);
        if (persisted is not null)
        {
            rootTranspiler.WritePersistedApi(writer, persisted);
        }

        writer.Dedent();
        writer.WriteLine("}");
        if (hasNamespace)
        {
            writer.Dedent();
            writer.WriteLine("}");
        }

        if (persisted is not null)
        {
            rootTranspiler.WritePersistedWrappers(writer, persisted);
        }

        var fullName = hasNamespace ? $"{ns}.{className}" : className;
        return new TranspiledModule(writer.ToSource(), ns ?? string.Empty, className, fullName);
    }
}
