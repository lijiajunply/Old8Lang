using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;


namespace Old8Lang.GlobalFunctions.Implementations.Reflection;

/// <summary>
/// GetClassInfo 函数 - 获取类的完整信息（合并了 GetClassName, GetClassMethods, GetClassFields）
/// </summary>
public sealed class GetClassInfoFunction : BaseGlobalFunction
{
    public override string[] Names => ["GetClassInfo"];
    public override string[] ParameterNames => ["obj"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        var obj = results[0];

        if (obj is not AnyLangValue anyValue)
        {
            throw new InvalidOperationError(position, "对象不是类实例");
        }

        return (LangValueType)ReflectionHelper.GetClassInfo(anyValue);
    }

    protected override void GenerateIlInternal(
        List<LangExpression> parameters,
        ILGenerator ilGenerator,
        LocalManager local,
        SourcePosition position)
    {
        // 加载对象参数（值类型接收者先装箱，交给运行期检查抛语言错误，避免生成无效 IL）
        ReflectionIlRuntime.EmitObjectArgument(parameters[0], ilGenerator, local);
        ReflectionIlRuntime.EmitEnsureClassInstanceReceiver(ilGenerator);

        // 调用 ReflectionHelper.GetClassInfo(object)
        var method = GlobalMethodInfoCache.GetMethod(typeof(ReflectionHelper), nameof(ReflectionHelper.GetClassInfo));
        ilGenerator.Emit(OpCodes.Call, method);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(object);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        var obj = arguments[0];

        var className = obj switch
        {
            BytecodeObjectInstance bytecode => bytecode.ClassName,
            Old8Lang.Runtime.IlSupport.IlClassInstance il => il.ClassName,
            _ => null
        };
        if (className is null)
        {
            throw new InvalidOperationException("对象不是类实例");
        }

        var vm = VMContext.CurrentVM;
        if (vm == null)
        {
            throw new InvalidOperationException("无法获取当前虚拟机实例");
        }

        var classMetadata = VMReflectionHelper.GetClassMetadata(vm, className);
        if (classMetadata == null)
        {
            throw new InvalidOperationException($"找不到类 {className} 的元数据");
        }

        var methodNames = VMReflectionHelper.GetAllMethodNames(vm, classMetadata);
        var fieldNames = VMReflectionHelper.GetAllFieldNames(vm, classMetadata);

        return new Dictionary<object, object?>
        {
            ["className"] = className,
            ["methods"] = methodNames.Cast<object?>().ToList(),
            ["fields"] = fieldNames.Cast<object?>().ToList(),
            ["isInterface"] = classMetadata.IsInterface,
            ["isAbstract"] = classMetadata.IsAbstract,
            ["isMixin"] = classMetadata.IsMixin,
            ["baseClass"] = classMetadata.BaseClassName,
            ["interfaces"] = classMetadata.InterfaceNames.Cast<object?>().ToList()
        };
    }
}
