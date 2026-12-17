using System.Reflection;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Errors;

/// <summary>
/// S2 业务异常：类型注册、构造透传、super 校验、保留成员冲突、别名与模块身份。
/// </summary>
public partial class ErrorFoundationCrossModeTests
{
    private static Exception? UnwrapError(Exception? error)
    {
        while (error is TargetInvocationException { InnerException: { } inner })
        {
            error = inner;
        }

        return error;
    }

    private static T InWorkspace<T>(
        string mainCode,
        (string Name, string Code)[] files,
        Func<string, string, T> action)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-business-errors-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            foreach (var (name, code) in files)
            {
                File.WriteAllText(Path.Combine(tempDir, name), code);
            }

            var mainPath = Path.Combine(tempDir, "main.old8");
            File.WriteAllText(mainPath, mainCode);
            return action(mainPath, tempDir);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static void AssertAllModesInWorkspace(
        string expected,
        string mainCode,
        params (string Name, string Code)[] files)
    {
        InWorkspace<object?>(mainCode, files, (mainPath, tempDir) =>
        {
            var interpreter = RunInterpreter(mainCode, mainPath);
            Assert.Null(interpreter.Error);
            Assert.Equal(expected, interpreter.Output);

            var il = RunIl(mainCode, mainPath);
            Assert.Null(il.Error);
            Assert.Equal(expected, il.Output);

            var vm = RunVm(mainCode, mainPath, tempDir);
            Assert.Null(vm.Error);
            Assert.Equal(expected, vm.Output);
            return null;
        });
    }

    [Fact]
    public void TwoLevelBusinessInheritance_ParentCatchKeepsTypeFieldsAndData_AllModes()
    {
        const string code = """
            class BusinessError : RuntimeError { }
            class PaymentError : BusinessError {
                public OrderId <- ""
                public Amount <- 0
                public func Kind() { return "pay" }
            }
            err <- PaymentError("余额不足", "PAYMENT_BALANCE")
            err.OrderId <- "ORD-10001"
            err.Amount <- 500
            err.Data["k"] <- "v"
            orig <- err
            try {
                throw err
            } catch (BusinessError e) {
                PrintLine(typeof(e).Name)
                PrintLine(e.Message + ":" + e.ErrorCode + ":" + e.OrderId + ":" + e.Amount + ":" + e.Kind() + ":" + e.Data["k"])
                e.OrderId <- "ORD-20002"
                e.Data["k"] <- "v2"
                try {
                    throw e
                } catch (Exception inner) {
                    PrintLine(typeof(inner).Name + ":" + inner.OrderId + ":" + inner.Data["k"])
                }
            }
            PrintLine(orig.OrderId + ":" + orig.Data["k"])
            """;

        const string expected = """
            PaymentError
            余额不足:PAYMENT_BALANCE:ORD-10001:500:pay:v
            PaymentError:ORD-20002:v2
            ORD-20002:v2
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void ThreeLevelInheritance_CatchMiddleThenBase_AllModes()
    {
        const string code = """
            class BaseErr : RuntimeError {
                public BaseField <- "bf"
            }
            class MidErr : BaseErr {
                public MidField <- "mf"
            }
            class LeafErr : MidErr {
                public LeafField <- "lf"
            }
            x <- LeafErr("m", "CODE")
            PrintLine(typeof(x).Name + ":" + x.Message + ":" + x.ErrorCode + ":" + x.BaseField + ":" + x.MidField + ":" + x.LeafField)
            try {
                throw x
            } catch (MidErr e) {
                PrintLine("mid:" + typeof(e).Name + ":" + e.LeafField + ":" + e.MidField + ":" + e.BaseField)
                try {
                    throw e
                } catch (BaseErr p) {
                    PrintLine("base:" + typeof(p).Name + ":" + p.LeafField + ":" + p.Message)
                }
            }
            """;

        const string expected = """
            LeafErr:m:CODE:bf:mf:lf
            mid:LeafErr:lf:mf:bf
            base:LeafErr:lf:m
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void ImplicitSubclassInitAndNamedForwarding_AllModes()
    {
        const string code = """
            class MyErr : RuntimeError {
                public func init(m) {
                    super.init(m, "MY")
                }
            }
            class ChildNoInit : MyErr {
                public Extra <- "e"
            }
            a <- ChildNoInit("msg")
            PrintLine(typeof(a).Name + ":" + a.Message + ":" + a.ErrorCode + ":" + a.Extra)
            class ChildNamed : MyErr {
                public Tag <- ""
                public func init(m, tag) {
                    super.init(m)
                    Tag <- tag
                }
            }
            b <- ChildNamed("hello", tag: "T1")
            PrintLine(typeof(b).Name + ":" + b.Message + ":" + b.Tag)
            c <- ChildNamed(m: "hello2", tag: "T2")
            PrintLine(typeof(c).Name + ":" + c.Message + ":" + c.Tag)
            class DefaultErr : RuntimeError {
            }
            d <- DefaultErr(message: "named-default", errorCode: "ND")
            PrintLine(typeof(d).Name + ":" + d.Message + ":" + d.ErrorCode)
            """;

        const string expected = """
            ChildNoInit:msg:MY:e
            ChildNamed:hello:T1
            ChildNamed:hello2:T2
            DefaultErr:named-default:ND
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void ExplicitInit_SuperCountFailureAndInheritedFields_AllModes()
    {
        const string code = """
            class NoSuper : RuntimeError {
                public Tag <- "ns"
                public func init(m) {
                    Tag <- "set"
                }
            }
            try {
                x <- NoSuper("m")
                PrintLine("NO-SUPER-LEAK:" + x.Tag)
            } catch (e) {
                PrintLine("no-super:" + typeof(e).Name + ":" + e.ErrorCode + ":" + e.Message)
            }
            class TwiceSuper : RuntimeError {
                public func init(m) {
                    super.init(m)
                    super.init(m)
                }
            }
            try {
                y <- TwiceSuper("m")
                PrintLine("TWICE-LEAK")
            } catch (e) {
                PrintLine("twice:" + typeof(e).Name + ":" + e.ErrorCode + ":" + e.Message)
            }
            class BaseFail : RuntimeError {
                public func init(m) {
                    super.init(null)
                }
            }
            try {
                z <- BaseFail("m")
                PrintLine("FAIL-LEAK")
            } catch (e) {
                PrintLine("base-fail:" + typeof(e).Name + ":" + e.ErrorCode + ":" + e.Message)
            }
            class BranchNoSuper : RuntimeError {
                public func init(m, flag) {
                    if flag {
                        super.init(m, "BR")
                    }
                }
            }
            try {
                b1 <- BranchNoSuper("ok", true)
                PrintLine("branch-true:" + b1.Message + ":" + b1.ErrorCode)
                b2 <- BranchNoSuper("bad", false)
                PrintLine("BRANCH-LEAK:" + b2.Message)
            } catch (e) {
                PrintLine("branch-false:" + typeof(e).Name + ":" + e.ErrorCode + ":" + e.Message)
            }
            class MidBase : RuntimeError {
                public BaseField <- "bf"
                public func init(m, code) {
                    super.init(m, code)
                }
                public func BaseKind() { return "bk" }
            }
            class NoInitChild : MidBase {
                public ChildField <- "cf"
            }
            n <- NoInitChild("inherit-msg", "IERR")
            PrintLine("no-init:" + typeof(n).Name + ":" + n.Message + ":" + n.ErrorCode + ":" + n.BaseField + ":" + n.ChildField + ":" + n.BaseKind())
            class OwnCodeChild : MidBase {
                public func init(m) {
                    super.init(m, "OWN_CODE")
                }
            }
            o <- OwnCodeChild("own")
            try {
                throw o
            } catch (MidBase p) {
                PrintLine("parent-catch:" + typeof(p).Name + ":" + p.Message + ":" + p.ErrorCode)
            }
            """;

        const string expected = """
            no-super:ConstructorError:CONSTRUCTOR_ERROR:类 'NoSuper' 的构造函数错误: 类 'NoSuper' 的 init 正常返回前必须调用一次 super.init 初始化异常基部
            twice:ConstructorError:CONSTRUCTOR_ERROR:类 'TwiceSuper' 的构造函数错误: 类 'TwiceSuper' 重复调用 super.init：异常基部已初始化
            base-fail:TypeError:TYPE_ERROR:类型不匹配: 期望 string，但得到 Null
            branch-true:ok:BR
            branch-false:ConstructorError:CONSTRUCTOR_ERROR:类 'BranchNoSuper' 的构造函数错误: 类 'BranchNoSuper' 的 init 正常返回前必须调用一次 super.init 初始化异常基部
            no-init:NoInitChild:inherit-msg:IERR:bf:cf:bk
            parent-catch:OwnCodeChild:own:OWN_CODE
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void ReservedDiagnosticMembers_ConflictWithTypeErrorAndPosition_AllModes()
    {
        var cases = new (string Code, string Member, int Column)[]
        {
            // SourcePosition 列从 0 起算：诊断显示为 2:12 / 2:17 / 2:19。
            ("class BadErr : RuntimeError {\n    public Message <- \"x\"\n}\nPrintLine(\"after\")", "Message", 11),
            ("class BadErr : RuntimeError {\n    public func Format() { return \"x\" }\n}\nPrintLine(\"after\")", "Format", 16),
            ("class BadErr : RuntimeError {\n    public static Data <- \"x\"\n}\nPrintLine(\"after\")", "Data", 18)
        };

        foreach (var (code, member, column) in cases)
        {
            var (interpreter, il, vm) = RunAllModes(code);
            foreach (var result in new[] { interpreter, il, vm })
            {
                Assert.Equal(string.Empty, result.Output);
                Assert.IsType<TypeError>(UnwrapError(result.Error));
                var error = (Old8Exception)UnwrapError(result.Error)!;
                Assert.Equal("TYPE_ERROR", error.ErrorCode);
                Assert.Equal($"类 'BadErr' 声明的成员 '{member}' 与异常诊断保留成员冲突", error.OriginalMessage);
                Assert.Equal(2, error.Position.Line);
                Assert.Equal(column, error.Position.Column);
            }
        }
    }

    [Fact]
    public void PlainSameNameClass_IsNotBusinessException_AllModes()
    {
        const string code = """
            class FakeError {
                public Value <- "v"
                public func Kind() { return "plain" }
            }
            class RealErr : RuntimeError { }
            f <- FakeError()
            r <- RealErr("real")
            PrintLine(typeof(f).Name + ":" + f.Value + ":" + f.Kind())
            PrintLine(typeof(r).Name + ":" + r.Message + ":" + r.ErrorCode)
            try {
                throw f
            } catch (RealErr e) {
                PrintLine("WRONG")
            } catch (e) {
                PrintLine("plain-caught:" + typeof(e).Name)
            }
            try {
                throw r
            } catch (FakeError e) {
                PrintLine("WRONG2")
            } catch (RealErr e) {
                PrintLine("real-caught:" + typeof(e).Name + ":" + e.Message)
            }
            """;

        const string expected = """
            FakeError:v:plain
            RealErr:real:RUNTIME_ERROR
            plain-caught:FakeError
            real-caught:RealErr:real
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void LocalValueErrorAndErrorFunctions_KeepShadowing_AllModes()
    {
        const string code = """
            func ValueError(x: string) -> string {
                return "fn:" + x
            }
            func Error(x: string) -> string {
                return "errfn:" + x
            }
            PrintLine(ValueError("v"))
            PrintLine(Error("e"))
            class MyBiz : RuntimeError {
                public V <- 1
            }
            try {
                throw MyBiz("m")
            } catch (MyBiz c) {
                PrintLine("caught:" + c.Message + ":" + c.V.ToStr())
            } catch (Exception e) {
                PrintLine("fallback:" + e.Message)
            }
            """;

        const string expected = """
            fn:v
            errfn:e
            caught:m:1
            """;

        AssertAllModes(expected, code);
    }

    [Fact]
    public void SelectiveAliasImport_BusinessIdentityAndCatch_AllModes()
    {
        const string module = """
            class SameError : RuntimeError {
                public Tag <- "A"
            }
            """;

        const string main = """
            import { SameError as AError } from "./mod_a.old8"
            a <- AError("from-a", "CODE_A")
            PrintLine(typeof(a).Name + ":" + a.Message + ":" + a.ErrorCode + ":" + a.Tag)
            try {
                throw a
            } catch (AError e) {
                PrintLine("caught:" + typeof(e).Name + ":" + e.Tag)
            } catch (Exception e) {
                PrintLine("fallback:" + typeof(e).Name)
            }
            """;

        const string expected = """
            SameError:from-a:CODE_A:A
            caught:SameError:A
            """;

        AssertAllModesInWorkspace(expected, main, ("mod_a.old8", module));
    }

    [Fact]
    public void AliasedImportedBusinessParent_InheritanceAndCatch_AllModes()
    {
        const string module = """
            class BaseBiz : RuntimeError {
                public Tag <- "base"
            }
            """;

        const string main = """
            import { BaseBiz as B } from "./base_biz.old8"
            class ChildBiz : B {
                public Extra <- "child"
            }
            e <- ChildBiz("msg", "CODE")
            PrintLine(typeof(e).Name + ":" + e.Message + ":" + e.ErrorCode + ":" + e.Tag + ":" + e.Extra)
            try {
                throw e
            } catch (B p) {
                PrintLine("caught-B:" + typeof(p).Name + ":" + p.Tag + ":" + p.Extra)
            } catch (Exception f) {
                PrintLine("fallback-B:" + typeof(f).Name)
            }
            """;

        const string expected = """
            ChildBiz:msg:CODE:base:child
            caught-B:ChildBiz:base:child
            """;

        AssertAllModesInWorkspace(expected, main, ("base_biz.old8", module));
    }

    [Fact]
    public void SameNameBusinessClassInTwoModules_ModuleAlias_AllModes()
    {
        const string modA = """
            class SameError : RuntimeError {
                public Tag <- "A"
            }
            func MakeA() {
                return SameError("from-a", "CODE_A")
            }
            func CatchA(x) {
                try {
                    throw x
                } catch (SameError e) {
                    return "hitA:" + e.Tag
                } catch (Exception e) {
                    return "missA"
                }
            }
            """;

        const string modB = """
            class SameError : RuntimeError {
                public Tag <- "B"
            }
            func MakeB() {
                return SameError("from-b", "CODE_B")
            }
            func CatchB(x) {
                try {
                    throw x
                } catch (SameError e) {
                    return "hitB:" + e.Tag
                } catch (Exception e) {
                    return "missB"
                }
            }
            """;

        const string main = """
            import "./mod_a.old8" as a
            import "./mod_b.old8" as b
            ea <- a.MakeA()
            eb <- b.MakeB()
            PrintLine("ea:" + ea.Tag + ":" + ea.ErrorCode)
            PrintLine("eb:" + eb.Tag + ":" + eb.ErrorCode)
            PrintLine(a.CatchA(ea))
            PrintLine(a.CatchA(eb))
            PrintLine(b.CatchB(eb))
            PrintLine(b.CatchB(ea))
            """;

        const string expected = """
            ea:A:CODE_A
            eb:B:CODE_B
            hitA:A
            missA
            hitB:B
            missB
            """;

        AssertAllModesInWorkspace(expected, main,
            ("mod_a.old8", modA), ("mod_b.old8", modB));
    }

    [Fact]
    public void SameNameBusinessClass_SelectiveAliasImport_KnownInterpreterDuplicate_PerMode()
    {
        const string modA = """
            class SameError : RuntimeError {
                public Tag <- "A"
            }
            func MakeA() {
                return SameError("from-a", "CODE_A")
            }
            """;

        const string modB = """
            class SameError : RuntimeError {
                public Tag <- "B"
            }
            func MakeB() {
                return SameError("from-b", "CODE_B")
            }
            """;

        const string main = """
            import { SameError as EA, MakeA } from "./mod_a.old8"
            import { SameError as EB, MakeB } from "./mod_b.old8"
            PrintLine("ea:" + MakeA().Tag)
            PrintLine("eb:" + MakeB().Tag)
            try {
                throw EA("a", "A")
            } catch (EA e) {
                PrintLine("hit-EA")
            } catch (Exception e) {
                PrintLine("miss-EA")
            }
            try {
                throw EB("b", "B")
            } catch (EB e) {
                PrintLine("hit-EB")
            } catch (Exception e) {
                PrintLine("miss-EB")
            }
            """;

        InWorkspace<object?>(main, [("mod_a.old8", modA), ("mod_b.old8", modB)],
            (mainPath, tempDir) =>
            {
                var interpreter = RunInterpreter(main, mainPath);
                Assert.NotNull(interpreter.Error);
                Assert.Contains("DUPLICATE_NAME_ERROR", interpreter.Error.ToString());

                const string expected = """
                    ea:A
                    eb:B
                    hit-EA
                    hit-EB
                    """;
                var il = RunIl(main, mainPath);
                Assert.Null(il.Error);
                Assert.Equal(expected, il.Output);

                var vm = RunVm(main, mainPath, tempDir);
                Assert.Null(vm.Error);
                Assert.Equal(expected, vm.Output);
                return null;
            });
    }

    [Fact]
    public void SelectiveBusinessAlias_OriginalNameNotLeaked_InterpreterLegacy_PerMode()
    {
        const string module = """
            class BaseBiz : RuntimeError {
                public Tag <- "base"
            }
            func MakeBase() {
                return BaseBiz("msg", "CODE")
            }
            """;

        const string main = """
            import { BaseBiz as B, MakeBase } from "./base_biz.old8"
            e <- MakeBase()
            try {
                throw e
            } catch (BaseBiz original) {
                PrintLine("business-original:WRONG")
            } catch (Exception e) {
                PrintLine("business-original:FALLBACK")
            }
            try {
                throw e
            } catch (B alias) {
                PrintLine("business-alias:HIT")
            } catch (Exception e) {
                PrintLine("business-alias:MISS")
            }
            """;

        InWorkspace<object?>(main, [("base_biz.old8", module)],
            (mainPath, tempDir) =>
            {
                // 解释器把模块类登记进调用方可见表，未导入的原名仍能命中；这是既有行为，
                // 本批不改，按模式冻结以防进一步扩散。IL/VM 只暴露选择性别名。
                const string interpreterExpected = """
                    business-original:WRONG
                    business-alias:HIT
                    """;
                var interpreter = RunInterpreter(main, mainPath);
                Assert.Null(interpreter.Error);
                Assert.Equal(interpreterExpected, interpreter.Output);

                const string ilVmExpected = """
                    business-original:FALLBACK
                    business-alias:HIT
                    """;
                var il = RunIl(main, mainPath);
                Assert.Null(il.Error);
                Assert.Equal(ilVmExpected, il.Output);

                var vm = RunVm(main, mainPath, tempDir);
                Assert.Null(vm.Error);
                Assert.Equal(ilVmExpected, vm.Output);
                return null;
            });
    }

    [Fact]
    public void AsyncBusinessException_CatchBindsNativeInstanceAndBothEqualities_AllModes()
    {
        const string code = """
            class Biz : RuntimeError {
                public Tag <- "async"
                public func Kind() { return "biz-kind" }
            }
            orig <- Biz("async-biz", "BIZ_ASYNC")
            orig.Tag <- "T-ASYNC"
            async func failBiz() {
                throw orig
            }
            try {
                await failBiz()
            } catch (Biz e) {
                PrintLine("caught:" + typeof(e).Name + ":" + e.Message + ":" + e.ErrorCode + ":" + e.Tag + ":" + e.Kind())
                PrintLine("eq:" + (e == orig).ToStr() + ":" + (orig == e).ToStr())
            } catch (Exception e) {
                PrintLine("base:" + typeof(e).Name + ":" + e.Message)
            }
            """;

        AssertAllModes("""
            caught:Biz:async-biz:BIZ_ASYNC:T-ASYNC:biz-kind
            eq:true:true
            """, code);
    }

    [Fact]
    public void ModuleAlias_BusinessIdentityStaysLocalToModule_AllModes()
    {
        const string modA = """
            class ErrA : RuntimeError {
                public Tag <- "A"
            }
            func MakeA() {
                return ErrA("from-a", "CODE_A")
            }
            func CatchA(x) {
                try {
                    throw x
                } catch (ErrA e) {
                    return "hitA:" + e.Message + ":" + e.ErrorCode + ":" + e.Tag
                } catch (Exception e) {
                    return "missA:" + e.Message
                }
            }
            """;

        const string modB = """
            class ErrB : RuntimeError {
                public Tag <- "B"
            }
            func MakeB() {
                return ErrB("from-b", "CODE_B")
            }
            func CatchB(x) {
                try {
                    throw x
                } catch (ErrB e) {
                    return "hitB:" + e.Message + ":" + e.ErrorCode + ":" + e.Tag
                } catch (Exception e) {
                    return "missB:" + e.Message
                }
            }
            """;

        const string main = """
            import "./mod_a.old8" as a
            import "./mod_b.old8" as b
            ea <- a.MakeA()
            eb <- b.MakeB()
            PrintLine("ea:" + ea.Message + ":" + ea.ErrorCode + ":" + ea.Tag)
            PrintLine("eb:" + eb.Message + ":" + eb.ErrorCode + ":" + eb.Tag)
            PrintLine(a.CatchA(ea))
            PrintLine(a.CatchA(eb))
            PrintLine(b.CatchB(eb))
            PrintLine(b.CatchB(ea))
            """;

        const string expected = """
            ea:from-a:CODE_A:A
            eb:from-b:CODE_B:B
            hitA:from-a:CODE_A:A
            missA:from-b
            hitB:from-b:CODE_B:B
            missB:from-a
            """;

        AssertAllModesInWorkspace(expected, main,
            ("mod_a.old8", modA), ("mod_b.old8", modB));
    }
}
