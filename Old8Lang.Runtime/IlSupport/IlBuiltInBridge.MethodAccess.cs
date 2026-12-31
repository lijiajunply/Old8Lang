using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

public static partial class IlBuiltInBridge
{
    private static void ValidateIlMethodAccess(IlClassInstance instance, string methodName,
        string? callerClassName, string[]? callerClassChain, SourcePosition position)
    {
        var access = instance.GetMethodAccess(methodName);
        if (access is null or IlMemberAccess.Public)
            return;
        var declaringClassName = instance.GetMethodDeclaringClassName(methodName) ?? instance.ClassName;
        var allowed = false;
        if (!string.IsNullOrEmpty(callerClassName))
        {
            if (access == IlMemberAccess.Private)
                allowed = string.Equals(callerClassName, declaringClassName, StringComparison.Ordinal);
            else
                allowed = string.Equals(callerClassName, declaringClassName, StringComparison.Ordinal) ||
                          (callerClassChain?.Contains(declaringClassName, StringComparer.Ordinal) ?? false) ||
                          instance.IsAssignableTo(callerClassName);
        }

        if (allowed) return;
        var modifier = access == IlMemberAccess.Private ? "private" : "protected";
        throw new AccessViolationError(position, methodName, declaringClassName, modifier);
    }
}
