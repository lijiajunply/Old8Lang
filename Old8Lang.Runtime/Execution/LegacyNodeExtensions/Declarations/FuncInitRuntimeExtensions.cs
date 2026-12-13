using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>
/// FuncInit 的编译/装饰器辅助实现（阶段 2 从语法节点迁出）。
/// </summary>
public static partial class FuncInitRuntimeExtensions
{
    /// <summary>
    /// 验证函数的类型注解完整性（IL 模式要求）
    /// </summary>
    /// <param name="local">局部变量管理器，用于报告错误</param>
    internal static void ValidateTypeAnnotations(this FuncInit node, LocalManager local)
    {
        var FuncValue = node.GetFuncValue();
        var inferenceEnabled = TypeInferenceConfig.Instance.EnableTypeInference;

        // 1. 验证所有参数的类型注解
        if (FuncValue.Ids is not null)
        {
            for (int i = 0; i < FuncValue.Ids.Count; i++)
            {
                var param = FuncValue.Ids[i];

                // 如果参数没有类型注解，检查是否有默认值
                if (string.IsNullOrEmpty(param.AssumptionType))
                {
                    // 如果有默认值，可以从默认值推断类型，不报错
                    if (param.DefaultValue is not null)
                    {
                        // 验证默认值的类型有效性
                        if (param.DefaultValue.Accept(new TypeInferenceVisitor(local)) is null)
                        {
                            var defaultErrorMsg =
                                $"[IL 模式错误] 函数 '{FuncValue.Id?.IdName}' 的参数 '{param.IdName}' 的默认值类型无效\n\n" +
                                $"默认值必须是一个有效的表达式，可以推断出具体类型。\n\n" +
                                $"修复示例：\n" +
                                $"  func {FuncValue.Id?.IdName}(..., {param.IdName}: 0, ...) -> returnType {{ ... }}\n" +
                                $"  func {FuncValue.Id?.IdName}(..., {param.IdName}: \"string\", ...) -> returnType {{ ... }}";
                            local.ReportError(defaultErrorMsg, param.Position);
                        }

                        continue;
                    }

                    // 如果启用了类型推断，允许缺少类型注解
                    if (inferenceEnabled)
                    {
                        if (TypeInferenceConfig.Instance.DebugOutput)
                        {
                            Console.WriteLine($"  ℹ️  参数 {param.IdName} 缺少类型注解，将尝试推断");
                        }

                        continue;
                    }

                    // 既没有类型注解也没有默认值，且未启用类型推断，报错
                    var errorMsg =
                        $"[IL 模式错误] 函数 '{FuncValue.Id?.IdName}' 的参数 '{param.IdName}' (第{i + 1}个参数) 缺少类型注解\n\n" +
                        $"IL 模式下所有函数参数必须满足以下之一：\n" +
                        $"  1. 显式声明类型注解：{param.IdName}:int\n" +
                        $"  2. 提供默认值以推断类型：{param.IdName}: 123\n" +
                        $"  3. 启用类型推断功能（通过 TypeInferenceConfig）\n\n" +
                        $"修复示例：\n" +
                        $"  func {FuncValue.Id?.IdName}(..., {param.IdName}:int, ...) -> returnType {{ ... }}\n" +
                        $"  func {FuncValue.Id?.IdName}(..., {param.IdName}: 0, ...) -> returnType {{ ... }}\n\n" +
                        $"支持的类型：int, double, string, bool, char, void, list<T>, array<T>, dictionary<K,V>";
                    local.ReportError(errorMsg, param.Position);
                }
            }
        }

        // 2. 验证返回值类型注解
        if (FuncValue.Id is not null && string.IsNullOrEmpty(FuncValue.Id.AssumptionType))
        {
            // 对于Lambda表达式，如果没有显式的返回类型注解，尝试从函数体推断
            if (!node.IsLambda)
            {
                // 如果启用了类型推断，允许缺少返回类型注解
                if (inferenceEnabled && TypeInferenceConfig.Instance.InferReturnTypesFromBody)
                {
                    if (TypeInferenceConfig.Instance.DebugOutput)
                    {
                        Console.WriteLine($"  ℹ️  函数 {FuncValue.Id.IdName} 缺少返回类型注解，将尝试推断");
                    }

                    return;
                }

                // 普通函数必须显式声明返回类型
                var errorMsg = $"[IL 模式错误] 函数 '{FuncValue.Id.IdName}' 缺少返回值类型注解\n\n" +
                               $"IL 模式下所有函数必须显式声明返回类型，或启用类型推断功能。\n\n" +
                               $"修复示例：\n" +
                               $"  方式1：func {FuncValue.Id.IdName}(...) -> int {{ return ... }}\n" +
                               $"  方式2：func {FuncValue.Id.IdName}(...) -> void {{ ... }}\n" +
                               $"  方式3：{FuncValue.Id.IdName}:int(...) -> {{ return ... }}\n" +
                               $"  方式4：启用类型推断 (TypeInferenceConfig.Instance.EnableTypeInference = true)";
                local.ReportError(errorMsg, FuncValue.Id.Position);
            }
        }
        else if (FuncValue.Id is not null && !string.IsNullOrEmpty(FuncValue.Id.AssumptionType))
        {
            // 验证返回类型注解的有效性
            var returnType = FuncValue.Id.Accept(new TypeInferenceVisitor(local));
            if (returnType is null)
            {
                var errorMsg = $"[IL 模式错误] 函数 '{FuncValue.Id.IdName}' 的返回类型注解 '{FuncValue.Id.AssumptionType}' 无效\n\n" +
                               $"请使用有效的类型注解，如：int, double, string, bool, char, void, list<T>, array<T>, dictionary<K,V>\n\n" +
                               $"修复示例：\n" +
                               $"  func {FuncValue.Id.IdName}(...) -> int {{ return ... }}\n" +
                               $"  func {FuncValue.Id.IdName}(...) -> void {{ ... }}";
                local.ReportError(errorMsg, FuncValue.Id.Position);
            }
        }
    }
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
