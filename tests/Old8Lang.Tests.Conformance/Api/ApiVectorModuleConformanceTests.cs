using System.Reflection;
using System.Text.Json;
using Old8LangLib;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Vector 模块的 Vector2/Vector3/Vector4/VectorN 公共实例行为契约（API-MOD-150..213）。
/// 清单曾按名称并集误收的不存在成员已撤销，见 VectorAbsentMembers_AreRetiredFromCatalog。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiVectorModuleConformanceTests
{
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
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-VECTOR-STATIC-N1",
            ApiIds = ["API-MOD-165", "API-MOD-181", "API-MOD-197", "API-MOD-212", "API-MOD-213"],
            ScenarioKind = ScenarioKind.Normal,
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
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-VECTOR-ALIAS-N1",
            ApiIds = [
                "API-MOD-150", "API-MOD-151", "API-MOD-152", "API-MOD-153", "API-MOD-154",
                "API-MOD-155", "API-MOD-156", "API-MOD-157", "API-MOD-158", "API-MOD-159",
                "API-MOD-160", "API-MOD-161", "API-MOD-163", "API-MOD-166", "API-MOD-167",
                "API-MOD-168", "API-MOD-169", "API-MOD-170", "API-MOD-171", "API-MOD-172",
                "API-MOD-173", "API-MOD-174", "API-MOD-175", "API-MOD-176", "API-MOD-177",
                "API-MOD-179", "API-MOD-182", "API-MOD-184", "API-MOD-185", "API-MOD-186",
                "API-MOD-187", "API-MOD-188", "API-MOD-189", "API-MOD-190", "API-MOD-191",
                "API-MOD-192", "API-MOD-193", "API-MOD-195", "API-MOD-198", "API-MOD-200",
                "API-MOD-201", "API-MOD-202", "API-MOD-203", "API-MOD-204", "API-MOD-205",
                "API-MOD-206", "API-MOD-208", "API-MOD-209", "API-MOD-210", "API-MOD-211"
            ],
            ScenarioIds = [
                "API-MOD-150:import_alias_and_selective", "API-MOD-151:import_alias_and_selective",
                "API-MOD-152:import_alias_and_selective", "API-MOD-153:import_alias_and_selective",
                "API-MOD-154:import_alias_and_selective", "API-MOD-155:import_alias_and_selective",
                "API-MOD-156:import_alias_and_selective", "API-MOD-157:import_alias_and_selective",
                "API-MOD-158:import_alias_and_selective", "API-MOD-159:import_alias_and_selective",
                "API-MOD-160:import_alias_and_selective", "API-MOD-161:import_alias_and_selective",
                "API-MOD-163:import_alias_and_selective", "API-MOD-166:import_alias_and_selective",
                "API-MOD-167:import_alias_and_selective", "API-MOD-168:import_alias_and_selective",
                "API-MOD-169:import_alias_and_selective", "API-MOD-170:import_alias_and_selective",
                "API-MOD-171:import_alias_and_selective", "API-MOD-172:import_alias_and_selective",
                "API-MOD-173:import_alias_and_selective", "API-MOD-174:import_alias_and_selective",
                "API-MOD-175:import_alias_and_selective", "API-MOD-176:import_alias_and_selective",
                "API-MOD-177:import_alias_and_selective", "API-MOD-179:import_alias_and_selective",
                "API-MOD-182:import_alias_and_selective", "API-MOD-184:import_alias_and_selective",
                "API-MOD-185:import_alias_and_selective", "API-MOD-186:import_alias_and_selective",
                "API-MOD-187:import_alias_and_selective", "API-MOD-188:import_alias_and_selective",
                "API-MOD-189:import_alias_and_selective", "API-MOD-190:import_alias_and_selective",
                "API-MOD-191:import_alias_and_selective", "API-MOD-192:import_alias_and_selective",
                "API-MOD-193:import_alias_and_selective", "API-MOD-195:import_alias_and_selective",
                "API-MOD-198:import_alias_and_selective", "API-MOD-200:import_alias_and_selective",
                "API-MOD-201:import_alias_and_selective", "API-MOD-202:import_alias_and_selective",
                "API-MOD-203:import_alias_and_selective", "API-MOD-204:import_alias_and_selective",
                "API-MOD-205:import_alias_and_selective", "API-MOD-206:import_alias_and_selective",
                "API-MOD-208:import_alias_and_selective", "API-MOD-209:import_alias_and_selective",
                "API-MOD-210:import_alias_and_selective", "API-MOD-211:import_alias_and_selective"
            ],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Vector as V
                import { Vector2 } from Vector
                a <- Vector2(3.0, 4.0)
                b <- V.Vector2(1.0, 2.0)
                PrintLine("v2dot=" + a.Dot(b).ToStr())
                PrintLine("v2cross=" + a.Cross(b).ToStr())
                PrintLine("v2angle=" + (V.Vector2(1.0, 0.0).Angle(V.Vector2(0.0, 1.0)) > 1.57).ToStr())
                PrintLine("v2dist=" + a.Distance(V.Vector2(0.0, 0.0)).ToStr())
                PrintLine("v2div=" + a.Divide(2.0).ToString())
                PrintLine("v2lerp=" + a.Lerp(V.Vector2(5.0, 6.0), 0.5).ToString())
                PrintLine("v2mul=" + a.Multiply(2.0).ToString())
                PrintLine("v2proj=" + a.Project(V.Vector2(1.0, 0.0)).ToString())
                PrintLine("v2refl=" + a.Reflect(V.Vector2(0.0, 1.0)).ToString())
                PrintLine("v2eq=" + a.Equals(V.Vector2(3.0, 4.0)).ToStr())
                h2 <- a.GetHashCode()
                PrintLine("v2hash=" + (h2.ToString().Length > 0).ToStr())
                PrintLine("v2str=" + a.ToString())
                n2 <- V.Vector2(3.0, 4.0)
                n2.Normalize()
                PrintLine("v2norm=" + n2.ToString())
                c <- V.Vector3(3.0, 4.0, 0.0)
                d <- V.Vector3(1.0, 2.0, 0.0)
                PrintLine("v3dot=" + c.Dot(d).ToStr())
                PrintLine("v3cross=" + c.Cross(d).ToString())
                PrintLine("v3angle=" + (V.Vector3(1.0, 0.0, 0.0).Angle(V.Vector3(0.0, 1.0, 0.0)) > 1.57).ToStr())
                PrintLine("v3dist=" + c.Distance(V.Vector3(0.0, 0.0, 0.0)).ToStr())
                PrintLine("v3div=" + c.Divide(2.0).ToString())
                PrintLine("v3lerp=" + c.Lerp(V.Vector3(5.0, 6.0, 0.0), 0.5).ToString())
                PrintLine("v3mul=" + c.Multiply(2.0).ToString())
                PrintLine("v3proj=" + c.Project(V.Vector3(1.0, 0.0, 0.0)).ToString())
                PrintLine("v3refl=" + c.Reflect(V.Vector3(0.0, 1.0, 0.0)).ToString())
                PrintLine("v3eq=" + c.Equals(V.Vector3(3.0, 4.0, 0.0)).ToStr())
                h3 <- c.GetHashCode()
                PrintLine("v3hash=" + (h3.ToString().Length > 0).ToStr())
                PrintLine("v3str=" + c.ToString())
                n3 <- V.Vector3(3.0, 4.0, 0.0)
                n3.Normalize()
                PrintLine("v3norm=" + n3.ToString())
                e <- V.Vector4(3.0, 4.0, 0.0, 0.0)
                f <- V.Vector4(1.0, 2.0, 0.0, 0.0)
                PrintLine("v4dot=" + e.Dot(f).ToStr())
                PrintLine("v4angle=" + (V.Vector4(1.0, 0.0, 0.0, 0.0).Angle(V.Vector4(0.0, 1.0, 0.0, 0.0)) > 1.57).ToStr())
                PrintLine("v4dist=" + e.Distance(V.Vector4(0.0, 0.0, 0.0, 0.0)).ToStr())
                PrintLine("v4div=" + e.Divide(2.0).ToString())
                PrintLine("v4lerp=" + e.Lerp(V.Vector4(5.0, 6.0, 0.0, 0.0), 0.5).ToString())
                PrintLine("v4mul=" + e.Multiply(2.0).ToString())
                PrintLine("v4proj=" + e.Project(V.Vector4(1.0, 0.0, 0.0, 0.0)).ToString())
                PrintLine("v4refl=" + e.Reflect(V.Vector4(0.0, 1.0, 0.0, 0.0)).ToString())
                PrintLine("v4eq=" + e.Equals(V.Vector4(3.0, 4.0, 0.0, 0.0)).ToStr())
                h4 <- e.GetHashCode()
                PrintLine("v4hash=" + (h4.ToString().Length > 0).ToStr())
                PrintLine("v4str=" + e.ToString())
                n4 <- V.Vector4(3.0, 4.0, 0.0, 0.0)
                n4.Normalize()
                PrintLine("v4norm=" + n4.ToString())
                z <- V.VectorN(3)
                PrintLine("vndot=" + z.Dot(z).ToStr())
                PrintLine("vnangle=" + (z.Angle(z) > 0.0).ToStr())
                PrintLine("vndist=" + z.Distance(z).ToStr())
                PrintLine("vndiv=" + z.Divide(2.0).ToString())
                PrintLine("vnlerp=" + z.Lerp(z, 0.5).ToString())
                PrintLine("vnmul=" + z.Multiply(2.0).ToString())
                PrintLine("vnproj=" + z.Project(z).ToString())
                PrintLine("vnrefl=" + z.Reflect(z).ToString())
                PrintLine("vneq=" + z.Equals(V.VectorN(3)).ToStr())
                h <- z.GetHashCode()
                PrintLine("vnhash-ok")
                PrintLine("vnstr=" + z.ToString())
                PrintLine("vnarr=" + z.ToArray().Length.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                 "v2dot=11\n" + "v2cross=2\n" +
                "v2angle=true\n" + "v2dist=5\n" +
                "v2div=(1.5, 2)\n" + "v2lerp=(4, 5)\n" +
                "v2mul=(6, 8)\n" + "v2proj=(3, 0)\n" +
                "v2refl=(3, -4)\n" + "v2eq=true\n" +
                "v2hash=true\n" + "v2str=(3, 4)\n" +
                "v2norm=(0.6, 0.8)\n" + "v3dot=11\n" +
                "v3cross=(0, 0, 2)\n" + "v3angle=true\n" +
                "v3dist=5\n" + "v3div=(1.5, 2, 0)\n" +
                "v3lerp=(4, 5, 0)\n" + "v3mul=(6, 8, 0)\n" +
                "v3proj=(3, 0, 0)\n" + "v3refl=(3, -4, 0)\n" +
                "v3eq=true\n" + "v3hash=true\n" +
                "v3str=(3, 4, 0)\n" + "v3norm=(0.6, 0.8, 0)\n" +
                "v4dot=11\n" + "v4angle=true\n" +
                "v4dist=5\n" + "v4div=(1.5, 2, 0, 0)\n" +
                "v4lerp=(4, 5, 0, 0)\n" + "v4mul=(6, 8, 0, 0)\n" +
                "v4proj=(3, 0, 0, 0)\n" + "v4refl=(3, -4, 0, 0)\n" +
                "v4eq=true\n" + "v4hash=true\n" +
                "v4str=(3, 4, 0, 0)\n" + "v4norm=(0.6, 0.8, 0, 0)\n" +
                "vndot=0\n" + "vnangle=false\n" +
                "vndist=0\n" + "vndiv=(0, 0, 0)\n" +
                "vnlerp=(0, 0, 0)\n" + "vnmul=(0, 0, 0)\n" +
                "vnproj=(0, 0, 0)\n" + "vnrefl=(0, 0, 0)\n" +
                "vneq=true\n" + "vnhash-ok\n" +
                "vnstr=(0, 0, 0)\n" + "vnarr=3\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-VECTOR-BOUNDARY-N1",
            ApiIds = [
                "API-MOD-150", "API-MOD-151", "API-MOD-152", "API-MOD-153", "API-MOD-154",
                "API-MOD-155", "API-MOD-156", "API-MOD-157", "API-MOD-158", "API-MOD-159",
                "API-MOD-160", "API-MOD-161", "API-MOD-163", "API-MOD-166", "API-MOD-167",
                "API-MOD-168", "API-MOD-169", "API-MOD-170", "API-MOD-171", "API-MOD-172",
                "API-MOD-173", "API-MOD-174", "API-MOD-175", "API-MOD-176", "API-MOD-177",
                "API-MOD-179", "API-MOD-182", "API-MOD-184", "API-MOD-185", "API-MOD-186",
                "API-MOD-187", "API-MOD-188", "API-MOD-189", "API-MOD-190", "API-MOD-191",
                "API-MOD-192", "API-MOD-193", "API-MOD-195", "API-MOD-198", "API-MOD-200",
                "API-MOD-201", "API-MOD-202", "API-MOD-203", "API-MOD-204", "API-MOD-205",
                "API-MOD-206", "API-MOD-208", "API-MOD-209", "API-MOD-210", "API-MOD-211"
            ],
            ScenarioIds = [
                "API-MOD-150:boundary", "API-MOD-151:boundary", "API-MOD-152:boundary",
                "API-MOD-153:boundary", "API-MOD-154:boundary", "API-MOD-155:boundary",
                "API-MOD-156:boundary", "API-MOD-157:boundary", "API-MOD-158:boundary",
                "API-MOD-159:boundary", "API-MOD-160:boundary", "API-MOD-161:boundary",
                "API-MOD-163:boundary", "API-MOD-166:boundary", "API-MOD-167:boundary",
                "API-MOD-168:boundary", "API-MOD-169:boundary", "API-MOD-170:boundary",
                "API-MOD-171:boundary", "API-MOD-172:boundary", "API-MOD-173:boundary",
                "API-MOD-174:boundary", "API-MOD-175:boundary", "API-MOD-176:boundary",
                "API-MOD-177:boundary", "API-MOD-179:boundary", "API-MOD-182:boundary",
                "API-MOD-184:boundary", "API-MOD-185:boundary", "API-MOD-186:boundary",
                "API-MOD-187:boundary", "API-MOD-188:boundary", "API-MOD-189:boundary",
                "API-MOD-190:boundary", "API-MOD-191:boundary", "API-MOD-192:boundary",
                "API-MOD-193:boundary", "API-MOD-195:boundary", "API-MOD-198:boundary",
                "API-MOD-200:boundary", "API-MOD-201:boundary", "API-MOD-202:boundary",
                "API-MOD-203:boundary", "API-MOD-204:boundary", "API-MOD-205:boundary",
                "API-MOD-206:boundary", "API-MOD-208:boundary", "API-MOD-209:boundary",
                "API-MOD-210:boundary", "API-MOD-211:boundary"
            ],
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                import Vector
                z2 <- Vector.Vector2(0.0, 0.0)
                u2 <- Vector.Vector2(1.0, 0.0)
                PrintLine("v2dot=" + z2.Dot(z2).ToStr())
                PrintLine("v2cross=" + z2.Cross(z2).ToString())
                PrintLine("v2angle=" + u2.Angle(u2).ToStr())
                PrintLine("v2dist=" + z2.Distance(z2).ToStr())
                PrintLine("v2div=" + z2.Divide(1.0).ToString())
                PrintLine("v2lerp=" + z2.Lerp(z2, 0.0).ToString())
                PrintLine("v2mul=" + z2.Multiply(0.0).ToString())
                PrintLine("v2proj=" + z2.Project(u2).ToString())
                PrintLine("v2refl=" + z2.Reflect(u2).ToString())
                PrintLine("v2eq=" + z2.Equals(Vector.Vector2(0.0, 0.0)).ToStr())
                h2 <- z2.GetHashCode()
                PrintLine("v2hash=" + (h2.ToString().Length > 0).ToStr())
                PrintLine("v2str=" + z2.ToString())
                n2 <- Vector.Vector2(1.0, 0.0)
                n2.Normalize()
                PrintLine("v2norm=" + n2.ToString())
                z3 <- Vector.Vector3(0.0, 0.0, 0.0)
                u3 <- Vector.Vector3(1.0, 0.0, 0.0)
                PrintLine("v3dot=" + z3.Dot(z3).ToStr())
                PrintLine("v3cross=" + z3.Cross(z3).ToString())
                PrintLine("v3angle=" + u3.Angle(u3).ToStr())
                PrintLine("v3dist=" + z3.Distance(z3).ToStr())
                PrintLine("v3div=" + z3.Divide(1.0).ToString())
                PrintLine("v3lerp=" + z3.Lerp(z3, 0.0).ToString())
                PrintLine("v3mul=" + z3.Multiply(0.0).ToString())
                PrintLine("v3proj=" + z3.Project(u3).ToString())
                PrintLine("v3refl=" + z3.Reflect(u3).ToString())
                PrintLine("v3eq=" + z3.Equals(Vector.Vector3(0.0, 0.0, 0.0)).ToStr())
                h3 <- z3.GetHashCode()
                PrintLine("v3hash=" + (h3.ToString().Length > 0).ToStr())
                PrintLine("v3str=" + z3.ToString())
                n3 <- Vector.Vector3(1.0, 0.0, 0.0)
                n3.Normalize()
                PrintLine("v3norm=" + n3.ToString())
                z4 <- Vector.Vector4(0.0, 0.0, 0.0, 0.0)
                u4 <- Vector.Vector4(1.0, 0.0, 0.0, 0.0)
                PrintLine("v4dot=" + z4.Dot(z4).ToStr())
                PrintLine("v4angle=" + u4.Angle(u4).ToStr())
                PrintLine("v4dist=" + z4.Distance(z4).ToStr())
                PrintLine("v4div=" + z4.Divide(1.0).ToString())
                PrintLine("v4lerp=" + z4.Lerp(z4, 0.0).ToString())
                PrintLine("v4mul=" + z4.Multiply(0.0).ToString())
                PrintLine("v4proj=" + z4.Project(u4).ToString())
                PrintLine("v4refl=" + z4.Reflect(u4).ToString())
                PrintLine("v4eq=" + z4.Equals(Vector.Vector4(0.0, 0.0, 0.0, 0.0)).ToStr())
                h4 <- z4.GetHashCode()
                PrintLine("v4hash=" + (h4.ToString().Length > 0).ToStr())
                PrintLine("v4str=" + z4.ToString())
                n4 <- Vector.Vector4(1.0, 0.0, 0.0, 0.0)
                n4.Normalize()
                PrintLine("v4norm=" + n4.ToString())
                z1 <- Vector.VectorN(1)
                PrintLine("vnangle=" + (z1.Angle(z1) > 0.0).ToStr())
                PrintLine("vndot=" + z1.Dot(z1).ToStr())
                PrintLine("vndist=" + z1.Distance(z1).ToStr())
                PrintLine("vndiv=" + z1.Divide(1.0).ToString())
                PrintLine("vnlerp=" + z1.Lerp(z1, 0.0).ToString())
                PrintLine("vnmul=" + z1.Multiply(0.0).ToString())
                PrintLine("vnproj=" + z1.Project(z1).ToString())
                PrintLine("vnrefl=" + z1.Reflect(z1).ToString())
                PrintLine("vneq=" + z1.Equals(Vector.VectorN(1)).ToStr())
                h1 <- z1.GetHashCode()
                PrintLine("vnhash=" + (h1.ToString().Length > 0).ToStr())
                PrintLine("vnstr=" + z1.ToString())
                PrintLine("vnarr=" + z1.ToArray().Length.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout:                 "v2dot=0\n" + "v2cross=0\n" +
                "v2angle=0\n" + "v2dist=0\n" +
                "v2div=(0, 0)\n" + "v2lerp=(0, 0)\n" +
                "v2mul=(0, 0)\n" + "v2proj=(0, 0)\n" +
                "v2refl=(0, 0)\n" + "v2eq=true\n" +
                "v2hash=true\n" + "v2str=(0, 0)\n" +
                "v2norm=(1, 0)\n" + "v3dot=0\n" +
                "v3cross=(0, 0, 0)\n" + "v3angle=0\n" +
                "v3dist=0\n" + "v3div=(0, 0, 0)\n" +
                "v3lerp=(0, 0, 0)\n" + "v3mul=(0, 0, 0)\n" +
                "v3proj=(0, 0, 0)\n" + "v3refl=(0, 0, 0)\n" +
                "v3eq=true\n" + "v3hash=true\n" +
                "v3str=(0, 0, 0)\n" + "v3norm=(1, 0, 0)\n" +
                "v4dot=0\n" + "v4angle=0\n" +
                "v4dist=0\n" + "v4div=(0, 0, 0, 0)\n" +
                "v4lerp=(0, 0, 0, 0)\n" + "v4mul=(0, 0, 0, 0)\n" +
                "v4proj=(0, 0, 0, 0)\n" + "v4refl=(0, 0, 0, 0)\n" +
                "v4eq=true\n" + "v4hash=true\n" +
                "v4str=(0, 0, 0, 0)\n" + "v4norm=(1, 0, 0, 0)\n" +
                "vnangle=false\n" + "vndot=0\n" +
                "vndist=0\n" + "vndiv=(0)\n" +
                "vnlerp=(0)\n" + "vnmul=(0)\n" +
                "vnproj=(0)\n" + "vnrefl=(0)\n" +
                "vneq=true\n" + "vnhash=true\n" +
                "vnstr=(0)\n" + "vnarr=1\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-VECTOR-INVALID-N1",
            ApiIds = [
                "API-MOD-150", "API-MOD-151", "API-MOD-152", "API-MOD-153", "API-MOD-154",
                "API-MOD-155", "API-MOD-157", "API-MOD-158", "API-MOD-160", "API-MOD-161",
                "API-MOD-166", "API-MOD-167", "API-MOD-168", "API-MOD-169", "API-MOD-170",
                "API-MOD-171", "API-MOD-173", "API-MOD-174", "API-MOD-176", "API-MOD-177",
                "API-MOD-182", "API-MOD-184", "API-MOD-185", "API-MOD-186", "API-MOD-187",
                "API-MOD-189", "API-MOD-190", "API-MOD-192", "API-MOD-193", "API-MOD-198",
                "API-MOD-200", "API-MOD-201", "API-MOD-202", "API-MOD-203", "API-MOD-205",
                "API-MOD-206", "API-MOD-208", "API-MOD-209"
            ],
            ScenarioIds = [
                "API-MOD-150:invalid_args_negative", "API-MOD-151:invalid_args_negative",
                "API-MOD-152:invalid_args_negative", "API-MOD-153:invalid_args_negative",
                "API-MOD-154:invalid_args_negative", "API-MOD-155:invalid_args_negative",
                "API-MOD-157:invalid_args_negative", "API-MOD-158:invalid_args_negative",
                "API-MOD-160:invalid_args_negative", "API-MOD-161:invalid_args_negative",
                "API-MOD-166:invalid_args_negative", "API-MOD-167:invalid_args_negative",
                "API-MOD-168:invalid_args_negative", "API-MOD-169:invalid_args_negative",
                "API-MOD-170:invalid_args_negative", "API-MOD-171:invalid_args_negative",
                "API-MOD-173:invalid_args_negative", "API-MOD-174:invalid_args_negative",
                "API-MOD-176:invalid_args_negative", "API-MOD-177:invalid_args_negative",
                "API-MOD-182:invalid_args_negative", "API-MOD-184:invalid_args_negative",
                "API-MOD-185:invalid_args_negative", "API-MOD-186:invalid_args_negative",
                "API-MOD-187:invalid_args_negative", "API-MOD-189:invalid_args_negative",
                "API-MOD-190:invalid_args_negative", "API-MOD-192:invalid_args_negative",
                "API-MOD-193:invalid_args_negative", "API-MOD-198:invalid_args_negative",
                "API-MOD-200:invalid_args_negative", "API-MOD-201:invalid_args_negative",
                "API-MOD-202:invalid_args_negative", "API-MOD-203:invalid_args_negative",
                "API-MOD-205:invalid_args_negative", "API-MOD-206:invalid_args_negative",
                "API-MOD-208:invalid_args_negative", "API-MOD-209:invalid_args_negative"
            ],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import Vector
                a <- Vector.Vector2(3.0, 4.0)
                b <- Vector.Vector3(3.0, 4.0, 0.0)
                c <- Vector.Vector4(3.0, 4.0, 0.0, 0.0)
                d <- Vector.VectorN(3)
                n2 <- 0
                try { a.Dot() } catch x { n2 <- n2 + 1 }
                try { a.Cross() } catch x { n2 <- n2 + 1 }
                try { a.Angle() } catch x { n2 <- n2 + 1 }
                try { a.Distance() } catch x { n2 <- n2 + 1 }
                try { a.Divide() } catch x { n2 <- n2 + 1 }
                try { a.Lerp() } catch x { n2 <- n2 + 1 }
                try { a.Multiply() } catch x { n2 <- n2 + 1 }
                try { a.Project() } catch x { n2 <- n2 + 1 }
                try { a.Reflect() } catch x { n2 <- n2 + 1 }
                try { a.Equals() } catch x { n2 <- n2 + 1 }
                PrintLine("v2arity=" + n2.ToStr())
                n3 <- 0
                try { b.Dot() } catch x { n3 <- n3 + 1 }
                try { b.Cross() } catch x { n3 <- n3 + 1 }
                try { b.Angle() } catch x { n3 <- n3 + 1 }
                try { b.Distance() } catch x { n3 <- n3 + 1 }
                try { b.Divide() } catch x { n3 <- n3 + 1 }
                try { b.Lerp() } catch x { n3 <- n3 + 1 }
                try { b.Multiply() } catch x { n3 <- n3 + 1 }
                try { b.Project() } catch x { n3 <- n3 + 1 }
                try { b.Reflect() } catch x { n3 <- n3 + 1 }
                try { b.Equals() } catch x { n3 <- n3 + 1 }
                PrintLine("v3arity=" + n3.ToStr())
                n4 <- 0
                try { c.Dot() } catch x { n4 <- n4 + 1 }
                try { c.Angle() } catch x { n4 <- n4 + 1 }
                try { c.Distance() } catch x { n4 <- n4 + 1 }
                try { c.Divide() } catch x { n4 <- n4 + 1 }
                try { c.Lerp() } catch x { n4 <- n4 + 1 }
                try { c.Multiply() } catch x { n4 <- n4 + 1 }
                try { c.Project() } catch x { n4 <- n4 + 1 }
                try { c.Reflect() } catch x { n4 <- n4 + 1 }
                try { c.Equals() } catch x { n4 <- n4 + 1 }
                PrintLine("v4arity=" + n4.ToStr())
                nn <- 0
                try { d.Dot() } catch x { nn <- nn + 1 }
                try { d.Angle() } catch x { nn <- nn + 1 }
                try { d.Distance() } catch x { nn <- nn + 1 }
                try { d.Divide() } catch x { nn <- nn + 1 }
                try { d.Lerp() } catch x { nn <- nn + 1 }
                try { d.Multiply() } catch x { nn <- nn + 1 }
                try { d.Project() } catch x { nn <- nn + 1 }
                try { d.Reflect() } catch x { nn <- nn + 1 }
                try { d.Equals() } catch x { nn <- nn + 1 }
                PrintLine("vnarity=" + nn.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "v2arity=10\n" +
                        "v3arity=10\n" +
                        "v4arity=9\n" +
                        "vnarity=9\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-VECN-NORMALIZE-N1",
            ApiIds = ["API-MOD-207"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["API-MOD-207:normal", "API-MOD-207:boundary"],
            SourceCode = """
                import Vector
                v <- Vector.VectorN(3.0, 4.0, 0.0)
                v.Normalize()
                PrintLine(v.ToString())
                z <- Vector.VectorN(3)
                try {
                    z.Normalize()
                } catch e {
                    PrintLine("zero-caught")
                }
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "(0.6, 0.8, 0)\nzero-caught\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-VECN-ALIAS-N1",
            ApiIds = ["API-MOD-207"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["API-MOD-207:import_alias_and_selective"],
            SourceCode = """
                import Vector as V
                v <- V.VectorN(3.0, 4.0, 0.0)
                v.Normalize()
                PrintLine(v.ToString())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "(0.6, 0.8, 0)\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-VECN-INVALID-N1",
            ApiIds = ["API-MOD-207"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-MOD-207:invalid_args_negative"],
            SourceCode = """
                import Vector
                v <- Vector.VectorN(3.0, 4.0, 0.0)
                caught <- 0
                try {
                    v.Normalize(1)
                } catch e {
                    caught <- caught + 1
                }
                PrintLine("arg-caught=" + caught.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "arg-caught=1\n")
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
    /// 清单曾按四个类的成员名并集生成，误收了 8 个不存在的成员。它们已按 never_existed 撤销：
    /// 类型（含继承）上确实没有该成员，清单不再登记，台账保留撤销依据。
    /// </summary>
    [Theory]
    [InlineData("API-MOD-162", typeof(Vector2), "ToArray")]
    [InlineData("API-MOD-164", typeof(Vector2), "Unit")]
    [InlineData("API-MOD-178", typeof(Vector3), "ToArray")]
    [InlineData("API-MOD-180", typeof(Vector3), "Unit")]
    [InlineData("API-MOD-183", typeof(Vector4), "Cross")]
    [InlineData("API-MOD-194", typeof(Vector4), "ToArray")]
    [InlineData("API-MOD-196", typeof(Vector4), "Unit")]
    [InlineData("API-MOD-199", typeof(VectorN), "Cross")]
    public void VectorAbsentMembers_AreRetiredFromCatalog(string apiId, Type type, string member)
    {
        Assert.Empty(MembersNamed(type, member));
        Assert.DoesNotContain(Cases, c => c.ApiIds.Contains(apiId));

        using var catalog = ReadCatalog("api-catalog.json");
        Assert.DoesNotContain(catalog.RootElement.GetProperty("entries").EnumerateArray(), entry =>
            entry.GetProperty("id").GetString() == apiId ||
            (entry.GetProperty("receiverOrModule").GetString() == $"Vector.{type.Name}" &&
             entry.GetProperty("name").GetString() == member));

        using var ledger = ReadCatalog("scenario-dimensions.json");
        var retired = ledger.RootElement.GetProperty("retired");
        foreach (var dimension in ledger.RootElement.GetProperty("registered").GetProperty(apiId).EnumerateArray())
        {
            var record = retired.GetProperty($"{apiId}:{dimension.GetString()}");
            Assert.Equal("never_existed", record.GetProperty("kind").GetString());
            Assert.Equal($"Vector.{type.Name}.{member}", record.GetProperty("member").GetString());
        }
    }

    /// <summary>同名成员在真正拥有它的类上存在，清单登记必须保留。</summary>
    [Theory]
    [InlineData("API-MOD-151", typeof(Vector2), "Cross")]
    [InlineData("API-MOD-167", typeof(Vector3), "Cross")]
    [InlineData("API-MOD-210", typeof(VectorN), "ToArray")]
    [InlineData("API-MOD-212", typeof(VectorN), "Unit")]
    public void VectorSameNamedMembers_RemainInCatalog(string apiId, Type type, string member)
    {
        Assert.Single(MembersNamed(type, member));

        using var catalog = ReadCatalog("api-catalog.json");
        var entry = Assert.Single(catalog.RootElement.GetProperty("entries").EnumerateArray(),
            entry => entry.GetProperty("id").GetString() == apiId);
        Assert.Equal($"Vector.{type.Name}", entry.GetProperty("receiverOrModule").GetString());
        Assert.Equal(member, entry.GetProperty("name").GetString());
    }

    private static MemberInfo[] MembersNamed(Type type, string member) => type.GetMember(member,
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static |
        BindingFlags.FlattenHierarchy | BindingFlags.IgnoreCase);

    private static JsonDocument ReadCatalog(string fileName) => JsonDocument.Parse(
        File.ReadAllText(Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", fileName)));

    /// <summary>
    /// Vector2/3/4/N 的 Zero（及 VectorN 的 Unit）是模块静态成员，三种模式都必须可用；
    /// 用例保持正确契约，不再挂 KnownDefectLink。
    /// </summary>
    [Fact]
    public void VectorStaticMembers_AreCoveredAcrossModes()
    {
        var caseDef = Cases.Single(c => c.CaseId == "API-MOD-VECTOR-STATIC-N1");
        Assert.Null(caseDef.KnownDefectLink);
        Assert.Equal(5, caseDef.ApiIds.Count);
    }



    [Fact]
    public void VectorSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
