using Old8Lang.Semantic;

namespace Old8Lang.Tests.Runtime.Semantic;

/// <summary>requires 静态检查的已知标量：只报告必然违反，循环、异常、闭包与跨函数写回后不沿用旧值。</summary>
public class ContractFactsStaticTests
{
    private static StaticSemanticDiagnostic[] ContractDiagnostics(string source) =>
        [.. StaticSemanticAnalysis.AnalyzeText(source, uri: "file:///memory/contract_facts.old8",
                level: TypeCheckLevel.Strict).Diagnostics
            .Where(diagnostic => diagnostic.Code is StaticDiagnosticCodes.ContractPreconditionViolation
                or StaticDiagnosticCodes.ContractPostconditionViolation
                or StaticDiagnosticCodes.ContractDeclarationInvalid)];

    [Theory]
    [InlineData("""
        func need(n:int):int requires { n > 0 } { return n }
        func a():int {
          x <- -1
          if x > 0 { return need(x) }
          y <- x > 0 and need(x) > 0
          z <- x > 0 ? need(x) : 0
          while x > 0 { need(x) }
          for i <- 0, i < x, i++ { need(x) }
          switch x {
            case 5 { need(x) }
            default { z <- 1 } }
          for j <- 0, j < 2, j++ { if j > 0 { need(j) } }
          return z }
        PrintLine(a())
        func b():int {
          x <- -1
          defer { need(x) }
          x <- 5
          return x }
        PrintLine(b())
        func c():int {
          x <- 0
          y <- x++
          return need(x) }
        PrintLine(c())
        func d():int ensures { result == 1 } {
          x <- 0
          y <- x++
          return x }
        PrintLine(d())
        total <- 0
        func bump():int {
          total <- 1
          return 0 }
        func e():int ensures { result == 1 } {
          total <- 0
          y <- bump()
          return total }
        PrintLine(e())
        class K {
          private n:int <- 0
          func up():int {
            this.n <- 3
            return 0 }
          public func go():int {
            this.n <- -1
            this.up()
            return need(this.n) } }
        PrintLine(K().go())
        [h, ..rest] <- [-1, 2]
        h <- -1
        [h, ..rest] <- [4, 5]
        PrintLine(need(h))
        """)]
    [InlineData("""
        func need(n:int):int requires { n > 0 } { return n }
        func t():int {
          x <- -1
          r <- 0
          for i in [1,2] {
            if i == 2 { r <- need(x) }
            x <- 5 }
          return r }
        PrintLine(t())
        """)]
    [InlineData("""
        func need(n:int):int requires { n > 0 } { return n }
        func t():int {
          x <- -1
          i <- 0
          while i < 2 {
            if i == 1 { need(x) }
            x <- 5
            i++ }
          return x }
        PrintLine(t())
        g <- -1
        func setg() { g <- 7 }
        setg()
        PrintLine(need(g))
        """)]
    [InlineData("""
        func need(n:int):int requires { n > 0 } { return n }
        func t(c:bool):int {
          x <- -1
          try { x <- 5
           if c { throw "a" } } catch e { return need(x) }
          return need(x) }
        PrintLine(t(true))
        func tt():int {
          x <- -1
          try { return 1 } finally { x <- 3
           need(x) }
          return 0 }
        PrintLine(tt())
        func sw(k:int):int {
          x <- -1
          switch k {
           case 1 { x <- 4 }
           default { x <- 6 } }
          return need(x) }
        PrintLine(sw(1))
        (p, q) <- (-1, -2)
        p <- -3
        (p, q) <- (4, 5)
        PrintLine(need(p))
        """)]
    public void ValuesThatMayChangeOrNeverRun_AreNotReported(string source) =>
        Assert.Empty(ContractDiagnostics(source));

    [Fact]
    public void DefiniteViolations_AreStillReported()
    {
        var diagnostics = ContractDiagnostics("""
            func need(n:int):int requires { n > 0 } { return n }
            func a():int {
              x <- -1
              return need(x) }
            func b(f:bool):int {
              x <- -2 * 3
              if f { x <- -4 } else { x <- -4 }
              return need(x) }
            func c():int {
              for i in [1] { z <- i }
              x <- -1
              if x < 0 { return need(x) }
              return 0 }
            need(-1)
            """);
        Assert.Equal([4, 8, 12, 14], [.. diagnostics.Select(diagnostic => diagnostic.Line)]);
        Assert.All(diagnostics, diagnostic =>
            Assert.Equal(StaticDiagnosticCodes.ContractPreconditionViolation, diagnostic.Code));
    }
}
