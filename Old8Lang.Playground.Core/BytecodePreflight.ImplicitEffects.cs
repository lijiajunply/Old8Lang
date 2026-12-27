using Old8Lang.AST;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Playground.Core;

// 不写成调用、但 VM 会执行用户代码的指令（运算符重载、属性访问器、defer、释放、惰性迭代），以及跳转和异常途经的 finally。
// 这里只让受影响的局部与全局类型事实失效；求值栈由各指令自身的增量维护。
internal sealed partial class BytecodePreflight
{
    // 内建容器的迭代器，推进与释放都不执行用户代码。Kind 仍是 Unknown，不会被当作已知接收者。
    private static readonly ReceiverType PlainIterator = new(ReceiverKind.Unknown, "iterator");

    private readonly Dictionary<string, HashSet<string>> _instanceMembers = new(StringComparer.Ordinal);
    private HashSet<string>? _allInstanceMembers;

    private sealed class FinallyEffects
    {
        public HashSet<int> Locals { get; } = [];
        public HashSet<string> Globals { get; } = new(StringComparer.Ordinal);
        public bool MayRunUserCode { get; set; }

        /// <summary>体内有跳到区间外的分支，写入范围无法界定。</summary>
        public bool Escapes { get; set; }
    }

    private static ReceiverType ClassifyIterator(ReceiverType source) =>
        source is { Kind: ReceiverKind.BuiltIn, Name: "list" or "array" or "dict" or "tuple" or "range" or "string" }
            ? PlainIterator : ReceiverType.Unknown;

    /// <summary>根据指令执行前的状态判断它是否可能隐式执行用户代码。</summary>
    private bool MayRunUserCode(FunctionMetadata function, Instruction instruction, AbstractState state)
    {
        var stack = state.Stack;
        switch (instruction.OpCode)
        {
            // 二元运算只按左操作数分派重载。
            case OpCode.Add: return MayDispatch(stack.Peek(1), "_add");
            case OpCode.Sub: return MayDispatch(stack.Peek(1), "_sub");
            case OpCode.Mul: return MayDispatch(stack.Peek(1), "_mul");
            case OpCode.Div: return MayDispatch(stack.Peek(1), "_div");
            case OpCode.Mod: return MayDispatch(stack.Peek(1), "_mod");
            case OpCode.Pow: return MayDispatch(stack.Peek(1), "_pow");
            case OpCode.Neg: return MayDispatch(stack.Peek(0), "_neg");
            case OpCode.Not: return MayDispatch(stack.Peek(0), "_not");
            case OpCode.IncLocal or OpCode.AddLocalConst or OpCode.AddLocals or OpCode.LoadLocalAddStore or OpCode.AddLocalConstStore:
                return MayDispatch(LeftLocal(instruction, state), "_add");
            case OpCode.DecLocal or OpCode.SubLocalConst or OpCode.SubLocals:
                return MayDispatch(LeftLocal(instruction, state), "_sub");
            case OpCode.MulLocals:
                return MayDispatch(LeftLocal(instruction, state), "_mul");
            // 任一侧为 null 时 VM 直接得出结果，不调用 _eq。
            case OpCode.Equal or OpCode.NotEqual or OpCode.BranchIfEqual or OpCode.BranchIfNotEqual:
                return !IsNullConstant(stack.Peek(0)) && MayDispatch(stack.Peek(1), "_eq");
            // 融合分支执行的是取反前的比较：BranchIfLessEqual 对应 Greater，其余类推。
            case OpCode.Greater or OpCode.BranchIfLessEqual: return MayDispatch(stack.Peek(1), "_gt");
            case OpCode.Less or OpCode.BranchIfGreaterEqual: return MayDispatch(stack.Peek(1), "_lt");
            case OpCode.GreaterEqual or OpCode.BranchIfLess: return MayDispatch(stack.Peek(1), "_ge", "_gt", "_eq");
            case OpCode.LessEqual or OpCode.BranchIfGreater: return MayDispatch(stack.Peek(1), "_le", "_lt", "_eq");
            case OpCode.In: return MayContainmentRunUserCode(stack.Peek(1), stack.Peek(0));
            case OpCode.GetIndex: return MayDispatch(stack.Peek(1), "_getitem");
            case OpCode.SetIndex: return MayDispatch(stack.Peek(2), "_setitem");
            case OpCode.GetField when instruction.Operand is string read:
                return MayDispatch(stack.Peek(0), PropertyRuntime.GetterName(read));
            // \u0001 是初始化写入前缀；\u0002 与 \u0003 是标记指令，不写字段。
            case OpCode.SetField when instruction.Operand is string { Length: > 0 } written && written[0] is not ('\u0002' or '\u0003'):
                var property = written[0] == '\u0001' ? written[1..] : written;
                return MayDispatch(stack.Peek(1), PropertyRuntime.SetterName(property), PropertyRuntime.InitSetterName(property));
            case OpCode.ExecuteDefers:
                return function.Instructions.Any(candidate => candidate.OpCode == OpCode.DeferClosure);
            case OpCode.IteratorMoveNext: return stack.Peek(0) != PlainIterator;
            case OpCode.DisposeResource: return MayDisposeRunUserCode(stack.Peek(0));
            default: return false;
        }
    }

    private static bool IsNullConstant(ReceiverType type) => type is { Kind: ReceiverKind.BuiltIn, Name: "null" };

    // 融合指令的左操作数在局部槽中：IncLocal/DecLocal 直接给出槽位，其余打包在高 16 位。
    private static ReceiverType LeftLocal(Instruction instruction, AbstractState state)
    {
        if (instruction.Operand is not int operand) return ReceiverType.Unknown;
        var slot = instruction.OpCode is OpCode.IncLocal or OpCode.DecLocal ? operand : (operand >> 16) & 0xFFFF;
        return (uint)slot < (uint)state.Locals.Length ? state.Locals[slot] : ReceiverType.Unknown;
    }

    // in 以容器元素为左操作数调用 _eq；来源不明的容器还可能是生成器或惰性序列。
    private bool MayContainmentRunUserCode(ReceiverType value, ReceiverType collection) => collection switch
    {
        { Kind: ReceiverKind.Unknown } => true,
        { Kind: ReceiverKind.BuiltIn, Name: "list" or "array" or "dict" } =>
            !IsNullConstant(value) && MayDispatch(ReceiverType.Unknown, "_eq"),
        _ => false,
    };

    // VM 按忽略大小写的名字查找 Dispose；来源不明的资源可能是挂起的生成器。
    private bool MayDisposeRunUserCode(ReceiverType resource) => resource.Kind switch
    {
        ReceiverKind.BuiltIn or ReceiverKind.UserStatic => false,
        ReceiverKind.UserInstance => GetInstanceMembers(resource.Name).Any(name => name.Equals("Dispose", StringComparison.OrdinalIgnoreCase)),
        _ => resource != PlainIterator,
    };

    private bool MayDispatch(ReceiverType receiver, params string[] members)
    {
        _allInstanceMembers ??=
        [
            .. _bytecode.Classes.SelectMany(type => type.Methods).Select(method => method.Name),
            .. _bytecode.Mixins.SelectMany(mixin => mixin.Methods).Select(method => method.Name),
        ];
        if (!members.Any(_allInstanceMembers.Contains)) return false;
        return receiver.Kind switch
        {
            ReceiverKind.BuiltIn or ReceiverKind.UserStatic => false,
            ReceiverKind.UserInstance => members.Any(GetInstanceMembers(receiver.Name).Contains),
            // this 可能是任意子类的实例。
            ReceiverKind.UserThis => _classByName.Keys.Any(name =>
                members.Any(GetInstanceMembers(name).Contains) && WalkHierarchy(name).Any(type => type.Name == receiver.Name)),
            _ => true,
        };
    }

    // 类自身、父类及全部（含间接）混入声明的实例方法名。
    private HashSet<string> GetInstanceMembers(string className)
    {
        if (_instanceMembers.TryGetValue(className, out var cached)) return cached;
        var members = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        foreach (var type in WalkHierarchy(className))
        {
            members.UnionWith(type.Methods.Select(method => method.Name));
            foreach (var mixin in type.Mixins) pending.Push(mixin);
        }

        while (pending.TryPop(out var name))
        {
            if (!visited.Add(name) || !_mixinByName.TryGetValue(name, out var mixin)) continue;
            members.UnionWith(mixin.Methods.Select(method => method.Name));
            foreach (var parent in mixin.Mixins) pending.Push(parent);
        }

        return _instanceMembers[className] = members;
    }

    // 逐条汇总异常表中的 finally 体，下标与异常表一致。体内操作数类型未知，按最保守情形判断。
    private FinallyEffects?[] SummarizeFinallies(FunctionMetadata function)
    {
        var unknown = new AbstractState(AbstractStack.EmptyUnknownDepth.Clone(), [], new(StringComparer.Ordinal));
        return [.. function.ExceptionTable.Select(entry => entry.FinallyStart < 0 ? null : Summarize(entry))];

        FinallyEffects Summarize(ExceptionTableEntry entry)
        {
            var effects = new FinallyEffects();
            for (var i = entry.FinallyStart; i < Math.Min(entry.FinallyEnd, function.Instructions.Count); i++)
            {
                var instruction = function.Instructions[i];
                if (GetWrittenLocal(instruction) is { } slot) effects.Locals.Add(slot);
                if (instruction is { OpCode: OpCode.StoreGlobal or OpCode.DeleteGlobal, Operand: string name }) effects.Globals.Add(name);
                effects.MayRunUserCode |= IsExplicitCall(instruction.OpCode) || MayRunUserCode(function, instruction, unknown);
                effects.Escapes |= IsBranch(instruction.OpCode) && instruction.Operand is int target &&
                                   (target < entry.FinallyStart || target > entry.FinallyEnd);
            }

            return effects;
        }
    }

    private static int? GetWrittenLocal(Instruction instruction) => instruction switch
    {
        { OpCode: OpCode.StoreLocal or OpCode.DeleteLocal or OpCode.IncLocal or OpCode.DecLocal, Operand: int slot } => slot,
        { OpCode: OpCode.LoadLocalAddStore or OpCode.AddLocalConstStore, Operand: int packed } => (packed >> 16) & 0xFFFF,
        _ => null,
    };

    private static bool IsExplicitCall(OpCode opCode) => opCode is OpCode.Call or OpCode.CallNative or OpCode.CallDynamic
        or OpCode.CallMethod or OpCode.CallSuperMethod or OpCode.CallSpread or OpCode.CallExtern
        or >= OpCode.MutexCreate and <= OpCode.AwaitUncancellable;

    private static bool IsBranch(OpCode opCode) => opCode is OpCode.Jump or OpCode.JumpIfFalse or OpCode.JumpIfTrue
        or OpCode.JumpIfFalseStrict or >= OpCode.BranchIfNotEqual and <= OpCode.BranchIfLess;

    // 与 VM 一致：Jump 从 try/catch 离开 [TryStart, FinallyEnd) 时，先执行该条目的 finally。
    private static List<FinallyEffects> FinalliesLeftByJump(FunctionMetadata function, FinallyEffects?[] finallies, int index)
    {
        List<FinallyEffects> crossed = [];
        if (function.Instructions[index] is not { OpCode: OpCode.Jump, Operand: int target }) return crossed;
        for (var i = 0; i < finallies.Length; i++)
        {
            var entry = function.ExceptionTable[i];
            if (finallies[i] is { } effects && IsProtected(entry, index) && (target < entry.TryStart || target >= entry.FinallyEnd))
                crossed.Add(effects);
        }

        return crossed;
    }

    // VM 按异常表顺序由内向外分派，到达 handler 之前会先执行排在前面且覆盖该指令的 finally。
    private static List<FinallyEffects> FinalliesBeforeHandler(FunctionMetadata function, FinallyEffects?[] finallies, int index, int handler)
    {
        List<FinallyEffects> crossed = [];
        var last = function.ExceptionTable.FindLastIndex(entry =>
            (entry.CatchStart == handler || entry.FinallyStart == handler) &&
            (IsProtected(entry, index) || entry.IsInFinallyBlock(index)));
        for (var i = 0; i < last; i++)
        {
            var entry = function.ExceptionTable[i];
            if (finallies[i] is { } effects && entry.FinallyStart != handler && IsProtected(entry, index)) crossed.Add(effects);
        }

        return crossed;
    }

    private static bool IsProtected(ExceptionTableEntry entry, int index) => entry.IsInTryBlock(index) || entry.IsInCatchBlock(index);

    private void ApplyFinallies(List<FinallyEffects> crossed, FunctionMetadata function, AbstractState state, bool isEntryPoint, bool hasMakeClosure)
    {
        foreach (var effects in crossed)
        {
            if (effects.Escapes)
            {
                Array.Fill(state.Locals, ReceiverType.Unknown);
                state.Globals.Clear();
                continue;
            }

            foreach (var slot in effects.Locals)
                if ((uint)slot < (uint)state.Locals.Length) state.Locals[slot] = ReceiverType.Unknown;
            foreach (var name in effects.Globals) state.Globals.Remove(name);
            if (effects.MayRunUserCode) InvalidateAfterCall(function, state, isEntryPoint, hasMakeClosure);
        }
    }
}
