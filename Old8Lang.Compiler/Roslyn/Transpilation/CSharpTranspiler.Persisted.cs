using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.LangParser;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private string PersistedEntryTypeName(RoslynPersistedOptions options) =>
        string.IsNullOrWhiteSpace(options.Namespace)
            ? "global::" + options.EntryClassName
            : $"global::{options.Namespace}.{options.EntryClassName}";

    internal void WritePersistedApi(CSharpSourceWriter writer, RoslynPersistedOptions options)
    {
        var sourcePath = CSharpLiteralEncoder.String(options.SourcePath ?? string.Empty);
        writer.WriteLine();
        writer.WriteLine($"private static {_moduleClassName}? __persistedInstance;");
        writer.WriteLine("private static global::Old8Lang.Interpreter.ILangInterpreter? __persistedInterpreter;");
        writer.WriteLine("private static readonly global::System.Threading.Lock __persistedLock = new();");
        writer.WriteLine();
        writer.WriteLine($"private static {_moduleClassName} __PersistedEnsureInstance()");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("if (__persistedInstance is not null) return __persistedInstance;");
        writer.WriteLine("lock (__persistedLock)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("if (__persistedInstance is null) __PersistedExecuteCore();");
        writer.WriteLine("return __persistedInstance!;");
        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine();
        writer.WriteLine("private static void __PersistedExecuteCore()");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("global::Old8Lang.Interpreter.InterpreterBackend.Register();");
        writer.WriteLine("global::Old8Lang.Modules.Official.OfficialModules.RegisterAll();");
        writer.WriteLine("var __interpreter = new global::Old8Lang.Interpreter.LangInterpreter();");
        writer.WriteLine($"var __instance = new {_moduleClassName}();");
        writer.WriteLine(
            $"__instance.__ExecuteCore(new global::Old8Lang.Runtime.Contracts.IlExecutionContext(__interpreter, {sourcePath}));");
        writer.WriteLine("__instance.ExportGlobals(__interpreter.Manager);");
        writer.WriteLine("__persistedInstance = __instance;");
        writer.WriteLine("__persistedInterpreter = __interpreter;");
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine();
        writer.WriteLine("public static void Execute()");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("lock (__persistedLock)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("__PersistedExecuteCore();");
        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");

        if (options.OutputKind == DllOutputKind.ConsoleApplication)
        {
            writer.WriteLine();
            writer.WriteLine("public static void Main(string[] args)");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine("_ = args;");
            if (options.EmitDslBootstrap)
            {
                var sourceDirectory = options.SourceDirectory ?? string.Empty;
                var dependencies = options.DslDependenciesJson ?? "[]";
                writer.WriteLine(
                    "global::Old8Lang.Hosting.DslArtifactBootstrap.Initialize(" +
                    $"{CSharpLiteralEncoder.String(sourceDirectory)}, {CSharpLiteralEncoder.String(dependencies)});");
            }

            writer.WriteLine("Execute();");
            writer.Dedent();
            writer.WriteLine("}");
        }

        WritePersistedFunctionWrappers(writer);
        WritePersistedClassFactory(writer);
    }

    private void WritePersistedFunctionWrappers(CSharpSourceWriter writer)
    {
        foreach (var decl in AllTopLevelFunctions())
        {
            var isAsync = decl.IsAsync && !ContainsYield(decl.Body);
            var returnAnnotation = decl.ReturnAnnotation;
            var returnType = isAsync ? "global::System.Threading.Tasks.Task<object?>" : PersistedClrType(returnAnnotation);
            var parameters = string.Join(", ", decl.Parameters.Select(parameter =>
                $"{PersistedClrType(parameter.AssumptionType)} {CSharpIdentifierEscaper.Escape(parameter.IdName)}"));
            writer.WriteLine();
            writer.WriteLine($"public static {(isAsync ? "async " : string.Empty)}{returnType} " +
                             $"{CSharpIdentifierEscaper.Escape(decl.Name)}({parameters})");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine($"var __instance = __PersistedEnsureInstance();");
            var argumentArray = decl.Parameters.Count == 0
                ? "global::System.Array.Empty<object?>()"
                : "new object?[] { " + string.Join(", ", decl.Parameters.Select(parameter =>
                    CSharpIdentifierEscaper.Escape(parameter.IdName))) + " }";
            var call =
                $"__instance.{decl.CSharpName}(new global::Old8Lang.Runtime.IlSupport.IlCallArguments(" +
                $"{argumentArray}, global::System.Array.Empty<global::System.Collections.Generic.KeyValuePair<string, object?>>()))";
            if (isAsync)
            {
                writer.WriteLine($"var __result = await {call};");
                writer.WriteLine("return __result;");
            }
            else if (PersistedIsVoid(returnAnnotation))
            {
                writer.WriteLine($"{call};");
            }
            else
            {
                writer.WriteLine($"var __result = {call};");
                writer.WriteLine($"return {PersistedReturnExpression(returnAnnotation, "__result")};");
            }

            writer.Dedent();
            writer.WriteLine("}");
        }
    }

    private void WritePersistedClassFactory(CSharpSourceWriter writer)
    {
        var classes = PersistedExportedClasses().ToList();
        if (classes.Count == 0) return;
        writer.WriteLine();
        writer.WriteLine("internal static global::Old8Lang.Runtime.IlSupport.IlClassInstance __PersistedCreateClass(string name)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("var __module = __PersistedEnsureInstance();");
        writer.WriteLine("switch (name)");
        writer.WriteLine("{");
        writer.Indent();
        foreach (var decl in classes)
        {
            writer.WriteLine($"case {CSharpLiteralEncoder.String(decl.Name)}:");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine($"var __instance = new {decl.CSharpName}();");
            writer.WriteLine("__instance.__module = __module;");
            writer.WriteLine("__instance.__initFields();");
            writer.WriteLine("return __instance;");
            writer.Dedent();
            writer.WriteLine("}");
        }

        writer.WriteLine("default:");
        writer.WriteLine("    throw new global::System.InvalidOperationException(\"未知导出类: \" + name);");
        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
    }

    internal void WritePersistedWrappers(CSharpSourceWriter writer, RoslynPersistedOptions options)
    {
        var entryType = PersistedEntryTypeName(options);
        foreach (var decl in PersistedExportedClasses())
        {
            writer.WriteLine();
            writer.WriteLine($"public sealed class {CSharpIdentifierEscaper.Escape(decl.Name)}");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine("private readonly global::Old8Lang.Runtime.IlSupport.IlClassInstance __instance;");
            writer.WriteLine($"public {CSharpIdentifierEscaper.Escape(decl.Name)}()");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine(
                $"__instance = {entryType}.__PersistedCreateClass({CSharpLiteralEncoder.String(decl.Name)});");
            writer.Dedent();
            writer.WriteLine("}");

            var methodNames = decl.Methods.Where(static method => !method.IsStatic && !method.IsPrivate && !method.IsProtected)
                .Select(static method => method.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var field in decl.Fields.Where(field => !field.IsStatic && !field.IsPrivate && !field.IsProtected &&
                                                              !Old8Lang.AST.PropertyRuntime.IsHiddenName(field.Name)))
            {
                if (methodNames.Contains(field.Name)) continue;
                var fieldType = PersistedClrType(field.Annotation);
                writer.WriteLine();
                writer.WriteLine(
                    $"public {fieldType} {CSharpIdentifierEscaper.Escape(field.Name)} {{ get => " +
                    $"{PersistedReturnExpression(field.Annotation, $"__instance.GetField({CSharpLiteralEncoder.String(field.Name)}, default)")}; " +
                    $"set => __instance.SetField({CSharpLiteralEncoder.String(field.Name)}, value, default); }}");
            }

            foreach (var method in decl.Methods.Where(static method => !method.IsStatic && !method.IsPrivate && !method.IsProtected))
            {
                var returnAnnotation = method.Syntax.Id?.AssumptionType;
                if (string.IsNullOrWhiteSpace(returnAnnotation) && method.Name == "init") returnAnnotation = "void";
                var parameters = string.Join(", ", method.Syntax.Parameters.Select(parameter =>
                    $"{PersistedClrType(parameter.AssumptionType)} {CSharpIdentifierEscaper.Escape(parameter.IdName)}"));
                writer.WriteLine();
                writer.WriteLine(
                    $"public {PersistedClrType(returnAnnotation)} {CSharpIdentifierEscaper.Escape(method.Name)}({parameters})");
                writer.WriteLine("{");
                writer.Indent();
                var args = method.Syntax.Parameters.Count == 0
                    ? "global::System.Array.Empty<object?>()"
                    : "new object?[] { " + string.Join(", ", method.Syntax.Parameters.Select(parameter =>
                        CSharpIdentifierEscaper.Escape(parameter.IdName))) + " }";
                var call =
                    $"__instance.InvokeMethod({CSharpLiteralEncoder.String(method.Name)}, {args}, " +
                    "new global::Old8Lang.SourcePosition(0, 0))";
                if (PersistedIsVoid(returnAnnotation))
                {
                    writer.WriteLine($"{call};");
                }
                else
                {
                    writer.WriteLine($"var __result = {call};");
                    writer.WriteLine($"return {PersistedReturnExpression(returnAnnotation, "__result")};");
                }

                writer.Dedent();
                writer.WriteLine("}");
            }

            writer.Dedent();
            writer.WriteLine("}");
        }
    }

    private IEnumerable<ClassDecl> PersistedExportedClasses() =>
        _classOrder.Where(decl => decl.Kind == ClassKind.Class && !decl.IsExternal &&
                                  string.Equals(decl.ModulePrefix, _modulePrefix, StringComparison.Ordinal))
            .GroupBy(static decl => decl.Name, StringComparer.Ordinal)
            .Select(static group => group.First());

    private static string PersistedClrType(string? annotation)
    {
        var trimmed = NormalizePersistedAnnotation(annotation);
        if (trimmed.Length == 0) return "object?";
        if (trimmed.EndsWith('?')) trimmed = trimmed[..^1].Trim();
        var lower = trimmed.ToLowerInvariant();
        return lower switch
        {
            "void" => "void",
            "int" or "int32" or "integer" => "int",
            "double" or "float" or "number" or "decimal" => "double",
            "bool" or "boolean" => "bool",
            "string" or "str" => "string",
            "char" => "char",
            "list" or "array" => lower == "list"
                ? "global::System.Collections.Generic.List<object>"
                : "object[]",
            "dict" or "dictionary" => "global::System.Collections.Generic.Dictionary<object, object>",
            _ when lower.StartsWith("list<", StringComparison.Ordinal) =>
                "global::System.Collections.Generic.List<object>",
            _ when lower.StartsWith("array<", StringComparison.Ordinal) => "object[]",
            _ when lower.StartsWith("dict<", StringComparison.Ordinal) ||
                   lower.StartsWith("dictionary<", StringComparison.Ordinal) =>
                "global::System.Collections.Generic.Dictionary<object, object>",
            _ => "object?"
        };
    }

    private static bool PersistedIsVoid(string? annotation) =>
        NormalizePersistedAnnotation(annotation).Equals("void", StringComparison.OrdinalIgnoreCase);

    private static string NormalizePersistedAnnotation(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return string.Empty;
        var trimmed = annotation.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["const ".Length..].Trim();
        return trimmed;
    }

    private static string PersistedReturnExpression(string? annotation, string resultExpression)
    {
        var trimmed = NormalizePersistedAnnotation(annotation);
        if (trimmed.EndsWith('?')) trimmed = trimmed[..^1].Trim();
        return trimmed.ToLowerInvariant() switch
        {
            "int" or "int32" or "integer" =>
                $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToInt({resultExpression})",
            "double" or "float" or "number" or "decimal" =>
                $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToDouble({resultExpression})",
            "bool" or "boolean" =>
                $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToBool({resultExpression})",
            "char" => $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToChar({resultExpression})",
            "string" or "str" =>
                $"({resultExpression} is string __text ? __text : global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ToDisplayString({resultExpression}))",
            "list" or "array" or "dict" or "dictionary" =>
                $"(({PersistedClrType(annotation)}?){resultExpression})!",
            _ when trimmed.StartsWith("list<", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("array<", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("dict<", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("dictionary<", StringComparison.OrdinalIgnoreCase) =>
                $"(({PersistedClrType(annotation)}?){resultExpression})!",
            _ => resultExpression
        };
    }
}
