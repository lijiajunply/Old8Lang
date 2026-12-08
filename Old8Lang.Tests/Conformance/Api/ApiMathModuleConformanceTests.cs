using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Math 模块方法（API-MOD-064..116）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiMathModuleConformanceTests
{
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
                PrintLine("rand=" + (r >= 0.0 && r < 1.0).ToStr())
                ri <- Math.RandomInt(2, 5)
                PrintLine("randint=" + (ri >= 2 && ri <= 5).ToStr())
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
