using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Tests.Integration.Ide;

public class DocumentPathConverterTests
{
    [Theory]
    [InlineData("/c:/Users/Mixed/a.old8", "C:\\Users\\Mixed\\a.old8")]
    [InlineData("c:\\Users\\a.old8", "C:\\Users\\a.old8")]
    [InlineData("D:\\a.old8", "D:\\a.old8")]
    [InlineData("\\\\server\\share\\a.old8", "\\\\server\\share\\a.old8")]
    [InlineData("/tmp/a.old8", "/tmp/a.old8")]
    public void NormalizeWindowsPath_OnlyUnifiesDriveSpelling(string path, string expected) =>
        Assert.Equal(expected, DocumentPathConverter.NormalizeWindowsPath(path));
}
