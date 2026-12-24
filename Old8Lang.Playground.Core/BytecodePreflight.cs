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
internal sealed class BytecodePreflight
{
    private const string AsyncMessage = "浏览器中暂不支持 async/await 与 Task";
    private const string ThreadMessage = "浏览器中不支持线程";
    private const string NativeMessage = "浏览器中不支持 extern 与 native";
    private const string DynamicModuleName = "__dynamic_module__";

    // 这些全局函数会创建任务、线程或异步序列，但编译结果只是普通调用。
    private static readonly Dictionary<string, string> ConcurrentGlobals = new(
        [
            new("Spawn", ThreadMessage),
            new("spawn", ThreadMessage),
            new("CaptureAsync", AsyncMessage),
            new("TaskCompletionSource", AsyncMessage),
            .. AsyncSequenceCatalog.All.Select(operation => new KeyValuePair<string, string>(operation.Name, AsyncMessage)),
        ],
        StringComparer.Ordinal);

    // 异步序列与 Task 的实例方法，编译结果是普通的方法调用。Task 方法另有小写别名，因此不区分大小写。
    private static readonly HashSet<string> AsyncMethods = new(
        [
            .. AsyncSequenceCatalog.All.Select(operation => operation.Name),
            "Await", "Then", "Catch", "Finally", "ContinueWith", "WithTimeout",
        ],
        StringComparer.OrdinalIgnoreCase);

    private readonly BytecodeFile _bytecode;
    private readonly HashSet<string> _declaredGlobals = new(StringComparer.Ordinal);
    private readonly HashSet<(FunctionMetadata Function, string Name)> _captures = [];
    private readonly HashSet<string> _asyncFunctions;
    private readonly HashSet<string> _declaredMembers = new(StringComparer.Ordinal);
    private readonly HashSet<string> _asyncMembers = new(StringComparer.Ordinal);
    private readonly List<PlaygroundDiagnostic> _diagnostics = [];

    private BytecodePreflight(BytecodeFile bytecode)
    {
        _bytecode = bytecode;
        _asyncFunctions = [.. bytecode.Functions.Where(function => function.IsAsync).Select(function => function.Name)];
        CollectGlobals();
        CollectCaptures();
        CollectMembers();
    }

    /// <summary>返回全部不支持的用法，按源码位置排列，同一位置只报一次。</summary>
    public static IReadOnlyList<PlaygroundDiagnostic> Scan(BytecodeFile bytecode)
    {
        var scan = new BytecodePreflight(bytecode);
        // 编译器把类、混入和扩展的方法体也登记在这个列表里，不需要另外遍历元数据。
        foreach (var function in bytecode.Functions)
        {
            for (var index = 0; index < function.Instructions.Count; index++)
                scan.Check(function, index);
        }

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
        _declaredGlobals.UnionWith(_bytecode.Functions.Where(function => !methods.Contains(function)).Select(function => function.Name));
        _declaredGlobals.UnionWith(_bytecode.Classes.Select(type => type.Name));
        _declaredGlobals.UnionWith(_bytecode.Dependencies.Select(dependency => dependency.ModuleAlias).OfType<string>());
        _declaredGlobals.UnionWith(_bytecode.Dependencies
            .SelectMany(dependency => dependency.ImportedSymbols ?? [])
            .Select(symbol => symbol.EffectiveName));
        _declaredGlobals.UnionWith(OperandNames(OpCode.StoreGlobal));
    }

    // 闭包按名字读取捕获的外层局部变量，指令与读取全局变量相同。
    private void CollectCaptures()
    {
        foreach (var instruction in _bytecode.Functions.SelectMany(function => function.Instructions))
        {
            if (instruction.OpCode != OpCode.MakeClosure || instruction.Operand is not object?[] { Length: > 0 } operands ||
                operands[0] is not int index || index < 0 || index >= _bytecode.Functions.Count)
            {
                continue;
            }

            var target = _bytecode.Functions[index];
            foreach (var name in operands.OfType<string>().Concat(operands.OfType<string[]>().SelectMany(names => names)))
                _captures.Add((target, name));
        }
    }

    private IEnumerable<string> OperandNames(OpCode opCode) => _bytecode.Functions
        .SelectMany(function => function.Instructions)
        .Where(instruction => instruction.OpCode == opCode)
        .Select(instruction => instruction.Operand)
        .OfType<string>();

    // 用户声明的方法，以及可能存放函数值的字段。
    private void CollectMembers()
    {
        foreach (var type in _bytecode.Classes)
        {
            foreach (var method in type.Methods.Concat(type.StaticMethods))
                AddMember(method.Name, method.Function.IsAsync);
            _declaredMembers.UnionWith(type.DeclaredMemberPositions.Keys);
            _declaredMembers.UnionWith(type.Fields.Concat(type.StaticFields).Select(field => field.Name));
            _declaredMembers.UnionWith(type.RecordFields.Select(field => field.Name));
            _declaredMembers.UnionWith(type.UnionTags.Select(tag => tag.Name));
        }

        foreach (var mixin in _bytecode.Mixins)
        {
            foreach (var method in mixin.Methods)
                AddMember(method.Name, method.Function.IsAsync);
            _declaredMembers.UnionWith(mixin.Fields.Select(field => field.Name));
        }

        // 扩展方法的函数名形如“目标类型$方法名”。
        foreach (var method in _bytecode.Extensions.SelectMany(extension => extension.Methods))
            AddMember(method.Name[(method.Name.LastIndexOf('$') + 1)..], method.IsAsync);

        // 未在类中声明、直接赋值的字段。
        _declaredMembers.UnionWith(OperandNames(OpCode.SetField));
    }

    private void AddMember(string name, bool isAsync)
    {
        _declaredMembers.Add(name);
        if (isAsync) _asyncMembers.Add(name);
    }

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
            case OpCode.LoadGlobal or OpCode.Call or OpCode.CallNative or OpCode.NewObject:
                // 编译期已绑定到用户函数的调用，最后一个操作数是函数索引。
                var bound = instruction.Operand is object?[] { Length: > 0 } call && call[^1] is >= 0;
                foreach (var name in Names(instruction.Operand))
                    CheckName(instruction, function, name, bound);
                break;
            // 操作数是 [实参个数（含接收者）, 方法名, ...]。命名实参的名字排在方法名之后，不能参与判断。
            case OpCode.CallMethod when instruction.Operand is object?[] { Length: >= 2 } operands && operands[1] is string method:
                CheckMethod(function, index, method, hasArguments: operands[0] is not 1);
                break;
            case OpCode.CallSpread when instruction.Operand is object?[] { Length: >= 6 } spread && spread[3] is string callee:
                CheckSpreadCall(function, index, spread[0], callee, bound: spread[5] is >= 0);
                break;
        }
    }

    // 带实参展开的调用，操作数是 [种类, 实参个数, 命名实参个数, 名称, 命名实参名, 函数索引, 展开标记]。
    private void CheckSpreadCall(FunctionMetadata function, int index, object? kind, string callee, bool bound)
    {
        switch (kind)
        {
            // 局部变量或表达式中的函数值，名称不代表全局函数；值的来源在读取处检查。
            case 1:
                break;
            // 实例方法与 super 方法。
            case 2 or 3:
                CheckMethod(function, index, callee, hasArguments: true);
                break;
            default:
                CheckName(function.Instructions[index], function, callee, bound);
                break;
        }
    }

    // 字节码不带接收者类型。用户声明过同名成员时放行，除非能确定接收者是自带 AsAsync 的内置序列。
    private void CheckMethod(FunctionMetadata function, int index, string method, bool hasArguments)
    {
        // 带实参时，紧邻调用之前的是实参而不是接收者，不能用来判断。
        var isBuiltInAsAsync = method == AsyncSequenceCatalog.AsAsync.Name && !hasArguments && IsBuiltInSequence(function, index);
        var isAsyncApi = AsyncMethods.Contains(method) && (isBuiltInAsAsync || !_declaredMembers.Contains(method));
        if (isAsyncApi || _asyncMembers.Contains(method))
            Report(function.Instructions[index], function, AsyncMessage);
    }

    /// <summary>无参调用的接收者是否确定为内置序列：字面量，或只被赋过序列字面量的顶层变量。</summary>
    private bool IsBuiltInSequence(FunctionMetadata function, int call)
    {
        if (TakesSequenceLiteral(function, call)) return true;
        if (call == 0 || IsJumpTarget(function, call) || !ReferenceEquals(function, _bytecode.GetEntryPoint()) ||
            function.Instructions[call - 1] is not { OpCode: OpCode.LoadGlobal, Operand: string variable })
        {
            return false;
        }

        var assigned = false;
        foreach (var writer in _bytecode.Functions)
        {
            for (var index = 0; index < writer.Instructions.Count; index++)
            {
                if (writer.Instructions[index] is not { OpCode: OpCode.StoreGlobal, Operand: string target } || target != variable)
                    continue;
                if (!TakesSequenceLiteral(writer, index)) return false;
                assigned = true;
            }
        }

        return assigned;
    }

    /// <summary>指令取用的栈顶值是否一定来自紧邻其前的序列字面量。</summary>
    private static bool TakesSequenceLiteral(FunctionMetadata function, int consumer) =>
        consumer > 0 && !IsJumpTarget(function, consumer) &&
        function.Instructions[consumer - 1].OpCode is OpCode.NewArray or OpCode.NewList or OpCode.NewRange;

    // 条件表达式等会从别处跳到这里，此时前一条指令不一定是值的来源。
    private static bool IsJumpTarget(FunctionMetadata function, int index) =>
        function.Instructions.Any(instruction =>
            instruction.OpCode is >= OpCode.Jump and <= OpCode.JumpIfTrue or OpCode.JumpIfFalseStrict
                or >= OpCode.BranchIfNotEqual and <= OpCode.BranchIfLess &&
            instruction.Operand is int target && target == index);

    private void CheckModule(Instruction instruction, FunctionMetadata function, string module)
    {
        if (module == DynamicModuleName)
            Report(instruction, function, ImportPreflight.DynamicImportMessage);
        else if (ImportPreflight.Explain(module) is { } message)
            Report(instruction, function, message);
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
        if (index < 0 || index >= _bytecode.Functions.Count) return;

        var target = _bytecode.Functions[index];
        if (target.IsAsync && target.Name.StartsWith('<'))
            Report(instruction, function, AsyncMessage, target);
    }

    private void CheckName(Instruction instruction, FunctionMetadata function, string name, bool bound)
    {
        if (_asyncFunctions.Contains(name) || name == "Task" || name.StartsWith("Task.", StringComparison.Ordinal) ||
            name.EndsWith(":Task", StringComparison.Ordinal) || name.Contains(":Task.", StringComparison.Ordinal))
        {
            Report(instruction, function, AsyncMessage);
        }
        else if (!bound && ConcurrentGlobals.TryGetValue(name, out var message) &&
                 !_declaredGlobals.Contains(name) && !_captures.Contains((function, name)))
        {
            Report(instruction, function, message);
        }
    }

    private static IEnumerable<string> Names(object? operand) => operand switch
    {
        string name => [name],
        object?[] operands => operands.OfType<string>(),
        _ => [],
    };

    private void Report(Instruction instruction, FunctionMetadata function, string message, FunctionMetadata? target = null)
    {
        var position = target is { DeclarationPosition.Line: > 0 }
            ? target.DeclarationPosition
            : function.DeclarationPosition;
        var hasOwnPosition = instruction.LineNumber is > 0;
        _diagnostics.Add(new PlaygroundDiagnostic(
            PlaygroundSeverity.Error,
            PlaygroundErrorCodes.Unsupported,
            message,
            hasOwnPosition ? instruction.LineNumber!.Value : position.Line,
            hasOwnPosition ? instruction.ColumnNumber ?? 0 : position.Column));
    }
}
