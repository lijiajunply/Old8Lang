using System.Text.Json;
using Old8Lang.Error;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Semantic;
using Old8Lang.TypeSystem;

namespace Old8Lang.Tests.Backends.Contracts;

[Collection("Sequential")]
public class ContractStaticAndExportTests
{
    private const string FloorAtSource = """
        func floorAt(x:int, lower:int):int
            requires { lower >= 0 }
            ensures { result >= lower }
            ensures { result >= x }
        {
            if x < lower { return lower }
            return x
        }
        PrintLine(floorAt(4, -1).ToStr())
        """;

    [Theory]
    [InlineData(SemanticTargetMode.Interpreter)]
    [InlineData(SemanticTargetMode.Il)]
    [InlineData(SemanticTargetMode.Vm)]
    public void StaticRequiresCheck_ThreeLevelsAndTargetsAreConsistent(SemanticTargetMode mode)
    {
        var dynamic = ContractTestHost.Analyze(FloorAtSource, TypeCheckLevel.Dynamic, mode);
        Assert.DoesNotContain(dynamic.Diagnostics, d => d.Code.StartsWith("O8-CONTRACT", StringComparison.Ordinal));

        var checkedResult = ContractTestHost.Analyze(FloorAtSource, TypeCheckLevel.Checked, mode);
        var warning = Assert.Single(checkedResult.Diagnostics, d => d.Code == StaticDiagnosticCodes.ContractPreconditionViolation);
        Assert.Equal(StaticSemanticDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal(9, warning.Line);
        Assert.Contains("floorAt", warning.Message);
        Assert.Contains("requires", warning.Message);
        Assert.NotNull(warning.RelatedLocations);
        Assert.Contains(warning.RelatedLocations!, r => r.Line == 2);

        var strictResult = ContractTestHost.Analyze(FloorAtSource, TypeCheckLevel.Strict, mode);
        var error = Assert.Single(strictResult.Diagnostics, d => d.Code == StaticDiagnosticCodes.ContractPreconditionViolation);
        Assert.Equal(StaticSemanticDiagnosticSeverity.Error, error.Severity);
        Assert.Equal(warning.Line, error.Line);
        Assert.Equal(warning.Column, error.Column);
    }

    [Theory]
    [InlineData(4, 0)]
    [InlineData(4, "n")]
    public void StaticRequiresCheck_DoesNotReportSatisfiedOrUnknown(int xArg, object lowerArg)
    {
        var lowerExpression = lowerArg is string name ? name : lowerArg.ToString();
        var source = $$"""
            func floorAt(x:int, lower:int):int
                requires { lower >= 0 }
            {
                return x
            }
            {{(lowerArg is string ? "n <- 1" : "")}}
            PrintLine(floorAt({{xArg}}, {{lowerExpression}}).ToStr())
            """;

        foreach (var mode in new[] { SemanticTargetMode.Interpreter, SemanticTargetMode.Il, SemanticTargetMode.Vm })
        {
            var result = ContractTestHost.Analyze(source, TypeCheckLevel.Strict, mode);
            Assert.DoesNotContain(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.ContractPreconditionViolation);
        }
    }

    [Theory]
    [InlineData(SemanticTargetMode.Interpreter)]
    [InlineData(SemanticTargetMode.Il)]
    [InlineData(SemanticTargetMode.Vm)]
    public void StaticEnsuresCheck_DefiniteLiteralViolation(SemanticTargetMode mode)
    {
        const string source = """
            func bad():int
                ensures { result > 0 }
            {
                return 0
            }
            """;

        var checkedResult = ContractTestHost.Analyze(source, TypeCheckLevel.Checked, mode);
        var warning = Assert.Single(checkedResult.Diagnostics, d => d.Code == StaticDiagnosticCodes.ContractPostconditionViolation);
        Assert.Equal(StaticSemanticDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal(4, warning.Line);
        Assert.Contains(warning.RelatedLocations!, r => r.Line == 2);

        var strictResult = ContractTestHost.Analyze(source, TypeCheckLevel.Strict, mode);
        var error = Assert.Single(strictResult.Diagnostics, d => d.Code == StaticDiagnosticCodes.ContractPostconditionViolation);
        Assert.Equal(StaticSemanticDiagnosticSeverity.Error, error.Severity);
        Assert.Equal(warning.Line, error.Line);
    }

    [Fact]
    public void StaticBindingErrors_AreRejectedInDynamicToo()
    {
        const string source = """
            func bad(x:int):int
                requires { x + 1 }
            {
                return x
            }
            """;
        var result = ContractTestHost.Analyze(source, TypeCheckLevel.Dynamic, SemanticTargetMode.Interpreter);
        Assert.Contains(result.Diagnostics, d => d.Code == StaticDiagnosticCodes.ContractDeclarationInvalid &&
                                                 d.Severity == StaticSemanticDiagnosticSeverity.Error);
    }

    [Fact]
    public void JsonExporter_MatchesVersionedSchemaForFloorAt()
    {
        var json = ContractJsonExporter.Export(new ContractExportSource("sample.old8", FloorAtSource));
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        var function = Assert.Single(root.GetProperty("functions").EnumerateArray());
        Assert.Equal("sample.old8::floorAt(int,int)", function.GetProperty("id").GetString());
        Assert.Equal("int", function.GetProperty("returns").GetString());

        var parameters = function.GetProperty("parameters").EnumerateArray().ToArray();
        Assert.Equal(2, parameters.Length);
        Assert.Equal("x", parameters[0].GetProperty("name").GetString());
        Assert.Equal("int", parameters[0].GetProperty("type").GetString());
        Assert.Equal("lower", parameters[1].GetProperty("name").GetString());

        var clauses = function.GetProperty("clauses").EnumerateArray().ToArray();
        Assert.Equal(3, clauses.Length);
        Assert.Equal("requires", clauses[0].GetProperty("kind").GetString());
        Assert.Equal(2, clauses[0].GetProperty("line").GetInt32());
        Assert.Equal("lower >= 0", clauses[0].GetProperty("text").GetString());
        var firstExpr = clauses[0].GetProperty("expr");
        Assert.Equal("ge", firstExpr.GetProperty("op").GetString());
        var args = firstExpr.GetProperty("args").EnumerateArray().ToArray();
        Assert.Equal(1, args[0].GetProperty("param").GetInt32());
        Assert.Equal(0, args[1].GetProperty("int").GetInt32());

        Assert.Equal("ensures", clauses[1].GetProperty("kind").GetString());
        Assert.Equal(3, clauses[1].GetProperty("line").GetInt32());
        Assert.Equal("result >= lower", clauses[1].GetProperty("text").GetString());
        Assert.True(clauses[1].GetProperty("expr").GetProperty("args")[0].GetProperty("result").GetBoolean());

        Assert.Equal("ensures", clauses[2].GetProperty("kind").GetString());
        Assert.Empty(root.GetProperty("types").EnumerateArray());
    }

    [Fact]
    public void JsonExporter_SortsOverloadIdsAndExportsInvariantFieldReferences()
    {
        const string source = """
            func pick(x:bool):bool
                ensures { result == x }
            {
                return x
            }
            func pick(x:int):int
                ensures { result == x }
            {
                return x
            }
            class Counter {
                private count:int <- 0
                invariant { this.count >= 0 }
                public func get():int { return this.count }
            }
            """;

        var json = ContractJsonExporter.Export(new ContractExportSource("sample.old8", source));
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var functions = root.GetProperty("functions").EnumerateArray().ToArray();
        Assert.Equal(2, functions.Length);
        Assert.Equal("sample.old8::pick(bool)", functions[0].GetProperty("id").GetString());
        Assert.Equal("sample.old8::pick(int)", functions[1].GetProperty("id").GetString());

        var type = Assert.Single(root.GetProperty("types").EnumerateArray());
        Assert.Equal("sample.old8::Counter", type.GetProperty("id").GetString());
        var invariant = Assert.Single(type.GetProperty("clauses").EnumerateArray());
        Assert.Equal("invariant", invariant.GetProperty("kind").GetString());
        Assert.Equal("this.count >= 0", invariant.GetProperty("text").GetString());
        Assert.Equal("ge", invariant.GetProperty("expr").GetProperty("op").GetString());
        Assert.Equal("count", invariant.GetProperty("expr").GetProperty("args")[0].GetProperty("field").GetString());
    }

    [Fact]
    public void JsonExporter_RejectsInvalidContractsWithoutProducingJson()
    {
        var error = Assert.Throws<ContractDeclarationError>(() =>
            ContractJsonExporter.Export(new ContractExportSource("bad.old8", """
                func f(x:int):int
                    requires { x * 2 > 0 }
                {
                    return x
                }
                """)));
        Assert.Contains("不支持操作符", error.OriginalMessage);
    }

    [Fact]
    public void JsonExporter_IsDeterministic()
    {
        const string source = """
            func a(x:int):int ensures { result == x } { return x }
            func b(x:int):int requires { x > 0 } { return x }
            """;
        var first = ContractJsonExporter.Export(new ContractExportSource("sample.old8", source));
        var second = ContractJsonExporter.Export(new ContractExportSource("sample.old8", source));
        Assert.Equal(first, second);
        using var document = JsonDocument.Parse(first);
        var ids = document.RootElement.GetProperty("functions").EnumerateArray()
            .Select(item => item.GetProperty("id").GetString()!).ToArray();
        Assert.Equal(["sample.old8::a(int)", "sample.old8::b(int)"], ids);
    }
    [Theory]
    [InlineData(SemanticTargetMode.Interpreter)]
    [InlineData(SemanticTargetMode.Il)]
    [InlineData(SemanticTargetMode.Vm)]
    public void StaticRequiresCheck_ClassMethodAndConstructor(SemanticTargetMode mode)
    {
        const string source = """
            class Counter {
                private count:int <- 0
                public func set(n:int):int
                    requires { n >= 0 }
                    ensures { result >= n }
                {
                    this.count <- n
                    return this.count
                }
                public func init(v:int)
                    requires { v >= 0 }
                {
                    this.count <- v
                }
            }
            c <- Counter(1)
            c.set(-1)
            Counter(-1)
            """;

        var checkedResult = ContractTestHost.Analyze(source, TypeCheckLevel.Checked, mode);
        var warnings = checkedResult.Diagnostics
            .Where(d => d.Code == StaticDiagnosticCodes.ContractPreconditionViolation)
            .OrderBy(d => d.Line)
            .ToArray();
        Assert.Equal(2, warnings.Length);
        Assert.All(warnings, warning => Assert.Equal(StaticSemanticDiagnosticSeverity.Warning, warning.Severity));
        Assert.Equal([17, 18], warnings.Select(warning => warning.Line).ToArray());
        Assert.Contains("set", warnings[0].Message);
        Assert.Contains("init", warnings[1].Message);

        var strictResult = ContractTestHost.Analyze(source, TypeCheckLevel.Strict, mode);
        var errors = strictResult.Diagnostics
            .Where(d => d.Code == StaticDiagnosticCodes.ContractPreconditionViolation)
            .ToArray();
        Assert.Equal(2, errors.Length);
        Assert.All(errors, error => Assert.Equal(StaticSemanticDiagnosticSeverity.Error, error.Severity));
    }

    [Theory]
    [InlineData(SemanticTargetMode.Interpreter)]
    [InlineData(SemanticTargetMode.Il)]
    [InlineData(SemanticTargetMode.Vm)]
    public void StaticEnsuresCheck_ClassInstanceMethod(SemanticTargetMode mode)
    {
        const string source = """
            class Counter {
                private count:int <- 0
                public func bad():int
                    ensures { result > 0 }
                {
                    return 0
                }
            }
            """;

        var checkedResult = ContractTestHost.Analyze(source, TypeCheckLevel.Checked, mode);
        var warning = Assert.Single(checkedResult.Diagnostics,
            d => d.Code == StaticDiagnosticCodes.ContractPostconditionViolation);
        Assert.Equal(StaticSemanticDiagnosticSeverity.Warning, warning.Severity);
        Assert.Equal(6, warning.Line);
        Assert.Contains(warning.RelatedLocations!, r => r.Line == 4);

        var strictResult = ContractTestHost.Analyze(source, TypeCheckLevel.Strict, mode);
        var error = Assert.Single(strictResult.Diagnostics,
            d => d.Code == StaticDiagnosticCodes.ContractPostconditionViolation);
        Assert.Equal(StaticSemanticDiagnosticSeverity.Error, error.Severity);
        Assert.Equal(warning.Line, error.Line);
    }

    [Fact]
    public void JsonExporter_AcceptsNegativeIntegerDefault()
    {
        const string source = """
            func floorAt(x:int, lower:int <- -1):int
                requires { lower >= -1 }
            {
                return x
            }
            """;
        var json = ContractJsonExporter.Export(new ContractExportSource("sample.old8", source));
        using var document = JsonDocument.Parse(json);
        var function = Assert.Single(document.RootElement.GetProperty("functions").EnumerateArray());
        Assert.Equal("sample.old8::floorAt(int,int)", function.GetProperty("id").GetString());
        Assert.Contains("lower >= -1", function.GetProperty("clauses")[0].GetProperty("text").GetString());
    }

}
