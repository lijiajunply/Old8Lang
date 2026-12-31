using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private void ValidateClassInstantiable(ClassMetadata metadata, SourcePosition fallbackPosition)
    {
        if (metadata.IsInterface || metadata.IsMixin) return;
        if (_validatedInstantiableClasses.Contains(metadata)) return;

        var classFile = ResolveClassFile(metadata);
        var interfaceNames = new List<string>();
        var seenInterfaces = new HashSet<string>(StringComparer.Ordinal);
        var implemented = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (layer, _) in GetClassHierarchyWithFiles(metadata, classFile))
        {
            foreach (var name in layer.InterfaceNames)
            {
                if (seenInterfaces.Add(name)) interfaceNames.Add(name);
            }
            foreach (var name in layer.ImplementsInterfaces)
            {
                if (seenInterfaces.Add(name)) interfaceNames.Add(name);
            }
            foreach (var method in layer.Methods)
                implemented.Add(method.Name);
        }

        var visitedMixins = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (layer, layerFile) in GetClassHierarchyWithFiles(metadata, classFile))
        {
            foreach (var mixinName in layer.Mixins)
            {
                CollectMixinMethods(mixinName, layerFile, visitedMixins, implemented);
            }
        }

        var errorPosition = metadata.DeclarationPosition.Line > 0
            ? metadata.DeclarationPosition
            : fallbackPosition;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var interfaceName in interfaceNames)
        {
            ValidateInterface(interfaceName, metadata.Name, errorPosition, implemented, visited);
        }

        // 校验全部通过后才写缓存：首次实例化失败后再次尝试仍会报同一个缺方法错误。
        _validatedInstantiableClasses.Add(metadata);
    }

    private void CollectMixinMethods(string mixinName, BytecodeFile contextFile,
        HashSet<string> visitedMixins, HashSet<string> implemented)
    {
        if (!visitedMixins.Add(mixinName)) return;
        var resolution = ResolveMixinWithFile(mixinName, contextFile);
        if (resolution is not { } mixinResolution) return;
        var (mixin, mixinFile) = mixinResolution;
        foreach (var method in mixin.Methods)
            implemented.Add(method.Name);
        foreach (var parentMixin in mixin.Mixins)
            CollectMixinMethods(parentMixin, mixinFile, visitedMixins, implemented);
    }

    private void ValidateInterface(string interfaceName, string className, SourcePosition position,
        HashSet<string> implemented, HashSet<string> visited)
    {
        if (!visited.Add(interfaceName)) return;
        var interfaceMetadata = FindInterfaceMetadata(interfaceName);
        if (interfaceMetadata is null) return;
        foreach (var method in interfaceMetadata.Methods)
        {
            if (!implemented.Contains(method))
            {
                throw new TypeError(position,
                    $"类 '{className}' 未实现接口 '{interfaceName}' 的方法 '{method}'");
            }
        }

        foreach (var parentInterface in interfaceMetadata.ParentInterfaces)
        {
            ValidateInterface(parentInterface, className, position, implemented, visited);
        }
    }

    private InterfaceMetadata? FindInterfaceMetadata(string name)
    {
        foreach (var candidate in _bytecodeFile.Interfaces)
        {
            if (candidate.Name == name) return candidate;
        }

        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var moduleFile = _moduleRegistry.GetModule(moduleName)?.BytecodeFile;
            if (moduleFile is null) continue;
            foreach (var candidate in moduleFile.Interfaces)
            {
                if (candidate.Name == name) return candidate;
            }
        }

        return null;
    }

}
