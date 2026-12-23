using Old8Lang.Error;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Lexing;

public class ContextualKeywordRegistryTests
{
    [Theory]
    [InlineData("get", ContextualKeywordType.Get)]
    [InlineData("set", ContextualKeywordType.Set)]
    [InlineData("init", ContextualKeywordType.Init)]
    [InlineData("nameof", ContextualKeywordType.Nameof)]
    [InlineData("dsl", ContextualKeywordType.Dsl)]
    [InlineData("cdecl", ContextualKeywordType.Cdecl)]
    [InlineData("stdcall", ContextualKeywordType.StdCall)]
    [InlineData("winapi", ContextualKeywordType.WinApi)]
    [InlineData("union", ContextualKeywordType.Union)]
    [InlineData("requires", ContextualKeywordType.Requires)]
    [InlineData("ensures", ContextualKeywordType.Ensures)]
    [InlineData("invariant", ContextualKeywordType.Invariant)]
    [InlineData("result", ContextualKeywordType.Result)]
    public void ContextualWord_StaysIdentifier_WithRegisteredIdentity(string word, ContextualKeywordType identity)
    {
        var token = Assert.Single(LangTokenizer.Tokenize(word), t => t.Type != LangTokenType.EndOfFile);
        Assert.Equal(LangTokenType.Identifier, token.Type);
        Assert.Equal(word, token.Value);
        Assert.Equal(identity, token.ContextualKeyword);
        Assert.True(ContextualKeywordRegistry.TryGet(word, out var resolved));
        Assert.Equal(identity, resolved);
    }

    [Theory]
    [InlineData("record", LangTokenType.Record)]
    [InlineData("required", LangTokenType.Required)]
    public void ReservedKeyword_ProducesDedicatedToken_WithoutContextualIdentity(
        string word, LangTokenType expectedType)
    {
        var token = Assert.Single(LangTokenizer.Tokenize(word), t => t.Type != LangTokenType.EndOfFile);
        Assert.Equal(expectedType, token.Type);
        Assert.Equal(word, token.Value);
        Assert.Null(token.ContextualKeyword);
        Assert.False(ContextualKeywordRegistry.TryGet(word, out _));
        Assert.DoesNotContain(ContextualKeywordRegistry.Definitions, d => d.Spelling == word);
    }

    [Fact]
    public void ReservedKeywords_AreRegisteredAsFormalKeywords()
    {
        var keywordNames = Enum.GetNames<KeywordType>();
        Assert.Contains("Record", keywordNames);
        Assert.Contains("Required", keywordNames);

        var contextualNames = Enum.GetNames<ContextualKeywordType>();
        Assert.DoesNotContain("Record", contextualNames);
        Assert.DoesNotContain("Required", contextualNames);
    }

    [Fact]
    public void ContextualEnumValues_AreUnchanged()
    {
        Assert.Equal(2, (int)ContextualKeywordType.Get);
        Assert.Equal(3, (int)ContextualKeywordType.Set);
        Assert.Equal(4, (int)ContextualKeywordType.Init);
        Assert.Equal(5, (int)ContextualKeywordType.Nameof);
        Assert.Equal(6, (int)ContextualKeywordType.Dsl);
        Assert.Equal(8, (int)ContextualKeywordType.Cdecl);
        Assert.Equal(9, (int)ContextualKeywordType.StdCall);
        Assert.Equal(10, (int)ContextualKeywordType.WinApi);
        Assert.Equal(11, (int)ContextualKeywordType.Union);
        Assert.Equal(12, (int)ContextualKeywordType.Requires);
        Assert.Equal(13, (int)ContextualKeywordType.Ensures);
        Assert.Equal(14, (int)ContextualKeywordType.Invariant);
        Assert.Equal(15, (int)ContextualKeywordType.Result);
        Assert.Equal(16, (int)ContextualKeywordType.Type);
        Assert.Equal(17, (int)ContextualKeywordType.Distinct);
        Assert.Equal(18, (int)ContextualKeywordType.Old);
        Assert.Equal(19, (int)ContextualKeywordType.Value);
        Assert.Equal(20, (int)ContextualKeywordType.Scope);
        Assert.Equal(21, (int)ContextualKeywordType.Comptime);

        var definitions = ContextualKeywordRegistry.Definitions
            .Select(d => d.Spelling)
            .OrderBy(spelling => spelling, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            ["cdecl", "comptime", "distinct", "dsl", "ensures", "get", "init", "invariant", "nameof", "old", "requires", "result", "scope", "set", "stdcall", "type", "union", "value", "winapi"],
            definitions);
    }

    [Theory]
    [InlineData("recordx")]
    [InlineData("record_1")]
    [InlineData("_record")]
    [InlineData("record1")]
    [InlineData("myrecord")]
    [InlineData("requiredValue")]
    [InlineData("required_1")]
    [InlineData("_required")]
    [InlineData("required1")]
    [InlineData("myrequired")]
    [InlineData("Record")]
    [InlineData("Required")]
    [InlineData("RECORD")]
    public void ReservedKeyword_RequiresFullWordBoundary(string word)
    {
        var token = Assert.Single(LangTokenizer.Tokenize(word), t => t.Type != LangTokenType.EndOfFile);
        Assert.Equal(LangTokenType.Identifier, token.Type);
        Assert.Equal(word, token.Value);
        Assert.Null(token.ContextualKeyword);
    }

    [Theory]
    [InlineData("CDECL", ContextualKeywordType.Cdecl, "CDECL")]
    [InlineData("StdCall", ContextualKeywordType.StdCall, "StdCall")]
    [InlineData("WinApi", ContextualKeywordType.WinApi, "WinApi")]
    public void CallingConvention_IgnoresCase_AndKeepsSourceSpelling(
        string word, ContextualKeywordType identity, string value)
    {
        var token = Assert.Single(LangTokenizer.Tokenize(word), t => t.Type != LangTokenType.EndOfFile);
        Assert.Equal(LangTokenType.Identifier, token.Type);
        Assert.Equal(value, token.Value);
        Assert.Equal(identity, token.ContextualKeyword);
    }

    [Theory]
    [InlineData("// record required get set init nameof dsl\nPrintLine(\"record required\")")]
    [InlineData("\"\"\"\nrecord required get set init\n\"\"\"")]
    [InlineData("s <- $\"record required get set init\"")]
    public void KeywordSpellings_InsideStringsAndComments_AreNotTagged(string source)
    {
        var tokens = LangTokenizer.Tokenize(source);
        Assert.DoesNotContain(tokens, t => t.Type is LangTokenType.Record or LangTokenType.Required);
        Assert.DoesNotContain(tokens, t => t.Type == LangTokenType.Identifier && t.ContextualKeyword != null);
    }

    [Fact]
    public void FunctionSpelling_IsNotRegisteredAsContextualKeyword()
    {
        var token = Assert.Single(LangTokenizer.Tokenize("function"), t => t.Type != LangTokenType.EndOfFile);
        Assert.Equal(LangTokenType.Identifier, token.Type);
        Assert.Null(token.ContextualKeyword);
        Assert.False(ContextualKeywordRegistry.TryGet("function", out _));
    }

    [Fact]
    public void FunctionTypeName_RemainsUsable_AndClassMemberMisuseIsRejected()
    {
        const string typeCode = "func apply(cb:function):void {}";
        var typeTokens = LangTokenizer.Tokenize(typeCode);
        var typeProgram = new Old8Lang.LangParser.LangParser(typeTokens, typeCode).ParseProgram();
        Assert.True(typeProgram.Total > 0);

        const string misuse = "class A { static function f() -> void {} }";
        var misuseTokens = LangTokenizer.Tokenize(misuse);
        var error = Assert.Throws<SyntaxError>(() =>
            new Old8Lang.LangParser.LangParser(misuseTokens, misuse).ParseProgram());
        Assert.Contains("func", error.Message);
    }

    [Fact]
    public void GlobalReservedKeyword_IsNotReclassifiedAsContextual()
    {
        var token = Assert.Single(LangTokenizer.Tokenize("let"), t => t.Type != LangTokenType.EndOfFile);
        Assert.Equal(LangTokenType.Let, token.Type);
        Assert.Null(token.ContextualKeyword);
    }

    [Fact]
    public void SameNameIdentifiers_RemainValidDeclarations()
    {
        const string code = """
            func nameof(x):int { return x + 1 }
            func init(v:int):int { return v * 2 }
            get <- 3
            set <- 4
            init <- 5
            dsl <- 6
            function <- 7
            func use(get:int, set:int, init:int, dsl:int, function:int):int {
                return get + set + init + dsl + function + nameof(init)
            }
            PrintLine(use(1, 2, 3, 4, 5).ToStr())
            """;
        var tokens = LangTokenizer.Tokenize(code);
        var program = new Old8Lang.LangParser.LangParser(tokens, code).ParseProgram();
        Assert.True(program.Total > 0);
    }

    [Theory]
    [InlineData("record")]
    [InlineData("required")]
    public void ReservedKeyword_IsRejectedInNamingAndReferencePositions(string word)
    {
        var snippets = new[]
        {
            $"{word} <- 1",
            $"{word}:int <- 1",
            $"func use({word}:int) -> int {{ return 1 }}",
            $"func {word}() -> int {{ return 1 }}",
            $"class A {{ public {word}:int }}",
            $"class A {{ public func {word}() -> void {{}} }}",
            $"record R({word}:int) {{}}",
            $"PrintLine({word})"
        };

        foreach (var code in snippets)
        {
            var tokens = LangTokenizer.Tokenize(code);
            var error = Assert.Throws<SyntaxError>(() =>
                new Old8Lang.LangParser.LangParser(tokens, code).ParseProgram());
            Assert.Equal(SyntaxError.ErrorCode, ((Old8Exception)error).ErrorCode);
            Assert.True(error.Position.Line >= 1);
        }
    }

    [Theory]
    [InlineData(@"\record <- 1")]
    [InlineData(@"\required")]
    public void NoEscapeSyntax_IsIntroducedForReservedKeywords(string code)
    {
        var error = Assert.Throws<SyntaxError>(() => LangTokenizer.Tokenize(code));
        Assert.Contains("无法识别的字符", error.Message);
    }

    [Theory]
    [InlineData("abstract class A { abstract func f() -> 1 }")]
    [InlineData("f(a: 1, ...[2])")]
    public void RetractedOrRejectedSyntax_ThrowsSyntaxError(string code)
    {
        var tokens = LangTokenizer.Tokenize(code);
        Assert.Throws<SyntaxError>(() =>
            new Old8Lang.LangParser.LangParser(tokens, code).ParseProgram());
    }

    [Fact]
    public void AbstractMethodFatArrow_IsRejectedWithArrowHint()
    {
        const string code = "abstract class A { abstract func f() -> 1 }";
        var tokens = LangTokenizer.Tokenize(code);
        var error = Assert.Throws<SyntaxError>(() =>
            new Old8Lang.LangParser.LangParser(tokens, code).ParseProgram());
        Assert.Contains("->", error.Message);
        Assert.Contains("->", error.Message);
    }

    [Fact]
    public void SelectiveImport_FromIsKeywordToken()
    {
        var tokens = LangTokenizer.Tokenize("from Math import Sin");
        Assert.Equal(LangTokenType.From, tokens[0].Type);
        Assert.Null(tokens[0].ContextualKeyword);
    }
}
