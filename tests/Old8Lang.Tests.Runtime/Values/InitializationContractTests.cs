using System.Text.Json;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.AsyncGeneration;
using Old8Lang.Bytecode.Core;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Profiler;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.Loading;
using Moq;

namespace Old8Lang.Tests.Runtime.Values;

public class InitializationContractTests
{
    [Fact]
    public void Summary_RequiresSessionWhenReadAndSupportsDeserialization()
    {
        var summary = new PerformanceSummary();
        Assert.Throws<InvalidOperationException>(() => summary.Session);
        Assert.Throws<ArgumentNullException>(() => summary.Session = null!);
        var restored = JsonSerializer.Deserialize<PerformanceSummary>("""{"Session":{"Name":"test"}}""");
        Assert.NotNull(restored);
        Assert.Equal("test", restored.Session.Name);
    }

    [Fact]
    public void YieldPoint_RequiresStatementWhenRead()
    {
        var point = new GeneratorAstScanner.YieldPoint();
        Assert.Throws<InvalidOperationException>(() => point.Statement);
        Assert.Throws<ArgumentNullException>(() => point.Statement = null!);
        var statement = new YieldStatement(IntLangValue.Create(1));
        point.Statement = statement;
        Assert.Same(statement, point.Statement);
    }

    [Fact]
    public void EnumMetadata_ReturnsItselfOnlyWhenCompatibleWithVisitorResult()
    {
        var template = new EnumTemplate("Color", new Dictionary<string, int>());
        var valueVisitor = new Mock<IVisitor<LangValueType>>().Object;
        var numberVisitor = new Mock<IVisitor<int>>().Object;
        Assert.Same(template, template.Accept(valueVisitor));
        Assert.Throws<InvalidOperationException>(() => template.Accept(numberVisitor));
    }

    [Fact]
    public async Task EmptyAsyncEnumerator_HasNoCurrentValue()
    {
        await using var enumerator = new EmptyAsyncEnumerable().GetAsyncEnumerator();
        Assert.False(await enumerator.MoveNextAsync());
        Assert.Throws<InvalidOperationException>(() => enumerator.Current);
    }

    [Fact]
    public void InstructionArrayOperand_RoundTripsNullElements()
    {
        var instruction = new Instruction(OpCode.LoadConst, new object?[] { "a", null, 42 });
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        instruction.WriteTo(writer);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var restored = Instruction.ReadFrom(reader);
        Assert.Equal(new object?[] { "a", null, 42 }, Assert.IsType<object?[]>(restored.Operand));
    }

    [Fact]
    public void InstructionOperand_UpdatesIntegerCacheOnEveryAssignment()
    {
        var instruction = new Instruction(OpCode.LoadConst, 7);
        var cached = typeof(Instruction).GetField("IntOperand", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Assert.NotNull(cached);
        Assert.Equal(7, cached.GetValue(instruction));
        instruction.Operand = "text";
        Assert.Equal(0, cached.GetValue(instruction));
        instruction.Operand = 42;
        Assert.Equal(42, cached.GetValue(instruction));
        instruction.Operand = null;
        Assert.Equal(0, cached.GetValue(instruction));
    }

    [Fact]
    public void CacheTryMethods_ExposeNonNullOnlyOnSuccess()
    {
        var modules = new CacheManager();
        Assert.False(modules.TryGetCached("module", out var missingBlock));
        Assert.Null(missingBlock);
        Assert.Throws<ArgumentNullException>(() => modules.AddToCache("module", null!));
        var block = new BlockStatement([]);
        modules.AddToCache("module", block);
        Assert.True(modules.TryGetCached("module", out var cachedBlock));
        Assert.Same(block, cachedBlock);

        var manager = new VariateManager();
        Assert.False(manager.TryGetCachedFunction("f", out var missingFunction));
        Assert.Null(missingFunction);
        Assert.Throws<ArgumentNullException>(() => manager.CacheFunctionReference("f", null!));
        var function = IntLangValue.Create(1);
        manager.CacheFunctionReference("f", function);
        Assert.True(manager.TryGetCachedFunction("f", out var cachedFunction));
        Assert.Same(function, cachedFunction);
    }

    [Fact]
    public void LookupTryMethods_RepresentMissingOutputsAccurately()
    {
        var symbols = new SymbolTableCache();
        Assert.False(symbols.TryGetFunctionSignature("missing", out var missingSignature));
        Assert.Null(missingSignature);
        Assert.False(symbols.TryGetClassMember("C", "missing", out var missingMember));
        Assert.Null(missingMember);
        symbols.CacheFunctionSignature("f", "(int)");
        symbols.CacheClassMember("C", "field", "Int");
        Assert.True(symbols.TryGetFunctionSignature("f", out var signature));
        Assert.Equal("(int)", signature);
        Assert.True(symbols.TryGetClassMember("C", "field", out var member));
        Assert.Equal("Int", member);
        Assert.Throws<ArgumentNullException>(() => symbols.CacheFunctionSignature("f", null!));
        Assert.Throws<ArgumentNullException>(() => symbols.CacheClassMember("C", "field", null!));

        var locals = new LocalManager();
        Assert.False(locals.TryGetCapturedLocal("x", out var missingLocal));
        Assert.Null(missingLocal);
        var captured = new CapturedLocal(0, typeof(int));
        locals.CapturedLocals["x"] = captured;
        Assert.True(locals.TryGetCapturedLocal("x", out var found));
        Assert.Same(captured, found);

        Assert.True(TypeLangValue.TryResolveBuiltinTypeName("int", out var canonicalName));
        Assert.Equal("Int", canonicalName);
        Assert.False(TypeLangValue.TryResolveBuiltinTypeName("missing", out var missingName));
        Assert.Null(missingName);
    }
}
