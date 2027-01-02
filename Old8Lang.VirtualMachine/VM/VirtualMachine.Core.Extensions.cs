using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private VirtualMachine CreateWorkerVirtualMachine()
    {
        // 在派生 worker 虚拟机之前开启全局槽位并发无撕裂保护，确保后续跨线程读写 VmValue 安全。
        _globalsState.IsConcurrent = true;
        var worker = new VirtualMachine(
            _bytecodeFile,
            _baseDirectory,
            _globals,
            _globalsState,
            _globalsOwnerId,
            _functionByName,
            _classByName,
            _moduleSymbolCache,
            _moduleRegistry,
            _standardLibraries,
            _dslPlugins,
            initializeRuntimeMetadata: false,
            _jitPolicy, _sessionKey)
        {
            Output = Output,
            AsyncTaskScheduler = AsyncTaskScheduler
        };
        return worker;
    }

    private readonly Dictionary<(Type TargetType, string MethodName), BytecodeExtensionMethod> _vmExtensionMethods = new();

    // 用户类扩展：VM 里的用户类实例是 BytecodeObjectInstance，没有可解析的 .NET Type，
    // 因此按语言类名登记，调用时按实例 ClassName 沿继承链查找。
    private readonly Dictionary<(string ClassName, string MethodName), BytecodeExtensionMethod> _vmClassExtensionMethods = new();

    /// <summary>
    /// 注册扩展方法到虚拟机私有的扩展方法表
    /// </summary>
    /// <remarks>
    /// 这里**不能**再写入全局 <see cref="InstanceMethodRegistry"/>：
    /// <see cref="BytecodeExtensionMethod"/> 只实现了 VM 的执行入口（<c>ExecuteInVM</c>），
    /// 它的 <c>Execute</c>/<c>GenerateIl</c> 都会直接抛 <see cref="NotSupportedException"/>，
    /// 并且它不属于 <c>IsExtensionMethod</c>，会被重载解析当成"内置方法"优先命中。
    /// 一旦写入全局注册表，同进程后续的解释器 / IL 运行在声明同名扩展方法时就会解析到这个
    /// 只属于 VM 的包装器，把「带约束的泛型扩展」报成 INVALID_OPERATION_ERROR
    /// （BytecodeExtensionMethod 不支持解释模式）或 IL 编译失败。
    /// 虚拟机自身的调用统一走 <see cref="TryGetVmExtensionMethod"/> 查询本表。
    /// </remarks>
    private void RegisterExtensionMethods()
    {
        foreach (var extension in _bytecodeFile.Extensions)
        {
            // 解析目标类型
            var targetType = ResolveTargetType(extension.TargetTypeName);
            if (targetType == null && !_classByName.ContainsKey(extension.TargetTypeName))
            {
                // 如果无法解析类型，跳过此扩展方法
                continue;
            }

            // 为每个扩展方法创建包装器并登记到 VM 私有表
            foreach (var method in extension.Methods)
            {
                if (targetType == null)
                {
                    var classExtensionMethod = new BytecodeExtensionMethod(
                        typeof(BytecodeObjectInstance),
                        method,
                        this,
                        extension.TargetGenericParameters
                    );

                    foreach (var name in classExtensionMethod.Names)
                    {
                        _vmClassExtensionMethods[(extension.TargetTypeName, name)] = classExtensionMethod;
                    }

                    continue;
                }

                var extensionMethod = new BytecodeExtensionMethod(
                    targetType,
                    method,
                    this,
                    extension.TargetGenericParameters
                );

                foreach (var name in extensionMethod.Names)
                {
                    _vmExtensionMethods[(targetType, name)] = extensionMethod;
                }
            }
        }
    }

    private BytecodeExtensionMethod? TryGetVmClassExtensionMethod(BytecodeObjectInstance instance, string methodName)
    {
        if (_vmClassExtensionMethods.Count == 0)
        {
            return null;
        }

        var className = instance.ClassName;
        if (Execution.UnionRuntime.TryGetUnionParts(instance, out var declarationName, out _, out _, out _) &&
            !string.IsNullOrWhiteSpace(declarationName))
        {
            className = declarationName;
        }
        for (var depth = 0; !string.IsNullOrEmpty(className) && depth < 64; depth++)
        {
            if (_vmClassExtensionMethods.TryGetValue((className, methodName), out var method))
            {
                return method;
            }

            if (!_classByName.TryGetValue(className, out var metadata))
            {
                return null;
            }

            className = metadata.BaseClassName;
        }

        return null;
    }

    private BytecodeExtensionMethod? TryGetVmExtensionMethod(Type objType, string methodName)
    {
        if (_vmExtensionMethods.Count == 0)
        {
            return null;
        }

        if (_vmExtensionMethods.TryGetValue((objType, methodName), out var direct))
        {
            return direct;
        }

        var equivalentType = VMTypeMapper.GetEquivalentLangType(objType);
        if (_vmExtensionMethods.TryGetValue((equivalentType, methodName), out var equivalent))
        {
            return equivalent;
        }

        foreach (var ((registeredType, registeredName), method) in _vmExtensionMethods)
        {
            if (registeredName == methodName &&
                (registeredType.IsAssignableFrom(objType) || registeredType.IsAssignableFrom(equivalentType)))
            {
                return method;
            }
        }

        return null;
    }

    /// <summary>
    /// 解析目标类型名称到 .NET Type
    /// </summary>
    private static Type? ResolveTargetType(string typeName)
    {
        // 内置类型映射到 Old8Lang 的包装类型
        return typeName.ToLowerInvariant() switch
        {
            "string" => typeof(string),
            "int" => typeof(IntLangValue),
            "double" => typeof(DoubleLangValue),
            "bool" => typeof(BoolLangValue),
            "char" => typeof(CharLangValue),
            "byte" => typeof(byte),
            "short" => typeof(short),
            "decimal" => typeof(decimal),
            "object" => typeof(object),
            "list" => typeof(ListLangValue),
            "array" => typeof(ArrayLangValue),
            "dict" or "dictionary" => typeof(DictionaryLangValue),
            _ => Type.GetType(typeName) // 尝试通过完全限定名解析
        };
    }
}
