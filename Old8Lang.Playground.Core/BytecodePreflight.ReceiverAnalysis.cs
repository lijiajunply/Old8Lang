using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Runtime;

namespace Old8Lang.Playground.Core;

internal sealed partial class BytecodePreflight
{
    private void EnsureControlFlow(FunctionMetadata function)
    {
        if (_successors.ContainsKey(function)) return;
        var count = function.Instructions.Count;
        var normal = Enumerable.Range(0, count).Select(_ => new HashSet<int>()).ToArray();
        var except = Enumerable.Range(0, count).Select(_ => new HashSet<int>()).ToArray();
        var combined = Enumerable.Range(0, count).Select(_ => new HashSet<int>()).ToArray();

        void AddEdge(HashSet<int>[] bucket, int from, int target)
        {
            if ((uint)target >= (uint)count) return;
            bucket[from].Add(target);
            combined[from].Add(target);
        }

        for (var i = 0; i < count; i++)
        {
            var instruction = function.Instructions[i];
            switch (instruction.OpCode)
            {
                case OpCode.Jump:
                    if (instruction.Operand is int jumpTarget) AddEdge(normal, i, jumpTarget);
                    break;
                case OpCode.JumpIfFalse or OpCode.JumpIfTrue or OpCode.JumpIfFalseStrict
                    or >= OpCode.BranchIfNotEqual and <= OpCode.BranchIfLess:
                    if (instruction.Operand is int branchTarget) AddEdge(normal, i, branchTarget);
                    AddEdge(normal, i, i + 1);
                    break;
                case OpCode.Return or OpCode.ReturnVoid or OpCode.Throw or OpCode.ThrowError
                    or OpCode.Break or OpCode.Continue:
                    break;
                default:
                    AddEdge(normal, i, i + 1);
                    break;
            }
        }

        foreach (var entry in function.ExceptionTable)
        {
            int[] handlers = [.. new[] { entry.CatchStart, entry.FinallyStart }.Where(h => (uint)h < (uint)count).Distinct()];
            if (handlers.Length == 0) continue;
            foreach (var (start, end) in new[] { (entry.TryStart, entry.TryEnd), (entry.CatchStart, entry.CatchEnd), (entry.FinallyStart, entry.FinallyEnd) })
                for (var i = Math.Max(0, start); i < Math.Min(end, count); i++)
                    foreach (var handler in handlers) AddEdge(except, i, handler);
        }

        _normalSuccessors[function] = [.. normal.Select(set => set.ToArray())];
        _exceptionSuccessors[function] = [.. except.Select(set => set.ToArray())];
        _successors[function] = [.. combined.Select(set => set.ToArray())];
    }

    // 保守的前向接收者类型分析：只证明确定来源；分支不一致、跨函数改写、捕获或栈深度不明一律降级为 Unknown。
    private void AnalyzeReceivers()
    {
        var firstWriter = new Dictionary<string, FunctionMetadata>(StringComparer.Ordinal);
        foreach (var function in _bytecode.Functions)
            foreach (var instruction in function.Instructions)
            {
                if (instruction.OpCode == OpCode.StoreGlobal && instruction.Operand is string stored)
                {
                    _writtenGlobals.Add(stored);
                    if (firstWriter.TryGetValue(stored, out var existing))
                    {
                        if (!ReferenceEquals(existing, function)) _multiFunctionGlobals.Add(stored);
                    }
                    else firstWriter[stored] = function;
                }
                else if (instruction.OpCode == OpCode.DeleteGlobal && instruction.Operand is string deleted)
                    _deletedGlobals.Add(deleted);
            }

        foreach (var className in _classByName.Keys)
            if (!_nonClassDeclaredGlobals.Contains(className) && !_allCapturedNames.Contains(className) &&
                !_writtenGlobals.Contains(className) && !_deletedGlobals.Contains(className))
                _staticClassGlobals.Add(className);

        foreach (var function in _bytecode.Functions) AnalyzeFunctionReceivers(function);
    }

    private void AnalyzeFunctionReceivers(FunctionMetadata function)
    {
        var count = function.Instructions.Count;
        if (count == 0) { _entryStacks[function] = []; return; }

        EnsureControlFlow(function);
        var normalSuccessors = _normalSuccessors[function];
        var exceptionSuccessors = _exceptionSuccessors[function];
        var localCount = ComputeLocalSlotCount(function);
        var isEntryPoint = ReferenceEquals(function, _bytecode.GetEntryPoint());
        var hasMakeClosure = function.Instructions.Any(instruction => instruction.OpCode == OpCode.MakeClosure);
        var finallies = SummarizeFinallies(function);

        var entryStates = new AbstractState?[count];
        var worklist = new Queue<int>();
        var initialLocals = new ReceiverType[localCount];
        for (var i = 0; i < function.Parameters.Count && i < initialLocals.Length; i++)
        {
            var typeName = i < function.ParameterTypes.Count ? function.ParameterTypes[i] : string.Empty;
            initialLocals[i] = ClassifyParameterType(typeName);
        }
        entryStates[0] = new AbstractState(AbstractStack.EmptyExact.Clone(), initialLocals, new(StringComparer.Ordinal));
        worklist.Enqueue(0);

        var maxSteps = Math.Max(1024, count * 32);
        for (var steps = 0; worklist.Count > 0;)
        {
            if (++steps > maxSteps) { _entryStacks[function] = new AbstractStack?[count]; return; }

            var index = worklist.Dequeue();
            var entry = entryStates[index]!;
            if (exceptionSuccessors[index].Length > 0)
            {
                var exceptionState = entry.ForExceptionEdge(!isEntryPoint, _multiFunctionGlobals);
                foreach (var target in exceptionSuccessors[index])
                {
                    var incoming = exceptionState;
                    if (FinalliesBeforeHandler(function, finallies, index, target) is { Count: > 0 } unwound)
                    {
                        incoming = exceptionState.Clone();
                        ApplyFinallies(unwound, function, incoming, isEntryPoint, hasMakeClosure);
                    }

                    MergeState(entryStates, target, incoming, worklist);
                }
            }

            if (normalSuccessors[index].Length == 0) continue;
            var after = entry.Clone();
            StepInstruction(function, function.Instructions[index], after, isEntryPoint, hasMakeClosure);
            if (FinalliesLeftByJump(function, finallies, index) is { Count: > 0 } crossed)
            {
                after.Stack.ResetUnknown();
                ApplyFinallies(crossed, function, after, isEntryPoint, hasMakeClosure);
            }

            foreach (var target in normalSuccessors[index]) MergeState(entryStates, target, after, worklist);
        }

        _entryStacks[function] = [.. entryStates.Select(state => state?.Stack)];
    }

    private static void MergeState(AbstractState?[] entryStates, int target, AbstractState incoming, Queue<int> worklist)
    {
        if (entryStates[target] is null) { entryStates[target] = incoming.Clone(); worklist.Enqueue(target); return; }
        var merged = AbstractState.Meet(entryStates[target]!, incoming);
        if (!merged.StructurallyEquals(entryStates[target]!)) { entryStates[target] = merged; worklist.Enqueue(target); }
    }

    private static int ComputeLocalSlotCount(FunctionMetadata function)
    {
        var maxSlots = Math.Max(function.LocalCount, function.Parameters.Count);
        foreach (var instruction in function.Instructions)
        {
            if (instruction.OpCode is OpCode.LoadLocal or OpCode.StoreLocal or OpCode.DeleteLocal or OpCode.IncLocal or OpCode.DecLocal &&
                instruction.Operand is int slot && slot >= 0)
                maxSlots = Math.Max(maxSlots, slot + 1);
            else if (instruction.OpCode is OpCode.LoadLocalAddStore or OpCode.AddLocalConstStore &&
                     instruction.Operand is int packed)
                maxSlots = Math.Max(maxSlots, ((packed >> 16) & 0xFFFF) + 1);
        }

        return maxSlots;
    }

    private void StepInstruction(FunctionMetadata function, Instruction instruction, AbstractState state, bool isEntryPoint, bool hasMakeClosure)
    {
        var stack = state.Stack;
        var operand = instruction.Operand;
        var runsUserCode = MayRunUserCode(function, instruction, state);
        switch (instruction.OpCode)
        {
            case OpCode.Nop or OpCode.RefreshLocalBinding or OpCode.Jump or OpCode.TryBegin or OpCode.TryEnd
                or OpCode.CatchBegin or OpCode.CatchEnd or OpCode.FinallyBegin or OpCode.FinallyEnd
                or OpCode.UsingBegin or OpCode.UsingEnd or OpCode.ExecuteDefers or OpCode.DebugPrint
                or OpCode.Breakpoint or OpCode.CoverageHit or OpCode.AssertType or OpCode.EnsureNotDeleted
                or OpCode.MarkAnnotationCleared or OpCode.MarkAnnotationActive or OpCode.DefineEnum
                or OpCode.DefineInterface or OpCode.DefineMixin or OpCode.ApplyMixin or OpCode.CheckInterface
                or OpCode.LoadModule or OpCode.ImportSymbol or OpCode.ImportSymbolAs or OpCode.ImportAll
                or OpCode.ExportSymbol or OpCode.Defer:
                break;
            case OpCode.LoadConst: stack.Push(ClassifyConstant(operand)); break;
            case OpCode.LoadNull: stack.Push(ReceiverType.BuiltIn("null")); break;
            case OpCode.LoadTrue or OpCode.LoadFalse or OpCode.LoadAnnotationCleared: stack.Push(ReceiverType.BuiltIn("bool")); break;
            case OpCode.LoadThis or OpCode.LoadSuper:
                stack.Push(_methodOwnerClass.TryGetValue(function, out var ownerClass) ? ReceiverType.This(ownerClass.Name) : ReceiverType.Unknown);
                break;
            case OpCode.NewObject:
                stack.Push(operand is string className && _classByName.ContainsKey(className) ? ReceiverType.Instance(className) : ReceiverType.Unknown);
                break;
            case OpCode.LoadLocal:
                stack.Push(operand is int loadSlot && (uint)loadSlot < (uint)state.Locals.Length ? state.Locals[loadSlot] : ReceiverType.Unknown);
                break;
            case OpCode.StoreLocal:
                var localValue = stack.Peek(0);
                stack.Pop(1);
                if (operand is int storeSlot && (uint)storeSlot < (uint)state.Locals.Length)
                    state.Locals[storeSlot] = function.LocalVariableNames.TryGetValue(storeSlot, out var localName) && _allCapturedNames.Contains(localName)
                        ? ReceiverType.Unknown : localValue;
                break;
            case OpCode.DeleteLocal or OpCode.IncLocal or OpCode.DecLocal:
                if (operand is int mutatedSlot && (uint)mutatedSlot < (uint)state.Locals.Length) state.Locals[mutatedSlot] = ReceiverType.Unknown;
                break;
            case OpCode.LoadLocalAddStore or OpCode.AddLocalConstStore:
                if (operand is int packed && (uint)((packed >> 16) & 0xFFFF) < (uint)state.Locals.Length)
                    state.Locals[(packed >> 16) & 0xFFFF] = ReceiverType.Unknown;
                break;
            case OpCode.LoadGlobal:
                stack.Push(operand is string globalName
                    ? state.Globals.TryGetValue(globalName, out var tracked) ? tracked
                        : _staticClassGlobals.Contains(globalName) ? ReceiverType.Static(globalName) : ReceiverType.Unknown
                    : ReceiverType.Unknown);
                break;
            case OpCode.StoreGlobal:
                var globalValue = stack.Peek(0);
                stack.Pop(1);
                if (operand is string storedGlobal)
                {
                    if (!_allCapturedNames.Contains(storedGlobal) && !_deletedGlobals.Contains(storedGlobal) &&
                        !_declaredGlobals.Contains(storedGlobal) && globalValue.IsKnown)
                        state.Globals[storedGlobal] = globalValue;
                    else state.Globals.Remove(storedGlobal);
                }
                break;
            case OpCode.DeleteGlobal:
                if (operand is string deletedGlobal) state.Globals.Remove(deletedGlobal);
                break;
            case OpCode.Pop or OpCode.DisposeResource or OpCode.DeferClosure or OpCode.JumpIfFalse or OpCode.JumpIfTrue or OpCode.JumpIfFalseStrict:
                stack.Pop(1);
                break;
            case OpCode.Dup:
                if (stack.Count > 0) stack.Push(stack.Peek(0)); else stack.ResetUnknown();
                break;
            case OpCode.Swap: stack.SwapTopTwo(); break;
            case OpCode.NewArray: PopOrReset(stack, operand is int ac && ac >= 0 ? ac : -1); stack.Push(ReceiverType.BuiltIn("array")); break;
            case OpCode.NewList: PopOrReset(stack, operand is int lc && lc >= 0 ? lc : -1); stack.Push(ReceiverType.BuiltIn("list")); break;
            case OpCode.NewDict: PopOrReset(stack, operand is int pc && pc >= 0 ? pc : -1); stack.Push(ReceiverType.BuiltIn("dict")); break; // 每个键值对是一个元组
            case OpCode.NewTuple: PopOrReset(stack, operand is int tc && tc >= 0 ? tc : -1); stack.Push(ReceiverType.BuiltIn("tuple")); break;
            case OpCode.NewRange: stack.Pop(operand is true ? 5 : 4); stack.Push(ReceiverType.BuiltIn("range")); break;
            case OpCode.Add or OpCode.Sub or OpCode.Mul or OpCode.Div or OpCode.Mod or OpCode.Pow
                or OpCode.Equal or OpCode.NotEqual or OpCode.Greater or OpCode.Less or OpCode.GreaterEqual
                or OpCode.LessEqual or OpCode.In or OpCode.And or OpCode.Or or OpCode.GetIndex:
                stack.Pop(2); stack.Push(ReceiverType.Unknown);
                break;
            case OpCode.Neg or OpCode.Not or OpCode.IsNull or OpCode.GetField or OpCode.GetSuperField
                or OpCode.ArrayLength or OpCode.GroupDictToList or OpCode.Cast or OpCode.IsType or OpCode.TypeOf:
                stack.Pop(1); stack.Push(ReceiverType.Unknown);
                break;
            case OpCode.GetIterator:
                var iterator = ClassifyIterator(stack.Peek(0));
                stack.Pop(1); stack.Push(iterator);
                break;
            case OpCode.IteratorMoveNext or OpCode.IteratorCurrent: // 迭代器留在栈上，再压入结果
                if (stack.Count == 0) stack.ResetUnknown();
                stack.Push(instruction.OpCode == OpCode.IteratorMoveNext ? ReceiverType.BuiltIn("bool") : ReceiverType.Unknown);
                break;
            case OpCode.SetField:
                if (operand is string marker && marker.Length > 0 && marker[0] == '\u0002') break;
                if (operand is string tupleMarker && tupleMarker.Length > 0 && tupleMarker[0] == '\u0003') stack.ResetUnknown();
                else stack.Pop(2);
                break;
            case OpCode.SetSuperField or >= OpCode.BranchIfNotEqual and <= OpCode.BranchIfLess: stack.Pop(2); break;
            case OpCode.SetIndex or OpCode.AddToGroup: stack.Pop(3); break;
            case OpCode.Slice: stack.Pop(4); stack.Push(ReceiverType.Unknown); break;
            case OpCode.NewGroupDict or OpCode.MakeFunction or OpCode.MakeClosure or OpCode.GetModuleSymbol
                or OpCode.DslExecute or OpCode.AddLocalConst or OpCode.SubLocalConst or OpCode.AddLocals
                or OpCode.SubLocals or OpCode.MulLocals:
                stack.Push(ReceiverType.Unknown);
                break;
            case OpCode.Call:
                PopOrReset(stack, GetCallPopCount(operand, allowBoundIndex: true));
                stack.Push(ReceiverType.Unknown);
                InvalidateAfterCall(function, state, isEntryPoint, hasMakeClosure);
                break;
            case OpCode.CallNative:
                PopOrReset(stack, GetCallPopCount(operand, allowBoundIndex: false));
                stack.Push(ReceiverType.Unknown);
                InvalidateAfterCall(function, state, isEntryPoint, hasMakeClosure);
                break;
            case OpCode.CallDynamic:
                PopOrReset(stack, operand is int dynArgs && dynArgs >= 0 ? dynArgs + 1 : -1);
                stack.Push(ReceiverType.Unknown);
                InvalidateAfterCall(function, state, isEntryPoint, hasMakeClosure);
                break;
            case OpCode.CallMethod or OpCode.CallSuperMethod:
                PopOrReset(stack, operand is object?[] { Length: >= 1 } mOps && mOps[0] is int mArgs && mArgs >= 0 ? mArgs : -1);
                stack.Push(ReceiverType.Unknown);
                InvalidateAfterCall(function, state, isEntryPoint, hasMakeClosure);
                break;
            case OpCode.CallSpread:
                PopOrReset(stack, operand is object?[] { Length: >= 3 } sOps && sOps[1] is int rawPos && sOps[2] is int named && rawPos >= 0 && named >= 0
                    ? rawPos + named + (sOps[0] is 1 or 2 or 3 ? 1 : 0) : -1);
                stack.Push(ReceiverType.Unknown);
                InvalidateAfterCall(function, state, isEntryPoint, hasMakeClosure);
                break;
            default:
                stack.ResetUnknown();
                InvalidateAfterCall(function, state, isEntryPoint, hasMakeClosure);
                break;
        }

        if (runsUserCode) InvalidateAfterCall(function, state, isEntryPoint, hasMakeClosure);
    }

    private static void PopOrReset(AbstractStack stack, int count) { if (count < 0) stack.ResetUnknown(); else stack.Pop(count); }

    private static int GetCallPopCount(object? operand, bool allowBoundIndex) => operand switch
    {
        object?[] { Length: 2 } ops when ops[0] is int a && a >= 0 => a,
        object?[] { Length: 3 } ops when allowBoundIndex && ops[0] is int a && a >= 0 => a,
        object?[] { Length: 4 } ops when ops[0] is int p && ops[1] is int n && p >= 0 && n >= 0 => p + n,
        object?[] { Length: 5 } ops when allowBoundIndex && ops[0] is int p && ops[1] is int n && p >= 0 && n >= 0 => p + n,
        _ => -1,
    };

    private void InvalidateAfterCall(FunctionMetadata function, AbstractState state, bool isEntryPoint, bool hasMakeClosure)
    {
        if (!isEntryPoint) state.Globals.Clear();
        else if (state.Globals.Count > 0) foreach (var name in _multiFunctionGlobals) state.Globals.Remove(name);
        if (hasMakeClosure && function.LocalVariableNames.Count == 0) Array.Fill(state.Locals, ReceiverType.Unknown);
    }

    private ReceiverType ClassifyParameterType(string typeName)
    {
        var name = typeName.Trim();
        if (name.Length == 0) return ReceiverType.Unknown;
        if (_classByName.ContainsKey(name)) return ReceiverType.Instance(name);
        return name.ToLowerInvariant() switch
        {
            "string" => ReceiverType.BuiltIn("string"),
            "int" => ReceiverType.BuiltIn("int"),
            "double" => ReceiverType.BuiltIn("double"),
            "bool" => ReceiverType.BuiltIn("bool"),
            "char" => ReceiverType.BuiltIn("char"),
            _ => ReceiverType.Unknown,
        };
    }

    private ReceiverType ClassifyConstant(object? operand) =>
        operand is int index && (uint)index < (uint)_bytecode.ConstantPool.Count
            ? _bytecode.ConstantPool.GetConstant(index) switch
            {
                string => ReceiverType.BuiltIn("string"),
                int or long or byte or short => ReceiverType.BuiltIn("int"),
                double or float or decimal => ReceiverType.BuiltIn("double"),
                bool => ReceiverType.BuiltIn("bool"),
                char => ReceiverType.BuiltIn("char"),
                _ => ReceiverType.Unknown,
            }
            : ReceiverType.Unknown;

    private ReceiverType PeekReceiver(FunctionMetadata function, int index, int offsetFromTop) =>
        _entryStacks.TryGetValue(function, out var stacks) && (uint)index < (uint)stacks.Length && stacks[index] is { } stack
            ? stack.Peek(offsetFromTop) : ReceiverType.Unknown;

}
