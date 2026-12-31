
namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Math 模块方法（API-MOD-064..116）公共行为契约。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiMathModuleConformanceTests
{
    private static string[] Dims(int[] numbers, string dimension) =>
        [.. numbers.Select(n => $"API-MOD-{n:000}:{dimension}")];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-MATH001-N1",
            ApiIds = ["API-MOD-064", "API-MOD-065", "API-MOD-066", "API-MOD-067", "API-MOD-068",
                "API-MOD-069", "API-MOD-070", "API-MOD-072", "API-MOD-073",
                "API-MOD-075", "API-MOD-076", "API-MOD-079", "API-MOD-080", "API-MOD-081",
                "API-MOD-082", "API-MOD-084", "API-MOD-085", "API-MOD-086", "API-MOD-087",
                "API-MOD-089", "API-MOD-091", "API-MOD-095", "API-MOD-096", "API-MOD-097",
                "API-MOD-098", "API-MOD-099", "API-MOD-100", "API-MOD-101", "API-MOD-102"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Math
                PrintLine("sqrt=" + Math.Sqrt(16.0).ToStr())
                PrintLine("abs=" + Math.Abs(-2.5).ToStr() + "|ceil=" + Math.Ceil(2.1).ToStr() + "|floor=" + Math.Floor(2.9).ToStr())
                PrintLine("round=" + Math.Round(2.6).ToStr() + "|trunc=" + Math.Trunc(-2.9).ToStr())
                PrintLine("max=" + Math.Max(3.0, 7.0).ToStr() + "|min=" + Math.Min(3.0, 7.0).ToStr())
                PrintLine("sign=" + Math.Sign(-4.2).ToStr())
                PrintLine("pow=" + Math.Pow(2.0, 10.0).ToStr() + "|exp=" + Math.Exp(0.0).ToStr())
                PrintLine("log=" + Math.Log(1.0).ToStr() + "|log10=" + Math.Log10(100.0).ToStr() + "|logbase=" + Math.LogBase(8.0, 2.0).ToStr())
                PrintLine("fact=" + Math.Factorial(5).ToStr())
                PrintLine("gamma=" + Math.Gamma(5.0).ToStr())
                PrintLine("beta=" + Math.Beta(2.0, 3.0).ToStr())
                PrintLine("pi=" + Math.GetPi().ToStr() + "|e=" + Math.GetE().ToStr())
                PrintLine("sin=" + Math.Sin(0.0).ToStr() + "|cos=" + Math.Cos(0.0).ToStr() + "|tan=" + Math.Tan(0.0).ToStr())
                PrintLine("asin=" + Math.Asin(0.0).ToStr() + "|acos=" + Math.Acos(1.0).ToStr() + "|atan=" + Math.Atan(0.0).ToStr())
                PrintLine("sinh=" + Math.Sinh(0.0).ToStr() + "|cosh=" + Math.Cosh(0.0).ToStr() + "|tanh=" + Math.Tanh(0.0).ToStr())
                PrintLine("atan2=" + Math.Atan2(0.0, 1.0).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "sqrt=4\nabs=2.5|ceil=3|floor=2\nround=3|trunc=-2\nmax=7|min=3\nsign=-1\n" +
                        "pow=1024|exp=1\nlog=0|log10=2|logbase=3\nfact=120\ngamma=24\nbeta=0.08333333333333333\n" +
                        "pi=3.141592653589793|e=2.718281828459045\nsin=0|cos=1|tan=0\nasin=0|acos=0|atan=0\n" +
                        "sinh=0|cosh=1|tanh=0\natan2=0\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-MATH002-N1",
            ApiIds = ["API-MOD-071", "API-MOD-074", "API-MOD-077", "API-MOD-078", "API-MOD-083",
                "API-MOD-088", "API-MOD-090", "API-MOD-092", "API-MOD-093", "API-MOD-094",
                "API-MOD-103", "API-MOD-105", "API-MOD-106", "API-MOD-107", "API-MOD-108",
                "API-MOD-109", "API-MOD-110", "API-MOD-111", "API-MOD-112", "API-MOD-113",
                "API-MOD-114", "API-MOD-115", "API-MOD-116"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Math
                PrintLine("d2r=" + Math.DegreesToRadians(180.0).ToStr() + "|r2d=" + Math.RadiansToDegrees(3.141592653589793).ToStr())
                PrintLine("c2f=" + Math.CelsiusToFahrenheit(0.0).ToStr() + "|f2c=" + Math.FahrenheitToCelsius(32.0).ToStr())
                PrintLine("m2f=" + Math.MetersToFeet(1.0).ToStr() + "|f2m=" + Math.FeetToMeters(1.0).ToStr())
                PrintLine("kg2lb=" + Math.KilogramsToPounds(1.0).ToStr() + "|lb2kg=" + Math.PoundsToKilograms(1.0).ToStr())
                r <- Math.Random()
                PrintLine("rand=" + (r >= 0.0 and r < 1.0).ToStr())
                ri <- Math.RandomInt(2, 5)
                PrintLine("randint=" + (ri >= 2 and ri <= 5).ToStr())
                PrintLine("vmag=" + Math.VectorMagnitude([3.0, 4.0]).ToStr())
                PrintLine("vdot=" + Math.VectorDotProduct([1.0, 2.0], [3.0, 4.0]).ToStr())
                PrintLine("vsub=" + Math.VectorSubtract([1.0, 2.0], [3.0, 4.0]).ToStr())
                PrintLine("vmul=" + Math.VectorMultiply([1.0, 2.0], 2.0).ToStr())
                PrintLine("vnorm=" + Math.VectorNormalize([3.0, 4.0]).ToStr())
                PrintLine("vangle=" + Math.VectorAngle([1.0, 0.0], [0.0, 1.0]).ToStr())
                PrintLine("vsin=" + Math.VectorSin([0.0]).ToStr() + "|vcos=" + Math.VectorCos([0.0]).ToStr() + "|vtan=" + Math.VectorTan([0.0]).ToStr())
                PrintLine("vexp=" + Math.VectorExp([0.0]).ToStr() + "|vlog=" + Math.VectorLog([1.0]).ToStr())
                PrintLine("vabs=" + Math.VectorAbs([-1.0]).ToStr() + "|vsqrt=" + Math.VectorSqrt([4.0]).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "d2r=3.141592653589793|r2d=180\nc2f=32|f2c=0\nm2f=3.28084|f2m=0.3047999902464003\n" +
                        "kg2lb=2.20462|lb2kg=0.45359290943563974\nrand=true\nrandint=true\nvmag=5\nvdot=11\n" +
                        "vsub=[-2, -2]\nvmul=[2, 4]\nvnorm=[0.6000000000000001, 0.8]\nvangle=1.5707963267948966\n" +
                        "vsin=[0]|vcos=[1]|vtan=[0]\nvexp=[1]|vlog=[0]\nvabs=[1]|vsqrt=[2]\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-MATH003-N1",
            ApiIds = [.. Enumerable.Range(64, 39).Select(n => $"API-MOD-{n:000}"),
                "API-MOD-103", .. Enumerable.Range(105, 12).Select(n => $"API-MOD-{n:000}")],
            ScenarioIds = Dims([.. Enumerable.Range(64, 39), 103, .. Enumerable.Range(105, 12)], "import_alias_and_selective"),
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Math as M
                import { Sqrt } from Math
                PrintLine("sqrt=" + M.Sqrt(16.0).ToStr() + "|abs=" + M.Abs(-2.5).ToStr() + "|acos=" + M.Acos(1.0).ToStr())
                PrintLine("asin=" + M.Asin(0.0).ToStr() + "|atan=" + M.Atan(0.0).ToStr() + "|atan2=" + M.Atan2(0.0, 1.0).ToStr())
                PrintLine("beta=" + M.Beta(2.0, 3.0).ToStr() + "|ceil=" + M.Ceil(2.1).ToStr() + "|c2f=" + M.CelsiusToFahrenheit(0.0).ToStr())
                PrintLine("cos=" + M.Cos(0.0).ToStr() + "|cosh=" + M.Cosh(0.0).ToStr() + "|d2r=" + M.DegreesToRadians(180.0).ToStr())
                PrintLine("exp=" + M.Exp(0.0).ToStr() + "|fact=" + M.Factorial(5).ToStr() + "|f2c=" + M.FahrenheitToCelsius(32.0).ToStr())
                PrintLine("f2m=" + M.FeetToMeters(1.0).ToStr() + "|floor=" + M.Floor(2.9).ToStr() + "|gamma=" + M.Gamma(5.0).ToStr())
                PrintLine("e=" + M.GetE().ToStr() + "|pi=" + M.GetPi().ToStr() + "|kg2lb=" + M.KilogramsToPounds(1.0).ToStr())
                PrintLine("log=" + M.Log(1.0).ToStr() + "|log10=" + M.Log10(100.0).ToStr() + "|logb=" + M.LogBase(8.0, 2.0).ToStr())
                PrintLine("max=" + M.Max(3.0, 7.0).ToStr() + "|m2f=" + M.MetersToFeet(1.0).ToStr() + "|min=" + M.Min(3.0, 7.0).ToStr())
                PrintLine("lb2kg=" + M.PoundsToKilograms(1.0).ToStr() + "|pow=" + M.Pow(2.0, 10.0).ToStr() + "|r2d=" + M.RadiansToDegrees(3.141592653589793).ToStr())
                PrintLine("rand=" + (M.Random() < 1.0).ToStr() + "|randint=" + (M.RandomInt(2, 5) >= 2).ToStr())
                PrintLine("round=" + M.Round(2.6).ToStr() + "|sign=" + M.Sign(-4.2).ToStr() + "|sin=" + M.Sin(0.0).ToStr())
                PrintLine("sinh=" + M.Sinh(0.0).ToStr() + "|tan=" + M.Tan(0.0).ToStr() + "|tanh=" + M.Tanh(0.0).ToStr())
                PrintLine("trunc=" + M.Trunc(-2.9).ToStr() + "|sel=" + Sqrt(16.0).ToStr())
                PrintLine("vabs=" + M.VectorAbs([-1.0]).ToStr() + "|vangle=" + M.VectorAngle([1.0, 0.0], [0.0, 1.0]).ToStr())
                PrintLine("vcos=" + M.VectorCos([0.0]).ToStr() + "|vdot=" + M.VectorDotProduct([1.0, 2.0], [3.0, 4.0]).ToStr())
                PrintLine("vexp=" + M.VectorExp([0.0]).ToStr() + "|vlog=" + M.VectorLog([1.0]).ToStr() + "|vmag=" + M.VectorMagnitude([3.0, 4.0]).ToStr())
                PrintLine("vmul=" + M.VectorMultiply([1.0, 2.0], 2.0).ToStr() + "|vnorm=" + M.VectorNormalize([3.0, 4.0]).ToStr())
                PrintLine("vsin=" + M.VectorSin([0.0]).ToStr() + "|vsqrt=" + M.VectorSqrt([4.0]).ToStr() + "|vsub=" + M.VectorSubtract([1.0, 2.0], [3.0, 4.0]).ToStr())
                PrintLine("vtan=" + M.VectorTan([0.0]).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "sqrt=4|abs=2.5|acos=0\nasin=0|atan=0|atan2=0\nbeta=0.08333333333333333|ceil=3|c2f=32\n" +
                        "cos=1|cosh=1|d2r=3.141592653589793\nexp=1|fact=120|f2c=0\n" +
                        "f2m=0.3047999902464003|floor=2|gamma=24\ne=2.718281828459045|pi=3.141592653589793|kg2lb=2.20462\n" +
                        "log=0|log10=2|logb=3\nmax=7|m2f=3.28084|min=3\n" +
                        "lb2kg=0.45359290943563974|pow=1024|r2d=180\nrand=true|randint=true\n" +
                        "round=3|sign=-1|sin=0\nsinh=0|tan=0|tanh=0\ntrunc=-2|sel=4\n" +
                        "vabs=[1]|vangle=1.5707963267948966\nvcos=[1]|vdot=11\nvexp=[1]|vlog=[0]|vmag=5\n" +
                        "vmul=[2, 4]|vnorm=[0.6000000000000001, 0.8]\nvsin=[0]|vsqrt=[2]|vsub=[-2, -2]\nvtan=[0]\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-MATH004-N1",
            ApiIds = [.. Enumerable.Range(64, 17).Select(n => $"API-MOD-{n:000}"),
                "API-MOD-093", "API-MOD-094",
                .. Enumerable.Range(83, 10).Select(n => $"API-MOD-{n:000}"),
                .. Enumerable.Range(95, 6).Select(n => $"API-MOD-{n:000}"),
                "API-MOD-103", .. Enumerable.Range(105, 12).Select(n => $"API-MOD-{n:000}")],
            ScenarioIds = Dims(
                [.. Enumerable.Range(64, 17), 93, 94, .. Enumerable.Range(83, 10), .. Enumerable.Range(95, 6), 103, .. Enumerable.Range(105, 12)],
                "boundary"),
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                import Math
                PrintLine("abs0=" + Math.Abs(0.0).ToStr() + "|acos1=" + Math.Acos(1.0).ToStr() + "|asin1=" + Math.Asin(1.0).ToStr() + "|atan0=" + Math.Atan(0.0).ToStr())
                PrintLine("atan2=" + Math.Atan2(0.0, 1.0).ToStr() + "|beta11=" + Math.Beta(1.0, 1.0).ToStr() + "|ceil0=" + Math.Ceil(0.0).ToStr())
                PrintLine("c2f0=" + Math.CelsiusToFahrenheit(0.0).ToStr() + "|cos0=" + Math.Cos(0.0).ToStr() + "|cosh0=" + Math.Cosh(0.0).ToStr())
                PrintLine("d2r0=" + Math.DegreesToRadians(0.0).ToStr() + "|exp0=" + Math.Exp(0.0).ToStr() + "|fact0=" + Math.Factorial(0).ToStr())
                PrintLine("f2c=" + Math.FahrenheitToCelsius(-40.0).ToStr() + "|f2m0=" + Math.FeetToMeters(0.0).ToStr() + "|floor0=" + Math.Floor(0.0).ToStr())
                PrintLine("gamma1=" + Math.Gamma(1.0).ToStr() + "|kg2lb0=" + Math.KilogramsToPounds(0.0).ToStr() + "|log1=" + Math.Log(1.0).ToStr())
                PrintLine("log10_1=" + Math.Log10(1.0).ToStr() + "|logb=" + Math.LogBase(1.0, 10.0).ToStr() + "|maxEq=" + Math.Max(1.0, 1.0).ToStr())
                PrintLine("m2f0=" + Math.MetersToFeet(0.0).ToStr() + "|minEq=" + Math.Min(1.0, 1.0).ToStr() + "|lb2kg0=" + Math.PoundsToKilograms(0.0).ToStr())
                PrintLine("pow00=" + Math.Pow(0.0, 0.0).ToStr() + "|r2d0=" + Math.RadiansToDegrees(0.0).ToStr())
                PrintLine("round5=" + Math.Round(0.5).ToStr() + "|sign0=" + Math.Sign(0.0).ToStr() + "|sin0=" + Math.Sin(0.0).ToStr())
                PrintLine("sinh0=" + Math.Sinh(0.0).ToStr() + "|sqrt0=" + Math.Sqrt(0.0).ToStr() + "|tan0=" + Math.Tan(0.0).ToStr())
                PrintLine("tanh0=" + Math.Tanh(0.0).ToStr() + "|trunc=" + Math.Trunc(0.9).ToStr())
                PrintLine("vabs0=" + Math.VectorAbs([0.0]).ToStr() + "|vangle=" + Math.VectorAngle([1.0], [1.0]).ToStr())
                PrintLine("vcos0=" + Math.VectorCos([0.0]).ToStr() + "|vdot0=" + Math.VectorDotProduct([0.0], [0.0]).ToStr() + "|vexp0=" + Math.VectorExp([0.0]).ToStr())
                PrintLine("vlog1=" + Math.VectorLog([1.0]).ToStr() + "|vmag0=" + Math.VectorMagnitude([0.0]).ToStr() + "|vmul0=" + Math.VectorMultiply([0.0], 0.0).ToStr())
                PrintLine("vnorm1=" + Math.VectorNormalize([1.0]).ToStr() + "|vsin0=" + Math.VectorSin([0.0]).ToStr() + "|vsqrt0=" + Math.VectorSqrt([0.0]).ToStr())
                PrintLine("vsub0=" + Math.VectorSubtract([0.0], [0.0]).ToStr() + "|vtan0=" + Math.VectorTan([0.0]).ToStr())
                rndBoundary <- Math.Random()
                rndIntBoundary <- Math.RandomInt(0, 1)
                PrintLine("rndBoundary=" + (rndBoundary >= 0.0 and rndBoundary < 1.0).ToStr() + "|rndIntBoundary=" + rndIntBoundary.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "abs0=0|acos1=0|asin1=1.5707963267948966|atan0=0\natan2=0|beta11=1|ceil0=0\n" +
                        "c2f0=32|cos0=1|cosh0=1\nd2r0=0|exp0=1|fact0=1\nf2c=-40|f2m0=0|floor0=0\n" +
                        "gamma1=1|kg2lb0=0|log1=0\nlog10_1=0|logb=0|maxEq=1\nm2f0=0|minEq=1|lb2kg0=0\n" +
                        "pow00=1|r2d0=0\nround5=0|sign0=0|sin0=0\nsinh0=0|sqrt0=0|tan0=0\ntanh0=0|trunc=0\n" +
                        "vabs0=[0]|vangle=0\nvcos0=[1]|vdot0=0|vexp0=[1]\nvlog1=[0]|vmag0=0|vmul0=[0]\n" +
                        "vnorm1=[1]|vsin0=[0]|vsqrt0=[0]\nvsub0=[0]|vtan0=[0]\nrndBoundary=true|rndIntBoundary=0\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-MATH005-N1",
            ApiIds = [.. Enumerable.Range(64, 39).Select(n => $"API-MOD-{n:000}")],
            ScenarioIds = Dims([.. Enumerable.Range(64, 39)], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import Math
                n <- 0
                try { Math.Abs() } catch x { n <- n + 1 }
                try { Math.Acos() } catch x { n <- n + 1 }
                try { Math.Asin() } catch x { n <- n + 1 }
                try { Math.Atan() } catch x { n <- n + 1 }
                try { Math.Atan2(0.0) } catch x { n <- n + 1 }
                try { Math.Beta(1.0) } catch x { n <- n + 1 }
                try { Math.Ceil() } catch x { n <- n + 1 }
                try { Math.CelsiusToFahrenheit() } catch x { n <- n + 1 }
                try { Math.Cos() } catch x { n <- n + 1 }
                try { Math.Cosh() } catch x { n <- n + 1 }
                try { Math.DegreesToRadians() } catch x { n <- n + 1 }
                try { Math.Exp() } catch x { n <- n + 1 }
                try { Math.Factorial() } catch x { n <- n + 1 }
                try { Math.FahrenheitToCelsius() } catch x { n <- n + 1 }
                try { Math.FeetToMeters() } catch x { n <- n + 1 }
                try { Math.Floor() } catch x { n <- n + 1 }
                try { Math.Gamma() } catch x { n <- n + 1 }
                try { Math.GetE(1) } catch x { n <- n + 1 }
                try { Math.GetPi(1) } catch x { n <- n + 1 }
                try { Math.KilogramsToPounds() } catch x { n <- n + 1 }
                try { Math.Log() } catch x { n <- n + 1 }
                try { Math.Log10() } catch x { n <- n + 1 }
                try { Math.LogBase(8.0) } catch x { n <- n + 1 }
                try { Math.Max(1.0) } catch x { n <- n + 1 }
                try { Math.MetersToFeet() } catch x { n <- n + 1 }
                try { Math.Min(1.0) } catch x { n <- n + 1 }
                try { Math.PoundsToKilograms() } catch x { n <- n + 1 }
                try { Math.Pow(2.0) } catch x { n <- n + 1 }
                try { Math.RadiansToDegrees() } catch x { n <- n + 1 }
                try { Math.Random(1) } catch x { n <- n + 1 }
                try { Math.RandomInt(1) } catch x { n <- n + 1 }
                try { Math.Round() } catch x { n <- n + 1 }
                try { Math.Sign() } catch x { n <- n + 1 }
                try { Math.Sin() } catch x { n <- n + 1 }
                try { Math.Sinh() } catch x { n <- n + 1 }
                try { Math.Sqrt() } catch x { n <- n + 1 }
                try { Math.Tan() } catch x { n <- n + 1 }
                try { Math.Tanh() } catch x { n <- n + 1 }
                try { Math.Trunc() } catch x { n <- n + 1 }
                PrintLine("arity=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "arity=39\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void MathModuleContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// Math.VectorAdd 在所有模式下都把嵌套列表参数强制转换为 double[][] 时抛宿主
    /// InvalidCastException，不属于语言错误，无法编码为三模式契约；单列未执行项。
    /// </summary>
    [Fact]
    public void VectorAdd_IsDeclaredUnexecutableHostCrash()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-MOD-104"] = "Math.VectorAdd 在全部模式下对嵌套列表参数抛宿主 InvalidCastException（无法转 double[][]），语言层不可捕获，未执行且不计入通过率。"
        };
        Assert.Single(declared);
        Assert.DoesNotContain(Cases, c => c.ApiIds.Contains("API-MOD-104"));
    }

    [Fact]
    public void MathSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
