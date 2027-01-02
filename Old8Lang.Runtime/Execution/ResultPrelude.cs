using Old8Lang.AST;

using Old8Lang.AST.Statement;
using Old8Lang.LangParser;

namespace Old8Lang.Execution;

/// <summary>
/// 注入内建 <c>Result&lt;T,E&gt;</c> 联合声明及其方法。方法体以语言语法解析后并入类体，
/// 由三端各自原生编译，不经扩展方法的跨端桥接。
/// </summary>
public static class ResultPrelude
{
    public const string FileName = "<ResultPrelude>";

    private const string PreludeSource = """
union Result<T, E> {
    Ok(value: T)
    Err(error: E)
}

class __Old8ResultMethodSource {
    func IsSuccess():bool {
        return switch this {
            case Result.Ok(v) -> true
            case Result.Err(e) -> false
        }
    }

    func IsFailure():bool {
        return switch this {
            case Result.Ok(v) -> false
            case Result.Err(e) -> true
        }
    }

    func GetOrNull():any {
        return switch this {
            case Result.Ok(v) -> v
            case Result.Err(e) -> null
        }
    }

    func GetOrDefault(value):any {
        if this.IsSuccess() {
            return switch this {
                case Result.Ok(v) -> v
                case Result.Err(e) -> null
            }
        }
        return value
    }

    func GetOrElse(factory):any {
        if this.IsSuccess() {
            return switch this {
                case Result.Ok(v) -> v
                case Result.Err(e) -> null
            }
        }
        return factory()
    }

    func GetOrThrow():any {
        if this.IsSuccess() {
            return switch this {
                case Result.Ok(v) -> v
                case Result.Err(e) -> null
            }
        }
        __old8_r_err <- switch this {
            case Result.Ok(v) -> null
            case Result.Err(err) -> err
        }
        throw Exception.Wrap(__old8_r_err)
    }

    func Map(f):any {
        if this.IsSuccess() {
            __old8_r_v <- switch this {
                case Result.Ok(x) -> x
                case Result.Err(e) -> null
            }
            return Result<any, E>.Ok(f(__old8_r_v))
        }
        return this
    }

    func FlatMap(f):any {
        if this.IsSuccess() {
            __old8_r_v <- switch this {
                case Result.Ok(x) -> x
                case Result.Err(e) -> null
            }
            __old8_r_next <- f(__old8_r_v)
            __old8_r_matched <- switch __old8_r_next {
                case Result.Ok(x) -> true
                case Result.Err(e) -> true
                default -> false
            }
            if __old8_r_matched {
                if not __old8_result_flatmap_compatible(this, __old8_r_next) {
                    throw TypeError("FlatMap callback must return Result with compatible E")
                }
                return __old8_r_next
            }
            throw TypeError("FlatMap callback must return Result")
        }
        return this
    }

    func OnSuccess(action):any {
        if this.IsSuccess() {
            __old8_r_v <- switch this {
                case Result.Ok(x) -> x
                case Result.Err(e) -> null
            }
            action(__old8_r_v)
        }
        return this
    }

    func OnFailure(action):any {
        if this.IsFailure() {
            __old8_r_err <- switch this {
                case Result.Ok(v) -> null
                case Result.Err(err) -> err
            }
            action(__old8_r_err)
        }
        return this
    }

    static func Capture(action):any {
        try {
            return Result<any, any>.Ok(action())
        } catch e:Exception {
            if e.Type == "OperationCancelledError" or e.Type == "OutOfMemoryError" or e.Type == "RecursionError" or e.Type == "StackOverflowError" or e.Type == "InternalError" or e.Type == "SystemExit" or e.Type == "ProcessExit" {
                throw Exception.Wrap(e)
            }
            return Result<any, any>.Err(Exception.Wrap(e))
        }
    }

    static async func CaptureAsync(action):any {
        try {
            __old8_r_capture_value <- await action()
            return Result<any, any>.Ok(__old8_r_capture_value)
        } catch e:Exception {
            if e.Type == "OperationCancelledError" or e.Type == "OutOfMemoryError" or e.Type == "RecursionError" or e.Type == "StackOverflowError" or e.Type == "InternalError" or e.Type == "SystemExit" or e.Type == "ProcessExit" {
                throw Exception.Wrap(e)
            }
            return Result<any, any>.Err(Exception.Wrap(e))
        }
    }
}

async func CaptureAsync(action):any {
    try {
        __old8_r_v <- await action()
        return Result<any, any>.Ok(__old8_r_v)
    } catch e:Exception {
        if e.Type == "OperationCancelledError" or e.Type == "OutOfMemoryError" or e.Type == "RecursionError" or e.Type == "StackOverflowError" or e.Type == "InternalError" or e.Type == "SystemExit" or e.Type == "ProcessExit" {
            throw Exception.Wrap(e)
        }
        return Result<any, any>.Err(Exception.Wrap(e))
    }
}

""";

    public static void Inject(
        BlockStatement program,
        IReadOnlyList<LangToken> tokens,
        bool includeResult = true,
        bool includeCaptureAsync = true)
    {
        var usesResult = UsesResult(tokens);
        var usesCaptureAsync = UsesIdentifierReference(tokens, "CaptureAsync");
        var declaredNames = CollectTopLevelDeclaredNames(program);
        var hasUserResult = declaredNames.Contains("Result");
        var hasUserCaptureAsync = declaredNames.Contains("CaptureAsync");
        var needsCaptureAsync = includeCaptureAsync && usesCaptureAsync && !hasUserCaptureAsync;
        var needsResult = includeResult && (usesResult || needsCaptureAsync) && !hasUserResult;
        if (!needsResult && !needsCaptureAsync)
            return;

        var (tokensPrelude, directives) = LangTokenizer.TokenizeWithDirectives(PreludeSource);
        if (tokensPrelude is null)
            return;
        var parser = new LangParser.LangParser(tokensPrelude, directives, PreludeSource, FileName);
        var prelude = parser.ParseProgram();

        var resultClass = prelude.ImportStatements.Concat(prelude.OtherStatements)
            .OfType<ClassInit>()
            .FirstOrDefault(c => c.ClassName == "Result");
        var methodClass = prelude.ImportStatements.Concat(prelude.OtherStatements)
            .OfType<ClassInit>()
            .FirstOrDefault(c => c.ClassName == "__Old8ResultMethodSource");

        if (needsResult && resultClass is not null && methodClass is not null)
        {
            var includeResultCaptureAsync = UsesResultCaptureAsync(tokens);
            foreach (var statement in methodClass.Body.ImportStatements.Concat(methodClass.Body.OtherStatements))
            {
                // Result.CaptureAsync 是按需注入的异步静态入口：未使用时不注入，避免同步脚本
                // 被浏览器 Playground 预检误判为使用 async/await，或给性能诊断引入无关 prelude 符号。
                if (!includeResultCaptureAsync &&
                    (statement is AsyncFuncInit { Syntax.Id.IdName: "CaptureAsync" } ||
                     statement is ClassFuncInitStatement { Id.IdName: "CaptureAsync" }))
                {
                    continue;
                }

                resultClass.Body.OtherStatements.Add(statement);
            }

            program.ImportStatements.Insert(0, resultClass);
        }

        foreach (var helperName in new[] { "CaptureAsync" })
        {
            if (helperName == "CaptureAsync" && !needsCaptureAsync)
                continue;
            if (declaredNames.Contains(helperName))
                continue;
            OldStatement? helper = prelude.OtherStatements.Concat(prelude.ImportStatements)
                .OfType<AsyncFuncInit>()
                .FirstOrDefault(f => f.Syntax.Id?.IdName == helperName);
            if (helper is null)
                continue;
            var resultIndex = program.ImportStatements
                .FindIndex(s => s is ClassInit { ClassName: "Result" });
            program.ImportStatements.Insert(resultIndex >= 0 ? resultIndex + 1 : 0, helper);
        }
    }

    private static bool UsesResult(IReadOnlyList<LangToken> tokens)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (!IsIdentifier(tokens[i], "Result"))
                continue;
            if (i + 1 < tokens.Count &&
                tokens[i + 1].Type is LangTokenType.LessThan or LangTokenType.Dot)
                return true;
        }

        return false;
    }

    private static bool UsesResultCaptureAsync(IReadOnlyList<LangToken> tokens)
    {
        for (var i = 2; i < tokens.Count; i++)
        {
            if (!IsIdentifier(tokens[i], "CaptureAsync") || tokens[i - 1].Type != LangTokenType.Dot)
                continue;

            var receiverIndex = i - 2;
            if (tokens[receiverIndex].Type == LangTokenType.GreaterThan)
            {
                var depth = 0;
                while (receiverIndex >= 0)
                {
                    if (tokens[receiverIndex].Type == LangTokenType.GreaterThan) depth++;
                    else if (tokens[receiverIndex].Type == LangTokenType.LessThan)
                    {
                        depth--;
                        if (depth == 0)
                        {
                            receiverIndex--;
                            break;
                        }
                    }
                    receiverIndex--;
                }
            }

            if (receiverIndex >= 0 && IsIdentifier(tokens[receiverIndex], "Result"))
                return true;
        }

        return false;
    }

    private static bool UsesIdentifierReference(IReadOnlyList<LangToken> tokens, string name)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (!IsIdentifier(tokens[i], name))
                continue;
            if (i > 0 && tokens[i - 1].Type is LangTokenType.Dot or LangTokenType.QuestionDot)
                continue;
            return true;
        }

        return false;
    }

    private static HashSet<string> CollectTopLevelDeclaredNames(BlockStatement program)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var statement in program.ImportStatements.Concat(program.OtherStatements))
        {
            switch (statement)
            {
                case FuncInit { Id: { } id }:
                    names.Add(id.IdName);
                    break;
                case AsyncFuncInit { Id: { } id }:
                    names.Add(id.IdName);
                    break;
                case ClassInit classInit:
                    names.Add(classInit.ClassName);
                    break;
                case EnumInit enumInit:
                    names.Add(enumInit.EnumName);
                    break;
                case SetStatement { Id: { } id }:
                    names.Add(id.IdName);
                    break;
                case ImportStatement import:
                    if (!string.IsNullOrEmpty(import.ModuleAlias))
                        names.Add(import.ModuleAlias);
                    foreach (var specifier in import.Specifiers)
                        names.Add(specifier.Alias);
                    break;
            }
        }

        return names;
    }

    private static bool IsIdentifier(LangToken token, string name) =>
        token.Type == LangTokenType.Identifier && string.Equals(token.Value, name, StringComparison.Ordinal);
}
