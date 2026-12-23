using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 虚拟机异常类型匹配辅助类。
/// </summary>
internal static class VmExceptionTypeMatcher
{
    public static bool IsMatch(
        BytecodeFile bytecodeFile,
        Func<BytecodeObjectInstance, string, BytecodeFile?, bool?> tryMatchBusinessException,
        object? exceptionValue,
        string? expectedType,
        BytecodeFile? definingFile = null)
    {
        if (string.IsNullOrEmpty(expectedType))
            return true;

        if (exceptionValue is null or Old8Lang.AST.Expression.Value.NullLangValue)
            return expectedType is "Null" or "null";

        if (exceptionValue is Old8Exception codedException &&
            string.Equals(codedException.ErrorCode, expectedType, StringComparison.Ordinal))
        {
            return true;
        }

        if (exceptionValue is BytecodeObjectInstance businessInstance)
        {
            var businessMatch = tryMatchBusinessException(businessInstance, expectedType, definingFile);
            if (businessMatch.HasValue)
                return businessMatch.Value;
        }

        if (LangErrorBridge.GetErrorCapture(exceptionValue) is { } sharedCapture)
        {
            if (LangErrorTypes.IsLegacyCatchAll(expectedType))
                return true;
            return LangErrorTypes.IsSameOrSubtype(sharedCapture.Body.TypeName, expectedType);
        }

        if (exceptionValue is BytecodeObjectInstance instance)
        {
            if (instance.ClassName == expectedType)
                return true;

            var classMetadata = bytecodeFile.Classes.FirstOrDefault(c => c.Name == instance.ClassName);
            while (classMetadata != null && !string.IsNullOrEmpty(classMetadata.BaseClassName))
            {
                if (classMetadata.BaseClassName == expectedType)
                    return true;

                classMetadata = bytecodeFile.Classes.FirstOrDefault(c => c.Name == classMetadata.BaseClassName);
            }

            if (classMetadata != null)
            {
                if (classMetadata.InterfaceNames.Contains(expectedType) ||
                    classMetadata.ImplementsInterfaces.Contains(expectedType))
                {
                    return true;
                }

                var currentClass = classMetadata;
                while (currentClass != null && !string.IsNullOrEmpty(currentClass.BaseClassName))
                {
                    currentClass = bytecodeFile.Classes.FirstOrDefault(c => c.Name == currentClass.BaseClassName);
                    if (currentClass != null &&
                        (currentClass.InterfaceNames.Contains(expectedType) ||
                         currentClass.ImplementsInterfaces.Contains(expectedType)))
                    {
                        return true;
                    }
                }
            }

            return instance.Interfaces.Contains(expectedType);
        }

        if (exceptionValue is Exception ex)
        {
            if (ex is Old8Exception exOld8 &&
                string.Equals(exOld8.ErrorCode, expectedType, StringComparison.Ordinal))
            {
                return true;
            }

            if (ex.GetType().Name == expectedType || ex.GetType().FullName == expectedType)
                return true;

            Type? currentType = ex.GetType();
            while (currentType != null)
            {
                if (currentType.Name == expectedType || currentType.FullName == expectedType)
                    return true;
                currentType = currentType.BaseType;
            }

            if (expectedType == "Exception")
                return true;
        }

        return exceptionValue is string && expectedType == "string";
    }
}
