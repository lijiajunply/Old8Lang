using Old8Lang.LangParser;

namespace Old8Lang.Tests.Backends.VirtualMachine.BytecodeSerialization;

public class TokenEnumCompatibilityTests
{
    [Theory]
    [InlineData(LangTokenType.Pipe, 7)]
    [InlineData(LangTokenType.String, 9)]
    [InlineData(LangTokenType.Question, 26)]
    [InlineData(LangTokenType.QuestionDot, 27)]
    [InlineData(LangTokenType.Assignment, 29)]
    [InlineData(LangTokenType.Arrow, 40)]
    [InlineData(LangTokenType.Null, 47)]
    [InlineData(LangTokenType.EndOfFile, 66)]
    [InlineData(LangTokenType.NullIdentityCheck, 124)]
    [InlineData(LangTokenType.FatArrow, 133)]
    [InlineData(LangTokenType.Record, 134)]
    [InlineData(LangTokenType.Required, 135)]
    public void ExistingTokens_KeepNumericValues(LangTokenType token, int expected)
    {
        Assert.Equal(expected, (int)token);
    }

    [Fact]
    public void NewTokens_AreAppendedAfterExistingTokens()
    {
        Assert.Equal(8, (int)LangTokenType.ReservedToken);
        Assert.True((int)LangTokenType.RawString > (int)LangTokenType.NullIdentityCheck);
        Assert.True((int)LangTokenType.QuestionLeftBracket > (int)LangTokenType.RawString);
        Assert.True((int)LangTokenType.PercentAssignment > (int)LangTokenType.NullishCoalescingAssignment);
        Assert.True((int)LangTokenType.Record > (int)LangTokenType.FatArrow);
        Assert.True((int)LangTokenType.Required > (int)LangTokenType.Record);
    }
}
