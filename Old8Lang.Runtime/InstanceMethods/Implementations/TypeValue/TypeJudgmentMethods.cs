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
/// Type.IsInterface 方法 - 判断是否为接口类型
/// </summary>
public class TypeIsInterfaceMethod : BaseInstanceMethod
{
    public override string[] Names => ["IsInterface"];
    public override Type TargetType => typeof(TypeLangValue);
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var typeValue = (TypeLangValue)instance;
        return new BoolLangValue(typeValue.IsInterface(manager));
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        instance.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        ilGenerator.Emit(OpCodes.Call, typeof(RuntimeGlobalWriter).GetProperty(nameof(RuntimeGlobalWriter.CurrentManager))!.GetGetMethod()!);
        var helperMethod = typeof(TypeIsInterfaceMethod).GetMethod(nameof(IsInterfaceHelper),
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
        ilGenerator.Emit(OpCodes.Call, helperMethod!);
    }

    public static bool IsInterfaceHelper(LangValueType typeValueArg, VariateManager? manager)
    {
        return IlHelperGuards.Type(typeValueArg).IsInterface(manager ?? new VariateManager());
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(bool);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        var typeName = Runtime.VMReflectionHelper.ResolveTypeName(instance);
        if (string.IsNullOrEmpty(typeName)) return false;
        var vm = Bytecode.Core.VMContext.CurrentVM;
        if (vm == null) return false;
        var classMetadata = Runtime.VMReflectionHelper.GetClassMetadata(vm, typeName);
        // 接口不是运行期值，没有全局变量槽位，只能从字节码文件的接口声明判断
        return classMetadata?.IsInterface ?? Runtime.VMReflectionHelper.IsInterfaceType(vm, typeName);
    }
}

/// <summary>
/// Type.IsPrimitive 方法 - 判断是否为基本类型
/// </summary>
public class TypeIsPrimitiveMethod : BaseInstanceMethod
{
    public override string[] Names => ["IsPrimitive"];
    public override Type TargetType => typeof(TypeLangValue);
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var typeValue = (TypeLangValue)instance;
        return new BoolLangValue(typeValue.IsPrimitive());
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        instance.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var helperMethod = typeof(TypeIsPrimitiveMethod).GetMethod(nameof(IsPrimitiveHelper),
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
        ilGenerator.Emit(OpCodes.Call, helperMethod!);
    }

    public static bool IsPrimitiveHelper(LangValueType typeValueArg)
    {
        return IlHelperGuards.Type(typeValueArg).IsPrimitive();
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(bool);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        return Runtime.VMReflectionHelper.IsPrimitiveTypeName(
            Runtime.VMReflectionHelper.ResolveTypeName(instance));
    }
}

/// <summary>
/// Type.IsGeneric 方法 - 判断是否为泛型类型
/// </summary>
public class TypeIsGenericMethod : BaseInstanceMethod
{
    public override string[] Names => ["IsGeneric"];
    public override Type TargetType => typeof(TypeLangValue);
    public override int MinParameterCount => 0;
    public override int MaxParameterCount => 0;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var typeValue = (TypeLangValue)instance;
        return new BoolLangValue(typeValue.IsGeneric(manager));
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        instance.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        ilGenerator.Emit(OpCodes.Call, typeof(RuntimeGlobalWriter).GetProperty(nameof(RuntimeGlobalWriter.CurrentManager))!.GetGetMethod()!);
        var helperMethod = typeof(TypeIsGenericMethod).GetMethod(nameof(IsGenericHelper),
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
        ilGenerator.Emit(OpCodes.Call, helperMethod!);
    }

    public static bool IsGenericHelper(LangValueType typeValueArg, VariateManager? manager)
    {
        return IlHelperGuards.Type(typeValueArg).IsGeneric(manager ?? new VariateManager());
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(bool);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        var vm = Bytecode.Core.VMContext.CurrentVM;
        if (vm == null) return false;

        // 虚拟机只编译泛型类的特化版本（如 Box$int），类元数据上留有类型参数映射
        var classMetadata = Runtime.VMReflectionHelper.GetClassMetadataFromTypeValue(vm, instance);
        return Runtime.VMReflectionHelper.IsGenericType(classMetadata);
    }
}

/// <summary>
/// Type.IsAssignableFrom 方法 - 检查类型兼容性
/// </summary>
public class TypeIsAssignableFromMethod : BaseInstanceMethod
{
    public override string[] Names => ["IsAssignableFrom"];
    public override Type TargetType => typeof(TypeLangValue);
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position)
    {
        var typeValue = (TypeLangValue)instance;
        var arg = parameters[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        var otherType = TypeLangValue.RequireTypeArgument(arg, "IsAssignableFrom", position);

        return new BoolLangValue(typeValue.IsAssignableFrom(otherType, manager));
    }

    protected override void GenerateIlInternal(LangExpression instance, List<LangExpression> parameters,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        // 实参静态类型不一定是 TypeLangValue（IsAssignableFrom(42)）：按 TypeLangValue 形参直接
        // 发射 call 会生成无效 IL（[IL001]）。这里两项都按 object 传递，类型判定放到运行期 helper，
        // 非类型实参在运行期抛 INVALID_OPERATION_ERROR，与解释器/虚拟机一致。
        EmitObjectArgument(instance, ilGenerator, local);
        EmitObjectArgument(parameters[0], ilGenerator, local);
        ilGenerator.Emit(OpCodes.Call, typeof(RuntimeGlobalWriter).GetProperty(nameof(RuntimeGlobalWriter.CurrentManager))!.GetGetMethod()!);
        var helperMethod = typeof(TypeIsAssignableFromMethod).GetMethod(nameof(IsAssignableFromHelper),
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public);
        ilGenerator.Emit(OpCodes.Call, helperMethod!);
    }

    /// <summary>
    /// 按 <c>object</c> 形参加载一个实参（值类型先装箱）。
    /// </summary>
    private static void EmitObjectArgument(LangExpression expression, ILGenerator ilGenerator, LocalManager local)
    {
        expression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var expressionType = expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (expressionType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, expressionType);
        }
    }

    /// <summary>
    /// IL 运行期入口：接收者与实参都按运行期值校验后再做类型兼容判断。
    /// </summary>
    public static bool IsAssignableFromHelper(object? instance, object? other, VariateManager? manager)
    {
        var resolutionPosition = new SourcePosition();
        if (instance is not TypeLangValue typeValue)
        {
            throw new Error.InvalidOperationError(resolutionPosition,
                $"IsAssignableFrom 方法只能在 TypeLangValue 类型上调用，但实际类型是 {Runtime.VMReflectionHelper.DescribeValueType(instance)}");
        }

        var otherType = TypeLangValue.RequireTypeArgument(other, "IsAssignableFrom", resolutionPosition);
        return typeValue.IsAssignableFrom(otherType, manager ?? new VariateManager());
    }

    protected override Type GetReturnTypeInternal(Type instanceType, List<LangExpression> parameters, LocalManager local)
    {
        return typeof(bool);
    }

    protected override object ExecuteInVMInternal(object? instance, object?[] arguments)
    {
        // 非类型实参不能静默返回 false：与解释器一样抛 INVALID_OPERATION_ERROR，三种模式口径一致。
        var otherType = TypeLangValue.RequireTypeArgument(
            arguments.Length > 0 ? arguments[0] : null, "IsAssignableFrom", new SourcePosition());

        var vm = Bytecode.Core.VMContext.CurrentVM;
        if (vm == null) return false;

        var targetTypeName = Runtime.VMReflectionHelper.ResolveTypeName(instance);
        var sourceTypeName = otherType.Value;

        if (string.IsNullOrEmpty(targetTypeName) || string.IsNullOrEmpty(sourceTypeName))
        {
            return false;
        }

        return Runtime.VMReflectionHelper.IsAssignableFrom(vm, targetTypeName, sourceTypeName);
    }
}
