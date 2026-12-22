using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Statement;

/// <summary>函数装饰器应用辅助（解释与 IL 模式共用装饰器链求值）。</summary>
internal static class FunctionDecoratorApplier
{
    /// <summary>
    /// 在 IL 模式下应用单个装饰器
    /// </summary>
    internal static FuncLangValue ApplySingleDecoratorForCompiler(FunctionDecorator decorator, FuncLangValue targetFunc,
        VariateManager manager)
        => FuncLangValue.ApplySingleDecoratorCore(decorator, targetFunc, manager, preserveReturnTypeAnnotation: true);
    /// <summary>
    /// 在 IL 模式下应用装饰器到函数
    /// 策略：使用解释器执行装饰器函数，获取包装后的函数
    /// </summary>
    internal static FuncLangValue ApplyDecoratorsForCompiler(FuncLangValue originalFunc, LocalManager local)
    {
        if (originalFunc.Decorators is null || originalFunc.Decorators.Count == 0)
        {
            return originalFunc;
        }

        var manager = local.Interpreter!.Manager;
        var currentFunc = originalFunc;

        // 从下到上应用装饰器（最接近函数的装饰器最先应用）
        for (int i = originalFunc.Decorators.Count - 1; i >= 0; i--)
        {
            var decorator = originalFunc.Decorators[i];
            currentFunc = ApplySingleDecoratorForCompiler(decorator, currentFunc, manager);
        }

        return currentFunc;
    }
    /// <summary>
    /// 应用单个装饰器
    /// </summary>
    internal static FuncLangValue ApplySingleDecorator(FunctionDecorator decorator, FuncLangValue targetFunc,
        VariateManager manager)
        => FuncLangValue.ApplySingleDecoratorCore(decorator, targetFunc, manager, preserveReturnTypeAnnotation: true);
    /// <summary>
    /// 应用装饰器到函数
    /// </summary>
    internal static FuncLangValue ApplyDecorators(FuncLangValue originalFunc, VariateManager manager)
    {
        if (originalFunc.Decorators is null || originalFunc.Decorators.Count == 0)
        {
            return originalFunc;
        }

        var currentFunc = originalFunc;

        // 从下到上应用装饰器（最接近函数的装饰器最先应用）
        for (int i = originalFunc.Decorators.Count - 1; i >= 0; i--)
        {
            var decorator = originalFunc.Decorators[i];
            currentFunc = ApplySingleDecorator(decorator, currentFunc, manager);
        }

        return currentFunc;
    }
}
