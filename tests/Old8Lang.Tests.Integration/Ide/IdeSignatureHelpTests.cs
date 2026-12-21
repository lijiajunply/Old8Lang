using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeSignatureHelpTests
{
    [Fact]
    public void FormatterShowsCurrentSignatureAndOneBasedParameter()
    {
        var help = new LspSignatureHelpResult(
            "PrintLine(value: any)",
            null,
            ActiveSignature: 0,
            ActiveParameter: 0,
            Parameters: ["value: any"]);

        Assert.Equal("PrintLine(value: any)  [参数 1]", SignatureHelpFormatter.Format(help));
    }

    [Fact]
    public void FormatterClampsParameterAndClearsMissingSignature()
    {
        var help = new LspSignatureHelpResult(
            "Add(a, b)",
            null,
            ActiveSignature: 0,
            ActiveParameter: 9,
            Parameters: ["a", "b"]);

        Assert.Equal("Add(a, b)  [参数 2]", SignatureHelpFormatter.Format(help));
        Assert.Equal("", SignatureHelpFormatter.Format(help with { ActiveSignatureLabel = " " }));
        Assert.Equal("", SignatureHelpFormatter.Format(null));
    }

    [Fact]
    public void PresentationSplitsTheActiveParameterFromTheCurrentSignature()
    {
        var help = new LspSignatureHelpResult(
            "Add(first, second)",
            null,
            ActiveSignature: 0,
            ActiveParameter: 1,
            Parameters: ["first", "second"]);

        var presentation = SignatureHelpFormatter.Present(help);

        Assert.Equal("Add(first, ", presentation.Prefix);
        Assert.Equal("second", presentation.ActiveParameter);
        Assert.Equal(")", presentation.Suffix);
        Assert.Equal("[参数 2]", presentation.ParameterLabel);
        Assert.Equal("Add(first, second)  [参数 2]", presentation.AccessibleText);
        Assert.Equal("Add(first, second)", presentation.Prefix + presentation.ActiveParameter + presentation.Suffix);
    }

    [Fact]
    public void PresentationHandlesDuplicateLabelsAndMissingParameterLabels()
    {
        var duplicate = new LspSignatureHelpResult(
            "Pair(item, item)",
            null,
            ActiveSignature: 0,
            ActiveParameter: 1,
            Parameters: ["item", "item"]);
        var presentation = SignatureHelpFormatter.Present(duplicate);
        Assert.Equal("Pair(item, ", presentation.Prefix);
        Assert.Equal("item", presentation.ActiveParameter);
        Assert.Equal(")", presentation.Suffix);

        var missing = new LspSignatureHelpResult(
            "Dynamic(...)",
            null,
            ActiveSignature: 0,
            ActiveParameter: 3,
            Parameters: ["not-in-label"]);
        var fallback = SignatureHelpFormatter.Present(missing);
        Assert.Equal("Dynamic(...)", fallback.Prefix);
        Assert.Equal("", fallback.ActiveParameter);
        Assert.Equal("", fallback.Suffix);
        Assert.Equal("[参数 4]", fallback.ParameterLabel);
    }
}
