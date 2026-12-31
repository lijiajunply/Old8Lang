using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;

namespace Old8Lang.Bytecode.VM;

partial class VirtualMachine
{
    private static readonly object OmittedDefaultArgument = new();

    /// <summary>
    /// 解析一个缺省形参的默认值：常量直接返回，非常量调用所属字节码文件中的初始化函数，
    /// 按当前定义作用域（闭包环境/模块全局/全局表）求值。
    /// </summary>
    private object? ResolveDefaultArgument(
        FunctionMetadata function,
        int parameterIndex,
        object?[] arguments,
        ClosureEnvironment? closureEnvironment,
        ConstantPool? constantPool,
        ModuleGlobals? moduleGlobals)
    {
        if (parameterIndex < function.DefaultValues.Count && function.DefaultValues[parameterIndex] is { } constantValue)
            return ReferenceEquals(constantValue, FunctionMetadata.NullDefaultSentinel) ? null : constantValue;

        var initializerIndex = function.GetDefaultInitializerIndex(parameterIndex);
        if (initializerIndex < 0)
            return null;

        var definingFile = ResolveFunctionBytecodeFile(function, constantPool);
        if ((uint)initializerIndex >= (uint)definingFile.Functions.Count)
            throw new InvalidDataException($"无效的默认值初始化函数索引: {initializerIndex}");

        var initializer = definingFile.Functions[initializerIndex];
        object?[] initializerArguments = initializer.Parameters.Count == 1 &&
                                         initializer.Parameters[0] == "this" &&
                                         arguments.Length > 0
            ? [arguments[0]]
            : [];
        return InvokeDefaultInitializer(
            initializer,
            initializerArguments,
            closureEnvironment,
            definingFile.ConstantPool,
            moduleGlobals ?? FindLoadedModuleForFile(definingFile)?.Globals);
    }

    private object? InvokeDefaultInitializer(
        FunctionMetadata initializer,
        object?[] arguments,
        ClosureEnvironment? closureEnvironment,
        ConstantPool? constantPool,
        ModuleGlobals? moduleGlobals)
    {
        var stackBaseline = Stack.Count;
        try
        {
            var environment = AttachModuleGlobalsEnvironment(closureEnvironment, moduleGlobals);
            if (environment is not null && !environment.IsEmpty)
                CallClosureFunction(initializer, arguments, environment, constantPool);
            else
                CallFunction(initializer, arguments, constantPool, moduleGlobals);

            if (Stack.Count <= stackBaseline)
                return null;

            var result = Stack.PopObject();
            while (Stack.Count > stackBaseline)
                Stack.PopDiscard();
            return result;
        }
        catch
        {
            while (Stack.Count > stackBaseline)
                Stack.PopDiscard();
            throw;
        }
    }
}
