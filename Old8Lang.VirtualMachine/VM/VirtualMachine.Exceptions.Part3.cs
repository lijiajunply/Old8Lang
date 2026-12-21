using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.Exceptions.</summary>
public partial class VirtualMachine
{

    private bool IsExceptionTypeMatch(object? exceptionValue, string? expectedType,
        BytecodeFile? definingFile = null)
    {
        // 如果没有指定异常类型，匹配所有异常
        if (string.IsNullOrEmpty(expectedType))
            return true;

        if (exceptionValue == null)
            return false;

        if (exceptionValue is Old8Exception codedException &&
            string.Equals(codedException.ErrorCode, expectedType, StringComparison.Ordinal))
        {
            return true;
        }

        if (exceptionValue is BytecodeObjectInstance businessInstance)
        {
            var businessMatch = TryMatchBusinessExceptionType(
                businessInstance, expectedType, null, definingFile);
            if (businessMatch.HasValue)
                return businessMatch.Value;
        }

        if (LangErrorBridge.GetErrorCapture(exceptionValue) is { } sharedCapture)
        {
            if (LangErrorTypes.IsLegacyCatchAll(expectedType))
                return true;
            return LangErrorTypes.IsSameOrSubtype(sharedCapture.Body.TypeName, expectedType);
        }

        // 1. 检查 BytecodeObjectInstance
        if (exceptionValue is BytecodeObjectInstance instance)
        {
            // 检查类名
            if (instance.ClassName == expectedType)
                return true;

            // 检查继承关系
            var classMetadata = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == instance.ClassName);
            while (classMetadata != null && !string.IsNullOrEmpty(classMetadata.BaseClassName))
            {
                if (classMetadata.BaseClassName == expectedType)
                    return true;

                classMetadata = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == classMetadata.BaseClassName);
            }

            // 检查接口实现
            // 从 ClassMetadata 中获取接口信息
            if (classMetadata != null)
            {
                // 检查直接实现的接口
                if (classMetadata.InterfaceNames.Contains(expectedType))
                    return true;

                // 检查 ImplementsInterfaces（备用字段）
                if (classMetadata.ImplementsInterfaces.Contains(expectedType))
                    return true;

                // 检查父类实现的接口
                var currentClass = classMetadata;
                while (currentClass != null && !string.IsNullOrEmpty(currentClass.BaseClassName))
                {
                    currentClass = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == currentClass.BaseClassName);
                    if (currentClass != null)
                    {
                        if (currentClass.InterfaceNames.Contains(expectedType) ||
                            currentClass.ImplementsInterfaces.Contains(expectedType))
                            return true;
                    }
                }
            }

            // 也检查实例的 Interfaces 属性（如果已经被填充）
            if (instance.Interfaces.Contains(expectedType))
                return true;

            return false;
        }

        // 2. 检查 .NET 异常类型
        if (exceptionValue is Exception ex)
        {
            if (ex is Old8Exception exOld8 &&
                string.Equals(exOld8.ErrorCode, expectedType, StringComparison.Ordinal))
            {
                return true;
            }

            // 获取异常的类型名称
            string actualType = ex.GetType().Name;

            // 精确匹配
            if (actualType == expectedType)
                return true;

            // 匹配完整类型名称
            if (ex.GetType().FullName == expectedType)
                return true;

            // 检查继承关系
            Type? currentType = ex.GetType();
            while (currentType != null)
            {
                if (currentType.Name == expectedType || currentType.FullName == expectedType)
                    return true;
                currentType = currentType.BaseType;
            }

            // 特殊情况：如果是 "Exception"，匹配所有 Exception
            if (expectedType == "Exception")
                return true;
        }

        // 3. 字符串异常匹配 (如果 expectedType 是 "string" 或具体值?)
        // Old8Lang 中通常不建议用字符串作为异常类型，但为了兼容性
        if (exceptionValue is string str && expectedType == "string")
            return true;

        return false;
    }
}
