using System.Text.Json;
using System.Text.Json.Nodes;
using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.Semantic;

namespace Old8Lang.Runtime.Contracts;

/// <summary>契约导出输入：文件路径、源码与项目根目录。</summary>
public sealed record ContractExportSource(string FilePath, string SourceText, string? ProjectRoot = null);

/// <summary>
/// P2 机器可读规约导出：只解析与绑定目标源码，不执行模块、不求值默认表达式、不调用 AI 服务。
/// </summary>
public static class ContractJsonExporter
{
    /// <summary>导出单个文件为版本化 JSON 文本。</summary>
    public static string Export(ContractExportSource source)
        => ExportMany([source]);

    /// <summary>导出多个文件并按标识排序合并。</summary>
    public static string ExportMany(IReadOnlyList<ContractExportSource> sources)
    {
        var functions = new List<JsonObject>();
        var types = new List<JsonObject>();

        foreach (var source in sources)
        {
            var ast = ParseWithoutExecution(source.SourceText, source.FilePath);
            ContractProgramValidator.ValidateProgram(ast, source.FilePath);
            CollectDeclarations(source, ast, functions, types);
        }

        functions.Sort((a, b) => string.CompareOrdinal(a["id"]?.GetValue<string>(), b["id"]?.GetValue<string>()));
        types.Sort((a, b) => string.CompareOrdinal(a["id"]?.GetValue<string>(), b["id"]?.GetValue<string>()));

        var root = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["functions"] = new JsonArray(functions.ToArray()),
            ["types"] = new JsonArray(types.ToArray())
        };
        return root.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    private static BlockStatement ParseWithoutExecution(string sourceText, string filePath)
    {
        var (tokens, headerDirectives) = LangTokenizer.TokenizeWithDirectives(sourceText);
        var parser = new LangParser.LangParser(tokens, headerDirectives, sourceText, filePath);
        return parser.ParseProgram();
    }

    private static void CollectDeclarations(
        ContractExportSource source,
        BlockStatement ast,
        List<JsonObject> functions,
        List<JsonObject> types)
    {
        var relativePath = ResolveRelativePath(source.FilePath, source.ProjectRoot);
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Visit(ast, null, false);

        void Visit(object? node, string? ownerClass, bool stopAtClassBody)
        {
            _ = ownerClass;
            if (node is null || node is string || !visited.Add(node))
            {
                return;
            }

            switch (node)
            {
                case ClassInit classInit:
                    VisitClass(classInit.Syntax);
                    return;

                case ClassSyntax classSyntax:
                    VisitClass(classSyntax);
                    return;

                case FunctionSyntax when stopAtClassBody:
                    return;

                case FunctionSyntax functionSyntax:
                    AddFunction(functionSyntax, ownerClass: null, relativePath, functions);
                    break;
            }

            foreach (var child in AstTreeChildEnumerator.GetChildren(node))
            {
                if (child is IOldLangTree)
                {
                    Visit(child, ownerClass, stopAtClassBody);
                }
            }
        }

        void VisitClass(ClassSyntax classSyntax)
        {
            ContractBinder.TryGetCachedClass(classSyntax, out var classContract);
            if (classContract is { HasInvariants: true })
            {
                types.Add(BuildTypeNode(classSyntax, classContract, relativePath));
            }

            foreach (var statement in classSyntax.Body.ImportStatements.Concat(classSyntax.Body.OtherStatements))
            {
                switch (statement)
                {
                    case ClassFuncInitStatement method when method.Function.Id is not null:
                        AddFunction(method.Function, classSyntax.ClassName, relativePath, functions);
                        break;
                    case FuncInit method when method.Syntax.Id is not null:
                        AddFunction(method.Syntax, classSyntax.ClassName, relativePath, functions);
                        break;
                    case ClassInit nested:
                        VisitClass(nested.Syntax);
                        break;
                }
            }
        }
    }

    private static void AddFunction(
        FunctionSyntax syntax,
        string? ownerClass,
        string relativePath,
        List<JsonObject> functions)
    {
        if (syntax.ContractClauses.Count == 0)
        {
            return;
        }

        ContractBinder.TryGetCachedFunction(syntax, out var contract);
        if (contract is null)
        {
            return;
        }

        var name = ownerClass is null
            ? contract.FunctionName
            : $"{ownerClass}.{contract.FunctionName}";
        var paramTypes = string.Join(",", syntax.Parameters
            .Select(p => p.AssumptionType?.Trim() ?? string.Empty));
        var id = $"{relativePath}::{name}({paramTypes})";

        var parameterNodes = new JsonArray();
        foreach (var parameter in syntax.Parameters)
        {
            parameterNodes.Add(new JsonObject
            {
                ["name"] = parameter.IdName,
                ["type"] = parameter.AssumptionType?.Trim() ?? string.Empty
            });
        }

        var clauseNodes = new JsonArray();
        foreach (var clause in contract.Clauses)
        {
            clauseNodes.Add(BuildClauseNode(clause));
        }

        functions.Add(new JsonObject
        {
            ["id"] = id,
            ["parameters"] = parameterNodes,
            ["returns"] = contract.ReturnType,
            ["clauses"] = clauseNodes
        });
    }

    private static JsonObject BuildTypeNode(ClassSyntax syntax, BoundClassContract contract, string relativePath)
    {
        _ = syntax;
        var clauseNodes = new JsonArray();
        foreach (var clause in contract.Invariants)
        {
            clauseNodes.Add(BuildClauseNode(clause));
        }

        return new JsonObject
        {
            ["id"] = $"{relativePath}::{contract.ClassName}",
            ["clauses"] = clauseNodes
        };
    }

    private static JsonObject BuildClauseNode(BoundContractClause clause)
    {
        return new JsonObject
        {
            ["kind"] = clause.Kind switch
            {
                ContractClauseKind.Requires => "requires",
                ContractClauseKind.Ensures => "ensures",
                _ => "invariant"
            },
            ["line"] = clause.Position.Line,
            ["text"] = clause.Text,
            ["expr"] = BuildExpressionNode(clause.Predicate)
        };
    }

    private static string PublicFieldName(string name) =>
        name.StartsWith(Old8Lang.AST.PropertyRuntime.FieldPrefix, StringComparison.Ordinal)
            ? name[Old8Lang.AST.PropertyRuntime.FieldPrefix.Length..]
            : name;

    private static JsonObject BuildExpressionNode(ContractPredicate predicate)
    {
        switch (predicate)
        {
            case ContractLiteralPredicate literal:
                return literal.Value.Kind == ContractScalarKind.Int
                    ? new JsonObject { ["int"] = literal.Value.IntValue }
                    : new JsonObject { ["bool"] = literal.Value.BoolValue };

            case ContractParameterPredicate parameter:
                return new JsonObject { ["param"] = parameter.ParameterIndex };

            case ContractResultPredicate:
                return new JsonObject { ["result"] = true };

            case ContractFieldPredicate field:
                return new JsonObject { ["field"] = PublicFieldName(field.FieldName) };

            case ContractOldFieldPredicate oldField:
                return new JsonObject { ["oldField"] = PublicFieldName(oldField.FieldName) };

            case ContractArithmeticPredicate arithmetic:
                return new JsonObject
                {
                    ["op"] = arithmetic.Operator switch
                    {
                        ContractArithmeticOperator.Add => "add",
                        ContractArithmeticOperator.Subtract => "sub",
                        ContractArithmeticOperator.Multiply => "mul",
                        _ => "neg"
                    },
                    ["args"] = arithmetic.Right is null
                        ? new JsonArray(BuildExpressionNode(arithmetic.Left))
                        : new JsonArray(BuildExpressionNode(arithmetic.Left),
                            BuildExpressionNode(arithmetic.Right))
                };

            case ContractNotPredicate not:
                return new JsonObject
                {
                    ["op"] = "not",
                    ["args"] = new JsonArray(BuildExpressionNode(not.Operand))
                };

            case ContractAndPredicate and:
                return new JsonObject
                {
                    ["op"] = "and",
                    ["args"] = new JsonArray(BuildExpressionNode(and.Left), BuildExpressionNode(and.Right))
                };

            case ContractOrPredicate or:
                return new JsonObject
                {
                    ["op"] = "or",
                    ["args"] = new JsonArray(BuildExpressionNode(or.Left), BuildExpressionNode(or.Right))
                };

            case ContractComparisonPredicate comparison:
                return new JsonObject
                {
                    ["op"] = comparison.Operator switch
                    {
                        ContractComparisonOperator.Equal => "eq",
                        ContractComparisonOperator.NotEqual => "ne",
                        ContractComparisonOperator.Greater => "gt",
                        ContractComparisonOperator.Less => "lt",
                        ContractComparisonOperator.GreaterEqual => "ge",
                        _ => "le"
                    },
                    ["args"] = new JsonArray(
                        BuildExpressionNode(comparison.Left),
                        BuildExpressionNode(comparison.Right))
                };

            default:
                throw new InvalidOperationException($"未知的规约谓词类型: {predicate.GetType().Name}");
        }
    }

    private static string ResolveRelativePath(string filePath, string? projectRoot)
    {
        var normalized = filePath.Replace('\\', '/');
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return normalized;
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(filePath);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return Path.GetFileName(normalized);
        }

        var roots = new List<string>();
        if (!string.IsNullOrWhiteSpace(projectRoot))
        {
            roots.Add(projectRoot);
        }

        roots.Add(Directory.GetCurrentDirectory());
        foreach (var root in roots)
        {
            try
            {
                var fullRoot = Path.GetFullPath(root);
                var relative = Path.GetRelativePath(fullRoot, fullPath);
                if (!relative.StartsWith("..", StringComparison.Ordinal) &&
                    !Path.IsPathRooted(relative))
                {
                    return relative.Replace('\\', '/');
                }
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 忽略不可解析的根路径
            }
        }

        return Path.GetFileName(fullPath);
    }
}
