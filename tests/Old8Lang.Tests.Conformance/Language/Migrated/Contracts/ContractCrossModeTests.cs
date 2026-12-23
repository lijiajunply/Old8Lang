
namespace Old8Lang.Tests.Conformance.Language.Migrated.Contracts;

public class ContractCrossModeTests
{
    [Fact]
    public void FloorAt_RequiresAndEnsures_MatchAcrossModes()
    {
        const string code = """
            func floorAt(x:int, lower:int):int
                requires { lower >= 0 }
                ensures { result >= lower }
                ensures { result >= x }
            {
                if x < lower { return lower }
                return x
            }
            PrintLine(floorAt(-3, 2).ToStr())
            try {
                PrintLine(floorAt(4, -1).ToStr())
            } catch e {
                PrintLine(e.ErrorCode)
            }
            PrintLine(floorAt(4, 0).ToStr())
            """;

        ContractTestHost.AssertAllModes(code, "2\nPRECONDITION_ERROR\n4\n");
    }

    [Fact]
    public void Ensures_IsCheckedAfterFinallyCompletes()
    {
        const string code = """
            func bad(x:int):int
                ensures { result >= x }
            {
                try {
                    return x - 1
                } finally {
                    PrintLine("finally")
                }
            }
            try {
                bad(3)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """;

        ContractTestHost.AssertAllModes(code, "finally\nPOSTCONDITION_ERROR\n");
    }

    [Fact]
    public void Ensures_IsSkippedWhenBodyThrowsContractError()
    {
        const string code = """
            func inner(x:int):int
                requires { x > 0 }
            {
                return x
            }
            func outer(x:int):int
                ensures { result == x }
            {
                return inner(x)
            }
            try {
                outer(-1)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """;

        ContractTestHost.AssertAllModes(code, "PRECONDITION_ERROR\n");
    }

    [Fact]
    public void ParameterSnapshot_ReadsEntryValueEvenAfterBodyMutatesParameter()
    {
        const string code = """
            func mutate(x:int):int
                requires { x >= 0 }
                ensures { result >= x }
            {
                x <- 0
                return x
            }
            try {
                mutate(5)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """;

        ContractTestHost.AssertAllModes(code, "POSTCONDITION_ERROR\n");
    }

    [Fact]
    public void RequiresFailure_SkipsBodyAndEvaluatesArgumentsOnce()
    {
        const string code = """
            count <- 0
            func bump(v:int):int {
                count <- count + 1
                return v
            }
            func f(x:int):int
                requires { x > 0 }
                ensures { result == x }
            {
                count <- count + 1
                return x
            }
            try {
                f(bump(-1))
            } catch e {
                PrintLine(e.ErrorCode)
            }
            PrintLine(count.ToStr())
            """;

        ContractTestHost.AssertAllModes(code, "PRECONDITION_ERROR\n1\n");
    }

    [Fact]
    public void DefaultValues_FunctionValuesAndRecursion_WorkWithContracts()
    {
        const string code = """
            func floorAt(x:int, lower:int <- 0):int
                requires { lower >= 0 }
                ensures { result >= lower }
            {
                if x < lower { return lower }
                return x
            }
            func fact(n:int):int
                requires { n >= 0 }
                ensures { result >= 0 }
            {
                if n <= 1 { return 1 }
                return n * fact(n - 1)
            }
            PrintLine(floorAt(-3).ToStr())
            alias <- floorAt
            PrintLine(alias(4, 2).ToStr())
            PrintLine(fact(5).ToStr())
            """;

        ContractTestHost.AssertAllModes(code, "0\n4\n120\n");
    }

    [Fact]
    public void ContractErrors_AreCatchableByCodeAndByType()
    {
        const string code = """
            func needPositive(x:int):int
                requires { x > 0 }
                ensures { result == x }
            {
                return x
            }
            try {
                needPositive(-1)
            } catch e:PRECONDITION_ERROR {
                PrintLine("pre-code")
            }
            try {
                needPositive(-1)
            } catch e:PreconditionError {
                PrintLine("pre-type")
            }
            func bad(x:int):int
                ensures { result == x }
            {
                return x - 1
            }
            try {
                bad(2)
            } catch e:POSTCONDITION_ERROR {
                PrintLine("post-code")
            }
            try {
                bad(2)
            } catch e:PostconditionError {
                PrintLine("post-type")
            }
            """;

        ContractTestHost.AssertAllModes(code, "pre-code\npre-type\npost-code\npost-type\n");
    }

    [Fact]
    public void InvalidContractShapes_RejectAllBackendsBeforeSideEffects()
    {
        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            func f(x:int):int
                requires { x / 1 }
            {
                return x
            }
            PrintLine("side")
            """, "不支持操作符");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            func f(x:int):int
                requires { x + 1 }
            {
                return x
            }
            PrintLine("side")
            """, "bool 类型");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            func f(x:int):int
                requires { result > 0 }
            {
                return x
            }
            """, "result");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            func f(x:int, result:int):int
                ensures { result == x }
            {
                return x
            }
            """, "重命名形参");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            func helper(x:int):int { return x }
            func f(x:int):int
                requires { helper(x) > 0 }
            {
                return x
            }
            """, "不允许函数调用");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            func f(x:double):int
                requires { x > 0 }
            {
                return 1
            }
            """, "显式标注 int 或 bool");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            func f(x:int):int
                requires { x > 0 }
            {
                return x
            }
            func g(x:int):int
                requires { x > 0 }
            {
                yield x
                return x
            }
            """, "生成器函数");

        ContractTestHost.AssertDeclarationRejectedAllBackends("""
            func f(x:int):int
                requires { x > 0 }
            {
                return x
            }
            """.Replace("x:int", "x:int, lower:int <- 1.5"), "默认值");
    }
    [Fact]
    public void NegativeIntegerDefaultValue_IsAcceptedAcrossModes()
    {
        const string code = """
            func floorAt(x:int, lower:int <- -1):int
                requires { lower >= -1 }
                ensures { result >= x }
            {
                return x
            }
            PrintLine(floorAt(4).ToStr())
            PrintLine(floorAt(4, 0).ToStr())
            """;

        ContractTestHost.AssertAllModes(code, "4\n4\n");
    }

    [Fact]
    public void FunctionValueAlias_PreservesContractChecksAcrossModes()
    {
        const string code = """
            func positive(x:int):int
                requires { x > 0 }
                ensures { result >= x }
            {
                return x
            }
            alias <- positive
            try {
                PrintLine(alias(-1).ToStr())
            } catch e {
                PrintLine(e.ErrorCode)
            }
            PrintLine(alias(5).ToStr())
            """;

        ContractTestHost.AssertAllModes(code, "PRECONDITION_ERROR\n5\n");
    }

    [Fact]
    public void ContractErrors_ExposeClauseMembersInCatchAcrossModes()
    {
        const string code = """
            func needPositive(x:int):int
                requires { x > 0 and x <= 10 }
            {
                return x
            }
            try {
                needPositive(-1)
            } catch e {
                PrintLine(e.ErrorCode)
                PrintLine(e.ContractOwner)
                PrintLine(e.ClauseIndex.ToStr())
                PrintLine(e.ClauseText)
                PrintLine((e.CallPosition == null).ToStr())
            }
            """;

        ContractTestHost.AssertAllModes(code,
            "PRECONDITION_ERROR\nneedPositive\n1\nx > 0 and x <= 10\ntrue\n");
    }

    [Fact]
    public void DynamicNonScalarArguments_ReportTypeErrorWithoutUserConversion()
    {
        const string code = """
            func needPositive(x:int):int
                requires { x > 0 }
            {
                return x
            }
            class FakeInt {
                public v:int <- 0
                public func init(v:int) { this.v <- v }
                public func ToInt():int { PrintLine("CONVERT"); return this.v }
                public func _add(other:int):int { PrintLine("ADD"); return this.v + other }
            }
            o <- FakeInt(5)
            try {
                needPositive(o)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            try {
                needPositive("5")
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """;

        ContractTestHost.AssertAllModes(code, "TYPE_ERROR\nTYPE_ERROR\n");
    }

    [Fact]
    public void UnusedContractParameter_StillRequiresStrictScalar()
    {
        const string code = """
            func pick(x:int, unused:int):int
                requires { x > 0 }
            {
                return x
            }
            try {
                pick(1, "bad")
            } catch e {
                PrintLine(e.ErrorCode)
            }
            PrintLine(pick(1, 2).ToStr())
            """;

        ContractTestHost.AssertAllModes(code, "TYPE_ERROR\n1\n");
    }

    [Fact]
    public void FinallyThrow_SkipsEnsuresAndPreservesOriginalError()
    {
        const string code = """
            func f():int
                ensures { false }
            {
                try {
                    return 1
                } finally {
                    throw ValueError("finally")
                }
            }
            try {
                PrintLine(f().ToStr())
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """;

        ContractTestHost.AssertAllModes(code, "VALUE_ERROR\n");
    }

    [Fact]
    public void Interpreter_ContractErrorCallPosition_PointsToMethodCallSite()
    {
        const string code = """
            class Counter {
                public func set(x:int):int
                    requires { x > 0 }
                {
                    return x
                }
            }
            c <- Counter()
            try {
                c.set(-1)
            } catch e {
                PrintLine(e.CallPosition.ToStr())
            }
            """;

        var output = ContractTestHost.RunInterpreter(code).Trim();
        Assert.StartsWith("10:", output);
    }

}
