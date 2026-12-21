using System.Reflection.Emit;

namespace Old8Lang.Compiler.Specialization;

/// <summary>泛型特化共用的 IL 发射辅助。</summary>
internal static class GenericIlEmitHelpers
{
    /// <summary>把指定类型的默认值压入求值栈。</summary>
    internal static void EmitDefaultValue(ILGenerator il, Type type)
    {
        if (type == typeof(int))
        {
            il.Emit(OpCodes.Ldc_I4_0);
        }
        else if (type == typeof(double))
        {
            il.Emit(OpCodes.Ldc_R8, 0.0);
        }
        else if (type == typeof(bool))
        {
            il.Emit(OpCodes.Ldc_I4_0);
        }
        else if (type == typeof(string))
        {
            il.Emit(OpCodes.Ldnull);
        }
        else if (type.IsValueType)
        {
            var defaultLocal = il.DeclareLocal(type);
            il.Emit(OpCodes.Ldloca, defaultLocal);
            il.Emit(OpCodes.Initobj, type);
            il.Emit(OpCodes.Ldloc, defaultLocal);
        }
        else
        {
            il.Emit(OpCodes.Ldnull);
        }
    }
}