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
    private const string AsyncMessage = "浏览器中暂不支持 async/await 与 Task";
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
            new("CaptureAsync", AsyncMessage),
            new("TaskCompletionSource", AsyncMessage),
            .. AsyncSequenceCatalog.All.Select(operation => new KeyValuePair<string, string>(operation.Name, AsyncMessage)),
        ],
        StringComparer.OrdinalIgnoreCase);

    // 异步序列与 Task 的实例方法，编译结果是普通的方法调用。Task 方法另有小写别名，因此不区分大小写。
    private static readonly HashSet<string> AsyncMethods = new(
        [
            .. AsyncSequenceCatalog.All.Select(operation => operation.Name),
            "Await", "Then", "Catch", "Finally", "ContinueWith", "WithTimeout",
        ],
        StringComparer.OrdinalIgnoreCase);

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
    private readonly Dictionary<FunctionMetadata, int[][]> _successors = [];
    private readonly Dictionary<FunctionMetadata, int[][]> _normalSuccessors = [];
    private readonly Dictionary<FunctionMetadata, int[][]> _exceptionSuccessors = [];
    private readonly Dictionary<FunctionMetadata, bool[]> _reachable = [];

    private BytecodePreflight(BytecodeFile bytecode)
    {
        _bytecode = bytecode;
        _asyncFunctions = [.. bytecode.Functions.Where(function => function.IsAsync).Select(function => function.Name)];
        CollectGlobals();
        CollectCaptures();
        CollectTypeMetadata();
        AnalyzeReceivers();
    }

    /// <summary>返回全部不支持的用法，按源码位置排列，同一位置只报一次。</summary>
    public static IReadOnlyList<PlaygroundDiagnostic> Scan(BytecodeFile bytecode)
    {
        var scan = new BytecodePreflight(bytecode);
        // 编译器把类、混入和扩展的方法体也登记在这个列表里，不需要另外遍历元数据。
        foreach (var function in bytecode.Functions)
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
        HashSet<FunctionMetadata> methods =
        [
            .. _bytecode.Classes.SelectMany(type => type.Methods.Concat(type.StaticMethods)).Select(method => method.Function),
            .. _bytecode.Mixins.SelectMany(mixin => mixin.Methods).Select(method => method.Function),
        ];
        _nonClassDeclaredGlobals.UnionWith(_bytecode.Functions.Where(function => !methods.Contains(function)).Select(function => function.Name));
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
        foreach (var function in _bytecode.Functions)
            foreach (var captured in function.CapturedVariables)
            {
                _captures.Add((function, captured));
                _allCapturedNames.Add(captured);
            }

        foreach (var instruction in _bytecode.Functions.SelectMany(function => function.Instructions))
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
            case OpCode.Await or OpCode.AwaitUncancellable or OpCode.AwaitYield or OpCode.CallAsync
                or OpCode.NewTask or OpCode.NewAsyncGenerator or OpCode.CallAsyncGenerator:
                Report(instruction, function, AsyncMessage);
                break;
            case >= OpCode.ThreadCreate and <= OpCode.ThreadDispose:
                Report(instruction, function, ThreadMessage);
                break;
            case OpCode.LoadExtern or OpCode.CallExtern or OpCode.ImportNative:
                Report(instruction, function, NativeMessage);
                break;
            case OpCode.LoadModule when instruction.Operand is string module:
                CheckModule(instruction, function, module);
                break;
            case OpCode.MakeFunction or OpCode.MakeClosure:
                CheckAsyncLambda(instruction, function);
                break;
            case OpCode.LoadGlobal or OpCode.NewObject:
                foreach (var name in Names(instruction.Operand))
                    CheckDeclaredName(instruction, function, index, name);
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

    // 按真实接收者来源判定方法调用：未知、混合或未声明对应成员的接收者不得豁免受限异步方法。
    private void CheckMethod(FunctionMetadata function, int index, string method, ReceiverType receiver)
    {
        var reject = receiver.Kind switch
        {
            ReceiverKind.UserInstance or ReceiverKind.UserThis =>
                HasAsyncInstanceMethod(receiver.Name, method, includeSubclasses: receiver.Kind == ReceiverKind.UserThis) ||
                (!HasAnyInstanceMethod(receiver.Name, method, includeSubclasses: receiver.Kind == ReceiverKind.UserThis) &&
                 (HasObjectExtension(method, isAsync: true) ||
                  (AsyncMethods.Contains(method) && !HasObjectExtension(method, isAsync: false)))),
            ReceiverKind.UserStatic =>
                HasStaticMethod(receiver.Name, method, isAsync: true) ||
                (AsyncMethods.Contains(method) && !HasStaticMethod(receiver.Name, method, isAsync: false)),
            ReceiverKind.BuiltIn =>
                HasBuiltInExtension(receiver.Name, method, isAsync: true) ||
                (AsyncMethods.Contains(method) && !IsAllowedBuiltInExtension(receiver.Name, method)),
            _ => AsyncMethods.Contains(method) || _asyncMembers.Contains(method),
        };
        if (reject) Report(function.Instructions[index], function, AsyncMessage);
    }

    private void CheckSuperMethod(FunctionMetadata function, int index, string superMethod)
    {
        var reject = !_methodOwnerClass.TryGetValue(function, out var ownerClass) || string.IsNullOrEmpty(ownerClass.BaseClassName)
            ? AsyncMethods.Contains(superMethod) || _asyncMembers.Contains(superMethod)
            : HasAsyncInstanceMethod(ownerClass.BaseClassName, superMethod, includeSubclasses: false) ||
              (AsyncMethods.Contains(superMethod) && !HasNonAsyncInstanceMethod(ownerClass.BaseClassName, superMethod, includeClassExtensions: false));
        if (reject) Report(function.Instructions[index], function, AsyncMessage);
    }

    private IEnumerable<ClassMetadata> WalkHierarchy(string className)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        for (var current = className; !string.IsNullOrEmpty(current) && visited.Add(current) && _classByName.TryGetValue(current, out var type); current = type.BaseClassName)
            yield return type;
    }

    private bool HasAsyncInstanceMethod(string className, string methodName, bool includeSubclasses)
    {
        if (WalkHierarchy(className).Any(type => ClassHasMethod(type, methodName, isAsync: true, includeClassExtensions: true)))
            return true;
        if (!includeSubclasses) return false;
        var queue = new Queue<string>([className]);
        var visited = new HashSet<string>(StringComparer.Ordinal) { className };
        while (queue.Count > 0)
            if (_subclassesByBase.TryGetValue(queue.Dequeue(), out var subclasses))
                foreach (var sub in subclasses)
                    if (visited.Add(sub.Name))
                    {
                        if (ClassHasMethod(sub, methodName, isAsync: true, includeClassExtensions: true)) return true;
                        queue.Enqueue(sub.Name);
                    }
        return false;
    }

    private bool HasNonAsyncInstanceMethod(string className, string methodName, bool includeClassExtensions) =>
        WalkHierarchy(className).Any(type => ClassHasMethod(type, methodName, isAsync: false, includeClassExtensions));

    private bool HasAnyInstanceMethod(string className, string methodName, bool includeSubclasses)
    {
        if (WalkHierarchy(className).Any(type => ClassHasMethod(type, methodName, isAsync: false, includeClassExtensions: true) ||
                                                 ClassHasMethod(type, methodName, isAsync: true, includeClassExtensions: true)))
            return true;
        if (!includeSubclasses) return false;
        var queue = new Queue<string>([className]);
        var visited = new HashSet<string>(StringComparer.Ordinal) { className };
        while (queue.Count > 0)
            if (_subclassesByBase.TryGetValue(queue.Dequeue(), out var subclasses))
                foreach (var sub in subclasses)
                    if (visited.Add(sub.Name))
                    {
                        if (ClassHasMethod(sub, methodName, isAsync: false, includeClassExtensions: true) ||
                            ClassHasMethod(sub, methodName, isAsync: true, includeClassExtensions: true))
                            return true;
                        queue.Enqueue(sub.Name);
                    }
        return false;
    }

    private bool ClassHasMethod(ClassMetadata type, string methodName, bool isAsync, bool includeClassExtensions) =>
        type.Methods.Any(method => method.Name == methodName && method.Function.IsAsync == isAsync) ||
        FindMixinMethod(type.Mixins, methodName)?.Function.IsAsync == isAsync ||
        (includeClassExtensions && _bytecode.Extensions.Any(ext =>
            ext.TargetTypeName == type.Name &&
            ext.Methods.Any(method => ExtractExtensionMethodName(method.Name) == methodName && method.IsAsync == isAsync)));

    private bool HasObjectExtension(string methodName, bool isAsync) =>
        _bytecode.Extensions.Any(ext =>
            NormalizeBuiltInTypeName(ext.TargetTypeName) == "object" &&
            ext.Methods.Any(method => ExtractExtensionMethodName(method.Name) == methodName && method.IsAsync == isAsync));

    // VM visits the ordered direct mixins depth first, selecting the first named method.
    private MethodMetadata? FindMixinMethod(IReadOnlyList<string> names, string methodName)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(names.Reverse());
        while (pending.TryPop(out var name))
        {
            if (!visited.Add(name) || !_mixinByName.TryGetValue(name, out var mixin)) continue;
            if (mixin.Methods.FirstOrDefault(method => method.Name == methodName) is { } method) return method;
            foreach (var parent in mixin.Mixins.AsEnumerable().Reverse()) pending.Push(parent);
        }
        return null;
    }

    private bool HasStaticMethod(string className, string methodName, bool isAsync) =>
        WalkHierarchy(className).Any(type => type.StaticMethods.Any(method => method.Name == methodName && method.Function.IsAsync == isAsync));

    private bool HasBuiltInExtension(string builtInName, string methodName, bool isAsync) =>
        _bytecode.Extensions.Any(ext =>
            (NormalizeBuiltInTypeName(ext.TargetTypeName) == builtInName ||
             (NormalizeBuiltInTypeName(ext.TargetTypeName) == "object" &&
              builtInName is "string" or "int" or "double" or "bool" or "char" or "list" or "array" or "dict" or "tuple" or "range")) &&
            ext.Methods.Any(method => ExtractExtensionMethodName(method.Name) == methodName && method.IsAsync == isAsync));

    private bool IsAllowedBuiltInExtension(string builtInName, string methodName) =>
        !(builtInName is "list" or "array" or "range" &&
          string.Equals(methodName, AsyncSequenceCatalog.AsAsync.Name, StringComparison.OrdinalIgnoreCase)) &&
        HasBuiltInExtension(builtInName, methodName, isAsync: false);

    private static string NormalizeBuiltInTypeName(string typeName) =>
        typeName.ToLowerInvariant() is "dictionary" ? "dict" : typeName.ToLowerInvariant();

    private void CheckModule(Instruction instruction, FunctionMetadata function, string module)
    {
        if (module == DynamicModuleName) Report(instruction, function, ImportPreflight.DynamicImportMessage);
        else if (ImportPreflight.Explain(module) is { } message) Report(instruction, function, message);
    }

    // 具名 async 函数只声明不调用是允许的；async lambda 一经求值就是值，之后的调用无法再识别。
    private void CheckAsyncLambda(Instruction instruction, FunctionMetadata function)
    {
        var index = instruction.Operand switch
        {
            int direct => direct,
            object?[] { Length: > 0 } operands when operands[0] is int first => first,
            _ => -1,
        };
        if ((uint)index < (uint)_bytecode.Functions.Count && _bytecode.Functions[index] is { IsAsync: true } target && target.Name.StartsWith('<'))
            Report(instruction, function, AsyncMessage, target);
    }

    private void CheckDeclaredName(Instruction instruction, FunctionMetadata function, int index, string name)
    {
        if (IsAsyncName(name)) Report(instruction, function, AsyncMessage);
        else if (ConcurrentGlobals.TryGetValue(name, out var message) &&
                 !_declaredGlobals.Contains(name) && !_captures.Contains((function, name)) &&
                 !HasProvableUserGlobal(function, index, name))
            Report(instruction, function, message);
    }

    // 直接原生分派没有任何用户绑定重载；即使同名声明、捕获或全局赋值存在也必须拦截。
    private void CheckNativeName(Instruction instruction, FunctionMetadata function, string name)
    {
        if (IsThreadStaticName(name)) Report(instruction, function, ThreadMessage);
        else if (IsAsyncName(name)) Report(instruction, function, AsyncMessage);
        else if (ConcurrentGlobals.TryGetValue(name, out var message)) Report(instruction, function, message);
    }

    // 未绑定的普通调用在运行期会回退到 VM 构造函数或全局原生注册表；只有索引真实指向同名用户函数才放行。
    private void CheckDirectCallName(Instruction instruction, FunctionMetadata function, int index, string name, bool bound)
    {
        if (IsAsyncName(name)) Report(instruction, function, AsyncMessage);
        else if (!bound && ConcurrentGlobals.TryGetValue(name, out var message)) Report(instruction, function, message);
    }

    private bool IsAsyncName(string name) =>
        _asyncFunctions.Contains(name) || name == "Task" || name.StartsWith("Task.", StringComparison.Ordinal) ||
        name.EndsWith(":Task", StringComparison.Ordinal) || name.Contains(":Task.", StringComparison.Ordinal);

    private static bool IsThreadStaticName(string name) =>
        name == "Thread" || name.StartsWith("Thread.", StringComparison.Ordinal) ||
        name.EndsWith(":Thread", StringComparison.Ordinal) || name.Contains(":Thread.", StringComparison.Ordinal);

    private static string? GetCallNativeName(object? operand) => operand switch
    {
        object?[] { Length: 2 } operands when operands[1] is string name => name,
        object?[] { Length: 4 } operands when operands[2] is string name => name,
        _ => null,
    };

    private void CheckCall(Instruction instruction, FunctionMetadata function, int index)
    {
        var (name, targetIndex) = ParseCall(instruction.Operand);
        if (name is null) return;
        CheckDirectCallName(instruction, function, index, name, targetIndex is int target && IsBoundUserFunction(target, name));
    }

    // Call 操作数：[argCount, funcName] 或 [argCount, funcName, funcIndex]；
    // 有命名参数时：[positionalCount, namedCount, funcName, namedArgNames, funcIndex]。
    private static (string? Name, int? FunctionIndex) ParseCall(object? operand)
    {
        if (operand is not object?[] operands) return (null, null);
        var name = operands.Length switch
        {
            2 or 3 when operands[1] is string unboundName => unboundName,
            4 or 5 when operands[2] is string namedName => namedName,
            _ => null,
        };
        var targetIndex = operands.Length switch
        {
            3 when operands[2] is int index => index,
            5 when operands[4] is int index => index,
            _ => (int?)null,
        };
        return (name, targetIndex);
    }

    // 只有真实 VM 索引快路径会直接调用的普通用户函数才可豁免受限同名调用。
    // 装饰器函数与需要闭包环境的函数必须按名重新绑定，不能凭索引豁免。
    private bool IsBoundUserFunction(int index, string name) =>
        (uint)index < (uint)_bytecode.Functions.Count &&
        _bytecode.Functions[index] is { IsAsync: false, IsDecorated: false, NeedsClosureEnvironment: false } target &&
        string.Equals(target.Name, name, StringComparison.Ordinal);

    private static IEnumerable<string> Names(object? operand) => operand switch
    {
        string name => [name],
        object?[] operands => operands.OfType<string>(),
        _ => [],
    };

    private void Report(Instruction instruction, FunctionMetadata function, string message, FunctionMetadata? target = null)
    {
        var position = target is { DeclarationPosition.Line: > 0 } ? target.DeclarationPosition : function.DeclarationPosition;
        var hasOwnPosition = instruction.LineNumber is > 0;
        _diagnostics.Add(new PlaygroundDiagnostic(
            PlaygroundSeverity.Error,
            PlaygroundErrorCodes.Unsupported,
            message,
            hasOwnPosition ? instruction.LineNumber!.Value : position.Line,
            hasOwnPosition ? instruction.ColumnNumber ?? 0 : position.Column));
    }
}
