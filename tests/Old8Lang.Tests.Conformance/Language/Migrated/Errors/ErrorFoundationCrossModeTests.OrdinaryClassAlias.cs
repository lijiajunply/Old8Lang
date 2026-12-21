namespace Old8Lang.Tests.Conformance.Language.Migrated.Errors;

/// <summary>
/// T22：普通类的选择性导入别名可见性与类型身份捕获。
/// </summary>
public partial class ErrorFoundationCrossModeTests
{
    [Fact]
    public void SelectiveAliasImport_OrdinaryClass_OriginalHiddenAliasAndModuleCatch_AllModes()
    {
        const string module = """
            class Plain {
                public Tag <- "P"
            }
            func MakePlain() -> Plain {
                return Plain()
            }
            func CatchPlain(x) -> string {
                try {
                    throw x
                } catch (Plain e) {
                    return "module-plain:HIT:" + e.Tag
                } catch (Exception e) {
                    return "module-plain:FALLBACK"
                }
            }
            """;

        const string main = """
            import { Plain as P, MakePlain, CatchPlain } from "./mod.old8"
            e <- MakePlain()
            try {
                throw e
            } catch (Plain c) {
                PrintLine("plain-original:HIT")
            } catch (Exception c) {
                PrintLine("plain-original:FALLBACK")
            }
            try {
                throw e
            } catch (P c) {
                PrintLine("alias-P:HIT:" + c.Tag)
            } catch (Exception c) {
                PrintLine("alias-P:MISS")
            }
            PrintLine(CatchPlain(e))
            """;

        const string expected = """
            plain-original:FALLBACK
            alias-P:HIT:P
            module-plain:HIT:P
            """;
        AssertAllModesInWorkspace(expected, main, ("mod.old8", module));
    }

    [Fact]
    public void PlainImport_OrdinaryClassCatchByName_AllModes()
    {
        const string module = """
            class Plain {
                public Tag <- "P"
            }
            func MakePlain() -> Plain {
                return Plain()
            }
            """;

        const string main = """
            import "./mod.old8"
            e <- MakePlain()
            try {
                throw e
            } catch (Plain c) {
                PrintLine("plain-visible:HIT:" + c.Tag)
            } catch (Exception c) {
                PrintLine("plain-visible:FALLBACK")
            }
            """;

        AssertAllModesInWorkspace("plain-visible:HIT:P", main, ("mod.old8", module));
    }
}
