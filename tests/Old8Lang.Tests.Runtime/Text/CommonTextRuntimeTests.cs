using System.Globalization;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Runtime;

namespace Old8Lang.Tests.Text;

[Collection("Sequential")]
public class CommonTextRuntimeTests
{
    private static T WithCulture<T>(string cultureName, Func<T> action)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            return action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
        }
    }

    [Fact]
    public void FormatObject_UsesInvariantCulture()
    {
        var position = new Old8Lang.SourcePosition(1, 1);
        WithCulture("fr-FR", () =>
        {
            Assert.Equal("19.90", CommonTextRuntime.FormatObject(new DoubleLangValue(19.9), "F2", null, position));
            Assert.Equal("12.5%", CommonTextRuntime.FormatObject(new DoubleLangValue(0.125), "P1", null, position));
            Assert.Equal("000042", CommonTextRuntime.FormatObject(new IntLangValue(42), "D6", null, position));
            Assert.Equal("2A", CommonTextRuntime.FormatObject(new IntLangValue(42), "X", null, position));
            Assert.Equal("      19.9", CommonTextRuntime.FormatObject(new DoubleLangValue(19.9), null, 10, position));
            return 0;
        });
    }

    [Fact]
    public void ParseConversions_UseInvariantCultureAndRejectInvalidForms()
    {
        WithCulture("de-DE", () =>
        {
            Assert.Equal(42, CommonTextRuntime.ParseIntOrNull(" 42 "));
            Assert.Null(CommonTextRuntime.ParseIntOrNull("1,000"));
            Assert.Null(CommonTextRuntime.ParseIntOrNull("1_000"));
            Assert.Null(CommonTextRuntime.ParseIntOrNull("2147483648"));
            Assert.Equal(1.5, CommonTextRuntime.ParseDoubleOrNull("1.5"));
            Assert.Equal(350d, CommonTextRuntime.ParseDoubleOrNull("3.5e2"));
            Assert.Null(CommonTextRuntime.ParseDoubleOrNull("1,5"));
            Assert.Null(CommonTextRuntime.ParseDoubleOrNull("NaN"));
            Assert.Null(CommonTextRuntime.ParseDoubleOrNull("Infinity"));
            Assert.Null(CommonTextRuntime.ParseDoubleOrNull("1e999"));
            Assert.True(CommonTextRuntime.ParseBoolOrNull(" true "));
            Assert.False(CommonTextRuntime.ParseBoolOrNull("FALSE"));
            Assert.Null(CommonTextRuntime.ParseBoolOrNull("yes"));
            return 0;
        });
    }

    [Fact]
    public void StringOperations_EdgeCases()
    {
        var position = new Old8Lang.SourcePosition(1, 1);
        Assert.True(CommonTextRuntime.IsBlank(""));
        Assert.True(CommonTextRuntime.IsBlank(" \t\n"));
        Assert.False(CommonTextRuntime.IsBlank(" a "));
        Assert.Equal("data", CommonTextRuntime.RemovePrefix("prefix-data", "prefix-"));
        Assert.Equal("prefix-data", CommonTextRuntime.RemovePrefix("prefix-prefix-data", "prefix-"));
        Assert.Equal("prefix-data", CommonTextRuntime.RemovePrefix("prefix-data", ""));
        Assert.Equal("data", CommonTextRuntime.RemoveSuffix("data-suffix", "-suffix"));
        Assert.Equal("data-suffix", CommonTextRuntime.RemoveSuffix("data-suffix-suffix", "-suffix"));
        Assert.Equal("a", CommonTextRuntime.SubstringBefore("a:b:c", ":", position));
        Assert.Equal("b:c", CommonTextRuntime.SubstringAfter("a:b:c", ":", position));
        Assert.Equal("abc", CommonTextRuntime.SubstringBefore("abc", ":", position));
        Assert.Equal("abc", CommonTextRuntime.SubstringAfter("abc", ":", position));
        Assert.Throws<ArgumentError>(() => CommonTextRuntime.SubstringBefore("a:b", "", position));
        Assert.Throws<ArgumentError>(() => CommonTextRuntime.SubstringAfter("a:b", "", position));

        Assert.Equal(["a", "b", "c", "d", ""], CommonTextRuntime.Lines("a\r\nb\nc\rd\n"));
        Assert.Equal([""], CommonTextRuntime.Lines(""));
        Assert.Equal(["", ""], CommonTextRuntime.Lines("\n"));
        Assert.Equal("  a\r\n\r\n  b\n  c", CommonTextRuntime.Indent("a\r\n\r\nb\nc", 2, position));
        Assert.Throws<ArgumentError>(() => CommonTextRuntime.Indent("x", -1, position));

        Assert.Equal("😀", CommonTextRuntime.Truncate("😀a", 1, position));
        Assert.Equal("e\u0301", CommonTextRuntime.Truncate("e\u0301x", 1, position));
        Assert.Equal("", CommonTextRuntime.Truncate("abc", 0, position));
        Assert.Equal("abc", CommonTextRuntime.Truncate("abc", 5, position));
        Assert.Throws<ArgumentError>(() => CommonTextRuntime.Truncate("x", -1, position));
    }

    [Fact]
    public void FormatObject_TypeMismatchAndAlignmentBounds()
    {
        var position = new Old8Lang.SourcePosition(2, 3);
        var mismatch = Assert.Throws<TypeError>(() =>
            CommonTextRuntime.FormatObject(new StringLangValue("abc"), "F2", null, position));
        Assert.Contains("F2", mismatch.Message);
        Assert.Throws<ArgumentError>(() =>
            CommonTextRuntime.FormatObject(new IntLangValue(1), null, 4097, position));
    }

    [Fact]
    public void RuntimeStringOperations_PreserveLiteralBackslashes()
    {
        var raw = StringLangValue.CreateRaw("c:\\temp\\new");
        var suffix = StringLangValue.Create("!");

        var combined = Assert.IsType<StringLangValue>(raw.Plus(suffix));

        Assert.Equal("c:\\temp\\new!", combined.Value);
    }
}
