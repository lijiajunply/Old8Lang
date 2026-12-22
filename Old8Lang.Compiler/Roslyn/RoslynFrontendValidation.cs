using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Roslyn;

/// <summary>Roslyn 转译前的静态前端校验与类型推断诊断入口（不依赖旧 IL 发射器）。</summary>
public static class RoslynFrontendValidation
{
    public static void ValidateFunctionAnnotations(BlockStatement program)
    {
        var inference = TypeInferenceConfig.Instance;
        foreach (var statement in program.ImportStatements.Concat(program.OtherStatements))
        {
            ValidateStatement(statement, inference);
        }
    }

    private static void ValidateStatement(OldStatement statement, TypeInferenceConfig inference)
    {
        switch (statement)
        {
            case FuncInit func:
                ValidateNamedFunction(func.Id, func.Parameters, func.IsLambda, inference);
                return;
            case AsyncFuncInit asyncFunc:
                ValidateNamedFunction(asyncFunc.Id, asyncFunc.Parameters, asyncFunc.IsLambda, inference);
                return;
            case BlockStatement block:
                foreach (var child in block.ImportStatements.Concat(block.OtherStatements))
                    ValidateStatement(child, inference);
                return;
            case IfStatement ifStatement:
                foreach (var child in ifStatement.Children) ValidateStatement(child.Block, inference);
                if (ifStatement.ElseBlock is not null) ValidateStatement(ifStatement.ElseBlock, inference);
                return;
            case WhileStatement whileStatement:
                ValidateStatement(whileStatement.Block, inference);
                return;
            case ForStatement forStatement:
                ValidateStatement(forStatement.Block, inference);
                return;
            case ForInStatement forIn:
                ValidateStatement(forIn.Body, inference);
                return;
            case TryStatement tryStatement:
                ValidateStatement(tryStatement.TryBlock, inference);
                foreach (var clause in tryStatement.CatchClauses) ValidateStatement(clause.Body, inference);
                if (tryStatement.ElseBlock is not null) ValidateStatement(tryStatement.ElseBlock, inference);
                if (tryStatement.FinallyBlock is not null) ValidateStatement(tryStatement.FinallyBlock, inference);
                return;
            case SwitchStatement switchStatement:
                foreach (var switchCase in switchStatement.SwitchCaseList)
                    ValidateStatement(switchCase.BlockStatement, inference);
                if (switchStatement.DefaultBlockStatement is not null)
                    ValidateStatement(switchStatement.DefaultBlockStatement, inference);
                return;
        }
    }

    private static void ValidateNamedFunction(LangId? id, IReadOnlyList<LangId> parameters,
        bool isLambda, TypeInferenceConfig inference)
    {
        if (isLambda || id is null) return;
        for (var index = 0; index < parameters.Count; index++)
        {
            var parameter = parameters[index];
            if (!string.IsNullOrEmpty(parameter.AssumptionType)) continue;
            if (parameter.DefaultValue is not null) continue;
            if (inference.EnableTypeInference) continue;
            throw new CompilerException(
                $"[IL 模式错误] 函数 '{id.IdName}' 的参数 '{parameter.IdName}' (第{index + 1}个参数) 缺少类型注解",
                parameter.Position);
        }

        if (string.IsNullOrEmpty(id.AssumptionType))
        {
            if (inference.EnableTypeInference && inference.InferReturnTypesFromBody) return;
            throw new CompilerException(
                $"[IL 模式错误] 函数 '{id.IdName}' 缺少返回值类型注解",
                id.Position);
        }
    }

    public static void RunTypeInferenceDiagnostics(BlockStatement program, string path, ILangInterpreter? interpreter)
    {
        var inference = TypeInferenceConfig.Instance;
        if (!inference.EnableTypeInference) return;
        var local = new LocalManager
        {
            FilePath = path,
            Interpreter = interpreter
        };
        var engine = new TypeInferenceEngine(local);
        engine.InferTypes(program);
    }
}
