using System.Linq;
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

namespace Old8Lang.GlobalFunctions.Implementations.Reflection;

/// <summary>
/// GetMemberInfo 函数 - 获取成员详细信息（合并了 GetMethodInfo 和 GetFieldInfo）
/// 自动识别成员类型（方法或字段）并返回相应信息
/// </summary>
public sealed class GetMemberInfoFunction : BaseGlobalFunction
{
    public override string[] Names => ["GetMemberInfo"];
    public override string[] ParameterNames => ["obj", "memberName"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(
        List<LangExpression> parameters,
        VariateManager manager,
        SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        var obj = results[0];
        var memberName = ((StringLangValue)results[1]).Value;

        if (obj is not AnyLangValue anyValue)
        {
            throw new InvalidOperationError(position, "对象不是类实例");
        }

        return (LangValueType)ReflectionHelper.GetMemberInfo(anyValue, memberName);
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

        // 加载成员名参数
        parameters[1].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 调用 ReflectionHelper.GetMemberInfo(object, string)
        var method = GlobalMethodInfoCache.GetMethod(typeof(ReflectionHelper), nameof(ReflectionHelper.GetMemberInfo));
        ilGenerator.Emit(OpCodes.Call, method);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(object);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        var obj = arguments[0];
        var memberName = (string)arguments[1]!;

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

        var method = VMReflectionHelper.FindMethod(vm, classMetadata, memberName);
        if (method != null)
        {
            var methodTuples = VMReflectionHelper.CreateMethodInfoTuples(method);
            var dict = new Dictionary<object, object?> { ["type"] = "method" };
            foreach (var (key, value) in methodTuples)
            {
                dict[key] = value;
            }

            dict["overloadCount"] = classMetadata.Methods.Count(m => m.Name == memberName) +
                                     classMetadata.StaticMethods.Count(m => m.Name == memberName);
            return dict;
        }

        var field = VMReflectionHelper.FindField(vm, classMetadata, memberName);
        if (field != null)
        {
            var fieldTuples = VMReflectionHelper.CreateFieldInfoTuples(field);
            var dict = new Dictionary<object, object?> { ["type"] = "field" };
            foreach (var (key, value) in fieldTuples)
            {
                dict[key] = value;
            }
            return dict;
        }

        throw new AttributeError(new SourcePosition(), memberName, className);
    }
}
