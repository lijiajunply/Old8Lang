using System.Reflection;
using System.Reflection.Emit;

namespace Old8Lang.Compiler.CodeGeneration;

/// <summary>
/// 闭包捕获槽位：保存变量在闭包环境数组中的下标与静态类型，
/// 或在非共享显示类闭包中指向显示类上的强类型直存字段（避免 object[] 分配与值类型装箱）。
/// 当 <see cref="IsCell"/> 为 <c>true</c> 时，环境数组对应槽位存放的是单元素 <c>object[1]</c> 共享单元引用。
/// </summary>
public sealed record CapturedLocal(
    int Index,
    Type Type,
    FieldInfo? DirectField = null,
    bool IsCell = false);

/// <summary>
/// 外层函数已升级为共享捕获单元（<c>object[1]</c>）的局部变量/形参描述。
/// 同函数内的多个闭包与外层函数读写同一个单元，保证写回实时共享。
/// 同步函数的单元是局部变量 <see cref="CellLocal"/>；异步状态机中单元存放在
/// <see cref="CellField"/>（<c>object[]</c> 字段）里，挂起恢复后仍然有效。
/// </summary>
internal sealed record SharedCapturedLocal(LocalBuilder? CellLocal, Type Type, FieldBuilder? CellField = null);
