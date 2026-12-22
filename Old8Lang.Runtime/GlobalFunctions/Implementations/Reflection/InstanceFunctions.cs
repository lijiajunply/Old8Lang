using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

using Old8Lang.AST.Visitor;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.GlobalFunctions.Implementations.Reflection;

/// <summary>
/// CreateInstance 函数 - 动态创建实例
/// </summary>
public sealed class CreateInstanceFunction : BaseGlobalFunction
{
    public override string[] Names => ["CreateInstance"];
    public override string[] ParameterNames => ["className", "args"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        var className = ((StringLangValue)results[0]).Value;
        var args = results[1];

        if (args is not ListLangValue argsList)
        {
            throw new InvalidOperationError(position, "参数必须是列表");
        }

        // 查找类型
        var typeTemplate = TypeTemplate.FindType(className);
        if (typeTemplate is null)
        {
            throw new NameError(position, className);
        }

        // 创建实例
        var instance = typeTemplate.CreateInstance(manager);
        instance.Init(manager.Interpreter);

        // 调用 init 构造函数
        var arguments = argsList.Value.Select(v => v).ToList();
        instance.CallInit(arguments, manager);

        return instance;
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        // 加载类名参数
        parameters[0].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 加载参数列表
        parameters[1].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 加载 manager 参数
        ilGenerator.Emit(OpCodes.Call, typeof(RuntimeGlobalWriter).GetProperty(nameof(RuntimeGlobalWriter.CurrentManager))!.GetGetMethod()!);

        // 调用 ReflectionHelper.CreateInstance(string, object, VariateManager)
        var method = GlobalMethodInfoCache.GetMethod(typeof(ReflectionHelper), nameof(ReflectionHelper.CreateInstance));
        ilGenerator.Emit(OpCodes.Call, method);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(object);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        var className = (string)arguments[0]!;
        var args = arguments[1];

        var vm = VMContext.CurrentVM;
        if (vm == null)
        {
            throw new InvalidOperationException("无法获取当前虚拟机实例");
        }

        if (vm is Old8Lang.Runtime.IlSupport.IlVirtualMachineAdapter adapter)
        {
            var nativeArguments = args switch
            {
                null => [],
                ListLangValue listValue => [.. listValue.Values.Select(Old8Lang.InstanceMethods.Core.IlValueBridge.Unwrap)],
                object?[] array => array,
                System.Collections.IEnumerable enumerable => [.. enumerable.Cast<object?>()],
                _ => throw new InvalidOperationError(new SourcePosition(), "参数必须是列表")
            };
            if (Old8Lang.Runtime.IlSupport.IlReflectionRegistry.TryCreateInstance(adapter.Manager, className,
                    nativeArguments, [], out var created))
            {
                return created!;
            }
        }

        // 查找类元数据
        var classMetadata = VMReflectionHelper.GetClassMetadata(vm, className);
        if (classMetadata == null)
        {
            throw new InvalidOperationException($"找不到类 {className}");
        }

        // 创建实例
        var instance = new BytecodeObjectInstance(className);

        // 初始化接口信息（包括父类实现的接口）
        var allInterfaces = new HashSet<string>();
        var currentClassForInterfaces = classMetadata;
        while (currentClassForInterfaces != null)
        {
            // 添加当前类实现的接口
            foreach (var interfaceName in currentClassForInterfaces.InterfaceNames)
                allInterfaces.Add(interfaceName);
            foreach (var interfaceName in currentClassForInterfaces.ImplementsInterfaces)
                allInterfaces.Add(interfaceName);

            // 查找父类
            if (!string.IsNullOrEmpty(currentClassForInterfaces.BaseClassName))
            {
                currentClassForInterfaces = VMReflectionHelper.GetClassMetadata(vm, currentClassForInterfaces.BaseClassName);
            }
            else
            {
                break;
            }
        }
        instance.Interfaces = [.. allInterfaces];

        // 初始化字段（使用默认值）
        foreach (var field in classMetadata.Fields)
        {
            if (!field.IsStatic)
            {
                // 获取字段的默认值
                object? defaultValue = null;
                if (field.DefaultValueIndex >= 0)
                {
                    defaultValue = vm.GetConstant(field.DefaultValueIndex);
                }
                else if (field.IsDefaultNull)
                {
                    defaultValue = null;
                }
                instance.Fields[field.Name] = defaultValue;
            }
        }

        // 调用 init 构造函数（如果存在）
        var initMethod = classMetadata.Methods.FirstOrDefault(m => m.Name == "init");
        if (initMethod != null)
        {
            // 准备参数：第一个参数是 this（实例本身），后面是构造函数参数
            List<object?> methodArgs = [instance];

            // 将 args 转换为列表并添加到参数中
            if (args is object?[] argsArray)
            {
                methodArgs.AddRange(argsArray);
            }
            else if (args is List<object?> argsList)
            {
                methodArgs.AddRange(argsList);
            }

            vm.CallFunctionObject(initMethod.Function, [.. methodArgs]);
        }

        return instance;
    }
}

/// <summary>
/// IsInstanceOf 函数 - 检查对象是否是指定类的实例
/// </summary>
public sealed class IsInstanceOfFunction : BaseGlobalFunction
{
    public override string[] Names => ["IsInstanceOf"];
    public override string[] ParameterNames => ["obj", "className"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        var obj = results[0];
        var className = ((StringLangValue)results[1]).Value;

        if (obj is AnyLangValue anyValue)
        {
            return new BoolLangValue(anyValue.ClassId.IdName == className);
        }
        return new BoolLangValue();
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        // 加载对象参数
        parameters[0].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 加载类名参数
        parameters[1].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 调用 ReflectionHelper.IsInstanceOf(object, string)
        var method = GlobalMethodInfoCache.GetMethod(typeof(ReflectionHelper), nameof(ReflectionHelper.IsInstanceOf));
        ilGenerator.Emit(OpCodes.Call, method);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(bool);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        return ReflectionHelper.IsInstanceOf(arguments[0]!, (string)arguments[1]!);
    }
}
