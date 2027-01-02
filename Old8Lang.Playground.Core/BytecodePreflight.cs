using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Runtime;

namespace Old8Lang.Playground.Core;

/// <summary>
/// 在执行前扫描字节码，找出浏览器中无法工作的能力。
/// </summary>
/// <remarks>
/// 必须提前拦截：运行期的平台错误会被用户的 <c>catch</c> 吞掉，程序看似成功而结果是错的。
/// 判断从严，写了调用就拒绝，不分析是否会执行到。
/// </remarks>
internal sealed partial class BytecodePreflight
{
    private const string AsyncSequenceMessage = "浏览器中暂不支持异步序列";
    private const string AsyncMethodMessage = "浏览器中暂不支持该异步任务 API";
    private const string BlockingMessage = "浏览器中不支持阻塞等待";
    private const string AsyncGeneratorMessage = "浏览器中暂不支持异步生成器";
    private const string ThreadMessage = "浏览器中不支持线程";
    private const string NativeMessage = "浏览器中不支持 extern 与 native";
    private const string DynamicModuleName = "__dynamic_module__";

    // 这些全局函数会创建任务、线程或异步序列，但编译结果只是普通调用。
    // VM 的全局函数注册表按 OrdinalIgnoreCase 解析，大小写变体同样会命中这些实现。
    private static readonly Dictionary<string, string> ConcurrentGlobals = new(
        [
            new("Spawn", ThreadMessage),
            new("Sleep", ThreadMessage),
            new("GetCurrentThreadId", ThreadMessage),
            new("ChannelReceive", BlockingMessage),
            new("Mutex", BlockingMessage),
            new("Semaphore", BlockingMessage),
            new("Barrier", BlockingMessage),
            new("CountdownEvent", BlockingMessage),
            new("ReaderWriterLock", BlockingMessage),
            new("WaitAll", BlockingMessage),
            new("WaitAny", BlockingMessage),
            .. AsyncSequenceCatalog.All.Select(operation => new KeyValuePair<string, string>(operation.Name, AsyncSequenceMessage)),
        ],
        StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> AllowedAsyncStatics = new(
        ["Task.Delay", "Task.FromResult", "Task.WhenAll", "Task.WhenAny", "Task.Completed"],
        StringComparer.OrdinalIgnoreCase);

    // 浏览器可用的异步原语之外仍拒绝的异步序列与 Task 组合方法（小写别名统一按不区分大小写匹配）。
    private static readonly HashSet<string> StillRejectedAsyncMethods = new(
        [
            .. AsyncSequenceCatalog.All.Select(operation => operation.Name),
            "Then", "Catch", "Finally", "ContinueWith", "WithTimeout", "Retry",
        ],
        StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> BlockingMethods = new(
        ["Wait", "Await", "GetValue", "GetAwaiter", "GetResult"], StringComparer.OrdinalIgnoreCase);

    private enum ReceiverKind : byte { Unknown = 0, UserInstance, UserThis, UserStatic, BuiltIn }

    private readonly record struct ReceiverType(ReceiverKind Kind, string Name)
    {
        public static readonly ReceiverType Unknown = new(ReceiverKind.Unknown, string.Empty);
        public bool IsKnown => Kind != ReceiverKind.Unknown;
        public static ReceiverType Instance(string className) => new(ReceiverKind.UserInstance, className);
        public static ReceiverType This(string className) => new(ReceiverKind.UserThis, className);
        public static ReceiverType Static(string className) => new(ReceiverKind.UserStatic, className);
        public static ReceiverType BuiltIn(string builtInName) => new(ReceiverKind.BuiltIn, builtInName);
        public static ReceiverType Meet(ReceiverType left, ReceiverType right) => left == right ? left : Unknown;
    }

    private sealed class AbstractStack(List<ReceiverType> items, bool exactDepth)
    {
        public static readonly AbstractStack EmptyExact = new([], true);
        public static readonly AbstractStack EmptyUnknownDepth = new([], false);
        private readonly List<ReceiverType> _items = items;
        public bool ExactDepth { get; private set; } = exactDepth;
        public int Count => _items.Count;
        public AbstractStack Clone() => new([.. _items], ExactDepth);
        public void Push(ReceiverType value) => _items.Add(value);

        public void Pop(int count)
        {
            if (count <= 0) return;
            if (_items.Count >= count) _items.RemoveRange(_items.Count - count, count);
            else ResetUnknown();
        }

        public ReceiverType Peek(int offsetFromTop) =>
            offsetFromTop >= 0 && offsetFromTop < _items.Count ? _items[_items.Count - 1 - offsetFromTop] : ReceiverType.Unknown;

        public void SwapTopTwo()
        {
            if (_items.Count < 2) ResetUnknown();
            else (_items[^1], _items[^2]) = (_items[^2], _items[^1]);
        }

        public void ResetUnknown() { _items.Clear(); ExactDepth = false; }

        // 从栈顶对齐，只保留双方都能保证的顶部各项；长度只减不增，类型只降不升，因此收敛。
        public static AbstractStack Meet(AbstractStack left, AbstractStack right)
        {
            var count = Math.Min(left.Count, right.Count);
            var merged = new List<ReceiverType>(count);
            for (var i = count - 1; i >= 0; i--) merged.Add(ReceiverType.Meet(left.Peek(i), right.Peek(i)));
            return new AbstractStack(merged, left.ExactDepth && right.ExactDepth && left.Count == right.Count);
        }

        public bool StructurallyEquals(AbstractStack other) =>
            ExactDepth == other.ExactDepth && _items.SequenceEqual(other._items);
    }

    private sealed class AbstractState(AbstractStack stack, ReceiverType[] locals, Dictionary<string, ReceiverType> globals)
    {
        public AbstractStack Stack { get; } = stack;
        public ReceiverType[] Locals { get; } = locals;
        public Dictionary<string, ReceiverType> Globals { get; } = globals;

        public AbstractState Clone() =>
            new(Stack.Clone(), [.. Locals], new Dictionary<string, ReceiverType>(Globals, StringComparer.Ordinal));

        public AbstractState ForExceptionEdge(bool clearAllGlobals, HashSet<string> multiFunctionGlobals)
        {
            var globals = new Dictionary<string, ReceiverType>(StringComparer.Ordinal);
            if (!clearAllGlobals)
                foreach (var (name, type) in Globals)
                    if (!multiFunctionGlobals.Contains(name)) globals[name] = type;
            return new AbstractState(AbstractStack.EmptyUnknownDepth.Clone(), [.. Locals], globals);
        }

        public static AbstractState Meet(AbstractState left, AbstractState right)
        {
            var localCount = Math.Min(left.Locals.Length, right.Locals.Length);
            var locals = new ReceiverType[localCount];
            for (var i = 0; i < localCount; i++) locals[i] = ReceiverType.Meet(left.Locals[i], right.Locals[i]);
            var globals = new Dictionary<string, ReceiverType>(StringComparer.Ordinal);
            foreach (var (name, leftType) in left.Globals)
                if (right.Globals.TryGetValue(name, out var rightType) && leftType == rightType) globals[name] = leftType;
            return new AbstractState(AbstractStack.Meet(left.Stack, right.Stack), locals, globals);
        }

        public bool StructurallyEquals(AbstractState other) =>
            Stack.StructurallyEquals(other.Stack) &&
            Locals.AsSpan().SequenceEqual(other.Locals) &&
            Globals.Count == other.Globals.Count &&
            Globals.All(pair => other.Globals.TryGetValue(pair.Key, out var value) && value == pair.Value);
    }

    private readonly BytecodeFile _bytecode;
    private readonly HashSet<string> _declaredGlobals = new(StringComparer.Ordinal);
    private readonly HashSet<string> _nonClassDeclaredGlobals = new(StringComparer.Ordinal);
    private readonly HashSet<(FunctionMetadata Function, string Name)> _captures = [];
    private readonly HashSet<string> _allCapturedNames = new(StringComparer.Ordinal);
    private readonly List<FunctionMetadata> _allFunctions = [];
    private readonly HashSet<string> _asyncFunctions;
    private readonly HashSet<string> _asyncMembers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ClassMetadata> _classByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MixinMetadata> _mixinByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<ClassMetadata>> _subclassesByBase = new(StringComparer.Ordinal);
    private readonly Dictionary<FunctionMetadata, ClassMetadata> _methodOwnerClass = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FunctionMetadata, AbstractStack?[]> _entryStacks = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<string> _writtenGlobals = new(StringComparer.Ordinal);
    private readonly HashSet<string> _multiFunctionGlobals = new(StringComparer.Ordinal);
    private readonly HashSet<string> _deletedGlobals = new(StringComparer.Ordinal);
    private readonly HashSet<string> _staticClassGlobals = new(StringComparer.Ordinal);
    private readonly List<PlaygroundDiagnostic> _diagnostics = [];
    private readonly Dictionary<FunctionMetadata, int[][]> _successors = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FunctionMetadata, int[][]> _normalSuccessors = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FunctionMetadata, int[][]> _exceptionSuccessors = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FunctionMetadata, bool[]> _reachable = new(ReferenceEqualityComparer.Instance);

    private BytecodePreflight(BytecodeFile bytecode)
    {
        _bytecode = bytecode;
        CollectAllFunctions(bytecode);
        _asyncFunctions = [.. _allFunctions.Where(function => function.IsAsync).Select(function => function.Name)];
        CollectGlobals();
        CollectCaptures();
        CollectTypeMetadata();
        AnalyzeReceivers();
    }

    private void CollectAllFunctions(BytecodeFile bytecode)
    {
        var seen = new HashSet<FunctionMetadata>(ReferenceEqualityComparer.Instance);
        void Add(FunctionMetadata function)
        {
            if (seen.Add(function)) _allFunctions.Add(function);
        }

        foreach (var function in bytecode.Functions) Add(function);
        foreach (var type in bytecode.Classes)
        {
            foreach (var method in type.Methods) Add(method.Function);
            foreach (var method in type.StaticMethods) Add(method.Function);
        }
        foreach (var mixin in bytecode.Mixins)
            foreach (var method in mixin.Methods) Add(method.Function);
        foreach (var extension in bytecode.Extensions)
            foreach (var method in extension.Methods) Add(method);
    }

    /// <summary>返回全部不支持的用法，按源码位置排列，同一位置只报一次。</summary>
    public static IReadOnlyList<PlaygroundDiagnostic> Scan(BytecodeFile bytecode)
    {
        var scan = new BytecodePreflight(bytecode);
        foreach (var function in scan._allFunctions)
            for (var index = 0; index < function.Instructions.Count; index++)
                scan.Check(function, index);

        return
        [
            .. scan._diagnostics
                .DistinctBy(diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Message))
                .OrderBy(diagnostic => diagnostic.Line)
                .ThenBy(diagnostic => diagnostic.Column),
        ];
    }

    // 用户声明的函数、类、顶层变量和导入名，它们会遮蔽同名的内置函数。方法不会，因此要排除。
    private void CollectGlobals()
    {
        _nonClassDeclaredGlobals.UnionWith(_bytecode.Functions.Select(function => function.Name));
        _nonClassDeclaredGlobals.UnionWith(_bytecode.Dependencies.Select(dependency => dependency.ModuleAlias).OfType<string>());
        _nonClassDeclaredGlobals.UnionWith(_bytecode.Dependencies
            .SelectMany(dependency => dependency.ImportedSymbols ?? [])
            .Select(symbol => symbol.EffectiveName));
        _declaredGlobals.UnionWith(_nonClassDeclaredGlobals);
        _declaredGlobals.UnionWith(_bytecode.Classes.Select(type => type.Name));
    }

    // 闭包按名字读取捕获的外层局部变量，指令与读取全局变量相同。
    private void CollectCaptures()
    {
        foreach (var function in _allFunctions)
            foreach (var captured in function.CapturedVariables)
            {
                _captures.Add((function, captured));
                _allCapturedNames.Add(captured);
            }

        foreach (var instruction in _allFunctions.SelectMany(function => function.Instructions))
        {
            if (instruction.OpCode != OpCode.MakeClosure || instruction.Operand is not object?[] { Length: > 0 } operands ||
                operands[0] is not int index || index < 0 || index >= _bytecode.Functions.Count)
                continue;

            var target = _bytecode.Functions[index];
            foreach (var name in operands.OfType<string>().Concat(operands.OfType<string[]>().SelectMany(names => names)))
            {
                _captures.Add((target, name));
                _allCapturedNames.Add(name);
            }
        }
    }

    // 收集类、混入与扩展元数据：按真实接收者类型精确判定成员，不再用全局同名表或 SetField 放行任意接收者。
    private void CollectTypeMetadata()
    {
        foreach (var type in _bytecode.Classes)
        {
            _classByName.TryAdd(type.Name, type);
            if (!string.IsNullOrEmpty(type.BaseClassName))
            {
                if (!_subclassesByBase.TryGetValue(type.BaseClassName, out var subclasses))
                    _subclassesByBase[type.BaseClassName] = subclasses = [];
                subclasses.Add(type);
            }

            foreach (var method in type.Methods)
            {
                _methodOwnerClass[method.Function] = type;
                if (method.Function.IsAsync) _asyncMembers.Add(method.Name);
            }

            foreach (var staticMethod in type.StaticMethods)
                if (staticMethod.Function.IsAsync) _asyncMembers.Add(staticMethod.Name);
        }

        foreach (var mixin in _bytecode.Mixins)
        {
            _mixinByName.TryAdd(mixin.Name, mixin);
            foreach (var method in mixin.Methods)
                if (method.Function.IsAsync) _asyncMembers.Add(method.Name);
        }

        // 扩展方法的函数名形如“目标类型$方法名”。
        foreach (var method in _bytecode.Extensions.SelectMany(extension => extension.Methods))
            if (method.IsAsync) _asyncMembers.Add(ExtractExtensionMethodName(method.Name));
    }

    private static string ExtractExtensionMethodName(string functionName) =>
        functionName[(functionName.LastIndexOf('$') + 1)..];

    private void Check(FunctionMetadata function, int index)
    {
        var instruction = function.Instructions[index];
        switch (instruction.OpCode)
        {
            case OpCode.AwaitYield or OpCode.NewAsyncGenerator or OpCode.CallAsyncGenerator:
                Report(instruction, function, AsyncGeneratorMessage);
                break;
            case >= OpCode.ThreadCreate and <= OpCode.ThreadDispose:
                Report(instruction, function, ThreadMessage);
                break;
            case OpCode.MutexCreate or OpCode.MutexLock or OpCode.MutexUnlock or OpCode.MutexDispose
                or OpCode.ChannelCreate or OpCode.ChannelSend or OpCode.ChannelReceive or OpCode.ChannelClose
                or OpCode.ChannelTrySend or OpCode.ChannelTryReceive or OpCode.ChannelIsClosed
                or OpCode.SemaphoreCreate or OpCode.SemaphoreAcquire or OpCode.SemaphoreRelease:
                Report(instruction, function, BlockingMessage);
                break;
            case OpCode.LoadExtern or OpCode.CallExtern or OpCode.ImportNative:
                Report(instruction, function, NativeMessage);
                break;
            case OpCode.LoadModule when instruction.Operand is string module:
                CheckModule(instruction, function, module);
                break;
            case OpCode.GetField or OpCode.GetSuperField when instruction.Operand is "Result":
                var resultReceiver = PeekReceiver(function, index, 0);
                if (resultReceiver.Kind is ReceiverKind.Unknown or ReceiverKind.BuiltIn)
                    Report(instruction, function, BlockingMessage);
                break;
            case OpCode.LoadGlobal or OpCode.NewObject:
                foreach (var name in Names(instruction.Operand))
                    CheckDeclaredName(instruction, function, index, name);
                break;
            case OpCode.StoreGlobal when instruction.Operand is string storedName && IsThreadStaticName(NormalizeStaticName(storedName)):
                Report(instruction, function, ThreadMessage);
                break;
            case OpCode.Call:
                CheckCall(instruction, function, index);
                break;
            case OpCode.CallNative:
                if (GetCallNativeName(instruction.Operand) is { } nativeName)
                    CheckNativeName(instruction, function, nativeName);
                else
                    foreach (var name in Names(instruction.Operand))
                        CheckNativeName(instruction, function, name);
                break;
            // 操作数是 [实参个数（含接收者）, 方法名, ...]。命名实参的名字排在方法名之后，不能参与判断。
            case OpCode.CallMethod when instruction.Operand is object?[] { Length: >= 2 } operands && operands[1] is string method:
                CheckMethod(function, index, method,
                    operands[0] is int argCount && argCount >= 1 ? PeekReceiver(function, index, argCount - 1) : ReceiverType.Unknown);
                break;
            case OpCode.CallSuperMethod when instruction.Operand is object?[] { Length: >= 2 } operands && operands[1] is string superMethod:
                CheckSuperMethod(function, index, superMethod);
                break;
            case OpCode.CallSpread when instruction.Operand is object?[] { Length: >= 6 } spread && spread[3] is string callee:
                CheckSpreadCall(function, index, spread, callee);
                break;
        }
    }

    // 全局赋值只在同一函数内、且存储指令支配调用点时才可用；含 del 的函数保守拒绝。
    private bool HasProvableUserGlobal(FunctionMetadata function, int callIndex, string name)
    {
        var instructions = function.Instructions;
        if ((uint)callIndex >= (uint)instructions.Count) return false;
        if (instructions.Any(instruction => instruction.OpCode == OpCode.DeleteGlobal &&
                                             instruction.Operand is string deleted && deleted == name))
            return false;
        var reachable = GetReachable(function);
        if (!reachable[callIndex]) return false;

        for (var store = 0; store < callIndex; store++)
        {
            if (instructions[store] is not { OpCode: OpCode.StoreGlobal, Operand: string target } ||
                target != name || !reachable[store])
                continue;
            if (!CanReachWithout(function, blocked: store, target: callIndex)) return true;
        }

        return false;
    }

    private bool[] GetReachable(FunctionMetadata function)
    {
        if (_reachable.TryGetValue(function, out var cached)) return cached;
        var successors = GetSuccessors(function);
        var reachable = new bool[successors.Length];
        if (successors.Length == 0) return _reachable[function] = reachable;
        var stack = new Stack<int>();
        reachable[0] = true;
        stack.Push(0);
        while (stack.Count > 0)
            foreach (var next in successors[stack.Pop()])
                if (!reachable[next]) { reachable[next] = true; stack.Push(next); }

        return _reachable[function] = reachable;
    }

    private bool CanReachWithout(FunctionMetadata function, int blocked, int target)
    {
        if (target == 0) return blocked != 0;
        if (blocked == 0) return false;
        var successors = GetSuccessors(function);
        if (successors.Length == 0) return false;
        var visited = new bool[successors.Length];
        var stack = new Stack<int>();
        visited[0] = true;
        stack.Push(0);
        while (stack.Count > 0)
            foreach (var next in successors[stack.Pop()])
            {
                if (next == blocked || visited[next]) continue;
                if (next == target) return true;
                visited[next] = true;
                stack.Push(next);
            }

        return false;
    }

    private int[][] GetSuccessors(FunctionMetadata function) { EnsureControlFlow(function); return _successors[function]; }

    // 带实参展开的调用，操作数是 [种类, 实参个数, 命名实参个数, 名称, 命名实参名, 函数索引, 展开标记]。
    private void CheckSpreadCall(FunctionMetadata function, int index, object?[] spread, string callee)
    {
        switch (spread[0])
        {
            case 1: break;
            case 2:
                var receiver = spread[1] is int rawPos && spread[2] is int named && rawPos >= 0 && named >= 0
                    ? PeekReceiver(function, index, rawPos + named) : ReceiverType.Unknown;
                CheckMethod(function, index, callee, receiver);
                break;
            case 3:
                CheckSuperMethod(function, index, callee);
                break;
            default:
                CheckDirectCallName(function.Instructions[index], function, index, callee,
                    spread[5] is int target && IsBoundUserFunction(target, callee));
                break;
        }
    }

    // 按真实接收者来源判定方法调用：用户自定义方法（含异步方法）放行，仍受限的内建异步/阻塞方法拒绝。
    private void CheckMethod(FunctionMetadata function, int index, string method, ReceiverType receiver)
    {
        string? message = null;
        if (BlockingMethods.Contains(method))
        {
            message = receiver.Kind switch
            {
                ReceiverKind.UserInstance or ReceiverKind.UserThis =>
                    HasAnyInstanceMethod(receiver.Name, method, includeSubclasses: receiver.Kind == ReceiverKind.UserThis)
                        ? null
                        : BlockingMessage,
                ReceiverKind.UserStatic =>
                    HasStaticMethod(receiver.Name, method, isAsync: false) ||
                    HasStaticMethod(receiver.Name, method, isAsync: true)
                        ? null
                        : BlockingMessage,
                ReceiverKind.BuiltIn =>
                    IsAllowedBuiltInExtension(receiver.Name, method) || HasBuiltInExtension(receiver.Name, method, isAsync: false)
                        ? null
                        : BlockingMessage,
                _ => BlockingMessage
            };
        }
        else if (StillRejectedAsyncMethods.Contains(method))
        {
            var reject = receiver.Kind switch
            {
                ReceiverKind.UserInstance or ReceiverKind.UserThis =>
                    !HasAnyInstanceMethod(receiver.Name, method, includeSubclasses: false) &&
                    (HasObjectExtension(method, isAsync: true) ||
                     !HasObjectExtension(method, isAsync: false)),
                ReceiverKind.UserStatic =>
                    !(HasStaticMethod(receiver.Name, method, isAsync: false) ||
                      HasStaticMethod(receiver.Name, method, isAsync: true)),
                ReceiverKind.BuiltIn =>
                    HasBuiltInExtension(receiver.Name, method, isAsync: true) ||
                    !IsAllowedBuiltInExtension(receiver.Name, method),
                _ => true
            };
            if (reject)
                message = IsAsyncSequenceMethod(method) ? AsyncSequenceMessage : AsyncMethodMessage;
        }

        if (message is not null)
            Report(function.Instructions[index], function, message);
    }

    private static bool IsAsyncSequenceMethod(string method) =>
        AsyncSequenceCatalog.All.Any(operation => string.Equals(operation.Name, method, StringComparison.OrdinalIgnoreCase));

    private void CheckSuperMethod(FunctionMetadata function, int index, string superMethod)
    {
        string? message = null;
        if (BlockingMethods.Contains(superMethod))
        {
            var known = !_methodOwnerClass.TryGetValue(function, out var ownerClass) ||
                        string.IsNullOrEmpty(ownerClass.BaseClassName) ||
                        !HasAnyInstanceMethod(ownerClass.BaseClassName, superMethod, includeSubclasses: false);
            if (known) message = BlockingMessage;
        }
        else if (StillRejectedAsyncMethods.Contains(superMethod))
        {
            var reject = !_methodOwnerClass.TryGetValue(function, out var ownerClass) ||
                         string.IsNullOrEmpty(ownerClass.BaseClassName) ||
                         (!HasAnyInstanceMethod(ownerClass.BaseClassName, superMethod, includeSubclasses: false));
            if (reject)
                message = IsAsyncSequenceMethod(superMethod) ? AsyncSequenceMessage : AsyncMethodMessage;
        }

        if (message is not null)
            Report(function.Instructions[index], function, message);
    }

    private void CheckModule(Instruction instruction, FunctionMetadata function, string module)
    {
        if (module == DynamicModuleName) Report(instruction, function, ImportPreflight.DynamicImportMessage);
        else if (ImportPreflight.Explain(module) is { } message) Report(instruction, function, message);
    }

    private void CheckDeclaredName(Instruction instruction, FunctionMetadata function, int index, string rawName)
    {
        var name = NormalizeStaticName(rawName);
        if (IsThreadStaticName(name)) Report(instruction, function, ThreadMessage);
        else if (IsBlockedStaticClassName(name)) Report(instruction, function, AsyncMethodMessage);
        else if (ConcurrentGlobals.TryGetValue(name, out var message) &&
                 !_declaredGlobals.Contains(name) && !_captures.Contains((function, name)) &&
                 !HasProvableUserGlobal(function, index, name))
            Report(instruction, function, message);
    }

    private static bool IsBlockedStaticClassName(string name) =>
        name == "Task" || name.StartsWith("Task.", StringComparison.Ordinal);

    // 直接原生分派没有任何用户绑定重载；即使同名声明、捕获或全局赋值存在也必须拦截。
    private void CheckNativeName(Instruction instruction, FunctionMetadata function, string rawName)
    {
        var name = NormalizeStaticName(rawName);
        if (IsThreadStaticName(name)) Report(instruction, function, ThreadMessage);
        else if (CheckBlockedTaskName(instruction, function, name)) { }
        else if (ConcurrentGlobals.TryGetValue(name, out var message)) Report(instruction, function, message);
    }

    private bool CheckBlockedTaskName(Instruction instruction, FunctionMetadata function, string rawName)
    {
        var name = NormalizeStaticName(rawName);
        if (name == "Task") { Report(instruction, function, AsyncMethodMessage); return true; }
        if (!name.StartsWith("Task.", StringComparison.Ordinal)) return false;
        if (AllowedAsyncStatics.Contains(name)) return true;
        Report(instruction, function, name is "Task.Run" or "Task.StartNew" or "Task.Factory" or "Task.Factory.StartNew"
            ? ThreadMessage
            : name is "Task.WaitAll" or "Task.WaitAny" ? BlockingMessage : AsyncMethodMessage);
        return true;
    }

    private static string NormalizeStaticName(string name)
    {
        const string methodPrefix = "\u0001staticmethod:";
        const string classPrefix = "\u0001staticclass:";
        if (name.StartsWith(methodPrefix, StringComparison.Ordinal)) return name[methodPrefix.Length..];
        if (name.StartsWith(classPrefix, StringComparison.Ordinal)) return name[classPrefix.Length..];
        return name;
    }

    // 未绑定的普通调用在运行期会回退到 VM 构造函数或全局原生注册表；只有索引真实指向同名用户函数才放行。
    private void CheckDirectCallName(Instruction instruction, FunctionMetadata function, int index, string name, bool bound)
    {
        var normalized = NormalizeStaticName(name);
        if (IsThreadStaticName(normalized))
        {
            Report(instruction, function, ThreadMessage);
            return;
        }

        if (normalized == "Task" || normalized.StartsWith("Task.", StringComparison.Ordinal))
        {
            CheckBlockedTaskName(instruction, function, normalized);
            return;
        }

        if (!bound && normalized != "TaskCompletionSource" && ConcurrentGlobals.TryGetValue(normalized, out var message))
            Report(instruction, function, message);
    }

}
