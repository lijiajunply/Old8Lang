using System.Reflection;

namespace Old8Lang.Compiler.CodeGeneration;

/// <summary>
/// 闭包捕获槽位：保存变量在闭包环境数组中的下标与静态类型，
/// 或在非共享显示类闭包中指向显示类上的强类型直存字段（避免 object[] 分配与值类型装箱）。
/// </summary>
public sealed record CapturedLocal(int Index, Type Type, FieldInfo? DirectField = null);
