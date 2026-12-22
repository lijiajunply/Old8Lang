using System.Reflection;
using System.Reflection.Emit;

namespace Old8Lang.AST.Expression.Generators;

/// <summary>异步生成器方法体 IL 辅助：生成返回空 IAsyncEnumerable&lt;object&gt; 的方法实现。</summary>
internal static class AsyncGeneratorMethodEmitter
{
    /// <summary>
    /// 生成异步生成器方法体
    /// </summary>
    internal static void Generate(ILGenerator ilGenerator, ModuleBuilder? dynamicModule = null)
    {
        // 对于异步生成器，我们需要生成一个返回IAsyncEnumerable<object>的方法
        // 创建一个简单的空异步枚举器实现
        
        // 1. 创建类型构建器
        ModuleBuilder moduleBuilder;
        if (dynamicModule is not null)
        {
            moduleBuilder = dynamicModule;
        }
        else
        {
            var assemblyName = new AssemblyName("TempAsyncEnumerableAssembly");
            var assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(assemblyName, AssemblyBuilderAccess.RunAndCollect);
            moduleBuilder = assemblyBuilder.DefineDynamicModule("TempModule");
        }

        var typeBuilder = moduleBuilder.DefineType(
            $"EmptyAsyncEnumerable_{Guid.NewGuid():N}",
            TypeAttributes.Public | TypeAttributes.Class | TypeAttributes.Sealed | TypeAttributes.AnsiClass | TypeAttributes.BeforeFieldInit);
        
        // 实现IAsyncEnumerable<object>接口
        typeBuilder.AddInterfaceImplementation(typeof(IAsyncEnumerable<object>));
        
        // 2. 实现GetAsyncEnumerator方法
        var methodBuilder = typeBuilder.DefineMethod(
            "GetAsyncEnumerator",
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig,
            typeof(IAsyncEnumerator<object>),
            [typeof(CancellationToken)]);
        
        typeBuilder.DefineMethodOverride(methodBuilder, typeof(IAsyncEnumerable<object>).GetMethod("GetAsyncEnumerator")!);
        
        var methodIl = methodBuilder.GetILGenerator(64 * 1024);
        
        // 创建一个空的异步枚举器
        // 我们需要创建一个实现了IAsyncEnumerator<object>的类
        var enumeratorTypeBuilder = typeBuilder.DefineNestedType(
            "EmptyAsyncEnumerator",
            TypeAttributes.NestedPrivate | TypeAttributes.Sealed | TypeAttributes.AnsiClass | TypeAttributes.BeforeFieldInit);
        
        enumeratorTypeBuilder.AddInterfaceImplementation(typeof(IAsyncEnumerator<object>));
        
        // 定义Current属性
        var currentProperty = enumeratorTypeBuilder.DefineProperty(
            "Current",
            PropertyAttributes.None,
            typeof(object),
            Type.EmptyTypes);
        
        var currentGetMethod = enumeratorTypeBuilder.DefineMethod(
            "get_Current",
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig,
            typeof(object),
            Type.EmptyTypes);
        
        var currentGetIl = currentGetMethod.GetILGenerator(64 * 1024);
        currentGetIl.Emit(OpCodes.Ldnull);
        currentGetIl.Emit(OpCodes.Ret);
        
        currentProperty.SetGetMethod(currentGetMethod);
        
        // 定义MoveNextAsync方法
        var moveNextMethod = enumeratorTypeBuilder.DefineMethod(
            "MoveNextAsync",
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig,
            typeof(ValueTask<bool>),
            Type.EmptyTypes);
        
        var moveNextIl = moveNextMethod.GetILGenerator(64 * 1024);
        moveNextIl.Emit(OpCodes.Ldc_I4_0); // false
        moveNextIl.Emit(OpCodes.Newobj, typeof(ValueTask<bool>).GetConstructor([typeof(bool)])!);
        moveNextIl.Emit(OpCodes.Ret);
        
        // 定义DisposeAsync方法
        var disposeMethod = enumeratorTypeBuilder.DefineMethod(
            "DisposeAsync",
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig,
            typeof(ValueTask),
            Type.EmptyTypes);
        
        var disposeIl = disposeMethod.GetILGenerator(64 * 1024);
        disposeIl.Emit(OpCodes.Newobj, typeof(ValueTask).GetConstructor(Type.EmptyTypes)!);
        disposeIl.Emit(OpCodes.Ret);
        
        // 完成枚举器类型
        var enumeratorType = enumeratorTypeBuilder.CreateType();
        
        // 在GetAsyncEnumerator方法中创建枚举器实例
        var enumeratorConstructor = enumeratorType.GetConstructor(Type.EmptyTypes)!;
        methodIl.Emit(OpCodes.Newobj, enumeratorConstructor);
        methodIl.Emit(OpCodes.Ret);
        
        // 完成类型
        var type = typeBuilder.CreateType();
        
        // 在原始方法中创建实例
        ilGenerator.Emit(OpCodes.Newobj, type.GetConstructor(Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Ret);
    }
}
