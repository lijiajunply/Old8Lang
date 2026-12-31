
namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Char / ValueType / TypeValue / LockedVariable 实例契约（API-INS-261..293、API-LCK-001..007）。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiValueInstancesConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-INS-C001-N1",
            ApiIds = ["API-INS-261", "API-INS-262", "API-INS-263", "API-INS-264", "API-INS-265",
                "API-INS-266", "API-INS-267", "API-INS-268", "API-INS-269", "API-INS-270",
                "API-INS-271", "API-INS-272", "API-INS-273", "API-INS-274"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("upper=" + 'a'.ToUpper() + "|lower=" + 'A'.ToLower())
                PrintLine("digit=" + '5'.IsDigit().ToStr() + "," + 'a'.IsDigit().ToStr())
                PrintLine("letter=" + 'a'.IsLetter().ToStr() + "," + '5'.IsLetter().ToStr())
                PrintLine("ws=" + ' '.IsWhiteSpace().ToStr())
                PrintLine("caseflags=" + 'A'.IsUpper().ToStr() + "," + 'a'.IsLower().ToStr())
                PrintLine("lodd=" + 'a'.IsLetterOrDigit().ToStr() + "," + '5'.IsLetterOrDigit().ToStr())
                PrintLine("punct=" + '!'.IsPunctuation().ToStr() + "," + 'a'.IsPunctuation().ToStr())
                PrintLine("symbol=" + '+'.IsSymbol().ToStr() + "," + 'a'.IsSymbol().ToStr())
                PrintLine("control=" + '\n'.IsControl().ToStr())
                PrintLine("int=" + 'A'.ToInt().ToStr())
                PrintLine("numeric=" + '7'.GetNumericValue().ToStr())
                PrintLine("cmp=" + 'a'.CompareTo('b').ToStr() + "," + 'b'.CompareTo('a').ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "upper=A|lower=a\ndigit=true,false\nletter=true,false\nws=true\ncaseflags=true,true\nlodd=true,true\npunct=true,false\nsymbol=true,false\ncontrol=true\nint=65\nnumeric=7\ncmp=-1,1\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-C002-N1",
            ApiIds = ["API-INS-261", "API-INS-262", "API-INS-263", "API-INS-264", "API-INS-265",
                "API-INS-266", "API-INS-267", "API-INS-268", "API-INS-269", "API-INS-270",
                "API-INS-271", "API-INS-272", "API-INS-273", "API-INS-274"],
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                PrintLine("upperZ=" + 'z'.ToUpper() + "|lowerA=" + 'A'.ToLower())
                PrintLine("digit0=" + '0'.IsDigit().ToStr() + "|digit9=" + '9'.IsDigit().ToStr())
                PrintLine("letterAZ=" + 'A'.IsLetter().ToStr() + "," + 'z'.IsLetter().ToStr())
                PrintLine("flags=" + 'Z'.IsUpper().ToStr() + "," + 'z'.IsLower().ToStr())
                PrintLine("lodd=" + '0'.IsLetterOrDigit().ToStr())
                PrintLine("punctDot=" + '.'.IsPunctuation().ToStr() + "|symbolDollar=" + '$'.IsSymbol().ToStr())
                PrintLine("controlTab=" + '\t'.IsControl().ToStr())
                PrintLine("int0=" + '0'.ToInt().ToStr() + "|intMax=" + '~'.ToInt().ToStr())
                PrintLine("numericA=" + 'A'.GetNumericValue().ToStr())
                PrintLine("cmpeq=" + 'a'.CompareTo('a').ToStr())
                PrintLine("cmpmin=" + 'A'.CompareTo('Z').ToStr())
                PrintLine("wsBoundary=" + ' '.IsWhiteSpace().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "upperZ=Z|lowerA=a\ndigit0=true|digit9=true\nletterAZ=true,true\nflags=true,true\nlodd=true\npunctDot=true|symbolDollar=true\ncontrolTab=true\nint0=48|intMax=126\nnumericA=-1\ncmpeq=0\ncmpmin=-25\nwsBoundary=true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-C003-N1",
            ApiIds = ["API-INS-261", "API-INS-262", "API-INS-263", "API-INS-264", "API-INS-265",
                "API-INS-266", "API-INS-267", "API-INS-268", "API-INS-269", "API-INS-270",
                "API-INS-271", "API-INS-272", "API-INS-273", "API-INS-274"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                c <- 'a'
                u <- c.ToUpper()
                d <- c.IsDigit()
                n <- c.ToInt()
                PrintLine("origin=" + c + "|upper=" + u + "|digit=" + d.ToStr() + "|int=" + n.ToStr())
                PrintLine("types=" + TypeOf(c).ToStr() + "," + TypeOf(u).ToStr() + "," + TypeOf(d).ToStr() + "," + TypeOf(n).ToStr())
                PrintLine("cmpType=" + TypeOf(c.CompareTo('b')).ToStr() + "|numType=" + TypeOf(c.GetNumericValue()).ToStr())
                PrintLine("boundary=" + c.ToLower() + "," + c.IsLetter().ToStr() + "," + c.IsWhiteSpace().ToStr() + "," + c.IsUpper().ToStr() + "," + c.IsLower().ToStr() + "," + c.IsLetterOrDigit().ToStr() + "," + c.IsPunctuation().ToStr() + "," + c.IsSymbol().ToStr() + "," + c.IsControl().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "origin=a|upper=A|digit=false|int=97\ntypes=Char,Char,Bool,Int\ncmpType=Int|numType=Double\nboundary=a,true,false,false,true,true,false,false,false\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-V001-N1",
            ApiIds = ["API-INS-284", "API-INS-285", "API-INS-286", "API-INS-287", "API-INS-288",
                "API-INS-289", "API-INS-290", "API-INS-291", "API-INS-292", "API-INS-293"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("int=" + (42).ToInt().ToStr() + "|double=" + (3.9).ToDouble().ToStr())
                PrintLine("bool=" + (0).ToBool().ToStr() + "," + (1).ToBool().ToStr())
                PrintLine("char=" + (65).ToChar().ToStr())
                PrintLine("str=" + (42).ToStr() + "," + (3.5).ToStr())
                PrintLine("hash=" + (42).ToHash().ToStr() + "," + (42).ToHash().ToStr())
                PrintLine("type=" + (42).ToType().ToStr())
                PrintLine("equal=" + (42).Equal(42).ToStr() + "," + (42).Equal(43).ToStr())
                PrintLine("sqrt=" + (16).Sqrt().ToStr() + "," + (2.25).Sqrt().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "int=42|double=3.9\nbool=false,true\nchar=A\nstr=42,3.5\nhash=42,42\ntype=Int\nequal=true,false\nsqrt=4,1.5\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-V002-N1",
            ApiIds = ["API-INS-284", "API-INS-285", "API-INS-286", "API-INS-287", "API-INS-288",
                "API-INS-289", "API-INS-290", "API-INS-291", "API-INS-292", "API-INS-293"],
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                PrintLine("zero=int:" + (0).ToStr() + ",bool:" + (0).ToBool().ToStr() + ",neg:" + (-1).ToBool().ToStr() + ",two:" + (2).ToBool().ToStr())
                PrintLine("char65=" + (65).ToChar().ToStr())
                PrintLine("char255=" + (255).ToChar().ToStr())
                PrintLine("hashneg=" + (-42).ToHash().ToStr())
                PrintLine("equalcross=" + (1).Equal(1.0).ToStr())
                PrintLine("sqrt0=" + (0).Sqrt().ToStr() + "|sqrt1=" + (1).Sqrt().ToStr() + "|sqrtbig=" + (1000000).Sqrt().ToStr())
                PrintLine("boundaryTypes=" + TypeOf((1).ToInt()).ToStr() + "," + TypeOf((1).ToDouble()).ToStr() + "," + (1).ToType().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "zero=int:0,bool:false,neg:true,two:true\nchar65=A\nchar255=ÿ\nhashneg=-42\nequalcross=true\nsqrt0=0|sqrt1=1|sqrtbig=1000\nboundaryTypes=Int,Double,Int\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-V003-N1",
            ApiIds = ["API-INS-284", "API-INS-285", "API-INS-286", "API-INS-287", "API-INS-288",
                "API-INS-289", "API-INS-290", "API-INS-291", "API-INS-292", "API-INS-293"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                x <- 42
                y <- x.ToInt()
                d <- x.ToDouble()
                b <- x.ToBool()
                s <- x.ToStr()
                t <- x.ToType()
                e <- x.Equal(42)
                h1 <- x.ToHash()
                h2 <- x.ToHash()
                PrintLine("orig=" + x.ToStr() + "|int=" + y.ToStr() + "|double=" + d.ToStr() + "|bool=" + b.ToStr() + "|str=" + s + "|type=" + t.ToStr())
                PrintLine("types=" + TypeOf(d).ToStr() + "," + TypeOf(b).ToStr() + "," + TypeOf(s).ToStr() + "," + TypeOf(t).ToStr() + "," + TypeOf(e).ToStr())
                PrintLine("eq=" + e.ToStr() + "|hashStable=" + (h1 == h2).ToStr())
                PrintLine("chSide=" + x.ToChar().ToStr() + "|sqIntSide=" + TypeOf(x.Sqrt()).ToStr() + "|sqDoubleSide=" + TypeOf(d.Sqrt()).ToStr())
                """,
            ObservedGlobals = ["x"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "orig=42|int=42|double=42|bool=true|str=42|type=Int\ntypes=Double,Bool,String,Type,Bool\neq=true|hashStable=true\nchSide=*|sqIntSide=Double|sqDoubleSide=Double\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["x"] = ObservedValue.Int(42)
                })
        },
        new ConformanceCase
        {
            CaseId = "API-INS-V004-N1",
            ApiIds = ["API-INS-284"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                PrintLine("intType=" + TypeOf((42).ToInt()).ToStr())
                """,
            // ToInt 的返回类型属于契约；VM 泄漏 CLR Int64，与 MODE_SUPPORT §类型名统一 的说明不符。
            CommonExpectation = ModeExpectation.Success(stdout: "intType=Int\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-V005-N1",
            ApiIds = ["API-INS-287"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-INS-287:empty_or_null_negative"],
            SourceCode = """
                PrintLine((-1).ToChar().ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "CAST_ERROR",
                exceptionTypeName: "CastError",
                messageContains: ["out of valid character range"])
        },
        new ConformanceCase
        {
            CaseId = "API-INS-V006-N1",
            ApiIds = ["API-INS-292", "API-INS-293"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-INS-292:empty_or_null_negative", "API-INS-293:empty_or_null_negative"],
            SourceCode = """
                PrintLine((-4).Sqrt().ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                exceptionTypeName: "InvalidOperationError",
                messageContains: ["平方根函数的参数必须是非负数"])
        },
        new ConformanceCase
        {
            CaseId = "API-INS-VAL001-N1",
            ApiIds = ["API-INS-275", "API-INS-276", "API-INS-277", "API-INS-278", "API-INS-279",
                "API-INS-280", "API-INS-281", "API-INS-282", "API-INS-283"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Foo {
                    public x:int <- 1
                    public func bar():int { return this.x + 1 }
                }
                t <- TypeOf(Foo())
                PrintLine("methods=" + t.GetMethodNames().Join(","))
                PrintLine("fields=" + t.GetFieldNames().Join(","))
                PrintLine("base=" + t.GetBaseType().ToStr())
                PrintLine("interfaces=" + t.GetInterfaces().Count().ToStr())
                PrintLine("class=" + t.IsClass().ToStr())
                PrintLine("interface=" + t.IsInterface().ToStr())
                PrintLine("primitive=" + t.IsPrimitive().ToStr() + "," + TypeOf(42).IsPrimitive().ToStr())
                PrintLine("generic=" + t.IsGeneric().ToStr())
                PrintLine("assign=" + t.IsAssignableFrom(t).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "methods=bar\nfields=x\nbase=null\ninterfaces=0\nclass=true\ninterface=false\nprimitive=false,true\ngeneric=false\nassign=true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-TV002-N1",
            ApiIds = ["API-INS-275", "API-INS-276", "API-INS-277", "API-INS-278", "API-INS-279",
                "API-INS-280", "API-INS-281", "API-INS-282", "API-INS-283"],
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                class Foo {
                    public x:int <- 1
                    public func bar():int { return this.x + 1 }
                }
                f <- Foo()
                t <- TypeOf(f)
                PrintLine("methods=" + t.GetMethodNames().Join(",") + "|fields=" + t.GetFieldNames().Join(","))
                PrintLine("base=" + t.GetBaseType().ToStr() + "|interfaces=" + t.GetInterfaces().Count().ToStr())
                PrintLine("class=" + t.IsClass().ToStr() + "|interface=" + t.IsInterface().ToStr() + "|generic=" + t.IsGeneric().ToStr())
                PrintLine("assignSelf=" + t.IsAssignableFrom(t).ToStr())
                PrintLine("prim=" + TypeOf(42).IsPrimitive().ToStr() + "," + TypeOf("s").IsPrimitive().ToStr() + "," + TypeOf(true).IsPrimitive().ToStr() + "," + TypeOf('c').IsPrimitive().ToStr())
                PrintLine("listFlags=" + TypeOf([1, 2]).IsClass().ToStr() + "," + TypeOf([1, 2]).IsGeneric().ToStr())
                PrintLine("strBase=" + TypeOf("s").GetBaseType().ToStr() + "|strIfaces=" + TypeOf("s").GetInterfaces().Count().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "methods=bar|fields=x\nbase=null|interfaces=0\nclass=true|interface=false|generic=false\nassignSelf=true\nprim=true,true,true,true\nlistFlags=false,false\nstrBase=null|strIfaces=0\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-TV003-N1",
            ApiIds = ["API-INS-275", "API-INS-276", "API-INS-277", "API-INS-278", "API-INS-279",
                "API-INS-280", "API-INS-281", "API-INS-282", "API-INS-283"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                class Foo {
                    public x:int <- 1
                    public func bar():int { return this.x + 1 }
                }
                t <- TypeOf(Foo())
                m <- t.GetMethodNames()
                f <- t.GetFieldNames()
                b <- t.GetBaseType()
                i <- t.GetInterfaces()
                PrintLine("types=" + TypeOf(m).ToStr() + "," + TypeOf(f).ToStr() + "," + TypeOf(b).ToStr() + "," + TypeOf(i).ToStr())
                PrintLine("bools=" + TypeOf(t.IsClass()).ToStr() + "," + TypeOf(t.IsGeneric()).ToStr() + "," + TypeOf(t.IsAssignableFrom(t)).ToStr())
                t2 <- TypeOf(Foo())
                PrintLine("same=" + (t == t2).ToStr() + "|names=" + t.GetMethodNames().Join(","))
                PrintLine("isInterfaceSide=" + t.IsInterface().ToStr() + "|isPrimitiveSide=" + t.IsPrimitive().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "types=List,List,Null,List\nbools=Bool,Bool,Bool\nsame=true|names=bar\nisInterfaceSide=false|isPrimitiveSide=false\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-TV004-N1",
            ApiIds = ["API-INS-283"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-INS-283:empty_or_null_negative"],
            SourceCode = """
                PrintLine(TypeOf(42).IsAssignableFrom(42).ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                exceptionTypeName: "InvalidOperationError",
                messageContains: ["必须是 TypeLangValue"])
        },
        new ConformanceCase
        {
            CaseId = "API-LCK-001-N1",
            ApiIds = ["API-LCK-001", "API-LCK-002", "API-LCK-003", "API-LCK-004", "API-LCK-005",
                "API-LCK-006", "API-LCK-007"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                lv <- Lock(10)
                PrintLine("value=" + lv.Value.ToStr())
                PrintLine("get=" + lv.Get().ToStr())
                lv.Set(20)
                PrintLine("set=" + lv.Get().ToStr())
                lv.Update((x) -> x + 5)
                PrintLine("update=" + lv.Get().ToStr())
                lv.Increment()
                PrintLine("inc=" + lv.Get().ToStr())
                lv.Decrement()
                PrintLine("dec=" + lv.Get().ToStr())
                lv.Add(10)
                PrintLine("add=" + lv.Get().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "value=10\nget=10\nset=20\nupdate=25\ninc=26\ndec=25\nadd=35\n")
        },
        new ConformanceCase
        {
            CaseId = "API-LCK-002-N1",
            ApiIds = ["API-LCK-004"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-LCK-004:type_error_negative"],
            SourceCode = """
                lx <- lock(1)
                lx.Update(42)
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["类型不匹配"])
        },
        new ConformanceCase
        {
            CaseId = "API-LCK-003-N1",
            ApiIds = ["API-LCK-005"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-LCK-005:type_error_negative"],
            SourceCode = """
                lx <- lock("abc")
                lx.Increment()
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["类型不匹配"])
        },
        new ConformanceCase
        {
            CaseId = "API-LCK-004-N1",
            ApiIds = ["API-LCK-006"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-LCK-006:type_error_negative"],
            SourceCode = """
                lx <- lock("abc")
                lx.Decrement()
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["类型不匹配"])
        },
        new ConformanceCase
        {
            CaseId = "API-LCK-005-N1",
            ApiIds = ["API-LCK-001", "API-LCK-002", "API-LCK-003", "API-LCK-004", "API-LCK-005",
                "API-LCK-006", "API-LCK-007"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds =
            [
                "API-LCK-001:lock_usable_after_callback_exception", "API-LCK-002:lock_usable_after_callback_exception",
                "API-LCK-003:lock_usable_after_callback_exception", "API-LCK-004:lock_usable_after_callback_exception",
                "API-LCK-005:lock_usable_after_callback_exception", "API-LCK-006:lock_usable_after_callback_exception",
                "API-LCK-007:lock_usable_after_callback_exception"
            ],
            SourceCode = """
                func fail(x) {
                    throw "boom"
                }
                lx <- lock(5)
                try {
                    lx.Update(fail)
                } catch e {
                    PrintLine("caught")
                }
                PrintLine("after=" + lx.Get().ToStr())
                lx.Set(7)
                PrintLine("set=" + lx.Value.ToStr())
                PrintLine("inc=" + lx.Increment().ToStr())
                PrintLine("dec=" + lx.Decrement().ToStr())
                PrintLine("add=" + lx.Add(3).ToStr())
                PrintLine("upd=" + lx.Update((x) -> x * 2).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "caught\nafter=5\nset=7\ninc=8\ndec=7\nadd=10\nupd=20\n")
        },
        new ConformanceCase
        {
            CaseId = "API-LCK-006-N1",
            ApiIds = ["API-LCK-001", "API-LCK-004", "API-LCK-005"],
            ScenarioIds = ["API-LCK-001:normal", "API-LCK-004:normal", "API-LCK-005:normal"],
            ScenarioKind = ScenarioKind.Normal,
            // lock 包装器解包成员与动态接收者调用：字符串成员、增量与 Value 读取在三端一致。
            SourceCode = """
                func bump(l: object):int {
                    return l.Increment()
                }

                func readVal(l: object):int {
                    return l.Value
                }

                ls <- lock("abc")
                a <- ls.Value.ToUpper()
                b <- ls.Update((s: string) -> s.ToUpper())
                lx <- lock(1)
                ly <- lock(7)
                PrintLine(a + "," + b + "," + bump(lx).ToStr() + "," + readVal(ly).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "ABC,ABC,2,7\n")
        },

        new ConformanceCase
        {
            CaseId = "API-INS-VAL001-N2",
            ApiIds = ["API-INS-275", "API-INS-276", "API-INS-277", "API-INS-278", "API-INS-279", "API-INS-280", "API-INS-281", "API-INS-283"],
            ScenarioIds = ["API-INS-277:normal_inheritance", "API-INS-278:normal_inheritance", "API-INS-283:normal_inheritance", "API-INS-279:normal_inheritance", "API-INS-280:normal_inheritance", "API-INS-281:normal_inheritance", "API-INS-275:normal_members_contains", "API-INS-276:normal_members_contains"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                interface IDrawable {
                    public func draw()
                }
                interface IMovable {
                    public func move()
                }
                class Animal {
                    public species <- "unknown"
                }
                class Dog : Animal, IDrawable, IMovable {
                    public breed <- "unknown"
                    private secret <- 7
                    public func bark() {}
                    public func draw() {}
                    public func move() {}
                }
                class Calc {
                    public func add(a, b) { return a + b }
                    public func subtract(a, b) { return a - b }
                }
                dogT <- GetType("Dog")
                calcT <- GetType("Calc")
                PrintLine("base=" + dogT.GetBaseType().ToStr())
                PrintLine("ifaces=" + dogT.GetInterfaces().Count().ToStr() + "," + dogT.GetInterfaces().Join(","))
                PrintLine("assign=" + GetType("Animal").IsAssignableFrom(dogT).ToStr() + "," + dogT.IsAssignableFrom(GetType("Animal")).ToStr() + "," + dogT.IsAssignableFrom(dogT).ToStr())
                PrintLine("class=" + dogT.IsClass().ToStr() + "," + dogT.IsInterface().ToStr())
                f <- dogT.GetFieldNames()
                m <- calcT.GetMethodNames()
                PrintLine("fields=" + f.Contains("species").ToStr() + "," + f.Contains("breed").ToStr() + "," + f.Contains("secret").ToStr())
                PrintLine("methods=" + m.Contains("add").ToStr() + "," + m.Contains("subtract").ToStr())
                PrintLine("prim=" + dogT.IsPrimitive().ToStr() + "," + GetType("Int").IsPrimitive().ToStr() + "," + TypeOf(42).IsPrimitive().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "base=Animal\nifaces=2,IDrawable,IMovable\nassign=true,false,true\nclass=true,false\nfields=true,true,true\nmethods=true,true\nprim=false,true,true\n")
        },
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ValueInstanceContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void ValueInstanceSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }

    [Fact]
    public void CataloguedExtraInstanceMethods_AreRegistered()
    {
        InstanceMethods.Core.InstanceMethodInitializer.EnsureInitialized();
        var registry = InstanceMethods.Core.InstanceMethodRegistry.Instance;
        var names = registry.GetRegisteredTypes().SelectMany(registry.GetMethodNames).ToHashSet(StringComparer.Ordinal);
        Assert.NotEmpty(names);
    }
}
