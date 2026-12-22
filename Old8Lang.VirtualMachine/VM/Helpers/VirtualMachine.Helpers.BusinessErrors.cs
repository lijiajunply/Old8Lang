using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error.Enhanced;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private readonly HashSet<ClassMetadata> _vmBusinessRegistrationInProgress =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// 运行期补做业务异常类型登记：处理父类来自导入模块的延迟判定，
    /// 返回 null 表示该类型不是业务异常，或其父类身份在已加载模块中仍不可见。
    /// </summary>
    private BusinessErrorInfo? EnsureVmBusinessRegistration(ClassMetadata metadata)
    {
        if (BusinessErrorRuntime.TryGetInfo(metadata, out var existing))
        {
            metadata.IsBusinessExceptionClass = true;
            return existing;
        }

        if (metadata.IsBusinessExceptionClass == false)
            return null;

        if (metadata.IsInterface || metadata.IsMixin || string.IsNullOrEmpty(metadata.BaseClassName))
        {
            metadata.IsBusinessExceptionClass = false;
            return null;
        }

        if (!_vmBusinessRegistrationInProgress.Add(metadata))
            return null;

        try
        {
            var classFile = ResolveClassFile(metadata);
            var parentName = metadata.BaseClassName;
            BusinessErrorInfo? parentInfo = null;
            var parentDeferred = false;
            var parentNonBusiness = false;

            void ResolveParentClass(ClassMetadata candidate)
            {
                var info = EnsureVmBusinessRegistration(candidate);
                if (info != null)
                {
                    parentInfo = info;
                    return;
                }

                if (candidate.IsBusinessExceptionClass == false)
                    parentNonBusiness = true;
                else
                    parentDeferred = true;
            }

            var localParent = classFile.Classes.FirstOrDefault(candidate =>
                !ReferenceEquals(candidate, metadata) && candidate.Name == parentName);
            if (localParent != null)
            {
                ResolveParentClass(localParent);
            }
            else if (classFile.Dependencies.Count > 0)
            {
                var dependency = ResolveSymbolFromDependencies(parentName, classFile);
                if (dependency.Matched)
                {
                    if (dependency.Symbol is ClassMetadata dependencyParent && dependency.File != null)
                        ResolveParentClass(dependencyParent);
                    else
                        parentNonBusiness = true;
                }
                else if (IsVmParentShadowedByName(parentName, classFile) ||
                         !LangErrorTypes.IsSubclassable(parentName))
                {
                    parentNonBusiness = true;
                }
            }
            else
            {
                var importedParent = FindImportedClassMetadata(parentName);
                if (importedParent != null && !ReferenceEquals(importedParent, metadata))
                {
                    ResolveParentClass(importedParent);
                }
                else if (IsVmParentShadowedByName(parentName, classFile) ||
                         !LangErrorTypes.IsSubclassable(parentName))
                {
                    parentNonBusiness = true;
                }
            }

            if (parentDeferred)
                return null;

            if (parentNonBusiness)
            {
                metadata.IsBusinessExceptionClass = false;
                return null;
            }

            if (parentInfo == null && !LangErrorTypes.IsSubclassable(parentName))
            {
                metadata.IsBusinessExceptionClass = false;
                return null;
            }

            ValidateVmBusinessReservedMembers(metadata);

            var initPosition = metadata.InitPosition.Line > 0
                ? metadata.InitPosition
                : metadata.DeclarationPosition;
            var info = BusinessErrorRuntime.Register(
                metadata.Name,
                metadata,
                parentName,
                metadata.HasExplicitInit,
                initPosition,
                resolveBusinessParent: _ => parentInfo,
                isShadowedByNonBusiness: _ => false);

            metadata.BusinessInfo = info;
            metadata.IsBusinessExceptionClass = true;
            return info;
        }
        finally
        {
            _vmBusinessRegistrationInProgress.Remove(metadata);
        }
    }

    private bool IsVmParentShadowedByName(string name, BytecodeFile classFile)
    {
        if (classFile.Functions.Any(function => function.Name == name))
            return true;

        if (_functionByName.ContainsKey(name))
            return true;

        if (classFile.GlobalVariables.Contains(name))
        {
            if (!TryGetGlobalValue(name, out var classGlobal) || classGlobal is not ClassMetadata)
                return true;
        }

        if (TryGetGlobalValue(name, out var value) && value is not null and not ClassMetadata)
            return true;

        return false;
    }

    private static void ValidateVmBusinessReservedMembers(ClassMetadata metadata)
    {
        if (metadata.DeclaredMemberPositions.Count > 0)
        {
            BusinessErrorRuntime.ValidateReservedMembers(
                metadata.Name,
                metadata.DeclaredMemberPositions.Select(pair => (pair.Key, pair.Value)));
            return;
        }

        var position = metadata.DeclarationPosition;
        var members = new List<(string Name, SourcePosition Position)>();
        foreach (var field in metadata.Fields)
            members.Add((field.Name, position));
        foreach (var field in metadata.StaticFields)
            members.Add((field.Name, position));
        foreach (var method in metadata.Methods)
            members.Add((method.Name, position));
        foreach (var method in metadata.StaticMethods)
            members.Add((method.Name, position));
        BusinessErrorRuntime.ValidateReservedMembers(metadata.Name, members);
    }

    private void AttachVmBusinessState(ClassMetadata? metadata, BytecodeObjectInstance instance)
    {
        if (metadata == null || metadata.IsBusinessExceptionClass == false)
        {
            return;
        }

        if (BusinessErrorRuntime.GetState(instance) != null)
            return;

        var info = EnsureVmBusinessRegistration(metadata);
        if (info != null)
            BusinessErrorRuntime.Attach(instance, info);
    }

    private BytecodeFile ResolveFrameBytecodeFile(CallFrame? frame)
    {
        if (frame == null)
            return _bytecodeFile;

        return frame.DefiningFile ?? ResolveFunctionBytecodeFile(frame.Function, frame.ConstantPool);
    }

    private BytecodeFile ResolveVisibleBytecodeFile(string? sourceFile, BytecodeFile? definingFile)
    {
        if (definingFile != null)
            return definingFile;

        if (!string.IsNullOrWhiteSpace(sourceFile))
        {
            if (SourceFilesMatch(_bytecodeFile.SourceFilePath, sourceFile))
                return _bytecodeFile;

            foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
            {
                var moduleFile = _moduleRegistry.GetModule(moduleName)?.BytecodeFile;
                if (moduleFile != null && SourceFilesMatch(moduleFile.SourceFilePath, sourceFile))
                    return moduleFile;
            }
        }

        return _bytecodeFile;
    }

    private static bool SourceFilesMatch(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            return false;

        if (string.Equals(left, right, StringComparison.Ordinal))
            return true;

        try
        {
            return string.Equals(
                NormalizeSourceFile(left),
                NormalizeSourceFile(right),
                StringComparison.Ordinal);
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return false;
        }
    }

    private ClassMetadata? ResolveVisibleClassForTypeName(string typeName, BytecodeFile visibleFile)
    {
        var normalized = typeName.TrimEnd('?');
        foreach (var candidate in visibleFile.Classes)
        {
            if (candidate.Name == typeName || candidate.Name.TrimEnd('?') == normalized)
                return candidate;
        }

        if (visibleFile.Dependencies.Count > 0)
        {
            var dependency = ResolveSymbolFromDependencies(typeName, visibleFile);
            return dependency.Matched ? dependency.Symbol as ClassMetadata : null;
        }

        if (TryGetGlobalValue(typeName, out var globalValue) && globalValue is ClassMetadata globalClass)
            return globalClass;

        return FindImportedClassMetadata(typeName);
    }

    private bool? TryMatchBusinessExceptionType(
        BytecodeObjectInstance instance,
        string typeName,
        string? sourceFile,
        BytecodeFile? definingFile)
    {
        if (!BusinessErrorRuntime.IsBusinessException(instance))
            return null;

        var expected = typeName.Trim();
        if (expected.Length == 0)
            return null;

        if (expected.EndsWith("?", StringComparison.Ordinal))
        {
            var inner = expected[..^1].Trim();
            return TryMatchBusinessExceptionType(instance, inner, sourceFile, definingFile);
        }

        if (expected.Contains('<'))
            return null;

        if (ContainsTopLevelChar(expected, '&'))
        {
            foreach (var part in SplitTopLevel(expected, '&'))
            {
                if (!CheckTypeMatchInContext(part, instance, sourceFile, definingFile))
                    return false;
            }

            return true;
        }

        if (ContainsTopLevelChar(expected, '|'))
        {
            foreach (var part in SplitTopLevel(expected, '|'))
            {
                if (CheckTypeMatchInContext(part, instance, sourceFile, definingFile))
                    return true;
            }

            return false;
        }

        if (expected is "any" or "object")
            return true;
        if (expected == "null")
            return false;

        var visibleFile = ResolveVisibleBytecodeFile(sourceFile, definingFile);
        if (visibleFile.Interfaces.Any(item => item.Name == expected) ||
            visibleFile.Mixins.Any(item => item.Name == expected))
        {
            return null;
        }

        var resolvedClass = ResolveVisibleClassForTypeName(expected, visibleFile);
        if (resolvedClass != null)
            return BusinessErrorRuntime.MatchesExpectedName(instance, expected, resolvedClass);

        if (LangErrorTypes.IsLegacyCatchAll(expected) || LangErrorTypes.TryGet(expected, out _))
            return BusinessErrorRuntime.MatchesExpectedName(instance, expected);

        // 业务异常不按短名跨模块/跨文件匹配：当前可见声明解析不到该名字时直接否定，
        // 避免落入布局里的同名类/父类名字符串比较。
        return false;
    }
}
