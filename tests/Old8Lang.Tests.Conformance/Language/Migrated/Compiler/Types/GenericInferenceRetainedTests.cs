using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Types;

/// <summary>
/// 泛型函数隐式类型实参的递归、转发与嵌套推断保留：IL 对复用特化会向 stdout 打印
/// [DEBUG] Reusing existing specialization（见 changes/Todo.md），无法收敛为共享 stdout。
/// </summary>
public class GenericInferenceRetainedTests
{
    private const string Code = """
        func identity<T>(value:T) -> T {
            return value
        }

        func second<T>(a:T, b:T) -> T {
            return b
        }

        func countDown<T>(a:T, b:T) -> T {
            if a <= 0 {
                return b
            }
            return countDown(a - 1, b)
        }

        func wrap<T>(value:T) -> T {
            return value
        }

        func produce() -> string {
            return "ok"
        }

        func caller() -> string {
            return identity(produce())
        }

        func identityExplicit<T>(value:T) -> T {
            return value
        }

        func relay<T>(value:T) -> T {
            return identityExplicit<T>(value)
        }

        func makePair<K, V>(key:K, value:V) -> string {
            return key.ToStr() + "," + value.ToStr()
        }

        func getFirst<T>(arr:object) -> T {
            return arr[0]
        }

        x:int <- 42

        func fromParameter(v:double) -> double {
            return identity(v)
        }

        func fromLocal() -> string {
            s:string <- "hi"
            return identity(s)
        }

        PrintLine(second(1, 2.5))
        PrintLine(identity(x))
        PrintLine(fromParameter(1.5))
        PrintLine(fromLocal())
        PrintLine(identity(produce()))
        PrintLine(caller())
        PrintLine(countDown(3, 7))
        PrintLine(wrap(identity(42)))
        PrintLine(wrap(identity("hi")))
        PrintLine(relay(5))
        PrintLine(relay("hi"))
        PrintLine(makePair<string, int>("age", 25))
        numbers <- [10, 20, 30]
        PrintLine(getFirst<int>(numbers))
        PrintLine(identity<int>(100))
        PrintLine(identity<string>("test"))
        PrintLine(identity<double>(2.5))
        PrintLine(identity<bool>(true))

        """;

    private const string Expected = "2.5\n42\n1.5\nhi\nok\nok\n7\n42\nhi\n5\nhi\nage,25\n10\n100\ntest\n2.5\ntrue\n";

    private static string Capture(Action action)
    {
        var original = TestOutput.Out;
        var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
    }

    [Fact]
    public void ImplicitTypeArguments_RecursiveAndForwardingTiers_AllModes()
    {
        var interp = new LangInterpreter();
        Assert.Equal(Expected, Capture(() => interp.Build(Code).Run(interp.Manager)));

        var ilInterp = new LangInterpreter();
        var ilStdout = Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(Code), "test", ilInterp)());
        var filtered = string.Join('\n', ilStdout.Split('\n').Where(line =>
            !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));
        Assert.Equal(Expected, filtered);

        var vmInterp = new LangInterpreter();
        Assert.Equal(Expected, Capture(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(new BytecodeCompiler().Compile(vmInterp.Build(Code))).Execute()));
    }

    private const string ForwardedCode = """
        func MapList<A, B>(items:list<A>, fn:function<A, B>) -> list<B> {
            out <- {}
            for item in items { out.Add(fn(item)) }
            return out
        }

        func ForwardDirect<A, B>(items:list<A>, fn:function<A, B>) -> list<B> {
            return MapList(items, fn)
        }

        func ForwardMap<A, B>(items:list<A>, fn:function<A, B>) -> list<B> {
            return MapList(items, (x) -> fn(x))
        }

        func ForwardTwice<A, B, C>(items:list<A>, f:function<A, B>, g:function<B, C>) -> list<C> {
            middle:list<B> <- ForwardDirect(items, f)
            return ForwardDirect(middle, g)
        }

        func ForwardMapTwice<A, B, C>(items:list<A>, f:function<A, B>, g:function<B, C>) -> list<C> {
            middle:list<B> <- ForwardMap(items, f)
            return ForwardMap(middle, g)
        }

        func ApplyFn<A, B>(fn:function<A, B>, value:A) -> B {
            return fn(value)
        }

        func ApplyWrapper<A, B>(fn:function<A, B>, value:A) -> B {
            return ApplyFn(fn, value)
        }

        func UseLocal(nums:list<int>) -> list<int> {
            step:function<int, int> <- (x:int) -> x + 5
            return ForwardDirect(nums, step)
        }

        func DynApply(fn, value) {
            return fn(value)
        }

        nums:list<int> <- {1, 2, 3}
        words:list<string> <- {"a", "b"}
        inc:function<int, int> <- (x:int) -> x + 1
        shout:function<string, string> <- (s:string) -> s + "!"

        PrintLine(ForwardDirect(nums, inc))
        PrintLine(ForwardDirect(nums, (x) -> x + 1))
        PrintLine(ForwardMap(nums, (x) -> x + 1))
        PrintLine(ForwardDirect(words, shout))
        PrintLine(ForwardMap(words, (s) -> s + "!"))
        PrintLine(ForwardTwice(nums, inc, (x) -> x * 2))
        PrintLine(ForwardMapTwice(words, shout, (s) -> s + "?"))
        PrintLine(ApplyFn(inc, 10))
        PrintLine(ApplyWrapper((x) -> x * 3, 4))
        PrintLine(ForwardDirect<int, int>(nums, (x:int) -> x + 2))
        PrintLine(ForwardMap<string, string>(words, (s:string) -> s + "?"))
        PrintLine(UseLocal(nums))
        PrintLine(DynApply((x) -> x + 1, 1))
        PrintLine("R3_FORWARD_OK")
        """;

    private const string ForwardedExpected = "[2, 3, 4]\n[2, 3, 4]\n[2, 3, 4]\n[\"a!\", \"b!\"]\n" +
        "[\"a!\", \"b!\"]\n[4, 6, 8]\n[\"a!?\", \"b!?\"]\n11\n12\n[3, 4, 5]\n" +
        "[\"a?\", \"b?\"]\n[6, 7, 8]\n2\nR3_FORWARD_OK\n";

    private static string FilterIlOutput(string output) =>
        string.Join('\n', output.Split('\n').Where(line =>
            !line.StartsWith("[DEBUG]") && !line.StartsWith("[编译信息]")));

    [Fact]
    public void ForwardedFunctionTypes_DirectWrappedTwiceAndDynamicFallback_AllModes()
    {
        var interp = new LangInterpreter();
        Assert.Equal(ForwardedExpected, Capture(() => interp.Build(ForwardedCode).Run(interp.Manager)));

        var ilInterp = new LangInterpreter();
        Assert.Equal(ForwardedExpected, FilterIlOutput(Capture(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(ForwardedCode), "test", ilInterp)())));

        var vmInterp = new LangInterpreter();
        Assert.Equal(ForwardedExpected, Capture(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(new BytecodeCompiler().Compile(vmInterp.Build(ForwardedCode))).Execute()));
    }

    [Fact]
    public void ForwardedFunctionTypes_UnannotatedGenericForwarding_RejectsConservativelyInAllModes()
    {
        const string code = """
            func MapList<T, U>(items:list<T>, selector:function<T, U>) -> list<U> {
                out <- {}
                for item in items { out.Add(selector(item)) }
                return out
            }

            func ForwardDyn(items, fn) {
                return MapList(items, fn)
            }

            nums:list<int> <- {1, 2, 3}
            PrintLine(ForwardDyn(nums, (x) -> x + 1))
            """;

        var interpreter = new LangInterpreter();
        var interpreterError = CaptureError(() => interpreter.Build(code).Run(interpreter.Manager));
        Assert.Contains("无法推断泛型函数", interpreterError.ToString());

        var ilInterpreter = new LangInterpreter();
        var ilError = CaptureError(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)());
        Assert.Contains("无法推断泛型函数", ilError.ToString());

        var vmInterpreter = new LangInterpreter();
        var vmError = CaptureError(() =>
            new Old8Lang.Bytecode.VM.VirtualMachine(new BytecodeCompiler().Compile(vmInterpreter.Build(code))).Execute());
        Assert.Contains("无法推断泛型函数", vmError.ToString());
    }

    private static Exception CaptureError(Action action)
    {
        var original = TestOutput.Out;
        var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
        }
        catch (Exception ex)
        {
            return ex;
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        throw new InvalidOperationException("期望泛型转发保守拒绝，但执行成功。");
    }
}
