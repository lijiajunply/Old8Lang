using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.TypeSystem;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>
    /// 从指令获取源代码位置信息
    /// </summary>
    private static SourcePosition GetPosition(Instruction instruction)
    {
        return new SourcePosition(
            instruction.LineNumber ?? 0,
            instruction.ColumnNumber ?? 0,
            fileName: instruction.SourceFile
        );
    }

    /// <summary>
    /// 执行单条指令
    /// </summary>
    private void ExecuteInstruction(Instruction instruction, CallFrame frame)
    {
        switch (instruction.OpCode)
        {
            case OpCode.LoadConst:
            case OpCode.LoadLocal:
            case OpCode.StoreLocal:
            case OpCode.LoadGlobal:
            case OpCode.StoreGlobal:
            case OpCode.RefreshLocalBinding:
                ExecuteStackOperation(instruction, frame);
                return;
            case OpCode.Call:
            case OpCode.CallSpread:
            case OpCode.Jump:
            case OpCode.JumpIfFalse:
            case OpCode.JumpIfFalseStrict:
                ExecuteControlFlowOperation(instruction, frame);
                return;
            case OpCode.Add:
            case OpCode.Less:
                ExecuteHotOperation(instruction);
                return;
        }

        switch (instruction.OpCode)
        {

            // === 栈操作 ===
            case OpCode.Nop:
            case OpCode.LoadConst:
            case OpCode.LoadLocal:
            case OpCode.StoreLocal:
            case OpCode.LoadGlobal:
            case OpCode.StoreGlobal:
            case OpCode.Pop:
            case OpCode.Dup:
            case OpCode.LoadNull:
            case OpCode.LoadTrue:
            case OpCode.LoadFalse:
            case OpCode.Swap:
            case OpCode.IsNull:
            case OpCode.LoadAnnotationCleared:
            case OpCode.MarkAnnotationCleared:
            case OpCode.MarkAnnotationActive:
            case OpCode.RefreshLocalBinding:
            case OpCode.EnsureNotDeleted:
            case OpCode.DeleteLocal:
            case OpCode.DeleteGlobal:
                ExecuteStackOperation(instruction, frame);
                break;

            // === 算术运算 ===
            case OpCode.Add:
            case OpCode.Sub:
            case OpCode.Mul:
            case OpCode.Div:
            case OpCode.Mod:
            case OpCode.Pow:
            case OpCode.Neg:
                try
                {
                    ExecuteArithmeticOperation(instruction);
                }
                catch (DivideByZeroException)
                {
                    // 整数除/模零在 C# 侧是原生异常（无位置信息），换成语言错误并带上源码位置
                    // （与解释器的 ZERO_DIVISION_ERROR 一致）
                    throw new ZeroDivisionError(GetPosition(instruction));
                }

                break;

            // === 比较运算 ===
            case OpCode.Equal:
            case OpCode.NotEqual:
            case OpCode.Greater:
            case OpCode.Less:
            case OpCode.GreaterEqual:
            case OpCode.LessEqual:
            case OpCode.In:
                ExecuteComparisonOperation(instruction);
                break;

            // === 逻辑运算 ===
            case OpCode.And:
            case OpCode.Or:
            case OpCode.Not:
                ExecuteLogicalOperation(instruction);
                break;

            // === 控制流 ===
            case OpCode.Jump:
            case OpCode.JumpIfFalse:
            case OpCode.JumpIfFalseStrict:
            case OpCode.JumpIfTrue:
            case OpCode.Call:
            case OpCode.CallNative:
            case OpCode.CallDynamic:
            case OpCode.CallSpread:
            case OpCode.Return:
            case OpCode.ReturnVoid:
            case OpCode.Break:
            case OpCode.Continue:
            case OpCode.MakeFunction:
            case OpCode.MakeClosure:
                ExecuteControlFlowOperation(instruction, frame);
                break;

            // === 容器操作 ===
            case OpCode.NewArray:
            case OpCode.NewList:
            case OpCode.NewTuple:
            case OpCode.NewDict:
            case OpCode.ArrayLength:
            case OpCode.GetIndex:
            case OpCode.SetIndex:
            case OpCode.NewRange:
                ExecuteContainerOperation(instruction);
                break;

            // === 迭代器操作 ===
            case OpCode.GetIterator:
            case OpCode.IteratorMoveNext:
            case OpCode.IteratorCurrent:
            case OpCode.Slice:
            case OpCode.NewGroupDict:
            case OpCode.AddToGroup:
            case OpCode.GroupDictToList:
                ExecuteIteratorOperation(instruction);
                break;

            // === 类型操作 ===
            case OpCode.Cast:
            case OpCode.IsType:
            case OpCode.AssertType:
            case OpCode.TypeOf:
            case OpCode.DefineEnum:
            case OpCode.DefineInterface:
            case OpCode.DefineMixin:
            case OpCode.ApplyMixin:
            case OpCode.CheckInterface:
                ExecuteTypeOperation(instruction, frame);
                break;

            // === 并发原语 ===
            case OpCode.MutexCreate:
            case OpCode.MutexLock:
            case OpCode.MutexUnlock:
            case OpCode.MutexDispose:
            case OpCode.ChannelCreate:
            case OpCode.ChannelSend:
            case OpCode.ChannelReceive:
            case OpCode.ChannelClose:
            case OpCode.ChannelTrySend:
            case OpCode.ChannelTryReceive:
            case OpCode.ChannelIsClosed:
            case OpCode.SemaphoreCreate:
            case OpCode.SemaphoreAcquire:
            case OpCode.SemaphoreRelease:
                ExecuteConcurrencyOperation(instruction);
                break;

            // === Thread 支持 ===
            case OpCode.ThreadCreate:
            case OpCode.ThreadStart:
            case OpCode.ThreadJoin:
            case OpCode.ThreadIsAlive:
            case OpCode.ThreadDispose:
                ExecuteThreadOperation(instruction);
                break;

            // === 异步支持 ===
            case OpCode.NewTask:
            case OpCode.CallAsync:
            case OpCode.Await:
            case OpCode.NewAsyncGenerator:
            case OpCode.CallAsyncGenerator:
            case OpCode.AwaitYield:
            case OpCode.Yield:
                ExecuteAsyncOperation(instruction, frame);
                break;

            // === 异常处理 ===
            case OpCode.Throw:
            case OpCode.ThrowError:
            case OpCode.TryBegin:
            case OpCode.TryEnd:
            case OpCode.CatchBegin:
            case OpCode.CatchEnd:
            case OpCode.FinallyBegin:
            case OpCode.FinallyEnd:
            case OpCode.GetField:
            case OpCode.SetField:
            case OpCode.GetSuperField:
            case OpCode.SetSuperField:
            case OpCode.NewObject:
            case OpCode.CallMethod:
            case OpCode.LoadSuper:
            case OpCode.LoadThis:
            case OpCode.CallSuperMethod:
                ExecuteExceptionOperation(instruction, frame);
                break;

            // === 模块操作 ===
            case OpCode.LoadModule:
            case OpCode.ImportSymbol:
            case OpCode.ImportSymbolAs:
            case OpCode.ImportAll:
            case OpCode.GetModuleSymbol:
            case OpCode.DslExecute:
            case OpCode.DebugPrint:
                ExecuteModuleOperation(instruction);
                break;

            // === Defer 支持 ===
            case OpCode.Defer:
            case OpCode.DeferClosure:
            case OpCode.ExecuteDefers:
            case OpCode.LoadExtern:
            case OpCode.CallExtern:
            case OpCode.DisposeResource:
            case OpCode.ImportNative:
                ExecuteDeferOperation(instruction, frame);
                break;

            // === 超级指令与热点特化指令 ===
            case OpCode.IncLocal:
            case OpCode.DecLocal:
            case OpCode.AddLocalConst:
            case OpCode.SubLocalConst:
            case OpCode.AddLocals:
            case OpCode.SubLocals:
            case OpCode.MulLocals:
            case OpCode.BranchIfNotEqual:
            case OpCode.BranchIfEqual:
            case OpCode.BranchIfGreaterEqual:
            case OpCode.BranchIfGreater:
            case OpCode.BranchIfLessEqual:
            case OpCode.BranchIfLess:
            case OpCode.LoadLocalAddStore:
            case OpCode.AddLocalConstStore:
                ExecuteSuperinstruction(instruction, frame);
                break;

            default:
                throw new InvalidOperationError(GetPosition(instruction), 
                    $"未知的指令: {instruction.OpCode}");
        }
    }

    private void ExecuteSuperinstruction(Instruction instruction, CallFrame frame)
    {
        var stack = Stack;
        var locals = frame.Locals;
        var constantPool = frame.ConstantPool ?? _bytecodeFile.ConstantPool;

        switch (instruction.OpCode)
        {
            case OpCode.IncLocal:
            {
                int localIdx = instruction.IntOperand;
                var cur = locals[localIdx];
                if (cur.Kind == VmValueKind.Int && cur.AsInt != int.MaxValue)
                    locals[localIdx] = VmValue.FromInt(cur.AsInt + 1);
                else if (cur.Kind == VmValueKind.UpValue)
                    cur.AsUpValue.Value = Add(cur.AsUpValue.Value, VmValue.FromInt(1));
                else
                    locals[localIdx] = Add(cur, VmValue.FromInt(1));
                break;
            }
            case OpCode.DecLocal:
            {
                int localIdx = instruction.IntOperand;
                var cur = locals[localIdx];
                if (cur.Kind == VmValueKind.Int && cur.AsInt != int.MinValue)
                    locals[localIdx] = VmValue.FromInt(cur.AsInt - 1);
                else if (cur.Kind == VmValueKind.UpValue)
                    cur.AsUpValue.Value = Sub(cur.AsUpValue.Value, VmValue.FromInt(1));
                else
                    locals[localIdx] = Sub(cur, VmValue.FromInt(1));
                break;
            }
            case OpCode.AddLocalConst:
            {
                int packed = instruction.IntOperand;
                var lv = locals[(packed >> 16) & 0xFFFF];
                if (lv.Kind == VmValueKind.UpValue) lv = lv.AsUpValue.Value;
                stack.Push(Add(lv, constantPool.GetConstantValue(packed & 0xFFFF)));
                break;
            }
            case OpCode.SubLocalConst:
            {
                int packed = instruction.IntOperand;
                var lv = locals[(packed >> 16) & 0xFFFF];
                if (lv.Kind == VmValueKind.UpValue) lv = lv.AsUpValue.Value;
                stack.Push(Sub(lv, constantPool.GetConstantValue(packed & 0xFFFF)));
                break;
            }
            case OpCode.AddLocals:
            {
                int packed = instruction.IntOperand;
                var la = locals[(packed >> 16) & 0xFFFF];
                if (la.Kind == VmValueKind.UpValue) la = la.AsUpValue.Value;
                var lb = locals[packed & 0xFFFF];
                if (lb.Kind == VmValueKind.UpValue) lb = lb.AsUpValue.Value;
                stack.Push(Add(la, lb));
                break;
            }
            case OpCode.SubLocals:
            {
                int packed = instruction.IntOperand;
                var la = locals[(packed >> 16) & 0xFFFF];
                if (la.Kind == VmValueKind.UpValue) la = la.AsUpValue.Value;
                var lb = locals[packed & 0xFFFF];
                if (lb.Kind == VmValueKind.UpValue) lb = lb.AsUpValue.Value;
                stack.Push(Sub(la, lb));
                break;
            }
            case OpCode.MulLocals:
            {
                int packed = instruction.IntOperand;
                var la = locals[(packed >> 16) & 0xFFFF];
                if (la.Kind == VmValueKind.UpValue) la = la.AsUpValue.Value;
                var lb = locals[packed & 0xFFFF];
                if (lb.Kind == VmValueKind.UpValue) lb = lb.AsUpValue.Value;
                stack.Push(Mul(la, lb));
                break;
            }
            case OpCode.LoadLocalAddStore:
            {
                int packed = instruction.IntOperand;
                int dst = (packed >> 16) & 0xFFFF;
                int src = packed & 0xFFFF;
                var dstVal = locals[dst];
                var srcVal = locals[src];
                if (srcVal.Kind == VmValueKind.UpValue) srcVal = srcVal.AsUpValue.Value;
                if (dstVal.Kind == VmValueKind.UpValue)
                    dstVal.AsUpValue.Value = Add(dstVal.AsUpValue.Value, srcVal);
                else
                    locals[dst] = Add(dstVal, srcVal);
                break;
            }
            case OpCode.AddLocalConstStore:
            {
                int packed = instruction.IntOperand;
                int dst = (packed >> 16) & 0xFFFF;
                var cv = constantPool.GetConstantValue(packed & 0xFFFF);
                var dstVal = locals[dst];
                if (dstVal.Kind == VmValueKind.UpValue)
                    dstVal.AsUpValue.Value = Add(dstVal.AsUpValue.Value, cv);
                else
                    locals[dst] = Add(dstVal, cv);
                break;
            }
            case OpCode.BranchIfNotEqual:
            {
                var b = stack.Pop();
                var a = stack.Pop();
                if (!Equals(a, b)) frame.IP = instruction.IntOperand;
                break;
            }
            case OpCode.BranchIfEqual:
            {
                var b = stack.Pop();
                var a = stack.Pop();
                if (Equals(a, b)) frame.IP = instruction.IntOperand;
                break;
            }
            case OpCode.BranchIfGreaterEqual:
            {
                var b = stack.Pop();
                var a = stack.Pop();
                if (!Less(a, b)) frame.IP = instruction.IntOperand;
                break;
            }
            case OpCode.BranchIfGreater:
            {
                var b = stack.Pop();
                var a = stack.Pop();
                if (!LessEqual(a, b)) frame.IP = instruction.IntOperand;
                break;
            }
            case OpCode.BranchIfLessEqual:
            {
                var b = stack.Pop();
                var a = stack.Pop();
                if (!Greater(a, b)) frame.IP = instruction.IntOperand;
                break;
            }
            case OpCode.BranchIfLess:
            {
                var b = stack.Pop();
                var a = stack.Pop();
                if (!GreaterEqual(a, b)) frame.IP = instruction.IntOperand;
                break;
            }
        }
    }

    private void ExecuteHotOperation(Instruction instruction)
    {
        switch (instruction.OpCode)
        {
            case OpCode.Add:
                ExecuteArithmeticOperation(instruction);
                return;
            case OpCode.Less:
                ExecuteComparisonOperation(instruction);
                return;
        }
    }

    private VmValue ResolveGlobalVmValue(ClosureEnvironment closureEnv, string varName, Instruction instruction)
    {
        if (closureEnv.TryGetLocalIndex(varName, out var closureLocalIndex))
        {
            return closureEnv.GetLocalVmValue(closureLocalIndex);
        }

        if (closureEnv.TryGetVmValue(varName, out var closureValue))
        {
            return closureValue;
        }

        if (TryGetGlobalVmValue(varName, out var globalResolvedValue))
        {
            return globalResolvedValue;
        }

        throw new NameError(GetPosition(instruction), varName);
    }

    /// <summary>
    /// 解析 <c>LoadGlobal</c> 要读取的槽位；名字不存在时与旧行为一致地抛 <see cref="NameError"/>。
    /// </summary>
    private GlobalSlot ResolveGlobalSlot(string varName, Instruction instruction)
    {
        if (_globals.TryGetValue(varName, out var slot))
        {
            return slot;
        }

        throw new NameError(GetPosition(instruction), varName);
    }

    // === 辅助方法 ===

    private static readonly System.Buffers.SearchValues<char> ComplexTypeChars =
        System.Buffers.SearchValues.Create("&|?< ");

    /// <summary>
    /// 类型化值快速类型匹配（零装箱处理基础类型，复杂/泛型/自定义类型回落到 <see cref="CheckTypeMatch(string, object?)"/>）。
    /// </summary>
    private bool CheckTypeMatch(string typeName, VmValue val) =>
        CheckTypeMatchInContext(typeName, val, null, null);

    private bool CheckTypeMatchInContext(string typeName, VmValue val,
        string? sourceFile, BytecodeFile? definingFile)
    {
        // 空值走统一的 null 契约（与解释器 TypeChecker 一致）：
        // 非可空值类型注解拒绝，引用类型注解与 any/object 接受。
        if (val.Kind == VmValueKind.Null ||
            (val.Kind == VmValueKind.Object &&
             val.ObjectRef is null or AST.Expression.Value.NullLangValue))
        {
            return CheckTypeMatchInContext(typeName, (object?)null, sourceFile, definingFile);
        }

        switch (typeName)
        {
            case "int":
                if (val.Kind == VmValueKind.Int) return true;
                if (val.Kind != VmValueKind.Object) return false;
                return val.ObjectRef is AST.Expression.Value.IntLangValue;
            case "double":
                if (val.Kind is VmValueKind.Double or VmValueKind.Int) return true;
                if (val.Kind != VmValueKind.Object) return false;
                return val.ObjectRef is AST.Expression.Value.DoubleLangValue or AST.Expression.Value.IntLangValue;
            case "bool":
                if (val.Kind == VmValueKind.Bool) return true;
                if (val.Kind != VmValueKind.Object) return false;
                return val.ObjectRef is AST.Expression.Value.BoolLangValue;
            case "char":
                if (val.Kind == VmValueKind.Char) return true;
                if (val.Kind != VmValueKind.Object) return false;
                return val.ObjectRef is AST.Expression.Value.CharLangValue;
            case "string":
                return val.Kind == VmValueKind.Object &&
                       val.ObjectRef is string or AST.Expression.Value.StringLangValue;
            case "any":
            case "object":
                return true;
            case "null":
                return val.Kind == VmValueKind.Null ||
                       (val.Kind == VmValueKind.Object && val.ObjectRef is AST.Expression.Value.NullLangValue);
            case "array":
                return val.Kind == VmValueKind.Object && val.ObjectRef is Array;
            case "list":
                return val.Kind == VmValueKind.Object && val.ObjectRef is IList;
            case "dict":
            case "dictionary":
                return val.Kind == VmValueKind.Object &&
                       val.ObjectRef is IDictionary or AST.Expression.Value.DictionaryLangValue;
            case "tuple":
                return val.Kind == VmValueKind.Object && val.ObjectRef is Tuple<object?, object?>;
        }

        if (val.Kind == VmValueKind.Object &&
            val.ObjectRef is BytecodeObjectInstance businessObj)
        {
            var businessMatch = TryMatchBusinessExceptionType(
                businessObj, typeName, sourceFile, definingFile);
            if (businessMatch.HasValue)
                return businessMatch.Value;
        }

        // 自定义类 / 接口 / Mixin 零分配快速路径（使用预计算 ClassInstanceLayout）
        if (val.Kind == VmValueKind.Object &&
            val.ObjectRef is BytecodeObjectInstance bObj &&
            typeName.AsSpan().IndexOfAny(ComplexTypeChars) < 0)
        {
            // 普通类按当前可见声明解析身份：选择性别名导入只绑定别名，未导入的原名
            // 不得因为对象自身类名恰好相同而命中；别名解析到同一声明时正常命中。
            var visibleClassMatch = TryMatchVisibleUserClass(bObj, typeName, sourceFile, definingFile);
            if (visibleClassMatch.HasValue)
            {
                return visibleClassMatch.Value;
            }

            if (bObj.Layout is { } bLayout && bLayout.IsAssignableTo(typeName))
            {
                return true;
            }

            if (typeName.Equals("any", StringComparison.OrdinalIgnoreCase) ||
                typeName.Equals("object", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        return CheckTypeMatchInContext(typeName, val.ToObject(), sourceFile, definingFile);
    }

    private bool CheckTypeMatch(string typeName, object? val) =>
        CheckTypeMatchInContext(typeName, val, null, null);

    private bool CheckTypeMatchInContext(string typeName, object? val,
        string? sourceFile, BytecodeFile? definingFile)
    {
        if (val is Old8Exception codedError &&
            string.Equals(codedError.ErrorCode, typeName.Trim(), StringComparison.Ordinal))
        {
            return true;
        }

        if (val is BytecodeObjectInstance businessObj)
        {
            var businessMatch = TryMatchBusinessExceptionType(
                businessObj, typeName, sourceFile, definingFile);
            if (businessMatch.HasValue)
                return businessMatch.Value;
        }

        if (val is not null && LangErrorBridge.GetErrorCapture(val) is { } sharedErrorCapture)
        {
            var expected = typeName.Trim();
            if (expected is "any" or "object" or "Exception" or "Old8Exception")
                return true;
            if (string.Equals(sharedErrorCapture.Body.ErrorCode, expected, StringComparison.Ordinal))
                return true;
            return LangErrorTypes.IsSameOrSubtype(sharedErrorCapture.Body.TypeName, expected);
        }

        // await 等异步路径会把结果包在 LangValueType 里（如 IntLangValue），
        // 而类型注解校验按底层 CLR 值判断；先拆包，否则 `func f() -> int { return await g() }`
        // 会误报「期望 int，但得到 IntLangValue」。
        val = UnwrapValueWrapper(val);

        // null 契约（G1）：非可空值类型注解与无法解析的未知类型名拒绝 null；string、容器、
        // 已定义类/枚举等引用类型注解与 any/object/含 null 的联合类型接受 null。
        if (val == null)
        {
            var nullTarget = typeName.Trim();
            if (ContainsTopLevelChar(nullTarget, '&'))
            {
                return SplitTopLevel(nullTarget, '&').All(type => CheckTypeMatchInContext(type, (object?)null, sourceFile, definingFile));
            }

            if (ContainsTopLevelChar(nullTarget, '|'))
            {
                return SplitTopLevel(nullTarget, '|').Any(type => CheckTypeMatchInContext(type, (object?)null, sourceFile, definingFile));
            }

            return TypeChecker.AcceptsNullAnnotation(nullTarget, IsKnownVmTypeName);
        }

        // 基础类型零分配快速判定。
        // 通用分支会对类型名调用多次 ToLower()（每次都会分配一个新字符串），而
        // 返回值校验与参数校验在热路径上每次都调用本方法，因此这里先用精确匹配短路。
        // 语义与下面的通用分支完全一致（含 null 的处理差异）。
        switch (typeName)
        {
            case "int": return val is int;
            case "double": return val is double or int;
            case "string": return val is string;
            case "bool": return val is bool;
            case "char": return val is char;
            case "any": return true;
            // object 表示「任意值」，null 也算（与解释器 TypeChecker 及本方法下面的通用分支一致）
            case "object": return true;
            case "null": return val == null;
            case "array": return val is Array;
            case "list": return val is IList;
            case "dict": return val is IDictionary or AST.Expression.Value.DictionaryLangValue;
            case "tuple": return val is Tuple<object?, object?>;
        }

        typeName = typeName.Trim();

        // 1. Intersection Types (A & B) - but only at top level, not inside generics
        if (ContainsTopLevelChar(typeName, '&'))
        {
            var types = SplitTopLevel(typeName, '&');
            foreach (var type in types)
            {
                if (!CheckTypeMatchInContext(type, val, sourceFile, definingFile)) return false;
            }

            return true;
        }

        // 2. Union Types (A | B) - but only at top level, not inside generics
        if (ContainsTopLevelChar(typeName, '|'))
        {
            var types = SplitTopLevel(typeName, '|');
            foreach (var type in types)
            {
                if (CheckTypeMatchInContext(type, val, sourceFile, definingFile)) return true;
            }

            return false;
        }

        // 3. Nullable Types (T?)
        if (typeName.EndsWith("?"))
        {
            if (val == null) return true;
            return CheckTypeMatchInContext(typeName.Substring(0, typeName.Length - 1), val, sourceFile, definingFile);
        }

        // 4. Null Value Check
        if (val == null)
        {
            return typeName == "null" || typeName == "any";
        }

        // 5. Generic Types (list<T>/List<T>, array<T>/Array<T>, dict<K,V>/Dict<K,V>)
        var typeNameLower = typeName.ToLower();
        if (typeNameLower.StartsWith("list<") && typeNameLower.EndsWith(">"))
        {
            if (val is not IList list) return false;
            var innerType = typeName.Substring(5, typeName.Length - 6);
            foreach (var item in list)
            {
                if (!CheckTypeMatchInContext(innerType, item, sourceFile, definingFile)) return false;
            }

            return true;
        }

        if (typeNameLower.StartsWith("array<") && typeNameLower.EndsWith(">"))
        {
            if (val is not Array array) return false;
            var innerType = typeName.Substring(6, typeName.Length - 7);
            foreach (var item in array)
            {
                if (!CheckTypeMatchInContext(innerType, item, sourceFile, definingFile)) return false;
            }

            return true;
        }

        if (typeNameLower.StartsWith("dict<") && typeNameLower.EndsWith(">"))
        {
            if (val is not IDictionary dict) return false;
            var innerTypes = SplitGenericArgs(typeName.Substring(5, typeName.Length - 6));
            if (innerTypes.Length != 2) return false; // Invalid syntax
            var keyType = innerTypes[0];
            var valueType = innerTypes[1];

            foreach (DictionaryEntry entry in dict)
            {
                if (!CheckTypeMatchInContext(keyType, entry.Key, sourceFile, definingFile)) return false;
                if (!CheckTypeMatchInContext(valueType, entry.Value, sourceFile, definingFile)) return false;
            }

            return true;
        }

        // 6. Generic Tuple Types (tuple<T1, T2, ...>)
        // 虚拟机把元组编码成 Tuple<object?, object?>（3 元及以上为右嵌套），
        // 元素类型与个数按 VmTupleShape 登记的直接元素逐项校验，
        // 否则 tuple<int, int> 这类注解会落到 CheckCustomType 而误报。
        if (typeNameLower.StartsWith("tuple<") && typeNameLower.EndsWith(">"))
        {
            if (!Runtime.VmTupleShape.TryGetElements(val, out var tupleElements)) return false;

            var elementTypes = SplitGenericArgs(typeName.Substring(6, typeName.Length - 7));
            if (elementTypes.Length != tupleElements.Length) return false;

            for (var i = 0; i < elementTypes.Length; i++)
            {
                if (!CheckTypeMatchInContext(elementTypes[i], tupleElements[i], sourceFile, definingFile)) return false;
            }

            return true;
        }

        // 7. Function Types (function, function<int>, function<int, string, bool>)
        var typeNameLowerForFunc = typeName.ToLower();
        if (typeNameLowerForFunc == "function" || typeNameLowerForFunc.StartsWith("function<"))
        {
            return CheckFunctionTypeMatch(typeName, val);
        }

        // 8. Basic Types (with implicit numeric conversion: int -> double)
        return typeName.ToLower() switch
        {
            "int" => val is int,
            "double" => val is double or int,  // int can be implicitly converted to double
            "string" => val is string,
            "bool" => val is bool,
            "char" => val is char,
            "array" => val is Array,
            "list" => val is IList,
            "dict" => val is IDictionary or AST.Expression.Value.DictionaryLangValue,  // DictionaryLangValue 也是 dict 类型
            "tuple" => val is Tuple<object?, object?>,
            "null" => val is null,
            "any" => true,
            "object" => true,
            _ => CheckCustomType(typeName, val, sourceFile, definingFile)
        };
    }

    /// <summary>
    /// 普通类实例的可见类型身份匹配。返回 <c>null</c> 表示该类型名不是简单类名，
    /// 或目标是接口/Mixin/内置错误名，交回既有名称匹配路径。
    /// </summary>
    private bool? TryMatchVisibleUserClass(BytecodeObjectInstance instance, string typeName,
        string? sourceFile, BytecodeFile? definingFile)
    {
        // 没有帧文件上下文（如形参类型热路径校验）时无法判断调用方可见名，
        // 保持既有按类名匹配语义；显式类型操作/捕获检查才有可见性作用域。
        if (string.IsNullOrEmpty(sourceFile) && definingFile is null)
        {
            return null;
        }

        var normalized = typeName.TrimEnd('?');
        if (normalized.Length == 0 ||
            normalized is "Exception" or "Old8Exception" or "any" or "object" or "null" ||
            normalized.IndexOfAny(['<', '>', '.', '$', '|', '&']) >= 0)
        {
            return null;
        }

        var visibleFile = ResolveVisibleBytecodeFile(sourceFile, definingFile);
        if (DeclaresInterfaceOrMixin(visibleFile, normalized))
        {
            return null;
        }

        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var moduleFile = _moduleRegistry.GetModule(moduleName)?.BytecodeFile;
            if (moduleFile is not null && DeclaresInterfaceOrMixin(moduleFile, normalized))
            {
                return null;
            }
        }

        var resolvedClass = ResolveVisibleClassForTypeName(normalized, visibleFile);
        if (resolvedClass is null)
        {
            return false;
        }

        if (instance.Metadata is null)
        {
            return instance.ClassName == resolvedClass.Name;
        }

        var classFile = FindClassModule(instance.Metadata)?.BytecodeFile ?? visibleFile;
        foreach (var (metadata, _) in GetClassHierarchyWithFiles(instance.Metadata, classFile))
        {
            if (ReferenceEquals(metadata, resolvedClass))
                return true;
        }

        return false;
    }

    private static bool DeclaresInterfaceOrMixin(BytecodeFile file, string name)
    {
        if (file.Interfaces.Any(item => item.Name == name) ||
            file.Mixins.Any(item => item.Name == name))
        {
            return true;
        }

        // 泛型接口/带泛参的接口不一定写入 file.Interfaces；类的实现列表仍记录接口名。
        foreach (var cls in file.Classes)
        {
            if (cls.ImplementsInterfaces.Contains(name, StringComparer.Ordinal) ||
                cls.Mixins.Contains(name, StringComparer.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 供 null 注解契约判定自定义类型名是否已定义：字节码类/接口/mixin，
    /// 以及运行期已注册的枚举/类型模板全局。未定义的名字不得默认当作可空引用。
    /// </summary>
    private bool IsKnownVmTypeName(string typeName)
    {
        var normalized = NormalizeGenericTypeName(typeName.Trim()).TrimEnd('?');
        foreach (var cls in _bytecodeFile.Classes)
        {
            if (cls.Name == typeName || cls.Name == normalized) return true;
        }

        foreach (var iface in _bytecodeFile.Interfaces)
        {
            if (iface.Name == typeName || iface.Name == normalized) return true;
        }

        foreach (var mixin in _bytecodeFile.Mixins)
        {
            if (mixin.Name == typeName || mixin.Name == normalized) return true;
        }

        // 从模块导入的接口/Mixin/类只登记在模块自己的字节码文件里，不在主文件名表中。
        // `as` 转换失败时要把这些名字识别为「已知类型」才能返回 null，
        // 否则会把原值当作转换结果返回（解释器/IL 为 null）。
        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var moduleFile = _moduleRegistry.GetModule(moduleName)?.BytecodeFile;
            if (moduleFile is null)
                continue;

            foreach (var iface in moduleFile.Interfaces)
            {
                if (iface.Name == typeName || iface.Name == normalized) return true;
            }

            foreach (var mixin in moduleFile.Mixins)
            {
                if (mixin.Name == typeName || mixin.Name == normalized) return true;
            }

            foreach (var cls in moduleFile.Classes)
            {
                if (cls.Name == typeName || cls.Name == normalized) return true;
            }
        }

        return _globals.TryGetValue(typeName, out var slot) &&
               slot.Value is AST.Expression.AnyValues.EnumTemplate or AST.Expression.AnyValues.TypeTemplate;
    }

    /// <summary>
    /// 验证函数参数类型
    /// </summary>
    private void ValidateParameterTypes(FunctionMetadata function, object?[] args, Instruction instruction)
    {
        // 如果没有参数类型信息，跳过检查
        if (function.ParameterTypes == null || function.ParameterTypes.Count == 0)
            return;

        var checkCount = Math.Min(args.Length, function.ParameterTypes.Count);
        var hasGenericMapping = function.GenericTypeMapping is { Count: > 0 };

        for (int i = 0; i < checkCount; i++)
        {
            var expectedType = function.ParameterTypes[i];

            // 如果没有类型注解（空字符串），跳过检查
            if (string.IsNullOrEmpty(expectedType))
                continue;

            var actualValue = args[i];

            // 热路径快速校验：无泛型映射时，常见基础类型可直接判定，避免通用类型解析分支开销。
            if (!hasGenericMapping)
            {
                var fastTypeKind = function.GetFastParameterTypeKind(i);
                if (fastTypeKind != FunctionMetadata.FastParameterTypeKind.Other &&
                    fastTypeKind != FunctionMetadata.FastParameterTypeKind.None)
                {
                    if (!FastTypeMatches(fastTypeKind, actualValue))
                    {
                        var actualType = GetValueTypeName(actualValue);
                        var paramName = i < function.Parameters.Count ? function.Parameters[i] : $"参数{i}";
                        throw new TypeError(
                            GetPosition(instruction),
                            expectedType,
                            actualType,
                            $"参数 '{paramName}' 类型不匹配"
                        );
                    }

                    continue;
                }
            }

            // 如果函数有泛型类型映射，替换泛型类型参数
            var resolvedType = expectedType;
            if (hasGenericMapping)
            {
                // 检查 GenericTypeMapping 中是否包含泛型类型参数（如 Wrapper<T>）
                // 这是编译器的一个 bug，会导致类型解析错误
                // 作为临时变通方案，如果检测到这种情况，跳过类型检查
                bool hasNestedGenericMapping = function.GenericTypeMapping?.Values.Any(v => v?.Contains('<') == true) == true;
                if (hasNestedGenericMapping)
                {
                    // 跳过类型检查，因为编译器生成的 GenericTypeMapping 可能不正确
                    continue;
                }

                resolvedType = ResolveGenericType(expectedType, function.GenericTypeMapping!);
            }

            // 使用 CheckTypeMatch 进行类型检查
            if (!CheckTypeMatch(resolvedType, actualValue))
            {
                var actualType = GetValueTypeName(actualValue);
                var paramName = i < function.Parameters.Count ? function.Parameters[i] : $"参数{i}";
                throw new TypeError(
                    GetPosition(instruction),
                    resolvedType,
                    actualType,
                    $"参数 '{paramName}' 类型不匹配"
                );
            }
        }
    }

    /// <summary>
    /// 在同名重载方法中选出一个与实参匹配的候选：先按实参个数（含默认值补全）过滤，
    /// 再按已注解形参类型打分，精确元数与类型全匹配的优先级最高。
    /// </summary>
    /// <param name="candidates">候选方法（可含其他名字，内部按 <paramref name="methodName"/> 过滤）。</param>
    /// <param name="methodName">目标方法名。</param>
    /// <param name="positionalArgs">位置实参（不含隐式 this）。</param>
    /// <param name="thisOffset">形参列表开头隐式 this 的个数：实例方法 1，静态方法 0。</param>
    /// <param name="namedArgCount">命名实参个数（参与元数判断，不参与位置类型匹配）。</param>
    private MethodMetadata? SelectOverloadedMethod(
        IEnumerable<MethodMetadata> candidates,
        string methodName,
        object?[] positionalArgs,
        int thisOffset,
        int namedArgCount = 0)
    {
        MethodMetadata? best = null;
        var bestScore = int.MinValue;
        foreach (var candidate in candidates)
        {
            if (candidate.Name != methodName)
            {
                continue;
            }

            var score = ScoreOverload(candidate.Function, positionalArgs, thisOffset, namedArgCount);
            if (score > bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best;
    }

    /// <summary>
    /// 计算一个重载候选与实参的匹配得分；返回 -1 表示该候选无法接受这组实参。
    /// </summary>
    private int ScoreOverload(FunctionMetadata function, object?[] positionalArgs, int thisOffset, int namedArgCount)
    {
        var provided = positionalArgs.Length + namedArgCount;
        var declared = Math.Max(0, function.Parameters.Count - thisOffset);
        if (!AcceptsArity(function, provided, thisOffset))
        {
            return -1;
        }

        var paramsIndex = function.ParamsParameterIndex >= 0
            ? function.ParamsParameterIndex - thisOffset
            : -1;

        var score = provided == declared && paramsIndex < 0 ? 4 : 0;
        var checkCount = Math.Min(positionalArgs.Length, declared);
        for (var i = 0; i < checkCount; i++)
        {
            var paramPos = thisOffset + i;
            var expected = paramPos < function.ParameterTypes.Count ? function.ParameterTypes[paramPos] : "";
            if (string.IsNullOrEmpty(expected) || expected is "any" or "object")
            {
                continue;
            }

            // 有类型注解的形参要求实参类型匹配；不匹配则排除该重载，让更合适的候选胜出。
            if (!CheckTypeMatch(expected, positionalArgs[i]))
            {
                return -1;
            }

            score += 2;
        }

        return score;
    }

    /// <summary>
    /// 判断方法的形参列表能否接受给定个数的位置实参（省略的形参须有默认值）。
    /// </summary>
    private static bool AcceptsArity(FunctionMetadata function, int provided, int thisOffset)
    {
        var declared = Math.Max(0, function.Parameters.Count - thisOffset);
        if (function.ParamsParameterIndex >= 0)
        {
            return provided >= function.ParamsParameterIndex - thisOffset;
        }

        if (provided > declared)
        {
            return false;
        }

        for (var i = provided; i < declared; i++)
        {
            var paramPos = thisOffset + i;
            if (paramPos >= function.DefaultValues.Count || function.DefaultValues[paramPos] == null)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 统计同名方法中能接受给定实参个数的重载数量，用于判断方法调用内联缓存是否安全
    /// （同名同元数的多个重载不能只按类名与元数缓存）。
    /// </summary>
    private int CountAcceptingOverloads(ClassMetadata? classMetadata, string methodName, int providedArgCount,
        int thisOffset)
    {
        var count = 0;
        var visited = new HashSet<ClassMetadata>();
        var current = classMetadata;
        while (current != null && visited.Add(current))
        {
            foreach (var method in current.Methods)
            {
                if (method.Name == methodName && AcceptsArity(method.Function, providedArgCount, thisOffset))
                {
                    count++;
                }
            }

            current = string.IsNullOrEmpty(current.BaseClassName)
                ? null
                : _bytecodeFile.Classes.FirstOrDefault(c => c.Name == current.BaseClassName);
        }

        return count;
    }

    /// <summary>
    /// 方法调用内联缓存命中时的模块有效性校验：缓存条目的定义模块必须仍是当前已加载模块。
    /// 模块重载/卸载后旧条目立即失效，回到完整解析。
    /// </summary>
    private MethodCallInlineCache.Entry? LookupMethodCallInlineCache(
        MethodCallInlineCache cache,
        ClassMetadata classMetadata)
    {
        var entry = cache.Lookup(classMetadata, _globalsOwnerId);
        if (entry is null)
        {
            return null;
        }

        if (entry.DefiningModule is { } definingModule &&
            !ReferenceEquals(_moduleRegistry.GetModule(definingModule.Name), definingModule))
        {
            return null;
        }

        return entry;
    }

    /// <summary>
    /// 判断一条已完整解析的实例方法调用能否安全回填方法内联缓存。
    /// 必须同时满足：
    /// 1. 目标方法是公开、固定位置参数、无默认值、无泛型、同步且非装饰器/非闭包环境的方法；
    /// 2. 沿接收者类继承链、按现有解析顺序能找到的目标是唯一的：同签名覆盖会折叠为同一目标，
    ///    出现真实重载、不同签名、非公开候选、Mixin、跨模块继承或定义模块不一致时一律返回 false；
    /// 3. 调用点无命名参数（仅由调用方在 operands.Length == 2 时调用本方法保证）。
    /// </summary>
    private bool TryGetUniqueMethodCacheTarget(
        ClassMetadata receiverMetadata,
        BytecodeFile receiverClassFile,
        BytecodeFile resolvedMethodFile,
        string methodName,
        MethodMetadata resolvedMethod,
        int providedArgCount,
        int argCountIncludingReceiver,
        out ClassMetadata? declaringClass,
        out LoadedModule? definingModule)
    {
        declaringClass = null;
        definingModule = null;

        if (receiverMetadata.IsInterface || receiverMetadata.IsMixin || receiverMetadata.IsUnion ||
            receiverMetadata.Mixins.Count > 0)
        {
            return false;
        }

        var resolvedFunction = resolvedMethod.Function;
        if (!HasEligibleFixedMethodShape(resolvedMethod, resolvedFunction) ||
            resolvedFunction.Parameters.Count != argCountIncludingReceiver ||
            !HasNoDeclaredDefaults(resolvedFunction) ||
            !resolvedFunction.TryGetPositionalFastCallTypeKinds(argCountIncludingReceiver, out _))
        {
            return false;
        }

        if (!ReferenceEquals(resolvedMethodFile, receiverClassFile))
        {
            return false;
        }

        ClassMetadata? firstAcceptingClass = null;
        ClassMetadata? resolvedDeclaringClass = null;
        foreach (var (candidateClass, candidateFile) in GetClassHierarchyWithFiles(receiverMetadata, receiverClassFile))
        {
            // 跨模块/跨字节码文件的继承链解析走原路径，避免同名跨模块绑定变化影响缓存。
            if (!ReferenceEquals(candidateFile, receiverClassFile))
            {
                return false;
            }

            if (candidateClass.Mixins.Count > 0 ||
                candidateClass.IsUnion ||
                candidateClass.GenericTypeMapping is { Count: > 0 })
            {
                return false;
            }

            int acceptingCountInClass = 0;
            foreach (var candidateMethod in candidateClass.Methods)
            {
                if (candidateMethod.Name != methodName ||
                    !AcceptsArity(candidateMethod.Function, providedArgCount, 1))
                {
                    continue;
                }

                acceptingCountInClass++;
                if (!HasEligibleFixedMethodShape(candidateMethod, resolvedFunction) ||
                    !HasSameFixedSignature(candidateMethod.Function, resolvedFunction, 1))
                {
                    return false;
                }
            }

            if (acceptingCountInClass > 1)
            {
                return false;
            }

            if (acceptingCountInClass == 1)
            {
                firstAcceptingClass ??= candidateClass;
                if (candidateClass.Methods.Contains(resolvedMethod))
                {
                    resolvedDeclaringClass = candidateClass;
                }
            }
            else if (candidateClass.Methods.Contains(resolvedMethod))
            {
                // 完整解析得到的方法必须本身可接受当前实参数量。
                return false;
            }
        }

        if (resolvedDeclaringClass is null || !ReferenceEquals(firstAcceptingClass, resolvedDeclaringClass))
        {
            return false;
        }

        if (!ReferenceEquals(receiverClassFile, _bytecodeFile))
        {
            LoadedModule? module = null;
            foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
            {
                var candidateModule = _moduleRegistry.GetModule(moduleName);
                if (candidateModule is not null &&
                    ReferenceEquals(candidateModule.BytecodeFile, receiverClassFile))
                {
                    module = candidateModule;
                    break;
                }
            }

            if (module is null)
            {
                return false;
            }

            definingModule = module;
        }

        declaringClass = resolvedDeclaringClass;
        return true;
    }

    private static bool HasEligibleFixedMethodShape(MethodMetadata method, FunctionMetadata function)
    {
        if (method.AccessModifier != AccessModifier.Public || method.IsStatic || method.IsAbstract)
        {
            return false;
        }

        if (function.IsAsync || function.IsGenerator || function.IsDecorated ||
            function.NeedsClosureEnvironment)
        {
            return false;
        }

        if (function.ParamsParameterIndex >= 0 ||
            function.GenericTypeMapping is { Count: > 0 })
        {
            return false;
        }

        return HasNoDeclaredDefaults(function);
    }

    private static bool HasNoDeclaredDefaults(FunctionMetadata function)
    {
        if (function.DefaultValues.Count == 0)
        {
            return true;
        }

        foreach (var defaultValue in function.DefaultValues)
        {
            if (defaultValue is not null)
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasSameFixedSignature(
        FunctionMetadata candidate,
        FunctionMetadata target,
        int thisOffset)
    {
        if (candidate.Parameters.Count != target.Parameters.Count ||
            candidate.ParamsParameterIndex >= 0 ||
            target.ParamsParameterIndex >= 0)
        {
            return false;
        }

        for (int i = thisOffset; i < target.Parameters.Count; i++)
        {
            string candidateType = i < candidate.ParameterTypes.Count
                ? candidate.ParameterTypes[i] ?? ""
                : "";
            string targetType = i < target.ParameterTypes.Count
                ? target.ParameterTypes[i] ?? ""
                : "";
            if (!string.Equals(candidateType, targetType, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool FastTypeMatches(FunctionMetadata.FastParameterTypeKind kind, VmValue value)
    {
        return kind switch
        {
            FunctionMetadata.FastParameterTypeKind.Int => value.Kind == VmValueKind.Int,
            FunctionMetadata.FastParameterTypeKind.Double => value.Kind is VmValueKind.Double or VmValueKind.Int,
            // string 是引用类型：null 按 G1 契约放行（与 CheckTypeMatch 一致）。
            FunctionMetadata.FastParameterTypeKind.String =>
                value.Kind == VmValueKind.Null ||
                (value.Kind == VmValueKind.Object &&
                 value.ObjectRef is null or string or AST.Expression.Value.NullLangValue),
            FunctionMetadata.FastParameterTypeKind.Bool => value.Kind == VmValueKind.Bool,
            FunctionMetadata.FastParameterTypeKind.Char => value.Kind == VmValueKind.Char,
            FunctionMetadata.FastParameterTypeKind.Any => true,
            FunctionMetadata.FastParameterTypeKind.Object => true,
            _ => false
        };
    }

    private static bool FastTypeMatches(FunctionMetadata.FastParameterTypeKind kind, object? value)
    {
        return kind switch
        {
            FunctionMetadata.FastParameterTypeKind.Int => value is int,
            FunctionMetadata.FastParameterTypeKind.Double => value is double or int,
            // string 是引用类型：null 按 G1 契约放行（与 CheckTypeMatch 一致）。
            FunctionMetadata.FastParameterTypeKind.String =>
                value is null or string or AST.Expression.Value.NullLangValue,
            FunctionMetadata.FastParameterTypeKind.Bool => value is bool,
            FunctionMetadata.FastParameterTypeKind.Char => value is char,
            FunctionMetadata.FastParameterTypeKind.Any => true,
            FunctionMetadata.FastParameterTypeKind.Object => true,
            _ => false
        };
    }

    /// <summary>
    /// 解析泛型类型，将类型参数替换为实际类型
    /// 例如：T? -> int?，List<T> -> List<int>，Wrapper$T -> Wrapper$int
    /// </summary>
    private string ResolveGenericType(string typePattern, Dictionary<string, string> typeMapping)
    {
        // 处理可空类型：T? -> int?
        if (typePattern.EndsWith("?"))
        {
            var baseType = typePattern.Substring(0, typePattern.Length - 1);
            var resolvedBase = ResolveGenericType(baseType, typeMapping);
            return resolvedBase + "?";
        }

        // 处理泛型类型：List<T> -> List<int>
        var genericStart = typePattern.IndexOf('<');
        if (genericStart != -1)
        {
            var genericEnd = typePattern.LastIndexOf('>');
            if (genericEnd != -1)
            {
                var baseName = typePattern.Substring(0, genericStart);
                var genericArgs = typePattern.Substring(genericStart + 1, genericEnd - genericStart - 1);
                var argList = SplitGenericArgs(genericArgs);
                var resolvedArgs = argList.Select(arg => ResolveGenericType(arg, typeMapping)).ToArray();
                return $"{baseName}<{string.Join(", ", resolvedArgs)}>";
            }
        }

        // 处理特化类型：Wrapper$T -> Wrapper$int，Wrapper$Wrapper<T> -> Wrapper$Wrapper<int>
        var dollarIndex = typePattern.IndexOf('$');
        if (dollarIndex != -1)
        {
            var baseName = typePattern.Substring(0, dollarIndex);
            var typeArgs = typePattern.Substring(dollarIndex + 1);

            // 分割类型参数（使用下划线分隔，但要考虑嵌套的 <> 括号）
            var typeArgList = SplitSpecializedTypeArgs(typeArgs);
            var resolvedArgs = typeArgList.Select(arg => ResolveGenericType(arg.Trim(), typeMapping)).ToArray();

            return $"{baseName}${string.Join("_", resolvedArgs)}";
        }

        // 处理联合类型：T | null -> int | null
        if (ContainsTopLevelChar(typePattern, '|'))
        {
            var types = SplitTopLevel(typePattern, '|');
            var resolvedTypes = types.Select(t => ResolveGenericType(t, typeMapping)).ToArray();
            return string.Join(" | ", resolvedTypes);
        }

        // 处理交叉类型：T & U -> int & string
        if (ContainsTopLevelChar(typePattern, '&'))
        {
            var types = SplitTopLevel(typePattern, '&');
            var resolvedTypes = types.Select(t => ResolveGenericType(t, typeMapping)).ToArray();
            return string.Join(" & ", resolvedTypes);
        }

        // 简单类型参数替换：T -> int
        if (typeMapping.TryGetValue(typePattern.Trim(), out var mappedType))
        {
            return mappedType;
        }

        // 不是泛型类型参数，返回原类型
        return typePattern;
    }

    /// <summary>
    /// 把基本类型的 <see cref="Old8Lang.AST.Expression.LangValueType"/> 包装拆成底层 CLR 值。
    /// </summary>
    /// <remarks>
    /// 只拆基本类型与 null：<c>VoidLangValue</c> 表示「没有值」，
    /// 集合/类实例等包装不在此处理，保持原有判定路径。
    /// </remarks>
    private static object? UnwrapValueWrapper(object? val)
    {
        return val switch
        {
            AST.Expression.Value.IntLangValue i => i.Value,
            AST.Expression.Value.DoubleLangValue d => d.Value,
            AST.Expression.Value.StringLangValue s => s.Value,
            AST.Expression.Value.BoolLangValue b => b.Value,
            AST.Expression.Value.CharLangValue c => c.Value,
            AST.Expression.Value.NullLangValue => null,
            _ => val
        };
    }

    /// <summary>
    /// 获取类型化值的类型名称（零装箱处理基础类型）
    /// </summary>
    private string GetValueTypeName(VmValue value)
    {
        return value.Kind switch
        {
            VmValueKind.Null => "null",
            VmValueKind.Int => "int",
            VmValueKind.Double => "double",
            VmValueKind.Bool => "bool",
            VmValueKind.Char => "char",
            VmValueKind.Long => "Int64",
            VmValueKind.Object => GetValueTypeName(value.ObjectRef),
            VmValueKind.UpValue => GetValueTypeName(value.AsUpValue.Value),
            _ => GetValueTypeName(value.ToObject())
        };
    }

    /// <summary>
    /// 获取值的类型名称
    /// </summary>
    private string GetValueTypeName(object? value)
    {
        if (value == null) return "null";

        return value switch
        {
            int => "int",
            double => "double",
            string => "string",
            bool => "bool",
            char => "char",
            Array => "array",
            IList => "list",
            IDictionary => "dict",
            FunctionMetadata func => GetFunctionTypeString(func),
            ClosureValue closure => GetFunctionTypeString(closure.Function),
            BytecodeObjectInstance instance => instance.ClassName,
            // 包成 LangValueType 的值（异步结果、生成器 yield 等）用语言类型名，
            // 免得报错里出现 IntLangValue / ListLangValue 这类实现名。
            LangValueType langValue => langValue.TypeToString(),
            _ => DescribeValueType(value)
        };
    }

    /// <summary>
    /// 获取函数的完整类型字符串
    /// 格式: function<param1, param2, ..., returnType>
    /// 规则: 最后一个泛型参数是返回值类型，前面的都是参数类型
    /// </summary>
    private string GetFunctionTypeString(FunctionMetadata func)
    {
        // 如果没有返回类型注解，返回基本 function 类型
        if (string.IsNullOrEmpty(func.ReturnType))
        {
            return "function";
        }

        var typeParams = new List<string>();

        // 添加参数类型
        if (func.ParameterTypes is { Count: > 0 })
        {
            foreach (var paramType in func.ParameterTypes)
            {
                if (string.IsNullOrEmpty(paramType))
                {
                    // 如果参数没有类型注解，返回基本 function 类型
                    return "function";
                }
                typeParams.Add(paramType);
            }
        }

        // 添加返回类型
        typeParams.Add(func.ReturnType);

        // 如果只有返回类型（无参数函数），格式为 function<returnType>
        // 如果有参数，格式为 function<param1, param2, ..., returnType>
        return $"function<{string.Join(", ", typeParams)}>";
    }

    /// <summary>
    /// 检查函数类型匹配
    /// 规则：
    /// - 基本 function 类型兼容任何函数类型
    /// - 泛型函数类型 function<...> 需要检查参数数量和类型匹配
    /// - 最后一个泛型参数是返回类型，前面的是参数类型
    /// </summary>
    private bool CheckFunctionTypeMatch(string expectedType, object? val)
    {
        // 值必须是函数类型
        if (val is not FunctionMetadata && val is not ClosureValue)
        {
            return false;
        }

        // 获取实际的函数元数据
        var func = val is ClosureValue closure ? closure.Function : (FunctionMetadata)val;

        // 如果期望类型是基本 function（无泛型参数），兼容任何函数
        if (!expectedType.Contains('<'))
        {
            return true;
        }

        // 获取实际函数的类型字符串
        var actualType = GetFunctionTypeString(func);

        // 如果实际类型是基本 function（无泛型参数），在宽松模式下允许
        // 因为实际函数可能没有完整的类型注解
        if (!actualType.Contains('<'))
        {
            return true;
        }

        // 解析期望类型的泛型参数
        var expectedParams = ParseFunctionTypeParams(expectedType);
        var actualParams = ParseFunctionTypeParams(actualType);

        if (expectedParams == null || actualParams == null)
        {
            return false;
        }

        // 检查参数数量是否匹配
        if (expectedParams.Length != actualParams.Length)
        {
            return false;
        }

        // 检查每个类型参数是否兼容
        for (int i = 0; i < expectedParams.Length; i++)
        {
            var expectedParam = expectedParams[i].Trim();
            var actualParam = actualParams[i].Trim();

            // 比较类型名称是否相同（忽略大小写）
            if (!AreTypeNamesCompatible(expectedParam, actualParam))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 检查两个类型名称是否兼容
    /// </summary>
    private bool AreTypeNamesCompatible(string expectedType, string actualType)
    {
        // 完全匹配（忽略大小写）
        if (expectedType.Equals(actualType, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // any 类型兼容任何类型
        if (expectedType.Equals("any", StringComparison.OrdinalIgnoreCase) ||
            expectedType.Equals("object", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // int 可以隐式转换为 double
        if (expectedType.Equals("double", StringComparison.OrdinalIgnoreCase) &&
            actualType.Equals("int", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 处理可空类型
        if (expectedType.EndsWith("?"))
        {
            var baseExpected = expectedType.Substring(0, expectedType.Length - 1);
            if (actualType.Equals("null", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            return AreTypeNamesCompatible(baseExpected, actualType);
        }

        // 处理泛型类型（递归检查）
        if (expectedType.Contains('<') && actualType.Contains('<'))
        {
            var expectedBase = expectedType.Substring(0, expectedType.IndexOf('<'));
            var actualBase = actualType.Substring(0, actualType.IndexOf('<'));

            if (!expectedBase.Equals(actualBase, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var expectedArgs = ParseFunctionTypeParams(expectedType);
            var actualArgs = ParseFunctionTypeParams(actualType);

            if (expectedArgs == null || actualArgs == null || expectedArgs.Length != actualArgs.Length)
            {
                return false;
            }

            for (int i = 0; i < expectedArgs.Length; i++)
            {
                if (!AreTypeNamesCompatible(expectedArgs[i].Trim(), actualArgs[i].Trim()))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// 解析函数类型的泛型参数
    /// 例如: "function<int, string, bool>" -> ["int", "string", "bool"]
    /// </summary>
    private string[]? ParseFunctionTypeParams(string functionType)
    {
        var genericStart = functionType.IndexOf('<');
        if (genericStart < 0)
        {
            return null;
        }

        var genericEnd = FindMatchingBracket(functionType, genericStart);
        if (genericEnd < 0)
        {
            return null;
        }

        var paramsPart = functionType.Substring(genericStart + 1, genericEnd - genericStart - 1);
        return SplitGenericArgs(paramsPart);
    }

    /// <summary>
    /// 查找匹配的右尖括号
    /// </summary>
    private int FindMatchingBracket(string text, int startIndex)
    {
        int depth = 0;
        for (int i = startIndex; i < text.Length; i++)
        {
            if (text[i] == '<') depth++;
            else if (text[i] == '>') depth--;
            if (depth == 0) return i;
        }
        return -1;
    }

    private string[] SplitGenericArgs(string args)
    {
        var result = new List<string>();
        int depth = 0;
        int start = 0;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == '<') depth++;
            else if (args[i] == '>') depth--;
            else if (args[i] == ',' && depth == 0)
            {
                result.Add(args.Substring(start, i - start));
                start = i + 1;
            }
        }

        result.Add(args.Substring(start));
        return result.ToArray();
    }

    /// <summary>
    /// 分割特化类型参数（使用下划线分隔，但要考虑嵌套的 <> 括号）
    /// 例如：Wrapper<T>_int -> ["Wrapper<T>", "int"]
    /// </summary>
    private string[] SplitSpecializedTypeArgs(string args)
    {
        var result = new List<string>();
        int depth = 0;
        int start = 0;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == '<') depth++;
            else if (args[i] == '>') depth--;
            else if (args[i] == '_' && depth == 0)
            {
                result.Add(args.Substring(start, i - start));
                start = i + 1;
            }
        }

        result.Add(args.Substring(start));
        return result.ToArray();
    }

    /// <summary>
    /// 检查字符串中是否包含顶层的指定字符（不在尖括号内）
    /// </summary>
    private bool ContainsTopLevelChar(string str, char c)
    {
        int depth = 0;
        foreach (var ch in str)
        {
            if (ch == '<') depth++;
            else if (ch == '>') depth--;
            else if (ch == c && depth == 0) return true;
        }
        return false;
    }

    /// <summary>
    /// 按顶层的指定字符分割字符串（不分割尖括号内的字符）
    /// </summary>
    private string[] SplitTopLevel(string str, char separator)
    {
        var result = new List<string>();
        int depth = 0;
        int start = 0;
        for (int i = 0; i < str.Length; i++)
        {
            if (str[i] == '<') depth++;
            else if (str[i] == '>') depth--;
            else if (str[i] == separator && depth == 0)
            {
                result.Add(str.Substring(start, i - start).Trim());
                start = i + 1;
            }
        }
        result.Add(str.Substring(start).Trim());
        return result.ToArray();
    }

    private bool CheckCustomType(string typeName, object? val, string? sourceFile = null,
        BytecodeFile? definingFile = null)
    {
        // 类型化 catch：catch 块按语言错误类型名匹配（如 catch (ZeroDivisionError e)），
        // 与解释器的 IsMatch 一致，按异常类型自身的继承链比较。
        if (val is AST.Expression.Intermediates.ErrorLangValue errorValue)
        {
            val = errorValue.Exception;
        }

        if (val is Old8Exception languageError)
        {
            var normalizedErrorType = typeName.TrimEnd('?');
            for (var t = languageError.GetType(); t is not null; t = t.BaseType)
            {
                if (t.Name == normalizedErrorType || t.FullName == normalizedErrorType)
                    return true;
            }

            return false;
        }

        if (val is BytecodeObjectInstance instance)
        {
            var visibleClassMatch = TryMatchVisibleUserClass(instance, typeName, sourceFile, definingFile);
            if (visibleClassMatch.HasValue)
                return visibleClassMatch.Value;

            // 规范化类型名称：去掉可空标记进行比较
            // 例如：Container$int? 和 Container$int 应该匹配
            var normalizedTypeName = typeName.TrimEnd('?');
            var normalizedInstanceName = instance.ClassName.TrimEnd('?');

            // 直接比较类名（忽略可空标记）
            if (normalizedInstanceName == normalizedTypeName) return true;

            // 预计算的可赋值类型集合（类自身、父类链、实现的接口、递归父 Mixin）。
            // CheckTypeMatch(VmValue) 已经走这条快路径，参数校验走 object 重载时也必须一致，
            // 否则父 Mixin 的方法、父接口的默认方法都拿不到 this（误报「期望 Mixin，但得到类」）。
            if (instance.Layout is { } layout &&
                (layout.IsAssignableTo(normalizedTypeName) || layout.IsAssignableTo(typeName)))
            {
                return true;
            }

            // 处理泛型类型：将 ClassName<T1, T2> 格式转换为 ClassName$T1_T2 格式进行比较
            var normalizedGenericTypeName = NormalizeGenericTypeName(typeName).TrimEnd('?');
            var normalizedGenericInstanceName = NormalizeGenericTypeName(instance.ClassName).TrimEnd('?');
            if (normalizedGenericInstanceName == normalizedGenericTypeName) return true;

            // Check inheritance
            var classMetadata = instance.Metadata ?? _bytecodeFile.Classes
                .FirstOrDefault(m => m.Name == instance.ClassName || m.Name == normalizedInstanceName);
            if (classMetadata == null)
                return false;

            var classFile = FindClassModule(classMetadata)?.BytecodeFile ?? _bytecodeFile;
            foreach (var metadata in GetClassHierarchy(classMetadata, classFile))
            {
                var metadataName = metadata.Name.TrimEnd('?');
                if (metadataName == normalizedTypeName) return true;
                if (metadataName == normalizedGenericTypeName) return true;
                if (metadata.InterfaceNames.Contains(typeName)) return true; // Check interfaces
                if (metadata.Mixins.Contains(typeName)) return true; // Check mixins
                if (metadata.BaseClassName != null && metadata.BaseClassName.TrimEnd('?') == normalizedTypeName) return true;
            }
        }

        // 检查枚举类型
        if (val is AST.Expression.Value.EnumLangValue enumValue)
        {
            return enumValue.EnumTypeName == typeName;
        }

        return false;
    }

    /// <summary>
    /// 将泛型类型名称从 ClassName<T1, T2> 格式转换为 ClassName$T1_T2 格式
    /// </summary>
    private string NormalizeGenericTypeName(string typeName)
    {
        if (!typeName.Contains('<'))
            return typeName;

        var genericStart = typeName.IndexOf('<');
        var genericEnd = typeName.LastIndexOf('>');

        if (genericStart > 0 && genericEnd > genericStart)
        {
            var baseName = typeName.Substring(0, genericStart);
            var typeArgs = typeName.Substring(genericStart + 1, genericEnd - genericStart - 1);

            // 分割类型参数（考虑嵌套泛型）
            var typeArgList = SplitGenericArgs(typeArgs);
            var normalizedTypeArgs = typeArgList.Select(arg => NormalizeGenericTypeName(arg.Trim())).ToArray();

            return $"{baseName}${string.Join("_", normalizedTypeArgs)}";
        }

        return typeName;
    }

    private List<object?> ConvertToList(object? value)
    {
        if (value == null) return [];
        if (value is List<object?> list) return list;
        if (value is IEnumerable enumerable and not string)
        {
            return enumerable.Cast<object?>().ToList();
        }

        return [value];
    }

    private object?[] ConvertToArray(object? value)
    {
        if (value == null) return [];
        if (value is object?[] arr) return arr;
        if (value is List<object?> listObj) return listObj.ToArray();
        return value is IEnumerable enumerable and not string ? enumerable.Cast<object?>().ToArray() : ([value]);
    }
}
