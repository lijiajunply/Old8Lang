using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private bool TryHandleLanguageExtensionNative(string funcName, object?[] args,
        Core.Instruction? instruction, out object? result)
    {
        var callPosition = instruction is null ? default : GetPosition(instruction);
        switch (funcName)
        {
            case "__dict_set":
            {
                if (args.Length >= 3 && args[0] is IDictionary targetDictionary)
                {
                    DictionaryConstructionRuntime.SetObjectEntry(targetDictionary, args[1], args[2], callPosition);
                    result = null;
                    return true;
                }
                throw new TypeError(callPosition, "字典写入辅助函数的目标必须是字典");
            }

            case "__dict_spread":
            {
                if (args.Length >= 2 && args[0] is IDictionary targetDictionary)
                {
                    DictionaryConstructionRuntime.AppendObjectSpread(targetDictionary, args[1], callPosition);
                    result = null;
                    return true;
                }
                throw new TypeError(callPosition, "字典展开辅助函数的目标必须是字典");
            }

            case "__check_loop_invariant":
            {
                if (args.Length < 6)
                    throw new ArgumentError(new SourcePosition(), "循环不变量检查参数数量不足");
                var owner = args[1]?.ToString() ?? "while";
                var index = Convert.ToInt32(args[2]);
                var text = args[3]?.ToString() ?? string.Empty;
                var line = Convert.ToInt32(args[4]);
                var column = Convert.ToInt32(args[5]);
                bool passed;
                try
                {
                    passed = Old8Lang.Runtime.Contracts.LoopInvariantRuntime.ToBool(args[0]);
                }
                catch (TypeError error)
                {
                    throw new TypeError(new SourcePosition(line, column), "bool", args[0]?.GetType().Name ?? "null",
                        error.OriginalMessage ?? "循环不变量谓词必须返回布尔值");
                }

                if (!passed)
                    throw new InvariantError(new SourcePosition(line, column), owner, index, text);
                result = null;
                return true;
            }

            case "__require_bool":
            {
                if (args.Length < 1)
                    throw new ArgumentError(new SourcePosition(), "布尔校验参数数量不足");
                try
                {
                    result = Old8Lang.Runtime.Contracts.LoopInvariantRuntime.ToBool(args[0]);
                }
                catch (TypeError)
                {
                    throw new TypeError(new SourcePosition(), "bool", args[0]?.GetType().Name ?? "null",
                        "条件必须是布尔值");
                }
                return true;
            }

            case "__loop_inv_unary":
            case "__loop_inv_binary":
            {
                var isBinary = funcName == "__loop_inv_binary";
                var expectedArgs = isBinary ? 8 : 7;
                if (args.Length < expectedArgs)
                    throw new ArgumentError(new SourcePosition(), "循环不变量算术参数数量不足");
                var op = (LangTokenType)Convert.ToInt32(args[isBinary ? 2 : 1]);
                var line = Convert.ToInt32(args[isBinary ? 3 : 2]);
                var column = Convert.ToInt32(args[isBinary ? 4 : 3]);
                var owner = args[isBinary ? 5 : 4]?.ToString() ?? "while";
                var clauseIndex = Convert.ToInt32(args[isBinary ? 6 : 5]);
                var text = args[isBinary ? 7 : 6]?.ToString() ?? string.Empty;
                try
                {
                    result = isBinary
                        ? Old8Lang.Runtime.Contracts.LoopInvariantRuntime.Binary(op, args[0], args[1])
                        : Old8Lang.Runtime.Contracts.LoopInvariantRuntime.Unary(op, args[0]);
                }
                catch (OverflowException)
                {
                    throw new InvariantError(new SourcePosition(line, column), owner, clauseIndex, text);
                }
                return true;
            }

            case "__async_scope_begin":
            {
                result = StructuredConcurrencyRuntime.BeginScope(StructuredCancellationToken);
                return true;
            }

            case "__async_scope_success":
            {
                if (args.Length < 1 || args[0] is not StructuredConcurrencyRuntime.ScopeHandle successHandle)
                    throw new InvalidOperationError(new SourcePosition(), "无效的 async scope 句柄");
                StructuredConcurrencyRuntime.CompleteScopeSuccess(successHandle, new SourcePosition());
                result = null;
                return true;
            }

            case "__async_scope_failure":
            {
                if (args.Length < 2 || args[0] is not StructuredConcurrencyRuntime.ScopeHandle failureHandle)
                    throw new InvalidOperationError(new SourcePosition(), "无效的 async scope 句柄");
                var failure = Old8Lang.Execution.ThrownExceptionRuntime.ToException(
                    args[1], new SourcePosition(), "async scope 主体失败");
                StructuredConcurrencyRuntime.CompleteScopeFailure(failureHandle, failure, new SourcePosition());
                result = null;
                return true;
            }

            case "__async_scope_early":
            {
                if (args.Length < 1 || args[0] is not StructuredConcurrencyRuntime.ScopeHandle earlyHandle)
                    throw new InvalidOperationError(new SourcePosition(), "无效的 async scope 句柄");
                StructuredConcurrencyRuntime.CompleteScopeEarlyExit(earlyHandle, new SourcePosition());
                result = null;
                return true;
            }

            case "__await_using_validate":
            {
                if (args.Length < 3)
                    throw new ArgumentError(new SourcePosition(), "await using 校验参数数量不足");
                var validatePosition = new SourcePosition(Convert.ToInt32(args[1]), Convert.ToInt32(args[2]));
                if (args[0] is Old8Lang.Bytecode.Metadata.BytecodeObjectInstance vmObject)
                {
                    ValidateVmAwaitUsingResource(vmObject, validatePosition);
                    result = vmObject;
                }
                else
                {
                    result = Old8Lang.Execution.AwaitUsingRuntime.ValidateObject(args[0], validatePosition);
                }
                return true;
            }

            case "__await_using_combine":
            {
                if (args.Length < 4)
                    throw new ArgumentError(new SourcePosition(), "await using 聚合参数数量不足");
                result = Old8Lang.Execution.AwaitUsingRuntime.CombineAndThrow(
                    args[0], args[1], new SourcePosition(Convert.ToInt32(args[2]), Convert.ToInt32(args[3])));
                return true;
            }

            case "__await_using_rethrow":
            {
                if (args.Length < 3)
                    throw new ArgumentError(new SourcePosition(), "await using 重抛参数数量不足");
                result = Old8Lang.Execution.AwaitUsingRuntime.Rethrow(
                    args[0], new SourcePosition(Convert.ToInt32(args[1]), Convert.ToInt32(args[2])));
                return true;
            }

            case "__result_validate":
            {
                if (args.Length < 4)
                    throw new ArgumentError(new SourcePosition(), "Result 传播校验参数数量不足");
                var targetType = args[1]?.ToString() ?? string.Empty;
                var validationPosition = new SourcePosition(
                    Convert.ToInt32(args[2]), Convert.ToInt32(args[3]));
                result = Old8Lang.Execution.ResultPropagationRuntime.ValidateObject(
                    args[0], targetType, validationPosition,
                    // VM 实例的类型身份由字节码元数据决定，复用本 VM 的注解匹配。
                    (payload, annotation) => CheckTypeMatch(annotation, payload));
                return true;
            }

            case "__distinct_construct":
            {
                if (args.Length < 5)
                    throw new ArgumentError(new SourcePosition(), "强类型别名构造参数数量不足");
                var fileName = args[^1]?.ToString() ?? string.Empty;
                var column = Convert.ToInt32(args[^2]);
                var line = Convert.ToInt32(args[^3]);
                var count = Convert.ToInt32(args[^4]);
                var name = args[^5]?.ToString() ?? string.Empty;
                var values = args.Take(Math.Max(0, args.Length - 5)).ToArray();
                var position = new SourcePosition(line, column, fileName);
                if (count != values.Length)
                    throw new ArgumentError(position, "强类型别名构造参数数量不一致");
                result = TypeAliasRuntime.CreateDistinctFromObjects(name,
                    [.. values.Cast<object?>()], position);
                return true;
            }

            case "__distinct_restore":
            {
                if (args.Length < 6)
                    throw new ArgumentError(new SourcePosition(), "强类型别名恢复参数数量不足");
                var fileName = args[^1]?.ToString() ?? string.Empty;
                var column = Convert.ToInt32(args[^2]);
                var line = Convert.ToInt32(args[^3]);
                var typeName = args[^4]?.ToString() ?? string.Empty;
                var identity = args[^5]?.ToString() ?? string.Empty;
                var baseValue = Old8Lang.Execution.StructuralPatternRuntime.ToLangValue(args[0]);
                result = new Old8Lang.AST.Expression.Value.DistinctValueLangValue(
                    identity, typeName, baseValue, new SourcePosition(line, column, fileName));
                return true;
            }

            default:
                result = null;
                return false;
        }
    }

    private void ValidateVmAwaitUsingResource(
        Old8Lang.Bytecode.Metadata.BytecodeObjectInstance vmObject, SourcePosition position)
    {
        var classMetadata = vmObject.Metadata;
        if (classMetadata is null)
        {
            classMetadata = _bytecodeFile.Classes.FirstOrDefault(candidate => candidate.Name == vmObject.ClassName);
        }

        if (classMetadata is not null)
        {
            var classFile = FindClassModule(classMetadata)?.BytecodeFile ?? _bytecodeFile;
            foreach (var (candidate, _) in GetClassHierarchyWithFiles(classMetadata, classFile))
            {
                var disposeMethods = candidate.Methods
                    .Where(method =>
                        !method.IsStatic &&
                        string.Equals(method.Name, "DisposeAsync", StringComparison.Ordinal) &&
                        method.Function.Parameters.Count == 1)
                    .ToList();
                if (disposeMethods.Count > 0)
                {
                    if (disposeMethods.Any(method =>
                            (method.Function.IsAsync && !method.Function.IsGenerator) ||
                            AwaitUsingRuntime.IsAwaitableReturnAnnotation(method.Function.ReturnType)))
                        return;
                    throw new TypeError(position, "可等待任务", vmObject.ClassName,
                        "await using 资源的 DisposeAsync() 必须返回可等待任务");
                }
            }
        }

        throw new TypeError(position, "零参 DisposeAsync() 方法", vmObject.ClassName,
            "await using 资源必须提供零参 DisposeAsync() 方法，不回退到同步释放");
    }
}
