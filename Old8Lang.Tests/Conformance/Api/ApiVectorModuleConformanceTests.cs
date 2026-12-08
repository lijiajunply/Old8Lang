using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Vector 模块的 Vector2/Vector3/Vector4/VectorN 公共实例行为契约（API-MOD-150..213）。
/// 目录为按名称并集生成的产物：不存在的成员与仅解释器可用的静态属性单列声明。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiVectorModuleConformanceTests
{
    private const string Anchor = "changes/2026-12-08-测试体系重构方案/test.md";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-VEC2-N1",
            ApiIds = ["API-MOD-150", "API-MOD-151", "API-MOD-152", "API-MOD-153", "API-MOD-154",
                "API-MOD-155", "API-MOD-156", "API-MOD-157", "API-MOD-158", "API-MOD-159",
                "API-MOD-160", "API-MOD-161", "API-MOD-163"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Vector
                a <- Vector.Vector2(3.0, 4.0)
                b <- Vector.Vector2(1.0, 2.0)
                PrintLine("v2dot=" + a.Dot(b).ToStr())
                PrintLine("v2cross=" + a.Cross(b).ToStr())
                PrintLine("v2angle=" + (Vector.Vector2(1.0, 0.0).Angle(Vector.Vector2(0.0, 1.0)) > 1.57).ToStr())
                PrintLine("v2dist=" + a.Distance(Vector.Vector2(0.0, 0.0)).ToStr())
                PrintLine("v2div=" + a.Divide(2.0).ToString())
                PrintLine("v2lerp=" + a.Lerp(Vector.Vector2(5.0, 6.0), 0.5).ToString())
                PrintLine("v2mul=" + a.Multiply(2.0).ToString())
                PrintLine("v2proj=" + a.Project(Vector.Vector2(1.0, 0.0)).ToString())
                PrintLine("v2refl=" + a.Reflect(Vector.Vector2(0.0, 1.0)).ToString())
                PrintLine("v2eq=" + a.Equals(Vector.Vector2(3.0, 4.0)).ToStr())
                h2 <- a.GetHashCode()
                PrintLine("v2hash=" + (h2.ToString().Length > 0).ToStr())
                PrintLine("v2str=" + a.ToString())
                n2 <- Vector.Vector2(3.0, 4.0)
                n2.Normalize()
                PrintLine("v2norm=" + n2.ToString())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "v2dot=11\nv2cross=2\nv2angle=true\nv2dist=5\nv2div=(1.5, 2)\n" +
                        "v2lerp=(4, 5)\nv2mul=(6, 8)\nv2proj=(3, 0)\nv2refl=(3, -4)\n" +
                        "v2eq=true\nv2hash=true\nv2str=(3, 4)\nv2norm=(0.6, 0.8)\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-VEC3-N1",
            ApiIds = ["API-MOD-166", "API-MOD-167", "API-MOD-168", "API-MOD-169", "API-MOD-170",
                "API-MOD-171", "API-MOD-172", "API-MOD-173", "API-MOD-174", "API-MOD-175",
                "API-MOD-176", "API-MOD-177", "API-MOD-179"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Vector
                a <- Vector.Vector3(3.0, 4.0, 0.0)
                b <- Vector.Vector3(1.0, 2.0, 0.0)
                PrintLine("v3dot=" + a.Dot(b).ToStr())
                PrintLine("v3cross=" + a.Cross(b).ToString())
                PrintLine("v3angle=" + (Vector.Vector3(1.0, 0.0, 0.0).Angle(Vector.Vector3(0.0, 1.0, 0.0)) > 1.57).ToStr())
                PrintLine("v3dist=" + a.Distance(Vector.Vector3(0.0, 0.0, 0.0)).ToStr())
                PrintLine("v3div=" + a.Divide(2.0).ToString())
                PrintLine("v3lerp=" + a.Lerp(Vector.Vector3(5.0, 6.0, 0.0), 0.5).ToString())
                PrintLine("v3mul=" + a.Multiply(2.0).ToString())
                PrintLine("v3proj=" + a.Project(Vector.Vector3(1.0, 0.0, 0.0)).ToString())
                PrintLine("v3refl=" + a.Reflect(Vector.Vector3(0.0, 1.0, 0.0)).ToString())
                PrintLine("v3eq=" + a.Equals(Vector.Vector3(3.0, 4.0, 0.0)).ToStr())
                h3 <- a.GetHashCode()
                PrintLine("v3hash=" + (h3.ToString().Length > 0).ToStr())
                PrintLine("v3str=" + a.ToString())
                n3 <- Vector.Vector3(3.0, 4.0, 0.0)
                n3.Normalize()
                PrintLine("v3norm=" + n3.ToString())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "v3dot=11\nv3cross=(0, 0, 2)\nv3angle=true\nv3dist=5\nv3div=(1.5, 2, 0)\n" +
                        "v3lerp=(4, 5, 0)\nv3mul=(6, 8, 0)\nv3proj=(3, 0, 0)\nv3refl=(3, -4, 0)\n" +
                        "v3eq=true\nv3hash=true\nv3str=(3, 4, 0)\nv3norm=(0.6, 0.8, 0)\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-VEC4-N1",
            ApiIds = ["API-MOD-182", "API-MOD-184", "API-MOD-185", "API-MOD-186", "API-MOD-187",
                "API-MOD-188", "API-MOD-189", "API-MOD-190", "API-MOD-191", "API-MOD-192",
                "API-MOD-193", "API-MOD-195"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Vector
                a <- Vector.Vector4(3.0, 4.0, 0.0, 0.0)
                b <- Vector.Vector4(1.0, 2.0, 0.0, 0.0)
                PrintLine("v4dot=" + a.Dot(b).ToStr())
                PrintLine("v4angle=" + (Vector.Vector4(1.0, 0.0, 0.0, 0.0).Angle(Vector.Vector4(0.0, 1.0, 0.0, 0.0)) > 1.57).ToStr())
                PrintLine("v4dist=" + a.Distance(Vector.Vector4(0.0, 0.0, 0.0, 0.0)).ToStr())
                PrintLine("v4div=" + a.Divide(2.0).ToString())
                PrintLine("v4lerp=" + a.Lerp(Vector.Vector4(5.0, 6.0, 0.0, 0.0), 0.5).ToString())
                PrintLine("v4mul=" + a.Multiply(2.0).ToString())
                PrintLine("v4proj=" + a.Project(Vector.Vector4(1.0, 0.0, 0.0, 0.0)).ToString())
                PrintLine("v4refl=" + a.Reflect(Vector.Vector4(0.0, 1.0, 0.0, 0.0)).ToString())
                PrintLine("v4eq=" + a.Equals(Vector.Vector4(3.0, 4.0, 0.0, 0.0)).ToStr())
                h4 <- a.GetHashCode()
                PrintLine("v4hash=" + (h4.ToString().Length > 0).ToStr())
                PrintLine("v4str=" + a.ToString())
                n4 <- Vector.Vector4(3.0, 4.0, 0.0, 0.0)
                n4.Normalize()
                PrintLine("v4norm=" + n4.ToString())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "v4dot=11\nv4angle=true\nv4dist=5\nv4div=(1.5, 2, 0, 0)\n" +
                        "v4lerp=(4, 5, 0, 0)\nv4mul=(6, 8, 0, 0)\nv4proj=(3, 0, 0, 0)\nv4refl=(3, -4, 0, 0)\n" +
                        "v4eq=true\nv4hash=true\nv4str=(3, 4, 0, 0)\nv4norm=(0.6, 0.8, 0, 0)\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-VECN-N1",
            ApiIds = ["API-MOD-198", "API-MOD-200", "API-MOD-201", "API-MOD-202", "API-MOD-203",
                "API-MOD-204", "API-MOD-205", "API-MOD-206", "API-MOD-208", "API-MOD-209",
                "API-MOD-210", "API-MOD-211"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Vector
                z <- Vector.VectorN(3)
                PrintLine("vndot=" + z.Dot(z).ToStr())
                PrintLine("vnangle=" + (z.Angle(z) > 0.0).ToStr())
                PrintLine("vndist=" + z.Distance(z).ToStr())
                PrintLine("vndiv=" + z.Divide(2.0).ToString())
                PrintLine("vnlerp=" + z.Lerp(z, 0.5).ToString())
                PrintLine("vnmul=" + z.Multiply(2.0).ToString())
                PrintLine("vnproj=" + z.Project(z).ToString())
                PrintLine("vnrefl=" + z.Reflect(z).ToString())
                PrintLine("vneq=" + z.Equals(Vector.VectorN(3)).ToStr())
                h <- z.GetHashCode()
                PrintLine("vnhash-ok")
                PrintLine("vnstr=" + z.ToString())
                PrintLine("vnarr=" + z.ToArray().Length.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "vndot=0\nvnangle=false\nvndist=0\nvndiv=(0, 0, 0)\nvnlerp=(0, 0, 0)\n" +
                        "vnmul=(0, 0, 0)\nvnproj=(0, 0, 0)\nvnrefl=(0, 0, 0)\nvneq=true\n" +
                        "vnhash-ok\nvnstr=(0, 0, 0)\nvnarr=3\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void VectorModuleContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// 目录按四个类的成员名并集生成：ToArray/Unit 只存在于 VectorN，Cross 只存在于 Vector2/3，
    /// 对应 ID 并非真实成员，单列声明而不伪造契约。
    /// </summary>
    [Fact]
    public void VectorPhantomMembers_AreDeclaredCatalogArtifacts()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-MOD-162"] = "Vector2.ToArray 不存在（名称并集产物）。",
            ["API-MOD-164"] = "Vector2.Unit 不存在（Vector2 只有 UnitX/UnitY 静态属性）。",
            ["API-MOD-178"] = "Vector3.ToArray 不存在。",
            ["API-MOD-180"] = "Vector3.Unit 不存在。",
            ["API-MOD-183"] = "Vector4.Cross 不存在（Vector2/Vector3 才有 Cross）。",
            ["API-MOD-194"] = "Vector4.ToArray 不存在。",
            ["API-MOD-196"] = "Vector4.Unit 不存在。",
            ["API-MOD-199"] = "VectorN.Cross 不存在。"
        };
        Assert.Equal(8, declared.Count);
        Assert.DoesNotContain(Cases, c => c.ApiIds.Any(declared.ContainsKey));
    }

    /// <summary>
    /// Vector2/3/4/N 的 Zero（及 VectorN 的 Unit）是模块静态成员，只在解释模式可用；
    /// IL 编译期报 UnifiedModule 不支持 Visitor 访问，VM 运行期报类型无属性，单列已知差异。
    /// </summary>
    [Fact]
    public void VectorStaticMembers_AreInterpreterOnlyKnownDefects()
    {
        var caseDef = new ConformanceCase
        {
            CaseId = "API-MOD-VECTOR-STATIC-N1",
            ApiIds = ["API-MOD-165", "API-MOD-181", "API-MOD-197", "API-MOD-212", "API-MOD-213"],
            ScenarioKind = ScenarioKind.Normal,
            KnownDefectLink = Anchor,
            SourceCode = """
                import Vector
                PrintLine("z2=" + Vector.Vector2.Zero.ToString())
                PrintLine("z3=" + Vector.Vector3.Zero.ToString())
                PrintLine("z4=" + Vector.Vector4.Zero.ToString())
                nz <- Vector.VectorN.Zero(3)
                PrintLine("zn=" + nz.ToString())
                nu <- Vector.VectorN.Unit(3, 1)
                PrintLine("un=" + nu.ToString())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "z2=(0, 0)\nz3=(0, 0, 0)\nz4=(0, 0, 0, 0)\nzn=(0, 0, 0)\nun=(0, 1, 0)\n")
        };

        var result = new InterpreterAdapter().Execute(caseDef);

        Assert.Equal(ExecutionStatus.Succeeded, result.Status);
        Assert.Equal(caseDef.CommonExpectation.ExpectedStdout, result.Stdout);

        // 当前 IL/VM 对统一模块静态成员访问均不支持：IL 抛出未包装的 NotSupportedException（宿主异常），
        // VM 抛出包装为 VmException 的 AttributeError（语言错误）；失败属平台限制而非语言语义。
        Assert.Equal(ExecutionStatus.HostException, new IlAdapter().Execute(caseDef).Status);
        Assert.Equal(ExecutionStatus.LanguageError, new VmAdapter().Execute(caseDef).Status);
    }

    /// <summary>
    /// VectorN 的 params double[] 构造与 VectorN(int) 单参构造产生歧义，Normalize 只能在零向量上执行
    /// （零向量归一化会除零），API-MOD-207 单列未执行项。
    /// </summary>
    [Fact]
    public void VectorNNormalize_IsDeclaredUnexecutableNormalizeZeroVector()
    {
        Assert.DoesNotContain(Cases, c => c.ApiIds.Contains("API-MOD-207"));

        var caseDef = new ConformanceCase
        {
            CaseId = "API-MOD-VECN-NORMALIZE-PROBE",
            ApiIds = ["API-MOD-207"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Vector
                v <- Vector.VectorN(3.0, 4.0, 0.0)
                """,
            CommonExpectation = ModeExpectation.Success()
        };

        // 宿主参数绑定缺陷：VectorN(params double[]) 无法由三个参数调用。
        Assert.Equal(ExecutionStatus.HostException, new InterpreterAdapter().Execute(caseDef).Status);
    }

    [Fact]
    public void VectorSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
