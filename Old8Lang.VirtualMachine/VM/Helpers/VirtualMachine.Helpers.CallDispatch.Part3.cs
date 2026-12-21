using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Interop;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.InstanceMethods.Core;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.Helpers.CallDispatch.</summary>
public partial class VirtualMachine
{

    private bool TryGetModuleSymbolCached(string moduleName, string symbolName, out object? symbol)
    {
        var key = (moduleName, symbolName);
        if (_moduleSymbolCache.TryGetValue(key, out var cached))
        {
            if (ReferenceEquals(cached, ModuleSymbolMissing))
            {
                symbol = null;
                return false;
            }

            symbol = ReferenceEquals(cached, ModuleSymbolNull) ? null : cached;
            return true;
        }

        try
        {
            symbol = _moduleRegistry.GetModuleSymbol(moduleName, symbolName);
            _moduleSymbolCache[key] = symbol ?? ModuleSymbolNull;
            return true;
        }
        catch
        {
            _moduleSymbolCache[key] = ModuleSymbolMissing;
            symbol = null;
            return false;
        }
    }

    /// <summary>
    /// 锁定变量成员派发（R02）：以解释器 Dot 语义为基线做薄适配。
    /// 原子操作复用 <see cref="LockedVariableLangValue"/> 的后端无关核心方法，
    /// Update 回调按 VM 既有函数值调用契约执行，不拆成 Get+Set。
    /// </summary>
    private object? InvokeLockedVariableMember(
        LockedVariableLangValue lockedVar,
        string methodName,
        object?[] args,
        Instruction instruction)
    {
        switch (methodName)
        {
            case "Get" when args.Length == 0:
                return IlValueBridge.Unwrap(lockedVar.GetLockedValue());
            case "Set" when args.Length == 1:
                lockedVar.SetValue(IlValueBridge.Wrap(args[0]));
                return VoidLangValue.Instance;
            case "Update" when args.Length == 1:
            {
                // 只接受函数值；int 是 CallFunctionObject 的内部函数索引约定，不是用户可传的回调。
                var callback = args[0];
                if (callback is not (ClosureValue or FunctionMetadata))
                {
                    throw new TypeError(GetPosition(instruction), "Function", DescribeValueType(callback));
                }

                // VM 栈与回调实参都用原生 CLR 值；Core 的输入输出是 LangValueType，需双向桥接。
                return IlValueBridge.Unwrap(lockedVar.UpdateCore(current =>
                    IlValueBridge.Wrap(CallFunctionObject(callback, [IlValueBridge.Unwrap(current)]))));
            }
            case "Increment" when args.Length == 0:
                return IlValueBridge.Unwrap(lockedVar.IncrementCore());
            case "Decrement" when args.Length == 0:
                return IlValueBridge.Unwrap(lockedVar.DecrementCore());
            case "Add" when args.Length == 1:
                return IlValueBridge.Unwrap(lockedVar.AddCore(IlValueBridge.Wrap(args[0])));
            default:
            {
                // 解释器把未列出的成员转发给内部值处理（Lock("abc").ToStr() 等），
                // 这里解包后按普通实例方法分派，保持三种模式的成员集合一致。
                var inner = IlValueBridge.Unwrap(lockedVar.GetLockedValue());
                if (inner is null)
                {
                    if (methodName == "ToStr" && args.Length == 0)
                        return "null";

                    throw new NullReferenceError(GetPosition(instruction), methodName);
                }

                return InvokeTypeMethod(inner, methodName, args);
            }
        }
    }
}
