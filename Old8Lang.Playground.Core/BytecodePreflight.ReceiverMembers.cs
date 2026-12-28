using Old8Lang.Bytecode.Metadata;
using Old8Lang.Runtime;

namespace Old8Lang.Playground.Core;

internal sealed partial class BytecodePreflight
{
    private IEnumerable<ClassMetadata> WalkHierarchy(string className)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        for (var current = className; !string.IsNullOrEmpty(current) && visited.Add(current) && _classByName.TryGetValue(current, out var type); current = type.BaseClassName)
            yield return type;
    }

    private bool HasAsyncInstanceMethod(string className, string methodName, bool includeSubclasses)
    {
        if (WalkHierarchy(className).Any(type => ClassHasMethod(type, methodName, isAsync: true, includeClassExtensions: true)))
            return true;
        if (!includeSubclasses) return false;
        var queue = new Queue<string>([className]);
        var visited = new HashSet<string>(StringComparer.Ordinal) { className };
        while (queue.Count > 0)
            if (_subclassesByBase.TryGetValue(queue.Dequeue(), out var subclasses))
                foreach (var sub in subclasses)
                    if (visited.Add(sub.Name))
                    {
                        if (ClassHasMethod(sub, methodName, isAsync: true, includeClassExtensions: true)) return true;
                        queue.Enqueue(sub.Name);
                    }
        return false;
    }

    private bool HasNonAsyncInstanceMethod(string className, string methodName, bool includeClassExtensions) =>
        WalkHierarchy(className).Any(type => ClassHasMethod(type, methodName, isAsync: false, includeClassExtensions));

    private bool HasAnyInstanceMethod(string className, string methodName, bool includeSubclasses)
    {
        if (WalkHierarchy(className).Any(type => ClassHasMethod(type, methodName, isAsync: false, includeClassExtensions: true) ||
                                                 ClassHasMethod(type, methodName, isAsync: true, includeClassExtensions: true)))
            return true;
        if (!includeSubclasses) return false;
        var queue = new Queue<string>([className]);
        var visited = new HashSet<string>(StringComparer.Ordinal) { className };
        while (queue.Count > 0)
            if (_subclassesByBase.TryGetValue(queue.Dequeue(), out var subclasses))
                foreach (var sub in subclasses)
                    if (visited.Add(sub.Name))
                    {
                        if (ClassHasMethod(sub, methodName, isAsync: false, includeClassExtensions: true) ||
                            ClassHasMethod(sub, methodName, isAsync: true, includeClassExtensions: true))
                            return true;
                        queue.Enqueue(sub.Name);
                    }
        return false;
    }

    private bool ClassHasMethod(ClassMetadata type, string methodName, bool isAsync, bool includeClassExtensions) =>
        type.Methods.Any(method => method.Name == methodName && method.Function.IsAsync == isAsync) ||
        FindMixinMethod(type.Mixins, methodName)?.Function.IsAsync == isAsync ||
        (includeClassExtensions && _bytecode.Extensions.Any(ext =>
            ext.TargetTypeName == type.Name &&
            ext.Methods.Any(method => ExtractExtensionMethodName(method.Name) == methodName && method.IsAsync == isAsync)));

    private bool HasObjectExtension(string methodName, bool isAsync) =>
        _bytecode.Extensions.Any(ext =>
            NormalizeBuiltInTypeName(ext.TargetTypeName) == "object" &&
            ext.Methods.Any(method => ExtractExtensionMethodName(method.Name) == methodName && method.IsAsync == isAsync));

    // VM visits the ordered direct mixins depth first, selecting the first named method.
    private MethodMetadata? FindMixinMethod(IReadOnlyList<string> names, string methodName)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(names.Reverse());
        while (pending.TryPop(out var name))
        {
            if (!visited.Add(name) || !_mixinByName.TryGetValue(name, out var mixin)) continue;
            if (mixin.Methods.FirstOrDefault(method => method.Name == methodName) is { } method) return method;
            foreach (var parent in mixin.Mixins.AsEnumerable().Reverse()) pending.Push(parent);
        }
        return null;
    }

    private bool HasStaticMethod(string className, string methodName, bool isAsync) =>
        WalkHierarchy(className).Any(type => type.StaticMethods.Any(method => method.Name == methodName && method.Function.IsAsync == isAsync));

    private bool HasBuiltInExtension(string builtInName, string methodName, bool isAsync) =>
        _bytecode.Extensions.Any(ext =>
            (NormalizeBuiltInTypeName(ext.TargetTypeName) == builtInName ||
             (NormalizeBuiltInTypeName(ext.TargetTypeName) == "object" &&
              builtInName is "string" or "int" or "double" or "bool" or "char" or "list" or "array" or "dict" or "tuple" or "range")) &&
            ext.Methods.Any(method => ExtractExtensionMethodName(method.Name) == methodName && method.IsAsync == isAsync));

    private bool IsAllowedBuiltInExtension(string builtInName, string methodName) =>
        !(builtInName is "list" or "array" or "range" &&
          string.Equals(methodName, AsyncSequenceCatalog.AsAsync.Name, StringComparison.OrdinalIgnoreCase)) &&
        HasBuiltInExtension(builtInName, methodName, isAsync: false);

    private static string NormalizeBuiltInTypeName(string typeName) =>
        typeName.ToLowerInvariant() is "dictionary" ? "dict" : typeName.ToLowerInvariant();
}
