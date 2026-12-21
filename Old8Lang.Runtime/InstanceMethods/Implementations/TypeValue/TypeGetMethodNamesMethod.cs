using System.Reflection.Emit;
using Old8Lang.Compiler;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.InstanceMethods.Implementations.TypeValue;

/// <summary>
/// Type.GetMethodNames 方法 - 获取类型的所有方法名列表
/// </summary>
public class TypeGetMethodNamesMethod : BaseInstanceMethod
{
    public override string[] Names => ["GetMethodNames"];
    public override Type TargetType => typeof(TypeLangValue);
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var typeValue = (TypeLangValue)instance;
        var methodNames = typeValue.GetMethodNames(manager);

        return new ListLangValue(
            methodNames.Select(name => new StringLangValue(name))
                .Cast<LangValueType>()
                .ToList()
        );
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        // 加载 TypeLangValue 实例
        instance.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 加载 VariateManager（需要从 LocalManager 获取）
        ilGenerator.Emit(OpCodes.Call, typeof(RuntimeGlobalWriter).GetProperty(nameof(RuntimeGlobalWriter.CurrentManager))!.GetGetMethod()!);

        // 调用辅助方法
        var helperMethod = typeof(TypeGetMethodNamesMethod).GetMethod(nameof(GetMethodNamesHelper),
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
        ilGenerator.Emit(OpCodes.Call, helperMethod!);
    }

    /// <summary>
    /// 辅助方法：获取方法名列表
    /// </summary>
    public static ListLangValue GetMethodNamesHelper(LangValueType typeValueArg, VariateManager manager)
    {
        var typeValue = IlHelperGuards.Type(typeValueArg);
        var methodNames = typeValue.GetMethodNames(manager);
        return new ListLangValue(
            methodNames.Select(name => new StringLangValue(name))
                .Cast<LangValueType>()
                .ToList()
        );
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(ListLangValue);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        var typeName = Runtime.VMReflectionHelper.ResolveTypeName(instance);
        if (string.IsNullOrEmpty(typeName))
        {
            throw new InvalidOperationException(
                $"GetMethodNames 需要类型值，实际得到 {(instance is null ? "null" : instance.GetType().Name)}");
        }

        // 在 VM 模式下，需要从 VMContext 获取类型信息
        var vm = Bytecode.Core.VMContext.CurrentVM;
        if (vm == null)
        {
            return new List<string>();
        }

        var classMetadata = Runtime.VMReflectionHelper.GetClassMetadata(vm, typeName);
        if (classMetadata == null)
        {
            return new List<string>();
        }

        return Runtime.VMReflectionHelper.GetAllMethodNames(vm, classMetadata).Cast<object?>().ToList();
    }
}
